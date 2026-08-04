using System.Collections.Generic;
using ContainmentDetail.Core.Sim;
using Unity.Netcode;
using UnityEngine;

namespace ContainmentDetail.Runtime.Net
{
    /// <summary>
    /// Server-authoritative world over Netcode for GameObjects.
    ///
    /// The rule is unchanged from the single-process host and from the retired
    /// browser server: <b>netcode replicates, Core decides</b>. Only the server
    /// owns a <see cref="WorldState"/>. Clients send movement <i>intent</i> and
    /// receive snapshots; they never send a position and never tick an
    /// authoritative world of their own.
    ///
    /// Client prediction is deliberately not here yet. When it arrives it
    /// belongs on the Core side — replaying unacknowledged inputs against a
    /// server-confirmed snapshot — which is why NGO not shipping prediction
    /// costs this project little. See docs/NETCODE.md.
    /// </summary>
    [RequireComponent(typeof(NetworkObject))]
    public sealed class NetworkedWorldHost : NetworkBehaviour
    {
        [Header("Presentation")]
        [SerializeField] Transform viewRoot;

        /// <summary>Server only. Null on a pure client, and that is the point.</summary>
        WorldState _world;
        TickService _tick;

        WorldViewBinder _views;
        int _ticksSinceSnapshot;
        int _inputSeq;

        /// <summary>Set by whatever produces input on this client.</summary>
        public Vector2 MoveIntent { get; set; }
        public float Yaw { get; set; }

        /// <summary>Last snapshot this peer applied. Server included, for symmetry.</summary>
        public int LastAppliedTick { get; private set; } = -1;

        /// <summary>Server-side world, for tests and tooling. Null off the server.</summary>
        public WorldState ServerWorld => _world;

        /// <summary>
        /// Core identifies players by string; NGO by client id. Deriving the
        /// Core id from the connection means a client cannot name itself — the
        /// same reason the browser server ignored any identity in the payload.
        /// </summary>
        public static string PlayerIdFor(ulong clientId) => $"client-{clientId}";

        public override void OnNetworkSpawn()
        {
            if (viewRoot == null)
            {
                var root = new GameObject("Views");
                root.transform.SetParent(transform, false);
                viewRoot = root.transform;
            }
            _views = new WorldViewBinder(viewRoot);

            if (IsServer)
            {
                _world = new WorldState();
                _tick = new TickService();

                foreach (var clientId in NetworkManager.ConnectedClientsIds) AddPlayer(clientId);
                NetworkManager.OnClientConnectedCallback += AddPlayer;
                NetworkManager.OnClientDisconnectCallback += RemovePlayer;
            }
        }

        public override void OnNetworkDespawn()
        {
            if (!IsServer || NetworkManager == null) return;
            NetworkManager.OnClientConnectedCallback -= AddPlayer;
            NetworkManager.OnClientDisconnectCallback -= RemovePlayer;
        }

        void AddPlayer(ulong clientId)
        {
            string id = PlayerIdFor(clientId);
            if (!_world.HasPlayer(id)) _world.AddPlayer(id, id);
        }

        void RemovePlayer(ulong clientId) => _world?.RemovePlayer(PlayerIdFor(clientId));

        void Update()
        {
            if (IsServer) ServerTick();
            if (IsClient) SendInput();
        }

        void ServerTick()
        {
            int ticks = _tick.Advance(Time.deltaTime);
            for (int i = 0; i < ticks; i++)
            {
                _world.Step(SimConfig.TickSeconds);
                _ticksSinceSnapshot++;
            }

            if (_ticksSinceSnapshot < SnapshotEveryNTicks) return;
            _ticksSinceSnapshot = 0;
            BroadcastSnapshot();
        }

        /// <summary>30 Hz simulation, 15 Hz on the wire.</summary>
        const int SnapshotEveryNTicks = 2;

