using System.Collections.Generic;
using ContainmentDetail.Core.Items;
using ContainmentDetail.Core.Net;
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
    public sealed class NetworkedWorldHost : NetworkBehaviour, ILocalOperative
    {
        [Header("Presentation")]
        [SerializeField] Transform viewRoot;

        [Header("Session")]
        [Tooltip("Which registered map the server runs. Clients learn it from the session, never assume it.")]
        [SerializeField] string mapId = "arena";

        /// <summary>Server-side map selection; settable only before spawn.</summary>
        public string ServerMapId
        {
            get => mapId;
            set => mapId = value;
        }

        [Tooltip("Items the server grants each operative on join, until loadout selection exists.")]
        [SerializeField]
        string[] startingKit = { ItemCatalog.MotionSensor, ItemCatalog.RemoteCamera };

        /// <summary>Server-authored join kit; settable only before spawn.</summary>
        public string[] StartingKit
        {
            get => startingKit;
            set => startingKit = value;
        }

        /// <summary>
        /// The map this session runs, as this peer knows it. On the server it
        /// is the constructed world's map; on a client it arrives once via
        /// the session RPC and resolves against the compiled registry — an id
        /// is not geometry, and an unknown id refuses the session loudly
        /// (GDD 20.8) rather than guessing.
        /// </summary>
        public string SessionMapId { get; private set; }

        MapDefinition _sessionMap;
        bool _sessionRefused;

        /// <summary>Server only. Null on a pure client, and that is the point.</summary>
        WorldState _world;
        TickService _tick;

        /// <summary>
        /// Client only. Produces input at the tick rate rather than the frame
        /// rate — without it a 144Hz machine would queue nearly five times the
        /// input of a 60Hz one for the same held key, overflow the server's
        /// bounded queue, and diverge.
        /// </summary>
        TickService _clientTick;

        /// <summary>Client only. Predicts the local player between snapshots.</summary>
        PredictionClient _prediction;
        bool _predictionSeeded;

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

        /// <summary>Local prediction state, for tests and HUD. Null off a client.</summary>
        public PredictionClient Prediction => _prediction;

        /// <summary>Inputs produced locally. Should track ticks, never frames.</summary>
        public int LocalInputSeq => _inputSeq;

        /// <summary>Core id of the player this peer controls.</summary>
        public string LocalPlayerId =>
            NetworkManager != null ? PlayerIdFor(NetworkManager.LocalClientId) : null;

        /// <summary>
        /// Core identifies players by string; NGO by client id. Deriving the
        /// Core id from the connection means a client cannot name itself — the
        /// same reason the browser server ignored any identity in the payload.
        /// </summary>
        public static string PlayerIdFor(ulong clientId) => $"client-{clientId}";

        public override void OnNetworkSpawn()
        {
            // A respawn is a new session: an in-scene object survives
            // NetworkManager.Shutdown despawned-but-alive, so everything
            // learned from the last session must be forgotten here or a
            // re-host would start from a ghost of the old one — a stale
            // refusal gate, an extracted-list entry that isn't true yet,
            // a seeded prediction pointing at the old world.
            _sessionMap = null;
            SessionMapId = null;
            _sessionRefused = false;
            _predictionSeeded = false;
            LastAppliedTick = -1;
            MissionComplete = false;
            DebriefText = null;
            LocalMoveSpeedPct = 100;
            LocalHazardProximity = 0;
            LocalDowned = false;
            LocalDragging = null;
            LocalExtracted = false;
            LocalStressPct = 0;
            LastAnomaly = default;
            _extractedPlayers.Clear();
            _observations.Clear();
            _localInventory.Clear();
            _localConditions.Clear();

            if (viewRoot == null)
            {
                var root = new GameObject("Views");
                root.transform.SetParent(transform, false);
                viewRoot = root.transform;
            }
            _views = new WorldViewBinder(viewRoot);

            if (IsServer)
            {
                _world = new WorldState(Maps.ById(mapId) ?? Maps.Arena);
                _sessionMap = _world.Map;
                SessionMapId = _world.Map.Id;
                _tick = new TickService();

                foreach (var clientId in NetworkManager.ConnectedClientsIds) AddPlayer(clientId);
                NetworkManager.OnClientConnectedCallback += AddPlayer;
                NetworkManager.OnClientDisconnectCallback += RemovePlayer;
            }

            if (IsClient)
            {
                _clientTick = new TickService();
                _prediction = new PredictionClient();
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
            if (_world.HasPlayer(id)) return;

            // The session handshake: one map id, once, at join — never per
            // snapshot. The joining client resolves it against the compiled
            // registry or refuses.
            SessionRpc(_world.Map.Id,
                RpcTarget.Single(clientId, RpcTargetUse.Temp));

            // A completed mission seats nobody (Core refuses — seating a
            // late joiner would un-end the mission for everyone already
            // extracted, and every debrief screen would wedge over a world
            // that quietly resumed). The late joiner gets the report
            // instead: they arrived at a finished incident, and the debrief
            // is what a finished incident looks like. The one-shot
            // NotServer broadcast at completion cannot have reached them —
            // they were not connected when it fired.
            if (_world.AddPlayer(id, id) == null)
            {
                if (DebriefText != null)
                    LateDebriefRpc(DebriefText,
                        RpcTarget.Single(clientId, RpcTargetUse.Temp));
                return;
            }

            // The starting kit until loadout selection exists (GDD phase B).
            // Granted server-side on join — the client is never asked what it
            // owns, for the same reason it is never asked where it is.
            foreach (var item in startingKit) _world.GiveItem(id, item);
        }

        [Rpc(SendTo.SpecifiedInParams)]
        void LateDebriefRpc(string text, RpcParams rpcParams = default) => DebriefText = text;

        void RemovePlayer(ulong clientId) => _world?.RemovePlayer(PlayerIdFor(clientId));

        void Update()
        {
            if (IsServer) ServerTick();
            if (IsClient) ClientTick();
        }

        void ServerTick()
        {
            // Same one-frame shutdown window as ClientTick: IsServer can
            // outlive IsListening by an Update, and a snapshot interval
            // landing there would broadcast into a stopped manager.
            if (NetworkManager == null || !NetworkManager.IsListening || !IsSpawned) return;

            int ticks = _tick.Advance(Time.deltaTime);
            for (int i = 0; i < ticks; i++)
            {
                _world.Step(SimConfig.TickSeconds);
                _ticksSinceSnapshot++;
            }

            // Phase H: the mission completing publishes the debrief, once.
            // Built and rendered server-side — the report reads ledger
            // provenance and the anomaly's transition log, which never
            // cross the wire mid-mission; post-mission the rendered text is
            // exactly what everyone should see, so the TEXT is what ships.
            if (DebriefText == null && _world.MissionComplete)
            {
                DebriefText = ContainmentDetail.Core.Debrief.DebriefFormatter.Render(
                    ContainmentDetail.Core.Debrief.DebriefReport.Build(_world));
                DebriefRpc(DebriefText);
            }

            if (_ticksSinceSnapshot < SnapshotEveryNTicks) return;
            _ticksSinceSnapshot = 0;
            BroadcastSnapshot();
        }

        /// <summary>
        /// The rendered Phase H report; null until the mission completes.
        /// On the server it is built; on a client it arrives, once.
        /// </summary>
        public string DebriefText { get; private set; }

        [Rpc(SendTo.NotServer)]
        void DebriefRpc(string text) => DebriefText = text;

        /// <summary>30 Hz simulation, 15 Hz on the wire.</summary>
        const int SnapshotEveryNTicks = 2;

        /// <summary>
        /// Client-side view id for the thermal marker. A constant rather than
        /// the anomaly's instance id, which never crosses the wire.
        /// </summary>
        const string AnomalyViewId = "anomaly-thermal";

        /// <summary>
        /// The coarse body-tell: 0 outside 4m of an aware/hunting anomaly,
        /// 1-3 in thirds as it closes. Computed from server positions at
        /// broadcast time; directionless by design, so it warns without ever
        /// substituting for thermal coverage. Public and pure so the band
        /// contract is testable — the review found it had none.
        /// </summary>
        public static byte HazardProximityFor(
            System.Numerics.Vector3 playerPosition,
            ContainmentDetail.Core.Anomaly.AnomalyState anomaly)
        {
            if (anomaly == null) return 0;
            if (anomaly.Kind != ContainmentDetail.Core.Anomaly.AnomalyStateKind.Active &&
                anomaly.Kind != ContainmentDetail.Core.Anomaly.AnomalyStateKind.Hunting)
                return 0;

            float distance = ContainmentDetail.Core.Sim.Movement.DistanceXZ(
                playerPosition, anomaly.Position);
            float range = SimConfig.HazardProximityRangeMetres;
            if (distance > range) return 0;
            if (distance <= range / 3f) return 3;
            if (distance <= range * 2f / 3f) return 2;
            return 1;
        }

        void BroadcastSnapshot()
        {
            var snapshot = _world.Snapshot();

            var players = new PlayerSnap[snapshot.Players.Count];
            for (int i = 0; i < players.Length; i++)
            {
                var p = snapshot.Players[i];

                Unity.Collections.FixedString32Bytes[] carried = null;
                if (snapshot.Inventories != null &&
                    snapshot.Inventories.TryGetValue(p.Id, out var items))
                {
                    carried = new Unity.Collections.FixedString32Bytes[items.Count];
                    for (int j = 0; j < items.Count; j++) carried[j] = items[j];
                }

                ConditionSnap[] conditions = null;
                if (snapshot.Conditions != null &&
                    snapshot.Conditions.TryGetValue(p.Id, out var playerConditions))
                {
                    conditions = new ConditionSnap[playerConditions.Count];
                    for (int j = 0; j < playerConditions.Count; j++)
                        conditions[j] = new ConditionSnap
                        {
                            Kind = (byte)playerConditions[j].Kind,
                            Severity = (byte)playerConditions[j].Severity,
                            Stabilized = playerConditions[j].Stabilized,
                        };
                }

                players[i] = new PlayerSnap
                {
                    Id = p.Id,
                    Position = new Vector3(p.Position.X, p.Position.Y, p.Position.Z),
                    Yaw = p.Yaw,
                    Carrying = p.Carrying ?? string.Empty,
                    Dragging = p.Dragging ?? string.Empty,
                    StressPct = p.StressPct,
                    AckSeq = _world.AckFor(p.Id),
                    Inventory = carried,
                    MoveSpeedPct = p.MoveSpeedPct,
                    HazardProximity = HazardProximityFor(p.Position, snapshot.Anomaly),
                    LifeState = (byte)p.LifeState,
                    Conditions = conditions,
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

            var deployed = new DeployedSnap[snapshot.Deployed?.Count ?? 0];
            for (int i = 0; i < deployed.Length; i++)
            {
                var d = snapshot.Deployed[i];
                deployed[i] = new DeployedSnap
                {
                    Id = d.Id,
                    DefinitionId = d.DefinitionId,
                    Position = new Vector3(d.Position.X, d.Position.Y, d.Position.Z),
                };
            }

            var extracted = new Unity.Collections.FixedString32Bytes[_world.Extracted.Count];
            for (int i = 0; i < extracted.Length; i++) extracted[i] = _world.Extracted[i];

            var doors = new DoorSnap[snapshot.Doors?.Count ?? 0];
            for (int i = 0; i < doors.Length; i++)
                doors[i] = new DoorSnap { Id = snapshot.Doors[i].Id, Open = snapshot.Doors[i].Open };

            var circuits = new CircuitSnap[snapshot.Circuits?.Count ?? 0];
            for (int i = 0; i < circuits.Length; i++)
                circuits[i] = new CircuitSnap { Id = snapshot.Circuits[i].Id, On = snapshot.Circuits[i].On };

            var ledger = _world.Evidence.SnapshotAll();
            var observations = new ObservationSnap[ledger.Count];
            for (int i = 0; i < observations.Length; i++)
            {
                var record = ledger[i];
                observations[i] = new ObservationSnap
                {
                    Seq = record.Seq,
                    Tick = record.Tick,
                    Kind = (byte)record.Kind,
                    Type = (byte)record.Type,
                    Dimension = (byte)record.Dimension,
                    Reliability = (byte)record.Reliability,
                    Integrity = (byte)record.Integrity,
                    Source = (byte)record.Source,
                    SourceId = record.SourceId,
                    ChannelId = record.ChannelId,
                    Position = new Vector3(record.Position.X, record.Position.Y, record.Position.Z),
                    DurationTicks = record.DurationTicks,
                };
            }

            // The thermal gate is applied at build time, not draw time: when no
            // imager carrier has coverage, the position is zeroed HERE, so it
            // never crosses the wire for a client to dig out of the payload.
            var anomaly = default(AnomalySnap);
            if (snapshot.Anomaly != null && _world.AnomalyOnThermal())
                anomaly = new AnomalySnap
                {
                    Present = true,
                    Position = new Vector3(
                        snapshot.Anomaly.Position.X,
                        snapshot.Anomaly.Position.Y,
                        snapshot.Anomaly.Position.Z),
                    StateKind = (byte)snapshot.Anomaly.Kind,
                };

            var payload = new WorldSnapshotPayload
            {
                Tick = snapshot.Tick,
                Players = players,
                Crates = crates,
                Deployed = deployed,
                Extracted = extracted,
                MissionComplete = _world.MissionComplete,
                Observations = observations,
                Doors = doors,
                Circuits = circuits,
                Anomaly = anomaly,
            };

            // A host is also a client; apply locally rather than round-tripping.
            ApplySnapshot(payload);
            if (!IsHost || NetworkManager.ConnectedClientsIds.Count > 1) SnapshotRpc(payload);
        }

        /// <summary>
        /// One input per simulation tick, never per rendered frame.
        ///
        /// Each input is predicted locally the moment it is sent, so the player
        /// sees the result of their own movement immediately rather than a
        /// round trip later.
        /// </summary>
        void ClientTick()
        {
            // No session, no participation: before the map resolves there is
            // no geometry to predict against, and after a refusal there is no
            // session at all. Without this gate a refused client stayed a
            // blind live avatar — moving under unseen keypresses, radiating
            // heat, holding MissionComplete hostage.
            if (_sessionMap == null || _sessionRefused) return;

            // Shutdown is deferred a frame in NGO: IsClient can outlive
            // IsListening by exactly one Update, and an input tick landing in
            // that window sends an RPC into a stopped manager (an ILPP error
            // per keypress — the co-op review's dead-session complaint, one
            // frame wide). The session is over the moment the manager stops.
            if (NetworkManager == null || !NetworkManager.IsListening || !IsSpawned) return;

            int ticks = _clientTick.Advance(Time.deltaTime);
            if (ticks == 0) return;

            // The client validates its own input before predicting with it.
            //
            // The server guards too, but that guard runs after prediction has
            // already happened locally — so trusting it alone lets a broken
            // input source poison this client's own view while the server stays
            // perfectly correct. Non-finite intent becomes no intent: dropping
            // the input entirely would also stall the ack stream that
            // reconciliation depends on.
            float moveX = MoveIntent.x;
            float moveZ = MoveIntent.y;
            float yaw = Yaw;

            if (!IsFinite(moveX) || !IsFinite(moveZ)) { moveX = 0f; moveZ = 0f; }
            if (!IsFinite(yaw)) yaw = 0f;

            for (int i = 0; i < ticks; i++)
            {
                _inputSeq++;
                var command = new InputCommand(_inputSeq, moveX, moveZ, yaw);

                _prediction.RecordInput(command);
                SubmitInputRpc(command.Seq, command.MoveX, command.MoveZ, command.Yaw);
            }

            // Draw the local player at tick rate rather than waiting for the
            // next snapshot. Updating only on snapshots would show local
            // movement at the 15Hz wire rate, which is most of the benefit of
            // predicting thrown away.
            DrawPredictedLocalPlayer(yaw);
        }

        void DrawPredictedLocalPlayer(float yaw)
        {
            if (_prediction == null || _views == null) return;
            string id = LocalPlayerId;
            if (id == null) return;

            // An extracted player has left the simulation. SyncPlayer creates a
            // view if one is missing, so drawing prediction here would resurrect
            // a ghost capsule every tick after Retain removed it.
            if (_extractedPlayers.Contains(id)) return;

            var p = _prediction.Predicted;
            _views.SyncPlayer(id, new Vector3(p.X, p.Y, p.Z), yaw, LocalDowned);
        }

        /// <summary>Requests a grab or release. The server decides whether it happens.</summary>
        public void RequestInteract() => InteractRpc();

        /// <summary>Requests placing a carried item into the world.</summary>
        public void RequestDeploy(string itemId) => DeployRpc(itemId ?? string.Empty);

        /// <summary>Requests picking up the nearest deployed item.</summary>
        public void RequestRetrieveNearest() => RetrieveNearestRpc();

        /// <summary>Requests leaving the field. Refused unless inside the zone.</summary>
        public void RequestExtract() => ExtractRpc();

        /// <summary>Requests toggling the nearest door. Server checks reach and power.</summary>
        public void RequestToggleDoor() => ToggleDoorRpc();

        /// <summary>Requests toggling the nearest circuit switch.</summary>
        public void RequestToggleCircuit() => ToggleCircuitRpc();

        /// <summary>
        /// Loads an anomaly from content JSON into the server's world. Server
        /// only, by construction — a client has no world to load one into, and
        /// the definition's internals (windows, thresholds, senses) never
        /// leave the server. The refusing parser runs here, so a bad file
        /// fails the mission load, not the mission.
        /// </summary>
        public void LoadAnomaly(string contentJson)
        {
            if (_world == null)
                throw new System.InvalidOperationException(
                    "only the server loads anomalies; this peer has no world");
            _world.LoadAnomaly(Content.AnomalyContent.Parse(contentJson));
        }

        /// <summary>
        /// The anomaly as the last snapshot showed it: Present only while a
        /// thermal-imager carrier holds coverage. What the marker and the
        /// tablet's thermal view read.
        /// </summary>
        public AnomalySnap LastAnomaly { get; private set; }

        /// <summary>True once the server has declared the mission over.</summary>
        public bool MissionComplete { get; private set; }

        /// <summary>
        /// The evidence log as this client knows it, from the last snapshot.
        /// What the tablet's evidence tab will read.
        /// </summary>
        public IReadOnlyList<ObservationSnap> Observations => _observations;

        readonly List<ObservationSnap> _observations = new List<ObservationSnap>();

        /// <summary>Players who have extracted, from the last snapshot.</summary>
        public IReadOnlyList<string> ExtractedPlayers => _extractedPlayers;

        readonly List<string> _extractedPlayers = new List<string>();

        /// <summary>
        /// The local player's carried items, from the last snapshot. Empty until
        /// one arrives — the client's knowledge of its own kit is served to it,
        /// never asserted by it.
        /// </summary>
        public IReadOnlyList<string> LocalInventory => _localInventory;

        readonly List<string> _localInventory = new List<string>();

        /// <summary>The local player's conditions, from the last snapshot. The tablet's medical line.</summary>
        public IReadOnlyList<ConditionSnap> LocalConditions => _localConditions;

        readonly List<ConditionSnap> _localConditions = new List<ConditionSnap>();

        /// <summary>The local player's speed law, from the last snapshot.</summary>
        public byte LocalMoveSpeedPct { get; private set; } = 100;

        /// <summary>The local player's hazard band, from the last snapshot.</summary>
        public byte LocalHazardProximity { get; private set; }

        /// <summary>Whether the local player is down (GDD 9.5), from the last snapshot.</summary>
        public bool LocalDowned { get; private set; }

        /// <summary>The local operative's stress (GDD 9.4), from the last snapshot.</summary>
        public byte LocalStressPct { get; private set; }

        /// <summary>Teammate this peer is dragging (GDD 9.5), from the last snapshot; null when none.</summary>
        public string LocalDragging { get; private set; }

        /// <summary>
        /// Whether the local operative has left the field. Computed from the
        /// replicated extracted list every snapshot — the per-player Local*
        /// fields freeze at their last in-field values once the player stops
        /// appearing in snapshots, and a drag-extracted casualty's last
        /// in-field value was DOWN; this flag is what lets readers say
        /// "recovered" instead of repeating that forever.
        /// </summary>
        public bool LocalExtracted { get; private set; }

        /// <summary>Requests the three-second self-treat kneel. The server decides.</summary>
        public void RequestTreatSelf() => TreatSelfRpc();

        /// <summary>Requests treating the nearest hurt teammate. Resolved server-side.</summary>
        public void RequestTreatNearest() => TreatNearestRpc();

        /* ---------------------------------------------------------------- *
         * ILocalOperative — the same seam the single-process host offers,
         * answered from prediction and snapshots instead of an owned world.
         * ---------------------------------------------------------------- */

        void ILocalOperative.Interact() => RequestInteract();
        void ILocalOperative.Deploy(string itemId) => RequestDeploy(itemId);
        void ILocalOperative.RetrieveNearest() => RequestRetrieveNearest();
        void ILocalOperative.ToggleDoor() => RequestToggleDoor();
        void ILocalOperative.ToggleCircuit() => RequestToggleCircuit();
        void ILocalOperative.TreatSelf() => RequestTreatSelf();
        void ILocalOperative.Extract() => RequestExtract();

        // Freshness contract, stated because it DIVERGES from the
        // single-process host: WorldHost re-indexes carried items the
        // instant a deploy lands, while this list is rewritten only when a
        // snapshot applies — up to one broadcast interval stale (plus RTT
        // on a joiner). Two slot presses inside that window can therefore
        // resolve to the item that WAS in the slot. The server still
        // validates carried-and-deployable, so the worst case is deploying
        // what the tablet showed a heartbeat ago, never an item you don't
        // hold. That is the same bargain every snapshot consumer makes.
        public IReadOnlyList<string> CarriedItems => LocalInventory;

        /// <summary>The view transform for an entity, or null. Presentation-side lookups only.</summary>
        public Transform ViewFor(string id) => _views?.Find(id);

        public bool TryGetLocalBody(out Vector3 position, out bool downed)
        {
            // The eye rides prediction — the position the player's own
            // inputs have already reached — never the last snapshot, which
            // is a round trip behind.
            if (_prediction == null || !_predictionSeeded ||
                _extractedPlayers.Contains(LocalPlayerId ?? string.Empty))
            {
                position = default;
                downed = false;
                return false;
            }

            var predicted = _prediction.Predicted;
            position = new Vector3(predicted.X, predicted.Y, predicted.Z);
            downed = LocalDowned;
            return true;
        }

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

        /// <summary>
        /// The item id is the one claim a client is allowed to make here, and
        /// Core re-checks it against what the player actually carries. Identity
        /// still comes from SenderClientId, never the payload.
        /// </summary>
        [Rpc(SendTo.Server)]
        void DeployRpc(string itemId, RpcParams rpcParams = default)
        {
            var result = _world.Deploy(PlayerIdFor(rpcParams.Receive.SenderClientId), itemId);
            if (!result.Ok)
                InteractRefusedRpc(result.Reason,
                    RpcTarget.Single(rpcParams.Receive.SenderClientId, RpcTargetUse.Temp));
        }

        /// <summary>
        /// "Nearest" is resolved server-side rather than letting the client name
        /// a deployment id — the client's idea of what is nearby is one
        /// snapshot stale, and an id it should not know about is not a request
        /// it should be able to make.
        /// </summary>
        [Rpc(SendTo.Server)]
        void ToggleDoorRpc(RpcParams rpcParams = default)
        {
            var result = _world.ToggleNearestDoor(PlayerIdFor(rpcParams.Receive.SenderClientId));
            if (!result.Ok)
                InteractRefusedRpc(result.Reason,
                    RpcTarget.Single(rpcParams.Receive.SenderClientId, RpcTargetUse.Temp));
        }

        [Rpc(SendTo.Server)]
        void ToggleCircuitRpc(RpcParams rpcParams = default)
        {
            var result = _world.ToggleNearestCircuit(PlayerIdFor(rpcParams.Receive.SenderClientId));
            if (!result.Ok)
                InteractRefusedRpc(result.Reason,
                    RpcTarget.Single(rpcParams.Receive.SenderClientId, RpcTargetUse.Temp));
        }

        /// <summary>Self-treat: the 11.6 solo adaptation is the same channel, target = self.</summary>
        [Rpc(SendTo.Server)]
        void TreatSelfRpc(RpcParams rpcParams = default)
        {
            string playerId = PlayerIdFor(rpcParams.Receive.SenderClientId);
            var result = _world.BeginTreat(playerId, playerId);
            if (!result.Ok)
                InteractRefusedRpc(result.Reason,
                    RpcTarget.Single(rpcParams.Receive.SenderClientId, RpcTargetUse.Temp));
        }

        /// <summary>
        /// "Nearest hurt teammate" is resolved server-side — a client never
        /// names a target id, for the same reason RetrieveNearest never
        /// names a deployment.
        /// </summary>
        [Rpc(SendTo.Server)]
        void TreatNearestRpc(RpcParams rpcParams = default)
        {
            string medicId = PlayerIdFor(rpcParams.Receive.SenderClientId);
            string targetId = _world.NearestTreatablePlayer(medicId);

            var result = targetId == null
                ? new InteractResult(false, "no one in reach needs treatment")
                : _world.BeginTreat(medicId, targetId);

            if (!result.Ok)
                InteractRefusedRpc(result.Reason,
                    RpcTarget.Single(rpcParams.Receive.SenderClientId, RpcTargetUse.Temp));
        }

        [Rpc(SendTo.Server)]
        void ExtractRpc(RpcParams rpcParams = default)
        {
            var result = _world.Extract(PlayerIdFor(rpcParams.Receive.SenderClientId));
            if (!result.Ok)
                InteractRefusedRpc(result.Reason,
                    RpcTarget.Single(rpcParams.Receive.SenderClientId, RpcTargetUse.Temp));
        }

        [Rpc(SendTo.Server)]
        void RetrieveNearestRpc(RpcParams rpcParams = default)
        {
            string playerId = PlayerIdFor(rpcParams.Receive.SenderClientId);
            var nearest = _world.NearestDeployed(playerId);

            var result = nearest == null
                ? new InteractResult(false, "nothing in reach")
                : _world.Retrieve(playerId, nearest.Id);

            if (!result.Ok)
                InteractRefusedRpc(result.Reason,
                    RpcTarget.Single(rpcParams.Receive.SenderClientId, RpcTargetUse.Temp));
        }

        [Rpc(SendTo.SpecifiedInParams)]
        void InteractRefusedRpc(string reason, RpcParams rpcParams = default) =>
            Debug.Log($"[net] interact refused: {reason}");

        /// <summary>
        /// The session establishment: which compiled map this world runs. A
        /// client that cannot resolve the id refuses the session — applying
        /// snapshots against guessed geometry would mispredict at every wall.
        /// </summary>
        [Rpc(SendTo.SpecifiedInParams)]
        void SessionRpc(string sessionMapId, RpcParams rpcParams = default)
        {
            var map = Maps.ById(sessionMapId);
            if (map == null)
            {
                Debug.LogError(
                    $"[net] session refused: this build has no map '{sessionMapId}' — update the client");
                _sessionRefused = true;

                // Refusal means leaving: staying connected would keep a
                // server-side avatar alive for a player who can see nothing.
                if (NetworkManager != null && !IsServer) NetworkManager.Shutdown();
                return;
            }

            _sessionMap = map;
            SessionMapId = map.Id;
        }

        [Rpc(SendTo.NotServer)]
        void SnapshotRpc(WorldSnapshotPayload payload) => ApplySnapshot(payload);

        /* ---------------------------------------------------------------- */

        void ApplySnapshot(WorldSnapshotPayload payload)
        {
            // No session, no snapshot: a payload can outrun the session RPC
            // on a fresh connection, and applying it against no geometry (or
            // refused geometry) would be a guess wearing a world's clothes.
            if (_sessionMap == null || _sessionRefused) return;

            LastAppliedTick = payload.Tick;
            MissionComplete = payload.MissionComplete;

            _extractedPlayers.Clear();
            if (payload.Extracted != null)
                foreach (var id in payload.Extracted) _extractedPlayers.Add(id.ToString());

            // An extracted local never appears in Players[] again, so their
            // per-player Local* fields would freeze at the last in-field
            // values — for a drag-extracted casualty that means DOWN,
            // forever. Recovered is the truth.
            LocalExtracted = LocalPlayerId != null && _extractedPlayers.Contains(LocalPlayerId);
            if (LocalExtracted) LocalDowned = false;

            _observations.Clear();
            if (payload.Observations != null) _observations.AddRange(payload.Observations);

            var live = new HashSet<string>();
            string localId = LocalPlayerId;

            // Doors FIRST: the players loop below replays pending inputs
            // during reconciliation, and that replay must collide with THIS
            // snapshot's door set — the authoritative geometry is already in
            // hand, so replaying against the previous snapshot's solids would
            // be a stale collision by choice, not by latency. The map's
            // statics are the stable prefix; only the door tail changes.
            if (payload.Doors != null)
            {
                var solids = new List<ContainmentDetail.Core.Sim.Aabb>(_sessionMap.StaticSolids);
                foreach (var d in payload.Doors)
                {
                    string id = d.Id.ToString();
                    live.Add(id);

                    var solid = _sessionMap.DoorSolidFor(id);
                    _views.SyncDoor(id,
                        (solid.MinX + solid.MaxX) / 2f, (solid.MinZ + solid.MaxZ) / 2f,
                        solid.MaxX - solid.MinX, solid.MaxZ - solid.MinZ,
                        d.Open);

                    if (!d.Open) solids.Add(solid);
                }
                _prediction?.SetSolids(solids);
            }

            if (payload.Players != null)
                foreach (var p in payload.Players)
                {
                    string id = p.Id.ToString();
                    live.Add(id);

                    // The client's knowledge of its own kit comes from the
                    // server, not from tracking its own requests — a refused
                    // deploy therefore corrects itself on the next snapshot.
                    if (id == localId)
                    {
                        _localInventory.Clear();
                        if (p.Inventory != null)
                            foreach (var item in p.Inventory) _localInventory.Add(item.ToString());

                        _localConditions.Clear();
                        if (p.Conditions != null) _localConditions.AddRange(p.Conditions);
                        LocalMoveSpeedPct = p.MoveSpeedPct;
                        LocalHazardProximity = p.HazardProximity;
                        LocalDowned = p.LifeState == 1;
                        LocalStressPct = p.StressPct;
                        string dragging = p.Dragging.ToString();
                        LocalDragging = dragging.Length > 0 ? dragging : null;
                    }

                    bool downed = p.LifeState == 1;

                    // Remote players are drawn where the server says. Only the
                    // local player is predicted — guessing at other people's
                    // input has no upside.
                    if (_prediction == null || id != localId)
                    {
                        _views.SyncPlayer(id, p.Position, p.Yaw, downed);
                        continue;
                    }

                    // A late joiner does not start at the origin, so seed from
                    // the first snapshot rather than assuming.
                    if (!_predictionSeeded)
                    {
                        _prediction.Reset(new System.Numerics.Vector3(
                            p.Position.x, p.Position.y, p.Position.z));
                        _predictionSeeded = true;
                    }

                    // The snapshot that confirms the position also states the
                    // speed law that produced it. The law is gated on the
                    // snapshot's TICK, not its ack — an injury can land on a
                    // tick that consumed no input.
                    _prediction.ApplySnapshot(
                        new System.Numerics.Vector3(p.Position.x, p.Position.y, p.Position.z),
                        p.AckSeq,
                        p.MoveSpeedPct,
                        payload.Tick);

                    var predicted = _prediction.Predicted;
                    _views.SyncPlayer(id, new Vector3(predicted.X, predicted.Y, predicted.Z), p.Yaw, downed);
                }

            if (payload.Crates != null)
                foreach (var c in payload.Crates)
                {
                    string id = c.Id.ToString();
                    live.Add(id);
                    _views.SyncCrate(id, c.Position, c.Held);
                }

            if (payload.Deployed != null)
                foreach (var d in payload.Deployed)
                {
                    string id = d.Id.ToString();
                    live.Add(id);
                    _views.SyncDeployed(id, d.Position);
                }

            if (payload.Circuits != null)
                foreach (var c in payload.Circuits)
                {
                    string id = c.Id.ToString();
                    live.Add(id);
                    if (_sessionMap.SwitchPositionFor(id, out float sx, out float sz))
                        _views.SyncSwitch(id, new Vector3(sx, 0f, sz), c.On);
                }

            // The marker exists only while coverage holds. Losing the imager
            // carrier removes it via Retain on the next snapshot — the mass
            // drops off thermal, exactly the failure the approach-coverage
            // integrity condition is about.
            LastAnomaly = payload.Anomaly;
            if (payload.Anomaly.Present)
            {
                live.Add(AnomalyViewId);
                _views.SyncAnomaly(AnomalyViewId, payload.Anomaly.Position,
                    payload.Anomaly.StateKind);
            }

            _views.Retain(live);
        }

        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
