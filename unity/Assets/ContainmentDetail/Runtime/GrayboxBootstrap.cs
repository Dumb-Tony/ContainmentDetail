using System.IO;
using ContainmentDetail.Core.Items;
using ContainmentDetail.Core.Sim;
using UnityEngine;

namespace ContainmentDetail.Runtime
{
    /// <summary>
    /// Turns an empty scene into the playable graybox on Play: the arena
    /// shell, a single-process <see cref="WorldHost"/>, keyboard input, the
    /// authored content (equipment roster and the graybox-draught, loaded
    /// through the same refusing parsers a mission uses), a full field kit,
    /// and an IMGUI HUD that reads only what the simulation says.
    ///
    /// This is the editor's front door. The networked host is exercised by
    /// the PlayMode suite and the two-process harness; this scene exists so a
    /// person can walk the room the tests prove.
    /// </summary>
    public sealed class GrayboxBootstrap : MonoBehaviour
    {
        /// <summary>
        /// Which incident site this scene runs. Content maps are loaded
        /// before this resolves, so a scene can name a JSON map; an
        /// unavailable id falls back to the plant room with a loud note
        /// rather than an empty world.
        /// </summary>
        [SerializeField] string mapId = "plant-room-b1";

        public string MapId
        {
            get => mapId;
            set => mapId = value;
        }

        WorldHost _host;
        FirstPersonInputSource _input;
        TabletOverlay _tablet;
        Camera _overheadCamera;
        Camera _firstPersonCamera;
        string _contentNote;
        string _mapNote;
        bool _extractedHandoff;

        void Awake()
        {
            // Maps are content now: register every JSON map BEFORE the map
            // id resolves and the world seeds. A refused file is a note,
            // never a broken boot.
            LoadMapContent();

            var map = Maps.ById(mapId) ?? Maps.PlantRoom;
            if (map.Id != mapId)
                _mapNote = $"map '{mapId}' unavailable — running {map.Id}";

            GrayboxEnvironment.BuildShell(map);

            // The host lives on an inactive child just long enough to be
            // told which map to seed — Awake fires on activation, and the
            // world seeds exactly once, at construction.
            var hostObject = new GameObject("WorldHost");
            hostObject.transform.SetParent(transform, false);
            hostObject.SetActive(false);
            _host = hostObject.AddComponent<WorldHost>();
            _host.MapId = map.Id;
            _input = hostObject.AddComponent<FirstPersonInputSource>();
            _tablet = hostObject.AddComponent<TabletOverlay>();
            _tablet.Bind(_host);
            hostObject.SetActive(true);

            // Two eyes, one world: the first-person rig is the game; the
            // overhead camera is the map table, one Tab away. Only one is
            // ever enabled, so Camera.main stays unambiguous.
            _overheadCamera = GrayboxEnvironment.BuildCamera(new GameObject("CameraRig"));
            _overheadCamera.enabled = false;

            var eye = new GameObject("FirstPersonCamera") { tag = "MainCamera" };
            _firstPersonCamera = eye.AddComponent<Camera>();
            _firstPersonCamera.clearFlags = CameraClearFlags.SolidColor;
            _firstPersonCamera.backgroundColor = new Color(0.055f, 0.067f, 0.075f);
            _firstPersonCamera.fieldOfView = 70f;
            _firstPersonCamera.nearClipPlane = 0.05f;
            _firstPersonCamera.farClipPlane = 200f;
            eye.AddComponent<FirstPersonCameraRig>().Bind(_host, _input);
        }