        void BroadcastSnapshot()
        {
            var snapshot = _world.Snapshot();

            var players = new PlayerSnap[snapshot.Players.Count];
            for (int i = 0; i < players.Length; i++)
            {
                var p = snapshot.Players[i];
                players[i] = new PlayerSnap
                {
                    Id = p.Id,
                    Position = new Vector3(p.Position.X, p.Position.Y, p.Position.Z),
                    Yaw = p.Yaw,
                    Carrying = p.Carrying ?? string.Empty,
                };
            }

            var crates = new CrateSnap[snapshot.Crates.Count];
            for (int i = 0; i < crates.Length; i++)
            {
                var c = snapshot.Crates[i];
                crates[i] = new CrateSnap
                {
                    Id = c.Id,
                    Position = new Vector3(c.Position.X, c.Position.Y, c.Position.Z),
                    Held = c.HeldBy != null,
                };
            }

            var payload = new WorldSnapshotPayload
            {
                Tick = snapshot.Tick,
                Players = players,
                Crates = crates,
            };

            // A host is also a client; apply locally rather than round-tripping.
            ApplySnapshot(payload);
            if (!IsHost || NetworkManager.ConnectedClientsIds.Count > 1) SnapshotRpc(payload);
        }

        void SendInput()
        {
            _inputSeq++;
            SubmitInputRpc(_inputSeq, MoveIntent.x, MoveIntent.y, Yaw);
        }

        /// <summary>Requests a grab or release. The server decides whether it happens.</summary>
        public void RequestInteract() => InteractRpc();

        /* ---------------------------------------------------------------- *
         * RPCs — the trust boundary
         * ---------------------------------------------------------------- */

        /// <summary>
        /// Identity comes from <c>SenderClientId</c>, never from the payload, so
        /// a client cannot submit input as somebody else. Values are validated
        /// before they reach the simulation; a NaN position poisons every later
        /// comparison silently, so it is rejected rather than clamped.
        /// </summary>
        [Rpc(SendTo.Server)]
        void SubmitInputRpc(int seq, float moveX, float moveZ, float yaw, RpcParams rpcParams = default)
        {
            if (!IsFinite(moveX) || !IsFinite(moveZ) || !IsFinite(yaw)) return;
            if (seq <= 0) return;

            _world.SetInput(
                PlayerIdFor(rpcParams.Receive.SenderClientId),
                new InputCommand(
                    seq,
                    Mathf.Clamp(moveX, -1f, 1f),
                    Mathf.Clamp(moveZ, -1f, 1f),
                    yaw));
        }

        [Rpc(SendTo.Server)]
        void InteractRpc(RpcParams rpcParams = default)
        {
            var result = _world.Interact(PlayerIdFor(rpcParams.Receive.SenderClientId));
            if (!result.Ok)
                InteractRefusedRpc(result.Reason,
                    RpcTarget.Single(rpcParams.Receive.SenderClientId, RpcTargetUse.Temp));
        }

        [Rpc(SendTo.SpecifiedInParams)]
        void InteractRefusedRpc(string reason, RpcParams rpcParams = default) =>
            Debug.Log($"[net] interact refused: {reason}");

        [Rpc(SendTo.NotServer)]
        void SnapshotRpc(WorldSnapshotPayload payload) => ApplySnapshot(payload);

        /* ---------------------------------------------------------------- */

        void ApplySnapshot(WorldSnapshotPayload payload)
        {
            LastAppliedTick = payload.Tick;

            var live = new HashSet<string>();

            if (payload.Players != null)
                foreach (var p in payload.Players)
                {
                    string id = p.Id.ToString();
                    live.Add(id);
                    _views.SyncPlayer(id, p.Position, p.Yaw);
                }

            if (payload.Crates != null)
                foreach (var c in payload.Crates)
                {
                    string id = c.Id.ToString();
                    live.Add(id);
                    _views.SyncCrate(id, c.Position, c.Held);
                }

            _views.Retain(live);
        }

        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
