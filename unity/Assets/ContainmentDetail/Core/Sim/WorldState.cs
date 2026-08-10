using System.Collections.Generic;
using System.Numerics;
using ContainmentDetail.Core.Anomaly;
using ContainmentDetail.Core.Evidence;
using ContainmentDetail.Core.Items;

namespace ContainmentDetail.Core.Sim
{
    /// <summary>
    /// Authoritative world simulation.
    ///
    /// No engine types, no networking, no serialisation, no timers. That is
    /// what makes the deterministic simulation tests GDD 21.4 asks for possible
    /// at all — they run headless, without play mode, in milliseconds.
    ///
    /// Ported from the browser prototype's world.ts, whose behaviour is proven
    /// by 14 tests and a wire-protocol smoke test. The rules are carried over
    /// deliberately, not reinvented.
    /// </summary>
    public sealed class WorldState
    {
        readonly MapDefinition _map;

        readonly Dictionary<string, PlayerState> _players = new Dictionary<string, PlayerState>();
        readonly Dictionary<string, CrateState> _crates = new Dictionary<string, CrateState>();

        /// <summary>
        /// Queued inputs per player, consumed one per tick.
        ///
        /// A queue rather than a latest-wins slot because the client predicts
        /// each input as exactly one tick of movement. Dropping an input that
        /// arrived in the same gap as another would make the client's replay
        /// include movement the server never applied, and every burst would end
        /// in a correction.
        ///
        /// Consuming rather than repeating also means a client that stops
        /// sending stops moving. The alternative fails badly: engines and
        /// browsers alike throttle background work, and a repeating input would
        /// send that player sliding across the map unattended.
        /// </summary>
        readonly Dictionary<string, Queue<InputCommand>> _inputQueues =
            new Dictionary<string, Queue<InputCommand>>();

        /// <summary>Highest seq accepted into the queue, per player.</summary>
        readonly Dictionary<string, int> _lastAcceptedSeq = new Dictionary<string, int>();

        /// <summary>Highest seq actually applied, per player. Echoed to clients.</summary>
        readonly Dictionary<string, int> _ackSeq = new Dictionary<string, int>();

        int _tick;

        /// <summary>The arena: the deterministic physics fixture every systems test stands on.</summary>
        public WorldState() : this(Maps.Arena) { }

        /// <summary>
        /// A world seeded from a map. Injection at construction, never a
        /// post-hoc LoadMap — crates, doors and circuits seed here, and
        /// swapping a live map would strand all of them.
        /// </summary>
        public WorldState(MapDefinition map)
        {
            _map = map;

            for (int i = 0; i < map.CratePositions.Count; i++)
            {
                string id = $"crate-{i + 1}";
                _crates[id] = new CrateState
                {
                    Id = id,
                    Position = map.CratePositions[i],
                    HeldBy = null,
                };
            }

            SeedInfrastructure();
        }

        /// <summary>The map this world runs. Geometry both ends compile; never wire data.</summary>
        public MapDefinition Map => _map;

        public int Tick => _tick;
        public int PlayerCount => _players.Count;

        /// <summary>
        /// Seats a player — unless the mission is already over. A completed
        /// mission seats nobody, and returns null to say so: seating a late
        /// joiner would flip <see cref="MissionComplete"/> back to false,
        /// un-ending the mission every extracted player already finished
        /// (and wedging every debrief screen over a world that quietly
        /// resumed). The caller decides what a refused seat sees — the
        /// networked host sends the debrief.
        /// </summary>
        public PlayerState AddPlayer(string id, string name)
        {
            if (MissionComplete) return null;

            var player = new PlayerState
            {
                Id = id,
                Name = name,
                Position = _map.Spawn,
                Yaw = 0f,
                Carrying = null,
            };

            _players[id] = player;
            _inputQueues[id] = new Queue<InputCommand>();
            _lastAcceptedSeq[id] = 0;
            _ackSeq[id] = 0;

            // Sticky, never cleared: the isolation source needs to know a
            // squad EXISTED, because the live count reads the last teammate
            // leaving as relief (see StressSystem).
            if (_players.Count > 1) _hadSquad = true;

            return player;
        }

        bool _hadSquad;

        /// <summary>
        /// Renames without disturbing position or carry state.
        ///
        /// Separate from AddPlayer on purpose: reusing AddPlayer here would
        /// reset Carrying to null while the crate kept HeldBy pointing at this
        /// player, stranding it permanently. That was a real bug in the
        /// TypeScript original.
        /// </summary>
        public bool RenamePlayer(string id, string name)
        {
            if (!_players.TryGetValue(id, out var player)) return false;
            player.Name = name;
            return true;
        }

        /// <summary>Drops anything the player was carrying rather than deleting it with them.</summary>
        public void RemovePlayer(string id)
        {
            if (_players.TryGetValue(id, out var player) && player.Carrying != null)
            {
                if (_crates.TryGetValue(player.Carrying, out var crate))
                {
                    crate.HeldBy = null;
                    crate.Position = CrateDropPosition(player, crate.Position);
                }
            }

            _players.Remove(id);
            _inputQueues.Remove(id);
            _lastAcceptedSeq.Remove(id);
            _ackSeq.Remove(id);
            _motionSensors.ForgetPlayer(id);
            _anomaly?.ForgetPlayer(id);

            // Anyone kneeling over the departed stands up; the channel names
            // a person, and the person is gone.
            foreach (var medic in _players.Values)
            {
                if (medic.TreatingTargetId != id) continue;
                medic.TreatingTargetId = null;
                medic.TreatTicksRemaining = 0;
            }
        }

