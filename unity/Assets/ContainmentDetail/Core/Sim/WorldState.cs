using System.Collections.Generic;
using System.Numerics;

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
        static readonly Vector3[] InitialCratePositions =
        {
            new Vector3(3f, 0f, 2f),
            new Vector3(-4f, 0f, -3f),
            new Vector3(0f, 0f, 6f),
        };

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

        public WorldState()
        {
            for (int i = 0; i < InitialCratePositions.Length; i++)
            {
                string id = $"crate-{i + 1}";
                _crates[id] = new CrateState
                {
                    Id = id,
                    Position = InitialCratePositions[i],
                    HeldBy = null,
                };
            }
        }

        public int Tick => _tick;
        public int PlayerCount => _players.Count;

        public PlayerState AddPlayer(string id, string name)
        {
            var player = new PlayerState
            {
                Id = id,
                Name = name,
                Position = Vector3.Zero,
                Yaw = 0f,
                Carrying = null,
            };

            _players[id] = player;
            _inputQueues[id] = new Queue<InputCommand>();
            _lastAcceptedSeq[id] = 0;
            _ackSeq[id] = 0;
            return player;
        }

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
                    crate.Position = new Vector3(crate.Position.X, 0f, crate.Position.Z);
                }
            }

            _players.Remove(id);
            _inputQueues.Remove(id);
            _lastAcceptedSeq.Remove(id);
            _ackSeq.Remove(id);
        }

        public bool HasPlayer(string id) => _players.ContainsKey(id);

        public void SetInput(string id, InputCommand command)
        {
            if (!_inputQueues.TryGetValue(id, out var queue)) return;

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
        public InteractResult Interact(string id)
        {
            if (!_players.TryGetValue(id, out var player))
                return new InteractResult(false, "unknown player");

            if (player.Carrying != null)
            {
                _crates.TryGetValue(player.Carrying, out var held);
                player.Carrying = null;

                if (held == null)
                    return new InteractResult(false, "carried crate no longer exists");

                held.HeldBy = null;
                held.Position = new Vector3(held.Position.X, 0f, held.Position.Z);
                return new InteractResult(true, "released");
            }

            CrateState nearest = null;
            float nearestDistance = float.PositiveInfinity;

            foreach (var crate in _crates.Values)
            {
                if (crate.HeldBy != null) continue;
                float distance = Movement.DistanceXZ(player.Position, crate.Position);
                if (distance < nearestDistance)
                {
                    nearestDistance = distance;
                    nearest = crate;
                }
            }

            if (nearest == null) return new InteractResult(false, "no free crate");
            if (nearestDistance > SimConfig.InteractRange)
                return new InteractResult(false, "out of range");

            nearest.HeldBy = id;
            player.Carrying = nearest.Id;
            return new InteractResult(true, "grabbed");
        }

        /// <summary>Advances the simulation by one fixed step.</summary>
        public void Step(float deltaSeconds)
        {
            _tick++;

            foreach (var pair in _players)
            {
                var queue = _inputQueues[pair.Key];
                if (queue.Count == 0) continue;

                var input = queue.Dequeue();
                var player = pair.Value;

                player.Yaw = input.Yaw;
                player.Position = Movement.ApplyMoveIntent(
                    player.Position, input.MoveX, input.MoveZ, deltaSeconds);

                _ackSeq[pair.Key] = input.Seq;
            }

            // Carried crates follow their carrier. After all movement, so a
            // crate never lags a tick behind the player holding it.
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
        }

        public int AckFor(string id) => _ackSeq.TryGetValue(id, out int seq) ? seq : 0;

        public WorldSnapshot Snapshot()
        {
            var players = new List<PlayerState>(_players.Count);
            foreach (var player in _players.Values) players.Add(player.Copy());

            var crates = new List<CrateState>(_crates.Count);
            foreach (var crate in _crates.Values) crates.Add(crate.Copy());

            return new WorldSnapshot
            {
                Tick = _tick,
                Players = players,
                Crates = crates,
            };
        }
    }
}
