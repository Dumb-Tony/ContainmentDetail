using System.Collections.Generic;
using ContainmentDetail.Core.Sim;
using UnityEngine;

namespace ContainmentDetail.Runtime
{
    /// <summary>
    /// Owns the authoritative <see cref="WorldState"/>, drives it on a fixed
    /// tick, and mirrors the result into GameObjects.
    ///
    /// The direction of that last sentence matters. Core decides; this presents.
    /// Nothing here ever writes a position back into the simulation — a view
    /// that could shove the sim is a client that can teleport itself.
    ///
    /// This is the single-process stand-in for the authoritative session server
    /// the browser prototype runs. When netcode lands it takes over the role of
    /// deciding *when* to tick and *who* may send input; the ownership rule
    /// below does not change.
    /// </summary>
    public sealed class WorldHost : MonoBehaviour, ILocalOperative
    {
        public const string LocalPlayerId = "local";

        [Header("Simulation")]
        [Tooltip("Ticks the world even with no input, so remote motion keeps running.")]
        [SerializeField] bool runWhenIdle = true;

        [Tooltip("Which registered map this world runs. Set before the component wakes.")]
        [SerializeField] string mapId = "arena";

        /// <summary>Settable only before Awake — the world seeds from it once.</summary>
        public string MapId
        {
            get => mapId;
            set => mapId = value;
        }

        [Header("Presentation")]
        [SerializeField] Transform viewRoot;

        WorldViewBinder _views;
        TickService _tick;
        int _inputSeq;

        public WorldState World { get; private set; }

        /// <summary>Set by whatever is producing input this frame.</summary>
        public Vector2 MoveIntent { get; set; }
        public float Yaw { get; set; }

        void Awake()
        {
            World = new WorldState(Maps.ById(mapId) ?? Maps.Arena);
            _tick = new TickService();
            World.AddPlayer(LocalPlayerId, "operative");

            // Same fixed starting kit the networked host grants, so the two
            // hosts stay behaviourally interchangeable until loadouts exist.
            World.GiveItem(LocalPlayerId, ContainmentDetail.Core.Items.ItemCatalog.MotionSensor);
            World.GiveItem(LocalPlayerId, ContainmentDetail.Core.Items.ItemCatalog.RemoteCamera);

            if (viewRoot == null)
            {
                var root = new GameObject("Views");
                root.transform.SetParent(transform, false);
                viewRoot = root.transform;
            }

            _views = new WorldViewBinder(viewRoot);
        }

        /// <summary>
        /// The rendered Phase H report, non-null from the tick the mission
        /// completes. Built exactly once — the world keeps ticking under the
        /// debrief, but the report describes the operation, not the aftermath.
        /// </summary>
        public string DebriefText { get; private set; }

        void Update()
        {
            int ticks = _tick.Advance(Time.deltaTime);
            for (int i = 0; i < ticks; i++)
            {
                QueueLocalInput();
                World.Step(SimConfig.TickSeconds);
            }

            if (DebriefText == null && World.MissionComplete)
                DebriefText = Core.Debrief.DebriefFormatter.Render(
                    Core.Debrief.DebriefReport.Build(World));

            if (ticks > 0 || runWhenIdle) SyncViews();
        }

        /// <summary>
        /// One input per tick, never per frame.
        ///
        /// Sending per frame would mean a 144Hz machine queued more inputs for
        /// the same held key than a 60Hz one — refresh rate buying movement.
        /// The browser prototype learned this the same way.
        /// </summary>
        void QueueLocalInput()
        {
            _inputSeq++;
            World.SetInput(LocalPlayerId, new InputCommand(
                _inputSeq, MoveIntent.x, MoveIntent.y, Yaw));
        }

        /// <summary>Requests a grab or release. The server decides whether it happens.</summary>
        public InteractResult Interact()
        {
            var result = World.Interact(LocalPlayerId);
            if (!result.Ok) Debug.Log($"[world] interact refused: {result.Reason}");
            return result;
        }

        /// <summary>Places a carried item. Same validation path as the networked host.</summary>
        public InteractResult Deploy(string itemId)
        {
            var result = World.Deploy(LocalPlayerId, itemId);
            if (!result.Ok) Debug.Log($"[world] deploy refused: {result.Reason}");
            return result;
        }

        /// <summary>Leaves the field, if standing in the extraction zone.</summary>
        public InteractResult Extract()
        {
            var result = World.Extract(LocalPlayerId);
            if (!result.Ok) Debug.Log($"[world] extract refused: {result.Reason}");
            return result;
        }

        /// <summary>Picks up the nearest deployed item, if any is in reach.</summary>
        public InteractResult RetrieveNearest()
        {
            var nearest = World.NearestDeployed(LocalPlayerId);
            var result = nearest == null
                ? new InteractResult(false, "nothing in reach")
                : World.Retrieve(LocalPlayerId, nearest.Id);
            if (!result.Ok) Debug.Log($"[world] retrieve refused: {result.Reason}");
            return result;
        }