        public bool HasPlayer(string id) => _players.ContainsKey(id);

        /// <summary>
        /// The live player object, or null. Server-side handle for hosts,
        /// tests and tooling — the same standing as <see cref="Anomaly"/>;
        /// no client message path reaches it.
        /// </summary>
        public PlayerState PlayerFor(string id) =>
            _players.TryGetValue(id, out var player) ? player : null;

        public void SetInput(string id, InputCommand command)
        {
            if (!_inputQueues.TryGetValue(id, out var queue)) return;

            // The last line of defence against non-finite input, and the one
            // deterministic tests can actually reach — the RPC layer guards
            // too, but a guard only reachable through a socket is a guard a
            // refactor deletes with all tests green. One NaN yaw becomes a NaN
            // carried-crate position, then a NaN deployed-sensor position, and
            // then phantom records in an append-only ledger, permanently.
            if (float.IsNaN(command.MoveX) || float.IsInfinity(command.MoveX) ||
                float.IsNaN(command.MoveZ) || float.IsInfinity(command.MoveZ) ||
                float.IsNaN(command.Yaw) || float.IsInfinity(command.Yaw))
                return;

            // Out-of-order or replayed input is discarded. Without this a client
            // could resend an old seq and drag its own acknowledgement backwards.
            if (command.Seq <= _lastAcceptedSeq[id]) return;

            queue.Enqueue(command);
            _lastAcceptedSeq[id] = command.Seq;

            // Oldest inputs are dropped, so a burst is discarded rather than replayed.
            while (queue.Count > SimConfig.MaxQueuedInputs) queue.Dequeue();
        }

        /// <summary>
        /// Toggles carry state for the nearest eligible crate.
        ///
        /// Range is checked here against the server's position for the player,
        /// never against one the client supplied (GDD 20.9: validate distance,
        /// ownership, and state prerequisites).
        /// </summary>
        /// <summary>
        /// The one refusal every verb shares: a downed operative can speak
        /// (GDD 9.5), but their hands do nothing until a teammate kneels.
        /// Server-side, like every other state prerequisite (GDD 20.9).
        /// </summary>
        static InteractResult RefuseIfDowned(PlayerState player) =>
            player.LifeState == PlayerLifeState.Downed
                ? new InteractResult(false, "you are down")
                : default;

        public InteractResult Interact(string id)
        {
            if (!_players.TryGetValue(id, out var player))
                return new InteractResult(false, "unknown player");

            var downed = RefuseIfDowned(player);
            if (downed.Reason != null) return downed;

            // Hands empty in the order they filled: a dragged teammate is
            // let go before a carried crate is put down.
            if (player.Dragging != null) return ReleaseDragged(player);

            if (player.Carrying != null)
            {
                _crates.TryGetValue(player.Carrying, out var held);
                player.Carrying = null;
                HealthSystem.Recompute(player);

                if (held == null)
                    return new InteractResult(false, "carried crate no longer exists");

                held.HeldBy = null;
                held.Position = CrateDropPosition(player, held.Position);
                return new InteractResult(true, "released");
            }

            // A body outranks a box, always: if any downed teammate is in
            // reach (facing-aware like everything else), E means rescue and
            // the crates wait. One dragger per casualty.
            var bodyPick = AimPick<PlayerState>.WithinReach();
            foreach (var pair in _players)
            {
                if (pair.Key == id) continue;
                if (pair.Value.LifeState != PlayerLifeState.Downed) continue;
                if (DraggedByAnyone(pair.Key)) continue;
                bodyPick.Offer(pair.Value, pair.Key,
                    Movement.DistanceXZ(player.Position, pair.Value.Position),
                    Aim.InCone(player.Position, player.Yaw, pair.Value.Position));
            }

            var casualty = bodyPick.Best;
            if (casualty != null)
            {
                player.Dragging = casualty.Id;
                HealthSystem.Recompute(player);
                return new InteractResult(true, $"dragging {casualty.Id}");
            }

            // Faced crate preferred (see Aim): with two crates in reach, the
            // one under the crosshair is the one grabbed.
            var pick = AimPick<CrateState>.WithinReach();
            bool anyFree = false;
            foreach (var crate in _crates.Values)
            {
                if (crate.HeldBy != null) continue;
                anyFree = true;
                pick.Offer(crate, crate.Id,
                    Movement.DistanceXZ(player.Position, crate.Position),
                    Aim.InCone(player.Position, player.Yaw, crate.Position));
            }

            var nearest = pick.Best;
            if (nearest == null)
                return new InteractResult(false, anyFree ? "out of range" : "no free crate");

            nearest.HeldBy = id;
            player.Carrying = nearest.Id;

            // Hands full of mission object move slower (GDD 9.2). The speed
            // law is the same byte the injuries write, so the carrier's
            // client adopts it from the next snapshot like any other change.
            HealthSystem.Recompute(player);
            return new InteractResult(true, "grabbed");
        }