        void Update()
        {
            // Extraction removes the body; the first-person eye would freeze
            // mid-frame with the cursor captured. Hand over the map table —
            // same rule as the networked front door.
            if (!_extractedHandoff && _host != null && _host.World != null &&
                _host.World.PlayerFor(WorldHost.LocalPlayerId) == null)
            {
                _extractedHandoff = true;
                _firstPersonCamera.enabled = false;
                _overheadCamera.enabled = true;
                Cursor.lockState = CursorLockMode.None;
            }

            // Phase H owns the screen: the tablet stows when the debrief
            // publishes (they draw in the same space and would overprint),
            // and stays stowed — the report includes everything the tablet
            // was for.
            if (_host != null && _host.DebriefText != null &&
                _tablet != null && _tablet.Visible)
                _tablet.Toggle();

            if (!_extractedHandoff && Input.GetKeyDown(KeyCode.Tab))
            {
                bool firstPerson = !_firstPersonCamera.enabled;
                _firstPersonCamera.enabled = firstPerson;
                _overheadCamera.enabled = !firstPerson;
            }

            // In first person you are the camera, not the capsule — but the
            // overhead view still needs the body drawn. The binder recreates
            // views as needed, so this is re-asserted every frame.
            var view = _host.ViewFor(WorldHost.LocalPlayerId);
            if (view != null)
            {
                var renderer = view.GetComponent<MeshRenderer>();
                if (renderer != null) renderer.enabled = !_firstPersonCamera.enabled;
            }
        }

        /// <summary>
        /// Registers every top-level content map. Runs in Awake — the map id
        /// must resolve before the world seeds, unlike the equipment and
        /// anomaly content, which load after. Same editor-only pathing as
        /// Start's content pass; reference/ twins are deliberately skipped
        /// (built-in ids refuse registration by design).
        /// </summary>
        void LoadMapContent()
        {
            string mapsRoot = Path.GetFullPath(
                Path.Combine(Application.dataPath, "..", "..", "content", "maps"));
            if (!Directory.Exists(mapsRoot)) return;

            foreach (var file in Directory.GetFiles(mapsRoot, "*.json"))
            {
                try
                {
                    Content.MapContent.Apply(File.ReadAllText(file));
                }
                catch (System.Exception exception)
                {
                    _mapNote = $"map refused: {Path.GetFileName(file)}: {exception.Message}";
                    Debug.LogWarning($"[graybox] {_mapNote}");
                }
            }
        }

        void Start()
        {
            // Content loads in Start, after WorldHost.Awake has built the
            // world. Editor-only pathing: the repo's content directory sits
            // two levels above Assets. A shipped build will carry content in
            // StreamingAssets; the graybox is honest about not being one.
            string contentRoot = Path.GetFullPath(
                Path.Combine(Application.dataPath, "..", "..", "content"));

            try
            {
                Content.EquipmentContent.Apply(File.ReadAllText(
                    Path.Combine(contentRoot, "equipment", "items.json")));
                _host.LoadAnomaly(File.ReadAllText(
                    Path.Combine(contentRoot, "anomalies", "graybox-draught.json")));
                _contentNote = "graybox-draught is in the plant room, NW — " +
                    "it wakes if warmth lingers within 12m, and walls are not warmth's problem";
            }
            catch (System.Exception exception)
            {
                // A refused file is a loud note, not a broken scene: the
                // world still runs, anomaly-free, exactly like a mission
                // whose content failed the gate.
                _contentNote = $"content refused: {exception.Message}";
                Debug.LogWarning($"[graybox] {_contentNote}");
            }

            // The full field kit, on top of the host's standard issue
            // (motion sensor + remote camera): eyes for the thermal gate, a
            // lure and a case for the fence-and-seal loop. GDD 9.2 slots:
            // belt 2 (compact), general 2, long 1 — exactly full.
            _host.World.GiveItem(WorldHost.LocalPlayerId, ItemCatalog.ThermalImager);
            _host.World.GiveItem(WorldHost.LocalPlayerId, ItemCatalog.ReinforcedTransitCase);
            _host.World.GiveItem(WorldHost.LocalPlayerId, ItemCatalog.FloodlightTripod);
        }

