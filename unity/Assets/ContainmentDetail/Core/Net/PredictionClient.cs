using System.Collections.Generic;
using System.Numerics;
using ContainmentDetail.Core.Sim;

namespace ContainmentDetail.Core.Net
{
    /// <summary>
    /// Client-side prediction and reconciliation for the local player.
    ///
    /// Lives in Core, with no engine and no transport, because that is what
    /// makes it testable under simulated latency — and prediction that has
    /// never been tested under latency is prediction you have no reason to
    /// trust. NGO ships no prediction of its own (see docs/NETCODE.md); this is
    /// the replacement, and it is the same algorithm the retired browser
    /// prototype ran.
    ///
    /// The loop:
    ///   1. every tick, apply the input locally and remember it
    ///   2. when a snapshot arrives, discard inputs the server has applied
    ///   3. replay what is left on top of the server's confirmed position
    ///   4. ease toward that result rather than snapping, unless it is far
    ///
    /// Only the local player is predicted. Remote players come from snapshots
    /// as-is — predicting other people's input is guesswork with no upside.
    /// </summary>
    public sealed class PredictionClient
    {
        /// <summary>Beyond this divergence, snap — easing would visibly crawl.</summary>
        public const float SnapThresholdMetres = 2f;

        /// <summary>Fraction of remaining error removed per correction.</summary>
        public const float CorrectionRate = 0.2f;

        readonly List<InputCommand> _pending = new List<InputCommand>();
        readonly float _tickSeconds;

        IReadOnlyList<Sim.Aabb> _solids;

        /// <summary>
        /// The solids prediction collides with, rebuilt by the host from door
        /// state in each snapshot. Both ends must run the same geometry or the
        /// player rubber-bands at every wall; a door whose state is one
        /// round-trip stale mispredicts briefly and reconciles, which is the
        /// same bargain every predicted quantity makes.
        /// </summary>
        public void SetSolids(IReadOnlyList<Sim.Aabb> solids) => _solids = solids;

        public PredictionClient(float tickSeconds = SimConfig.TickSeconds)
            => _tickSeconds = tickSeconds;

        /// <summary>Where the local player is drawn.</summary>
        public Vector3 Predicted { get; private set; }

        /// <summary>The server's last word on where the local player is.</summary>
        public Vector3 Confirmed { get; private set; }

        /// <summary>Inputs sent but not yet acknowledged.</summary>
        public int PendingCount => _pending.Count;

        /// <summary>Divergence measured at the last snapshot, before easing.</summary>
        public float LastCorrection { get; private set; }

        public int LastAck { get; private set; }

        /// <summary>
        /// The injury speed law as this client last heard it — the server's
        /// quantized byte, adopted verbatim, applied to live prediction and
        /// replay alike. Both ends multiply the same constant by the same
        /// byte, which is what makes steady state bit-identical.
        /// </summary>
        public byte SpeedPct { get; private set; } = 100;

        int _lastSnapshotTick = -1;

        /// <summary>Applies an input locally and remembers it for replay.</summary>
        public void RecordInput(InputCommand command)
        {
            _pending.Add(command);
            Predicted = Movement.ApplyMoveIntent(
                Predicted, command.MoveX, command.MoveZ, _tickSeconds, _solids, SpeedPct);
        }

        /// <summary>Legacy shape: keeps the current speed law. Position rules unchanged.</summary>
        public void ApplySnapshot(Vector3 confirmedPosition, int ackSeq) =>
            ApplySnapshot(confirmedPosition, ackSeq, SpeedPct, _lastSnapshotTick);

        /// <summary>
        /// Reconciles against the server.
        ///
        /// <paramref name="ackSeq"/> is a high-water mark: the newest input the
        /// server has applied. That is what makes packet loss self-healing — a
        /// lost input is never acknowledged individually, but a later ack
        /// clears it along with everything older, and the client converges on
        /// server truth instead of replaying a movement that never happened.
        ///
        /// <paramref name="speedPct"/> is gated on <paramref name="snapshotTick"/>,
        /// NOT on the ack: an injury can land on a tick that consumed no
        /// input, so two snapshots can carry equal acks and different speed
        /// laws — ack ordering cannot protect the byte, tick ordering can.
        /// Adopted BEFORE the replay, so pending inputs replay at the
        /// snapshot's law, which is bit-for-bit what the server will do with
        /// them.
        /// </summary>
        public void ApplySnapshot(Vector3 confirmedPosition, int ackSeq, byte speedPct, int snapshotTick)
        {
            if (snapshotTick >= _lastSnapshotTick)
            {
                SpeedPct = speedPct;
                _lastSnapshotTick = snapshotTick;
            }

            // A snapshot that arrives after a newer one — the exact reordering
            // SimulatedLink exists to model — must not drag Confirmed backwards
            // and replay pending inputs on top of a stale position. Equal acks
            // stay idempotent: same ack means same confirmed position under
            // current rules, and applying it twice changes nothing.
            if (ackSeq < LastAck) return;

            Confirmed = confirmedPosition;
            LastAck = ackSeq;

            _pending.RemoveAll(command => command.Seq <= LastAck);

            var replayed = confirmedPosition;
            foreach (var command in _pending)
                replayed = Movement.ApplyMoveIntent(
                    replayed, command.MoveX, command.MoveZ, _tickSeconds, _solids, SpeedPct);

            LastCorrection = Movement.DistanceXZ(replayed, Predicted);

            Predicted = LastCorrection > SnapThresholdMetres
                ? replayed
                : new Vector3(
                    Predicted.X + (replayed.X - Predicted.X) * CorrectionRate,
                    replayed.Y,
                    Predicted.Z + (replayed.Z - Predicted.Z) * CorrectionRate);
        }

        /// <summary>Called on reconnect: the old session's inputs mean nothing.</summary>
        public void Reset(Vector3 position)
        {
            _pending.Clear();
            Predicted = position;
            Confirmed = position;
            LastAck = 0;
            LastCorrection = 0f;
            SpeedPct = 100;
            _lastSnapshotTick = -1;
        }
    }
}