        static float ClampToWorld(float value) =>
            value > SimConfig.PlayerLimit ? SimConfig.PlayerLimit
            : value < -SimConfig.PlayerLimit ? -SimConfig.PlayerLimit
            : value;

        bool DraggedByAnyone(string targetId)
        {
            foreach (var other in _players.Values)
                if (other.Dragging == targetId) return true;
            return false;
        }

        /// <summary>
        /// Lets go of a dragged teammate. Same guard as a crate drop: the
        /// trailing point can sit inside a wall band the dragger walked
        /// along, so a body that would land in geometry lands at the
        /// dragger's feet instead — the dragger stands there, so the spot is
        /// provably clear.
        /// </summary>
        InteractResult ReleaseDragged(PlayerState dragger)
        {
            if (_players.TryGetValue(dragger.Dragging, out var body))
            {
                var at = new Vector3(body.Position.X, 0f, body.Position.Z);
                foreach (var solid in _solids)
                    if (solid.OverlapsCircle(at, SimConfig.PlayerRadius))
                    {
                        body.Position = new Vector3(
                            dragger.Position.X, 0f, dragger.Position.Z);
                        break;
                    }
            }

            dragger.Dragging = null;
            HealthSystem.Recompute(dragger);
            return new InteractResult(true, "released teammate");
        }

        /// <summary>
        /// Where a released crate lands. The carried offset is 0.9m forward —
        /// deeper than a wall band plus a player radius — so a carrier pressed
        /// against a wall or closed door would otherwise post the mission
        /// object through sealed geometry (or into a shelf). If the held
        /// point, or the midpoint of the drop segment, sits in a solid, the
        /// crate lands at the carrier's feet instead: the carrier stands
        /// there, so the spot is provably clear.
        /// </summary>
        Vector3 CrateDropPosition(PlayerState carrier, Vector3 held)
        {
            var drop = new Vector3(held.X, 0f, held.Z);
            var mid = new Vector3(
                (carrier.Position.X + held.X) / 2f, 0f, (carrier.Position.Z + held.Z) / 2f);

            foreach (var solid in _solids)
                if (solid.OverlapsCircle(drop, 0.25f) || solid.OverlapsCircle(mid, 0.2f))
                    return new Vector3(carrier.Position.X, 0f, carrier.Position.Z);

            return drop;
        }

        /// <summary>Move intent above the stillness deadzone this tick, per player.</summary>
        readonly HashSet<string> _movedIntentThisTick = new HashSet<string>();

        /// <summary>Advances the simulation by one fixed step.</summary>
        public void Step(float deltaSeconds)
        {
            _tick++;
            _movedIntentThisTick.Clear();

            foreach (var pair in _players)
            {
                var queue = _inputQueues[pair.Key];
                if (queue.Count == 0) continue;

                var input = queue.Dequeue();
                var player = pair.Value;

                float intentSquared = input.MoveX * input.MoveX + input.MoveZ * input.MoveZ;
                bool aboveDeadzone = intentSquared >
                    SimConfig.TreatStillnessDeadzone * SimConfig.TreatStillnessDeadzone;

                // A kneeling medic is stationary BY RULE, not by measurement:
                // intent above the deadzone stands them up (the cancel below)
                // and moves them; intent inside it moves them nowhere at all.
                // Without the second half, sub-deadzone intent would creep a
                // "kneeling" player ~0.8m across a 3s channel — moving without
                // ever triggering the movement cancel. The review caught it
                // from three directions at once.
                player.Yaw = input.Yaw;
                if (player.TreatingTargetId == null || aboveDeadzone)
                    player.Position = Movement.ApplyMoveIntent(
                        player.Position, input.MoveX, input.MoveZ, deltaSeconds, _solids,
                        player.MoveSpeedPct);

                if (aboveDeadzone) _movedIntentThisTick.Add(pair.Key);

                _ackSeq[pair.Key] = input.Seq;
            }

            StepTreatmentChannels();

            // Dragged teammates trail their dragger — after all movement,
            // like carried crates, so the body is never a tick behind the
            // hands pulling it. Clamped to the world like any player. BEFORE
            // the crate follow, deliberately: a downed carrier being dragged
            // still holds their crate, and the crate must ride THIS tick's
            // body position — the review caught the reversed order making
            // the adjacent never-lags comment a lie for exactly that player.
            foreach (var pair in _players)
            {
                var dragger = pair.Value;
                if (dragger.Dragging == null) continue;

                if (!_players.TryGetValue(dragger.Dragging, out var body))
                {
                    // Extracted or disconnected out from under the grip.
                    dragger.Dragging = null;
                    HealthSystem.Recompute(dragger);
                    continue;
                }

                var back = Movement.ForwardFromYaw(dragger.Yaw);
                body.Position = new Vector3(
                    ClampToWorld(dragger.Position.X - back.X * SimConfig.DragOffset),
                    0f,
                    ClampToWorld(dragger.Position.Z - back.Z * SimConfig.DragOffset));
            }

            // Carried crates follow their carrier. After all movement AND
            // the drag follow, so a crate never lags a tick behind the
            // player holding it — even when that player is being dragged.
            foreach (var crate in _crates.Values)
            {
                if (crate.HeldBy == null) continue;

                if (!_players.TryGetValue(crate.HeldBy, out var carrier))
                {
                    // Carrier vanished without a clean removal; drop it in place.
                    crate.HeldBy = null;
                    crate.Position = new Vector3(crate.Position.X, 0f, crate.Position.Z);
                    continue;
                }

                var forward = Movement.ForwardFromYaw(carrier.Yaw);
                crate.Position = new Vector3(
                    carrier.Position.X + forward.X * SimConfig.CarryOffset,
                    0.6f,
                    carrier.Position.Z + forward.Z * SimConfig.CarryOffset);
            }

            // The anomaly steps after all player-driven movement, on this
            // tick's final heat picture; its landed contacts become injuries
            // immediately after, so a speed change takes effect on the NEXT
            // tick's movement on both ends — the prediction contract's
            // clean seam.
            if (_anomaly != null)
            {
                RebuildHeat();
                var deployedList = new List<DeployedItemState>(_deployed.Values);
                deployedList.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
                _anomaly.Step(_tick, _heat, deployedList, Pressure);

                if (_anomaly.ContactsThisTick.Count > 0)
                {
                    HealthSystem.ApplyContacts(
                        _tick, _anomaly.ContactsThisTick, _anomaly.Definition,
                        _anomaly.State.Id, _players, Evidence, Pressure);

                    // A dragger who just went down drops what they drag:
                    // both on the floor, side by side. The release guard
                    // keeps the body out of geometry.
                    foreach (var pair in _players)
                        if (pair.Value.LifeState == PlayerLifeState.Downed &&
                            pair.Value.Dragging != null)
                            ReleaseDragged(pair.Value);
                }
            }

            // Stress ticks after contacts have applied (the spikes
            // themselves live inside ApplyContacts, where landing happens).
            // Reads everything, slows nothing — the restraint is structural.
            StressSystem.Step(_players, _anomaly, _circuits, _deployed, _map, _hadSquad);

            // Sensors observe the tick's final positions, after movement,
            // carried-object follow AND the anomaly have all settled — an
            // anomaly drifting through a sensor's radius is a mover like any
            // other, which is exactly what makes it discoverable.
            _motionSensors.Step(_tick, _players, Evidence,
                _anomaly?.State.Id, _anomaly?.State.Position ?? default);
        }

