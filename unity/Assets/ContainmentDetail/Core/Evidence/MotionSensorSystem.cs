using System.Collections.Generic;
using System.Numerics;
using ContainmentDetail.Core.Sim;

namespace ContainmentDetail.Core.Evidence
{
    /// <summary>
    /// Runs every deployed motion sensor: edge-triggered detection with an
    /// arming delay, hysteresis and a rearm cooldown, emitting Started/Ended
    /// episode pairs into the ledger.
    ///
    /// Everything here is server-private runtime state. Clients receive
    /// observations; they never see detector internals, because internals they
    /// could see are internals they could predict around.
    ///
    /// Why edge-triggered and not level-triggered-with-dedup: a level trigger
    /// emits every tick and then leans on ledger queries to suppress spam,
    /// which puts an O(n) read on the hot path and makes append order depend on
    /// query heuristics — breaking the determinism the seq contract relies on.
    /// The edge is computed here, from state this system owns, and the ledger
    /// is write-only from its point of view.
    /// </summary>
    public sealed class MotionSensorSystem
    {
        /// <summary>Ticks after deployment before the sensor arms (~1.5s at 30Hz). Without this, every deployment logs its own deployer as junk record #1.</summary>
        public const int ArmingTicks = 45;

        public const float DetectionRadiusMetres = 4f;

        /// <summary>Quiet ticks before an open episode closes (~0.5s).</summary>
        public const int HysteresisTicks = 15;

        /// <summary>Ticks after an episode closes before a new one may open (~1s).</summary>
        public const int RearmTicks = 30;

        /// <summary>Per-tick displacement below this is standing still, not motion.</summary>
        public const float MotionEpsilonMetres = 0.01f;

        sealed class SensorRuntime
        {
            public string DeployedId;
            public Vector3 Position;
            public int ArmedAtTick;
            public bool EpisodeOpen;
            public int EpisodeStartTick;
            public int LastMotionTick;
            public int RearmedAtTick;
        }

        // A list in deployment order, not a dictionary: multiple sensors firing
        // on the same tick must append in a deterministic order, and dictionary
        // iteration order is not part of anyone's contract.
        readonly List<SensorRuntime> _sensors = new List<SensorRuntime>();
        readonly Dictionary<string, Vector3> _lastPositions = new Dictionary<string, Vector3>();

        public void OnDeployed(string deployedId, Vector3 position, int tick)
        {
            _sensors.Add(new SensorRuntime
            {
                DeployedId = deployedId,
                Position = position,
                ArmedAtTick = tick + ArmingTicks,
                RearmedAtTick = tick,
            });
        }

        /// <summary>
        /// Forgets a departed player's last position immediately. Without this,
        /// a player removed and re-added under the same id would be compared
        /// against their pre-departure position — one tick of fabricated
        /// displacement, and a phantom record in an append-only archive.
        /// </summary>
        public void ForgetPlayer(string id) => _lastPositions.Remove(id);

        /// <summary>
        /// A retrieved sensor flushes its open episode before it goes — the
        /// evidence it gathered is real even if the instrument left the field.
        /// </summary>
        public void OnRetrieved(string deployedId, int tick, EvidenceLedger ledger)
        {
            for (int i = 0; i < _sensors.Count; i++)
            {
                if (_sensors[i].DeployedId != deployedId) continue;
                if (_sensors[i].EpisodeOpen) CloseEpisode(_sensors[i], tick, ledger);
                _sensors.RemoveAt(i);
                return;
            }
        }