        void OnGUI()
        {
            var world = _host != null ? _host.World : null;
            if (world == null) return;

            // Mission over: the debrief is the screen now. The report, not a
            // rank — Phase H replaces the HUD, and the overhead camera the
            // extraction handoff switched to keeps showing the site behind it.
            if (_host.DebriefText != null)
            {
                DrawDebrief(_host.DebriefText);
                return;
            }

            // The HUD yields while the tablet is raised: two overlapping text
            // panels at graybox resolutions overprint each other, and the
            // evidence log is the one worth reading. Q closes the tablet and
            // the keybinds return.
            if (_tablet != null && _tablet.Visible)
            {
                if (_firstPersonCamera != null && _firstPersonCamera.enabled)
                    GUI.Label(new Rect(Screen.width / 2f - 4f, Screen.height / 2f - 8f, 12f, 16f), "·");
                return;
            }

            var snapshot = world.Snapshot();
            var builder = new System.Text.StringBuilder(512);

            builder.AppendLine("CONTAINMENT DETAIL — graybox");
            builder.AppendLine("Mouse look (click to capture, Esc to release)   WASD move   Tab overhead map");
            builder.AppendLine("Q tablet   E grab/release crate   1-6 deploy item   R retrieve");
            builder.AppendLine("T door   G switch   H treat self   X extract (in the green zone)");
            builder.AppendLine();

            var player = world.PlayerFor(WorldHost.LocalPlayerId);
            if (player == null)
            {
                builder.AppendLine(world.MissionComplete
                    ? "EXTRACTED — mission complete."
                    : "EXTRACTED.");
            }
            else
            {
                if (snapshot.Inventories.TryGetValue(WorldHost.LocalPlayerId, out var items))
                {
                    builder.AppendLine("Carried:");
                    for (int i = 0; i < items.Count; i++)
                        builder.AppendLine($"  {i + 1}. {items[i]}");
                }

                if (player.LifeState == PlayerLifeState.Downed)
                    builder.AppendLine("DOWN — a teammate must kneel beside you (solo: this run is over)");

                if (player.Carrying != null)
                    builder.AppendLine($"Hands: {player.Carrying} (carry law {SimConfig.CarrySpeedPct}%)");

                if (player.Dragging != null)
                    builder.AppendLine(
                        $"Dragging: {player.Dragging} (drag law {SimConfig.DragSpeedPct}%) — E releases, X in the ring extracts them first");

                builder.AppendLine($"Speed: {player.MoveSpeedPct}%");
                builder.AppendLine(
                    $"Stress: {player.StressPct}% ({ContainmentDetail.Core.Sim.StressSystem.BandWord(player.StressPct)})");
                foreach (var condition in player.Conditions)
                    builder.AppendLine(
                        $"  {condition.Kind} {condition.Severity}{(condition.Stabilized ? " (stabilized)" : "")}");

                if (player.TreatingTargetId != null)
                    builder.AppendLine($"Treating… {player.TreatTicksRemaining} ticks");
            }

            builder.AppendLine();
            builder.AppendLine(world.AnomalyOnThermal()
                ? "THERMAL: contact — the mass is on somebody's imager"
                : "THERMAL: no coverage");
            builder.AppendLine($"Observations: {world.Evidence.SnapshotAll().Count}");
            builder.AppendLine($"Site: {world.Map.Id}");
            builder.AppendLine(_contentNote ?? string.Empty);
            if (_mapNote != null) builder.AppendLine(_mapNote);

            GUI.Label(new Rect(12f, 10f, 560f, 460f), builder.ToString());

            // A crosshair only while the eye is first-person — and it is
            // load-bearing now: verbs prefer targets inside your facing
            // cone, so the dot indicates roughly what you mean (nearest
            // in-cone wins; it is a wide cone, not a ray).
            if (_firstPersonCamera != null && _firstPersonCamera.enabled)
                GUI.Label(new Rect(Screen.width / 2f - 4f, Screen.height / 2f - 8f, 12f, 16f), "·");
        }

        internal static void DrawDebrief(string text)
        {
            float width = Mathf.Min(720f, Screen.width - 40f);
            float height = Mathf.Min(560f, Screen.height - 40f);
            var area = new Rect(
                (Screen.width - width) / 2f, (Screen.height - height) / 2f, width, height);
            GUI.Box(area, GUIContent.none);
            GUI.Label(new Rect(area.x + 16f, area.y + 12f, width - 32f, height - 24f), text);
        }
    }
}