        /* ---------------------------------------------------------------- *
         * Deployable equipment
         * ---------------------------------------------------------------- */

        readonly Dictionary<string, DeployedItemState> _deployed =
            new Dictionary<string, DeployedItemState>();

        readonly MotionSensorSystem _motionSensors = new MotionSensorSystem();

        /* ---------------------------------------------------------------- *
         * Infrastructure (GDD 14.5)
         * ---------------------------------------------------------------- */

        // Lists rather than dictionaries: multiple doors resolving "nearest"
        // and rebuilding solids must not depend on hash order.
        readonly List<DoorState> _doors = new List<DoorState>();
        readonly List<CircuitState> _circuits = new List<CircuitState>();
        readonly List<Aabb> _solids = new List<Aabb>();

        /// <summary>Solids movement collides with right now — closed doors only, today.</summary>
        public IReadOnlyList<Aabb> Solids => _solids;

        void SeedInfrastructure()
        {
            foreach (var circuit in _map.Circuits)
                _circuits.Add(new CircuitState
                {
                    Id = circuit.Id,
                    On = circuit.InitiallyOn,
                    SwitchPosition = new Vector3(circuit.SwitchX, 0f, circuit.SwitchZ),
                });

            // The arena's door starts closed and unpowered: restoring the
            // circuit before the door will move is the GDD's "restore
            // utilities" beat in miniature. Maps author their own openings.
            foreach (var door in _map.Doors)
                _doors.Add(new DoorState
                {
                    Id = door.Id,
                    Open = door.InitiallyOpen,
                    CircuitId = door.CircuitId,
                });

            RebuildSolids();
        }

        void RebuildSolids()
        {
            // Statics first, always, in map order; closed doors append behind
            // them. The stable prefix is what lets the networked client cache
            // the static half and rebuild only the door tail per snapshot.
            _solids.Clear();
            foreach (var solid in _map.StaticSolids) _solids.Add(solid);
            foreach (var door in _doors)
                if (!door.Open) _solids.Add(_map.DoorSolidFor(door.Id));
        }