        /// <summary>
        /// Called once per simulation tick, after movement has been applied, so
        /// sensors observe the tick's final positions.
        ///
        /// The optional extra mover is the anomaly: to a motion sensor it is a
        /// mover like any other, and the record it produces is byte-identical
        /// in shape to one a player produces — no subject on the wire, which
        /// is precisely the investigation game. Who tripped what lives in
        /// provenance, server-side.
        /// </summary>
        public void Step(
            int tick,
            IReadOnlyDictionary<string, PlayerState> players,
            EvidenceLedger ledger,
            string extraMoverId = null,
            Vector3 extraMoverPosition = default)
        {
            // Who moved this tick. Sorted ids keep every downstream decision
            // independent of dictionary iteration order.
            var moved = new List<(string Id, Vector3 Position)>();
            foreach (var pair in players)
            {
                var current = pair.Value.Position;
                if (_lastPositions.TryGetValue(pair.Key, out var last))
                {
                    float dx = current.X - last.X;
                    float dz = current.Z - last.Z;
                    if (dx * dx + dz * dz > MotionEpsilonMetres * MotionEpsilonMetres)
                        moved.Add((pair.Key, current));
                }
                _lastPositions[pair.Key] = current;
            }

            if (extraMoverId != null)
            {
                if (_lastPositions.TryGetValue(extraMoverId, out var last))
                {
                    float dx = extraMoverPosition.X - last.X;
                    float dz = extraMoverPosition.Z - last.Z;
                    if (dx * dx + dz * dz > MotionEpsilonMetres * MotionEpsilonMetres)
                        moved.Add((extraMoverId, extraMoverPosition));
                }
                _lastPositions[extraMoverId] = extraMoverPosition;
            }

            moved.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));

            // Belt-and-braces sweep for departed players. ForgetPlayer is the
            // real mechanism; this runs unconditionally because a count-based
            // guard misses the remove-one-add-one case where counts are equal.
            var stale = new List<string>();
            foreach (var id in _lastPositions.Keys)
                if (!players.ContainsKey(id) && id != extraMoverId) stale.Add(id);
            foreach (var id in stale) _lastPositions.Remove(id);

            foreach (var sensor in _sensors)
            {
                if (tick < sensor.ArmedAtTick) continue;

                string subject = null;
                int inRadius = 0;
                foreach (var mover in moved)
                {
                    if (Movement.DistanceXZ(mover.Position, sensor.Position) > DetectionRadiusMetres)
                        continue;
                    inRadius++;
                    subject = mover.Id;
                }
                bool motion = inRadius > 0;

                if (sensor.EpisodeOpen)
                {
                    if (motion)
                    {
                        sensor.LastMotionTick = tick;
                    }
                    else if (tick - sensor.LastMotionTick >= HysteresisTicks)
                    {
                        CloseEpisode(sensor, tick, ledger);
                    }
                }
                else if (motion && tick - sensor.RearmedAtTick >= RearmTicks)
                {
                    sensor.EpisodeOpen = true;
                    sensor.EpisodeStartTick = tick;
                    sensor.LastMotionTick = tick;

                    ledger.Append(
                        Draft(sensor, ObservationKind.MotionStarted, 0),
                        // Identity is provenance, never record: exactly one
                        // candidate names them, more than one is ambiguity.
                        new ObservationProvenance(inRadius == 1 ? subject : string.Empty, string.Empty),
                        tick);
                }
            }
        }

        void CloseEpisode(SensorRuntime sensor, int tick, EvidenceLedger ledger)
        {
            ledger.Append(
                Draft(sensor, ObservationKind.MotionEnded, sensor.LastMotionTick - sensor.EpisodeStartTick),
                new ObservationProvenance(string.Empty, string.Empty),
                tick);

            sensor.EpisodeOpen = false;
            sensor.RearmedAtTick = tick;
        }

        static ObservationDraft Draft(SensorRuntime sensor, ObservationKind kind, int durationTicks) =>
            new ObservationDraft(
                kind,
                EvidenceType.Instrumental,
                EvidenceDimension.Presence,
                Reliability.Confirmed,
                IntegrityStatus.Intact,
                SourceKind.Instrument,
                sensor.DeployedId,
                "motion",
                sensor.Position,
                durationTicks);
    }
}