        /// <summary>Toggles the nearest door in reach. The world checks reach and power.</summary>
        public InteractResult ToggleDoor()
        {
            var result = World.ToggleNearestDoor(LocalPlayerId);
            if (!result.Ok) Debug.Log($"[world] door refused: {result.Reason}");
            return result;
        }

        /// <summary>Toggles the nearest circuit switch in reach.</summary>
        public InteractResult ToggleCircuit()
        {
            var result = World.ToggleNearestCircuit(LocalPlayerId);
            if (!result.Ok) Debug.Log($"[world] switch refused: {result.Reason}");
            return result;
        }

        /// <summary>Starts the three-second self-treat kneel (GDD 11.6's solo adaptation).</summary>
        public InteractResult TreatSelf()
        {
            var result = World.BeginTreat(LocalPlayerId, LocalPlayerId);
            if (!result.Ok) Debug.Log($"[world] treat refused: {result.Reason}");
            return result;
        }

        /// <summary>
        /// Loads an anomaly from content JSON through the same refusing parser
        /// the networked host uses, so the editor graybox and the screenshot
        /// harness exercise the mission's real content path.
        /// </summary>
        public void LoadAnomaly(string contentJson) =>
            World.LoadAnomaly(Content.AnomalyContent.Parse(contentJson));

        /// <summary>The view transform for an entity, or null. Presentation-side lookups only.</summary>
        public Transform ViewFor(string id) => _views?.Find(id);

        /* ---------------------------------------------------------------- *
         * ILocalOperative — the seam first-person presentation stands on
         * ---------------------------------------------------------------- */

        void ILocalOperative.Interact() => Interact();
        void ILocalOperative.Deploy(string itemId) => Deploy(itemId);
        void ILocalOperative.RetrieveNearest() => RetrieveNearest();
        void ILocalOperative.ToggleDoor() => ToggleDoor();
        void ILocalOperative.ToggleCircuit() => ToggleCircuit();
        void ILocalOperative.TreatSelf() => TreatSelf();
        void ILocalOperative.Extract() => Extract();

        static readonly IReadOnlyList<string> NoItems = new List<string>();

        public IReadOnlyList<string> CarriedItems =>
            World != null &&
            World.Snapshot().Inventories.TryGetValue(LocalPlayerId, out var items)
                ? items
                : NoItems;

        public bool TryGetLocalBody(out Vector3 position, out bool downed)
        {
            var player = World?.PlayerFor(LocalPlayerId);
            if (player == null)
            {
                position = default;
                downed = false;
                return false;
            }

            position = player.Position.ToUnity();
            downed = player.LifeState == PlayerLifeState.Downed;
            return true;
        }

        void SyncViews()
        {
            var snapshot = World.Snapshot();
            var live = new HashSet<string>();

            foreach (var player in snapshot.Players)
            {
                live.Add(player.Id);
                _views.SyncPlayer(player.Id, player.Position.ToUnity(), player.Yaw,
                    player.LifeState == PlayerLifeState.Downed);
            }

            foreach (var crate in snapshot.Crates)
            {
                live.Add(crate.Id);
                _views.SyncCrate(crate.Id, crate.Position.ToUnity(), crate.HeldBy != null);
            }

            if (snapshot.Deployed != null)
                foreach (var item in snapshot.Deployed)
                {
                    live.Add(item.Id);
                    _views.SyncDeployed(item.Id, item.Position.ToUnity());
                }

            if (snapshot.Doors != null)
                foreach (var door in snapshot.Doors)
                {
                    live.Add(door.Id);
                    var solid = World.Map.DoorSolidFor(door.Id);
                    _views.SyncDoor(door.Id,
                        (solid.MinX + solid.MaxX) / 2f, (solid.MinZ + solid.MaxZ) / 2f,
                        solid.MaxX - solid.MinX, solid.MaxZ - solid.MinZ,
                        door.Open);
                }

            if (snapshot.Circuits != null)
                foreach (var circuit in snapshot.Circuits)
                {
                    live.Add(circuit.Id);
                    _views.SyncSwitch(circuit.Id, circuit.SwitchPosition.ToUnity(), circuit.On);
                }

            // Same thermal gate as the networked host: the marker exists only
            // while an imager carrier holds coverage, even in single-process
            // play — the graybox teaches the real rule or it teaches a lie.
            if (snapshot.Anomaly != null && World.AnomalyOnThermal())
            {
                live.Add("anomaly-thermal");
                _views.SyncAnomaly("anomaly-thermal",
                    snapshot.Anomaly.Position.ToUnity(), (byte)snapshot.Anomaly.Kind);
            }

            // Mirrors NetworkedWorldHost: an entity that left the simulation
            // must take its GameObject with it, or a retrieved sensor haunts
            // the scene forever.
            _views.Retain(live);
        }
    }
}