        /// <summary>
        /// Toggles the faced door in reach (nearest as the fallback — see
        /// <see cref="Aim"/>). The server checks reach and facing against its
        /// own state for the player, and refuses a door whose circuit is
        /// dead — an unpowered door is stuck, not locked, and the difference is
        /// that power can be restored.
        /// </summary>
        public InteractResult ToggleNearestDoor(string playerId)
        {
            if (!_players.TryGetValue(playerId, out var player))
                return new InteractResult(false, "unknown player");

            var doorDowned = RefuseIfDowned(player);
            if (doorDowned.Reason != null) return doorDowned;

            var pick = AimPick<DoorState>.WithinReach();
            foreach (var door in _doors)
            {
                var solid = _map.DoorSolidFor(door.Id);
                var centre = new Vector3(
                    (solid.MinX + solid.MaxX) / 2f, 0f, (solid.MinZ + solid.MaxZ) / 2f);
                pick.Offer(door, door.Id,
                    Movement.DistanceXZ(player.Position, centre),
                    Aim.InCone(player.Position, player.Yaw, centre));
            }

            var nearest = pick.Best;
            if (nearest == null) return new InteractResult(false, "no door in reach");

            foreach (var circuit in _circuits)
            {
                if (circuit.Id != nearest.CircuitId) continue;
                if (!circuit.On) return new InteractResult(false, "door has no power");
            }

            nearest.Open = !nearest.Open;
            RebuildSolids();
            return new InteractResult(true, nearest.Open ? "opened" : "closed");
        }

        /// <summary>Toggles the faced circuit switch in reach (nearest as the fallback).</summary>
        public InteractResult ToggleNearestCircuit(string playerId)
        {
            if (!_players.TryGetValue(playerId, out var player))
                return new InteractResult(false, "unknown player");

            var circuitDowned = RefuseIfDowned(player);
            if (circuitDowned.Reason != null) return circuitDowned;

            var pick = AimPick<CircuitState>.WithinReach();
            foreach (var circuit in _circuits)
                pick.Offer(circuit, circuit.Id,
                    Movement.DistanceXZ(player.Position, circuit.SwitchPosition),
                    Aim.InCone(player.Position, player.Yaw, circuit.SwitchPosition));

            var nearest = pick.Best;
            if (nearest == null) return new InteractResult(false, "no switch in reach");

            nearest.On = !nearest.On;
            return new InteractResult(true, nearest.On ? "powered" : "unpowered");
        }

        /// <summary>
        /// The authoritative observation record. Server-side systems append;
        /// nothing else does — no client message path reaches it.
        /// </summary>
        public EvidenceLedger Evidence { get; } = new EvidenceLedger();

        /* ---------------------------------------------------------------- *
         * Treatment (GDD 9.3: stabilizes rather than erases)
         * ---------------------------------------------------------------- */

        /// <summary>
        /// Starts a three-second kneel channel: the medic stands still beside
        /// the target (themselves included — the 11.6 solo adaptation is the
        /// same channel), and the kit is consumed only on completion. Every
        /// claim is validated against server state (GDD 20.9); the client
        /// only ever expressed an intent.
        /// </summary>
        public InteractResult BeginTreat(string medicId, string targetId)
        {
            if (!_players.TryGetValue(medicId, out var medic))
                return new InteractResult(false, "unknown player");

            var medicDowned = RefuseIfDowned(medic);
            if (medicDowned.Reason != null) return medicDowned;

            if (medic.TreatingTargetId != null)
                return new InteractResult(false, "already treating");

            if (!medic.Inventory.Contains(ItemCatalog.TraumaKit))
                return new InteractResult(false, "no trauma kit");

            if (!_players.TryGetValue(targetId ?? string.Empty, out var target))
                return new InteractResult(false, "unknown target");

            if (Movement.DistanceXZ(medic.Position, target.Position) > SimConfig.InteractRange)
                return new InteractResult(false, "out of range");

            // A downed teammate is ALWAYS treatable — even with every
            // condition stabilized (a third contact clamps without clearing
            // stabilization), or a downed operative could be unrevivable.
            if (target.LifeState != PlayerLifeState.Downed && !HealthSystem.HasUnstabilized(target))
                return new InteractResult(false, "nothing to stabilize");

            medic.TreatingTargetId = targetId;
            // A shaken medic's hands take longer (GDD 9.4 "reduced fine
            // motor steadiness") — banded at channel START, stepwise like
            // every quantized law. The started length is remembered so the
            // completion record states the kneel that actually happened.
            medic.TreatTicksRemaining = StressSystem.TreatChannelTicksFor(medic);
            medic.TreatChannelLengthTicks = medic.TreatTicksRemaining;
            return new InteractResult(true, "treating");
        }

        /// <summary>
        /// Nearest OTHER player with an unstabilized condition within reach,
        /// or null. Resolved server-side so a client never names a target id
        /// — the RetrieveNearest reasoning, applied to people.
        /// </summary>
        public string NearestTreatablePlayer(string medicId)
        {
            if (!_players.TryGetValue(medicId, out var medic)) return null;

            // The faced teammate is preferred — with two hurt bodies in
            // reach, the medic kneels to the one they are looking at, and
            // only falls back to nearest when facing neither. Ties broken by
            // ordinal id within each tier, never dictionary order.
            string coneId = null;
            float coneDistance = SimConfig.InteractRange;
            string nearId = null;
            float nearDistance = SimConfig.InteractRange;

            foreach (var pair in _players)
            {
                if (pair.Key == medicId) continue;
                if (pair.Value.LifeState != PlayerLifeState.Downed &&
                    !HealthSystem.HasUnstabilized(pair.Value)) continue;

                float distance = Movement.DistanceXZ(medic.Position, pair.Value.Position);
                if (distance > SimConfig.InteractRange) continue;

                if (Take(distance, pair.Key, nearDistance, nearId))
                {
                    nearDistance = distance;
                    nearId = pair.Key;
                }

                if (Aim.InCone(medic.Position, medic.Yaw, pair.Value.Position) &&
                    Take(distance, pair.Key, coneDistance, coneId))
                {
                    coneDistance = distance;
                    coneId = pair.Key;
                }
            }

            return coneId ?? nearId;

            static bool Take(float distance, string id, float bestDistance, string bestId) =>
                distance < bestDistance ||
                (distance == bestDistance &&
                 (bestId == null || string.CompareOrdinal(id, bestId) < 0));
        }

        /// <summary>
        /// Per-tick channel upkeep. Sorted ids, so two channels completing on
        /// the same tick append to the ledger in an order that never depends
        /// on dictionary iteration.
        /// </summary>
        void StepTreatmentChannels()
        {
            List<string> medics = null;
            foreach (var pair in _players)
            {
                if (pair.Value.TreatingTargetId == null) continue;
                medics ??= new List<string>();
                medics.Add(pair.Key);
            }
            if (medics == null) return;
            medics.Sort(string.CompareOrdinal);

            foreach (var medicId in medics)
            {
                var medic = _players[medicId];
                bool targetExists = _players.TryGetValue(medic.TreatingTargetId, out var target);

                // A cancel costs time, never supplies: the kit survives. A
                // medic downed MID-channel cancels like everything else — the
                // review proved the alternative end to end: an unconscious
                // medic completing the kneel, and a solo operative
                // self-reviving through a channel that outlived their fall.
                if (_movedIntentThisTick.Contains(medicId) ||
                    medic.LifeState == PlayerLifeState.Downed ||
                    !targetExists ||
                    Movement.DistanceXZ(medic.Position, target.Position) > SimConfig.InteractRange)
                {
                    medic.TreatingTargetId = null;
                    medic.TreatTicksRemaining = 0;
                    continue;
                }

                if (--medic.TreatTicksRemaining > 0) continue;

                // Completion. A second medic finishing the same target this
                // tick finds nothing left to do and keeps their kit. Revive
                // covers both cases: a downed target stands back up
                // stabilized; a standing one just stabilizes.
                if (target.LifeState == PlayerLifeState.Downed ||
                    HealthSystem.HasUnstabilized(target))
                {
                    HealthSystem.Revive(target);
                    medic.Inventory.Remove(ItemCatalog.TraumaKit);

                    // Being cared for is relief (GDD 9.4 "medical support").
                    StressSystem.Relieve(target, SimConfig.StressTreatRelief);

                    // A revived operative stands up out of the drag:
                    // whoever was pulling them lets go — you drag a
                    // casualty, not a colleague. Through ReleaseDragged like
                    // every other release, because the trailing point can be
                    // inside a wall band and an ACTIVE player embedded in a
                    // solid is refused every move forever — the review found
                    // this path skipping the guard the other two use.
                    foreach (var pair in _players)
                        if (pair.Value.Dragging == target.Id)
                            ReleaseDragged(pair.Value);

                    // The record states the kneel that actually happened —
                    // the medic's started channel length, not the constant.
                    // A shaken medic's 4.5s recorded as 3.0s was fabricated
                    // evidence, GDD 9.4's own red line (the review's HIGH).
                    Evidence.Append(
                        new ObservationDraft(
                            ObservationKind.TreatmentApplied,
                            EvidenceType.Biological,
                            EvidenceDimension.None,
                            Reliability.Confirmed,
                            IntegrityStatus.Intact,
                            SourceKind.Instrument,
                            target.Id,
                            "treatment",
                            target.Position,
                            medic.TreatChannelLengthTicks),
                        new ObservationProvenance(medicId, string.Empty),
                        _tick);
                }

                medic.TreatingTargetId = null;
                medic.TreatTicksRemaining = 0;
            }
        }

        /* ---------------------------------------------------------------- *
         * The anomaly
         * ---------------------------------------------------------------- */

        AnomalySystem _anomaly;
        readonly List<HeatSource> _heat = new List<HeatSource>();

        /// <summary>GDD 5.4's director input. Server-only; never snapshotted.</summary>
        public IncidentPressure Pressure { get; } = new IncidentPressure();

        /// <summary>The running anomaly, or null. Server-side handle for tests and tooling.</summary>
        public AnomalySystem Anomaly => _anomaly;

        /// <summary>
        /// Manifests an anomaly at the map's authored spawn. Explicit rather
        /// than seeded, so every existing world stays anomaly-free until a
        /// mission asks for one.
        /// </summary>
        public void LoadAnomaly(AnomalyDefinition definition, string instanceId = "anomaly-1")
        {
            _anomaly = new AnomalySystem(definition, instanceId, _map.AnomalySpawn);
        }

        /// <summary>
        /// The thermal-visibility gate: true while at least one player carrying
        /// a thermal imager is within thermal range. This is the whole policy
        /// that decides whether the anomaly replicates — coverage is a role
        /// someone has to hold, not a rendering feature.
        /// </summary>
        public bool AnomalyOnThermal()
        {
            if (_anomaly == null) return false;
            foreach (var player in _players.Values)
            {
                if (!player.Inventory.Contains(ItemCatalog.ThermalImager)) continue;
                if (Movement.DistanceXZ(player.Position, _anomaly.State.Position) <= SimConfig.ThermalRangeMetres)
                    return true;
            }
            return false;
        }

        /// <summary>Players and hot deployed items, sorted by id for determinism.</summary>
        void RebuildHeat()
        {
            _heat.Clear();

            foreach (var player in _players.Values)
                _heat.Add(new HeatSource(
                    player.Id, player.Position,
                    SimConfig.BodyHeatC, SimConfig.BodyHeatCoreRadius, SimConfig.BodyHeatFalloffRadius,
                    isPlayer: true));

            foreach (var item in _deployed.Values)
            {
                var definition = ItemCatalog.Get(item.DefinitionId);
                if (definition == null || definition.HeatOutputCelsius <= 0f) continue;
                _heat.Add(new HeatSource(
                    item.Id, item.Position,
                    definition.HeatOutputCelsius, SimConfig.FloodlightCoreRadius, SimConfig.FloodlightFalloffRadius));
            }

            _heat.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        }

        int _nextDeployedId;

        /// <summary>How far in front of the operative a deployed item lands.</summary>
        const float DeployOffset = 1.0f;

        public IReadOnlyDictionary<string, DeployedItemState> Deployed => _deployed;

        /// <summary>Gives a player an item. Loadout selection will replace this.</summary>
        public bool GiveItem(string playerId, string itemId) =>
            _players.TryGetValue(playerId, out var player) && player.Inventory.TryAdd(itemId);

        /// <summary>
        /// Places a carried item into the world in front of the operative.
        ///
        /// Everything is checked here rather than trusted: that the player
        /// exists, that they are actually carrying the item, and that the item
        /// can be deployed at all. A client asking to deploy something it does
        /// not have is not an error to apologise for, it is a claim to refuse.
        /// </summary>
        public InteractResult Deploy(string playerId, string itemId)
        {
            if (!_players.TryGetValue(playerId, out var player))
                return new InteractResult(false, "unknown player");

            var deployDowned = RefuseIfDowned(player);
            if (deployDowned.Reason != null) return deployDowned;

            if (!ItemCatalog.TryGet(itemId, out var definition))
                return new InteractResult(false, "unknown item");

            if (!definition.Deployable)
                return new InteractResult(false, "item is not deployable");

            if (!player.Inventory.Contains(itemId))
                return new InteractResult(false, "not carrying that");

            var forward = Movement.ForwardFromYaw(player.Yaw);

            var deployedPosition = new Vector3(
                player.Position.X + forward.X * DeployOffset,
                0f,
                player.Position.Z + forward.Z * DeployOffset);

            // A tripod cannot stand inside a wall. Interior maps made this a
            // real claim to refuse — before them, nothing solid was ever a
            // metre in front of anyone (the map panel's ride-along finding).
            // Checked BEFORE the item leaves the inventory: a refusal must
            // never cost equipment.
            foreach (var solid in _solids)
                if (solid.OverlapsCircle(deployedPosition, 0.25f))
                    return new InteractResult(false, "blocked");

            player.Inventory.Remove(itemId);
            string id = $"deployed-{++_nextDeployedId}";

            _deployed[id] = new DeployedItemState
            {
                Id = id,
                DefinitionId = itemId,
                Position = deployedPosition,
                DeployedBy = playerId,
            };

            if (itemId == ItemCatalog.MotionSensor)
                _motionSensors.OnDeployed(id, deployedPosition, _tick);

            return new InteractResult(true, id);
        }

        /// <summary>
        /// Picks a deployed item back up.
        ///
        /// Range is validated against the server's position for the player, the
        /// same rule as grabbing a crate. Anyone may retrieve anyone's
        /// equipment — GDD 11.7 wants mission-critical tools ownership-free so a
        /// disconnect cannot strand them.
        /// </summary>
        public InteractResult Retrieve(string playerId, string deployedId)
        {
            if (!_players.TryGetValue(playerId, out var player))
                return new InteractResult(false, "unknown player");

            var retrieveDowned = RefuseIfDowned(player);
            if (retrieveDowned.Reason != null) return retrieveDowned;

            if (!_deployed.TryGetValue(deployedId ?? string.Empty, out var item))
                return new InteractResult(false, "no such deployment");

            if (Movement.DistanceXZ(player.Position, item.Position) > SimConfig.InteractRange)
                return new InteractResult(false, "out of range");

            if (!player.Inventory.CanAdd(item.DefinitionId))
                return new InteractResult(false, "no room");

            player.Inventory.TryAdd(item.DefinitionId);

            if (item.DefinitionId == ItemCatalog.MotionSensor)
                _motionSensors.OnRetrieved(deployedId, _tick, Evidence);

            _deployed.Remove(deployedId);
            return new InteractResult(true, "retrieved");
        }

        /// <summary>Faced deployed item within reach (nearest as the fallback), or null.</summary>
        public DeployedItemState NearestDeployed(string playerId)
        {
            if (!_players.TryGetValue(playerId, out var player)) return null;

            var pick = AimPick<DeployedItemState>.WithinReach();
            foreach (var item in _deployed.Values)
                pick.Offer(item, item.Id,
                    Movement.DistanceXZ(player.Position, item.Position),
                    Aim.InCone(player.Position, player.Yaw, item.Position));

            return pick.Best;
        }

        /* ---------------------------------------------------------------- *
         * Extraction
         * ---------------------------------------------------------------- */

        readonly List<string> _extracted = new List<string>();
        readonly List<int> _extractedTicks = new List<int>();

        /// <summary>Players who have left the field successfully, in order.</summary>
        public IReadOnlyList<string> Extracted => _extracted;

        /// <summary>
        /// The tick each extraction landed on, aligned index-for-index with
        /// <see cref="Extracted"/>. The debrief's timeline needs WHEN people
        /// left, not just that they did.
        /// </summary>
        public IReadOnlyList<int> ExtractedTicks => _extractedTicks;

        /// <summary>
        /// Custody of the mission ends when everyone still standing has walked
        /// out. False while nobody has extracted at all — an empty world that
        /// nobody ever left is not a success.
        /// </summary>
        public bool MissionComplete => _players.Count == 0 && _extracted.Count > 0;

        /// <summary>
        /// Arena-only compatibility shim for existing callers; the world
        /// itself asks its map. Flagged for retirement once every caller
        /// reads <see cref="Map"/>.
        /// </summary>
        public static bool InExtractionZone(Vector3 position) =>
            Maps.Arena.InExtractionZone(position);

        /// <summary>
        /// Leaves the field, if the player is actually standing in the zone.
        ///
        /// Position is the server's, as always. Extraction drops a carried
        /// crate rather than taking it along, because GDD 6.1 Phase G says
        /// custody is not complete until the payload reaches transfer — and
        /// transfer is not modelled yet, so a crate that vanished into an
        /// extraction would be a mission object deleted without custody ever
        /// being established. When the containment loop lands, extraction
        /// while carrying the payload becomes the Transfer handoff, and
        /// mission completion will weigh custody; today it only counts heads.
        /// Deployed equipment stays in the field; the debrief's equipment
        /// stewardship line is what notices it was never recovered.
        /// </summary>
        public InteractResult Extract(string playerId)
        {
            if (!_players.TryGetValue(playerId, out var player))
                return new InteractResult(false, "unknown player");

            var extractDowned = RefuseIfDowned(player);
            if (extractDowned.Reason != null) return extractDowned;

            if (!_map.InExtractionZone(player.Position))
                return new InteractResult(false, "not in the extraction zone");

            // GDD 9.5's third verb: a dragger in the ring sends the casualty
            // through FIRST — the body rides where the hands are, so the
            // dragger's position governs — and the next X extracts them too.
            // The casualty leaves the field alive, downed, and counted.
            if (player.Dragging != null &&
                _players.TryGetValue(player.Dragging, out var casualty))
            {
                string casualtyId = casualty.Id;
                player.Dragging = null;
                HealthSystem.Recompute(player);
                RemovePlayer(casualtyId);
                _extracted.Add(casualtyId);
                _extractedTicks.Add(_tick);
                return new InteractResult(true, "teammate extracted");
            }

            RemovePlayer(playerId);
            _extracted.Add(playerId);
            _extractedTicks.Add(_tick);
            return new InteractResult(true, "extracted");
        }

        public int AckFor(string id) => _ackSeq.TryGetValue(id, out int seq) ? seq : 0;

        public WorldSnapshot Snapshot()
        {
            var players = new List<PlayerState>(_players.Count);
            foreach (var player in _players.Values) players.Add(player.Copy());

            var crates = new List<CrateState>(_crates.Count);
            foreach (var crate in _crates.Values) crates.Add(crate.Copy());

            var deployed = new List<DeployedItemState>(_deployed.Count);
            foreach (var item in _deployed.Values) deployed.Add(item.Copy());

            var doors = new List<DoorState>(_doors.Count);
            foreach (var door in _doors) doors.Add(door.Copy());

            var circuits = new List<CircuitState>(_circuits.Count);
            foreach (var circuit in _circuits) circuits.Add(circuit.Copy());

            // Copied out rather than shared. PlayerState.Copy deliberately does
            // not clone the Inventory or Conditions, so handing the live ones
            // to a snapshot consumer would let it mutate the simulation from
            // the outside.
            var inventories = new Dictionary<string, IReadOnlyList<string>>(_players.Count);
            var conditions = new Dictionary<string, IReadOnlyList<ConditionState>>(_players.Count);
            foreach (var pair in _players)
            {
                inventories[pair.Key] = pair.Value.Inventory.Snapshot();

                var copied = new List<ConditionState>(pair.Value.Conditions.Count);
                foreach (var condition in pair.Value.Conditions) copied.Add(condition.Copy());
                conditions[pair.Key] = copied;
            }

            return new WorldSnapshot
            {
                Tick = _tick,
                Players = players,
                Crates = crates,
                Deployed = deployed,
                Doors = doors,
                Circuits = circuits,
                Anomaly = _anomaly?.State.Copy(),
                Inventories = inventories,
                Conditions = conditions,
            };
        }
    }
}
