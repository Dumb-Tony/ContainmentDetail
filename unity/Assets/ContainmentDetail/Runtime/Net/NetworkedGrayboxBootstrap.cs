using System.IO;
using ContainmentDetail.Core.Sim;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

namespace ContainmentDetail.Runtime.Net
{
    /// <summary>
    /// The co-op graybox: the same plant room, over the real netcode. A
    /// Host/Join menu, then the first-person rig, verbs and tablet bound to
    /// the networked host through the same seams the single-process scene
    /// uses — the components cannot tell which transport carries them,
    /// which is the point of the seams.
    ///
    /// The scene carries the NetworkManager and an in-scene
    /// <see cref="NetworkedWorldHost"/> (the NetPeer pattern: scene
    /// NetworkObjects need scene management, which this project runs with).
    /// Everything visual builds at runtime from the map, as always.
    /// </summary>
    public sealed class NetworkedGrayboxBootstrap : MonoBehaviour
    {
        [SerializeField] NetworkedWorldHost host;

        /// <summary>Wires the in-scene host. Scene authoring and tests both use it.</summary>
        public void BindHost(NetworkedWorldHost sceneHost) => host = sceneHost;

        /// <summary>
        /// True while the presentation is bound to a live session. Public so
        /// tests can pin the whole lifecycle: menu, bind, session death,
        /// menu again.
        /// </summary>
        public bool SessionBound => _bound;

        FirstPersonInputSource _input;
        FirstPersonCameraRig _rig;
        NetworkedTabletOverlay _tablet;
        Camera _overheadCamera;
        Camera _firstPersonCamera;
        string _address = "127.0.0.1";
        string _contentNote;
        string _sessionNote;
        bool _bound;
        bool _extractedHandoff;

        void Awake()
        {
            GrayboxEnvironment.BuildShell(Maps.PlantRoom);

            _overheadCamera = GrayboxEnvironment.BuildCamera(new GameObject("CameraRig"));
            _overheadCamera.enabled = false;

            var eye = new GameObject("FirstPersonCamera") { tag = "MainCamera" };
            _firstPersonCamera = eye.AddComponent<Camera>();
            _firstPersonCamera.clearFlags = CameraClearFlags.SolidColor;
            _firstPersonCamera.backgroundColor = new Color(0.055f, 0.067f, 0.075f);
            _firstPersonCamera.fieldOfView = 70f;
            _firstPersonCamera.nearClipPlane = 0.05f;
            _firstPersonCamera.farClipPlane = 200f;
            _rig = eye.AddComponent<FirstPersonCameraRig>();

            _input = gameObject.AddComponent<FirstPersonInputSource>();
            _tablet = gameObject.AddComponent<NetworkedTabletOverlay>();
        }

        /// <summary>Starts hosting. Public so a test can drive it without the menu.</summary>
        public void StartHostSession() => NetworkManager.Singleton.StartHost();

        /// <summary>Joins a running host at the given address.</summary>
        public void StartClientSession(string address)
        {
            var transport = (UnityTransport)NetworkManager.Singleton.NetworkConfig.NetworkTransport;
            transport.SetConnectionData(address, transport.ConnectionData.Port);
            NetworkManager.Singleton.StartClient();
        }

        void Update()
        {
            // The host object spawns when the session starts; bind the
            // presentation the moment it exists rather than assuming when.
            if (!_bound && host != null && host.IsSpawned)
            {
                _input.Bind(host);
                _rig.Bind(host, _input);
                _tablet.Bind(host);
                _bound = true;
                _extractedHandoff = false;
                _sessionNote = null;

                if (host.IsServer) LoadContent();
            }

            // Binding is not one-way: the host quitting, the transport
            // timing out, or a refused session all despawn the in-scene
            // host without destroying it. A seam bound to a dead session
            // would keep the HUD saying "joined" and turn every verb key
            // into an RPC error — so the moment the session is gone, so is
            // the binding, and the menu is the front door again.
            if (_bound && SessionDead) Unbind();

            if (!_bound) return;

            HandleExtractionHandoff();

            // Phase H owns the screen: the tablet stows when the debrief
            // arrives and stays stowed — the two panels overprint otherwise.
            if (host.DebriefText != null && _tablet != null && _tablet.Visible)
                _tablet.Toggle();

            if (!_extractedHandoff && Input.GetKeyDown(KeyCode.Tab))
            {
                bool firstPerson = !_firstPersonCamera.enabled;
                _firstPersonCamera.enabled = firstPerson;
                _overheadCamera.enabled = !firstPerson;
            }

            // You are the camera, not the capsule — re-asserted per frame
            // because the binder recreates views as snapshots arrive.
            var view = host.ViewFor(host.LocalPlayerId ?? string.Empty);
            if (view != null)
            {
                var renderer = view.GetComponent<MeshRenderer>();
                if (renderer != null) renderer.enabled = !_firstPersonCamera.enabled;
            }
        }

        bool SessionDead =>
            host == null || !host.IsSpawned ||
            NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening;

        void Unbind()
        {
            _bound = false;
            _extractedHandoff = false;
            if (_tablet.Visible) _tablet.Toggle();
            _input.Bind(null);
            _rig.Bind(null, null);
            _tablet.Bind(null);

            // Hand the desk back: cursor free for the menu, the default
            // first-person eye ready for whatever session comes next.
            Cursor.lockState = CursorLockMode.None;
            _firstPersonCamera.enabled = true;
            _overheadCamera.enabled = false;
            _sessionNote = "session ended — host left, or this build was refused";
        }

        void HandleExtractionHandoff()
        {
            // Extraction removes the body from the world; the first-person
            // eye has nothing left to ride and would freeze mid-frame with
            // the cursor captured. Hand the player the map table instead —
            // the mission continues for the team, and they get to watch it.
            // Gated on an applied snapshot so a stale extracted-list from a
            // previous session can never trigger it.
            if (_extractedHandoff || host.LastAppliedTick < 0) return;
            if (!LocalOperativeExtracted()) return;

            _extractedHandoff = true;
            _firstPersonCamera.enabled = false;
            _overheadCamera.enabled = true;
            Cursor.lockState = CursorLockMode.None;
        }

        bool LocalOperativeExtracted()
        {
            string id = host.LocalPlayerId ?? string.Empty;
            var extracted = host.ExtractedPlayers;
            for (int i = 0; i < extracted.Count; i++)
                if (extracted[i] == id) return true;
            return false;
        }

        void LoadContent()
        {
            string contentRoot = Path.GetFullPath(
                Path.Combine(Application.dataPath, "..", "..", "content"));
            try
            {
                Content.EquipmentContent.Apply(File.ReadAllText(
                    Path.Combine(contentRoot, "equipment", "items.json")));
                host.LoadAnomaly(File.ReadAllText(
                    Path.Combine(contentRoot, "anomalies", "graybox-draught.json")));
                _contentNote = "graybox-draught is in the plant room, NW";
            }
            catch (System.Exception exception)
            {
                _contentNote = $"content refused: {exception.Message}";
                Debug.LogWarning($"[coop] {_contentNote}");
            }
        }

        void OnGUI()
        {
            if (!_bound)
            {
                DrawMenu();
                return;
            }

            // Mission over: Phase H replaces the HUD on every peer — the
            // same rendered report the server built, drawn over the map
            // table the extraction handoff switched to.
            if (host.DebriefText != null)
            {
                GrayboxBootstrap.DrawDebrief(host.DebriefText);
                return;
            }

            if (_tablet != null && _tablet.Visible)
            {
                DrawCrosshair();
                return;
            }

            var builder = new System.Text.StringBuilder(256);
            builder.AppendLine("CONTAINMENT DETAIL — co-op graybox");
            builder.AppendLine(host.IsServer ? "hosting" : "joined");

            if (_extractedHandoff)
            {
                builder.AppendLine();
                builder.AppendLine(host.MissionComplete
                    ? "EXTRACTED — mission complete."
                    : "EXTRACTED — the map table watches the rest of the mission.");
                builder.AppendLine("Q tablet");
            }
            else
            {
                builder.AppendLine("Mouse look (click to capture, Esc to release)   WASD move   Tab overhead map");
                builder.AppendLine("Q tablet   E grab   1-6 deploy   R retrieve   T door   G switch   H treat   X extract");
                builder.AppendLine();
                builder.AppendLine($"speed {host.LocalMoveSpeedPct}%" + (host.LocalDowned ? "   DOWN" : "") +
                    $"   stress {host.LocalStressPct}% ({Core.Sim.StressSystem.BandWord(host.LocalStressPct)})");
                if (host.LocalDragging != null)
                    builder.AppendLine(
                        $"dragging {host.LocalDragging} — E releases, X in the ring extracts them first");
            }

            builder.AppendLine(_contentNote ?? string.Empty);
            GUI.Label(new Rect(12f, 10f, 560f, 200f), builder.ToString());

            DrawCrosshair();
        }

        void DrawMenu()
        {
            var area = new Rect(Screen.width / 2f - 160f, Screen.height / 2f - 70f, 320f, 140f);
            GUI.Box(area, "CONTAINMENT DETAIL — co-op");

            if (GUI.Button(new Rect(area.x + 20f, area.y + 35f, 280f, 28f), "Host"))
                StartHostSession();

            _address = GUI.TextField(new Rect(area.x + 20f, area.y + 72f, 190f, 24f), _address);
            if (GUI.Button(new Rect(area.x + 216f, area.y + 70f, 84f, 28f), "Join"))
                StartClientSession(_address);

            // Why the menu is back, when it is back for a reason.
            if (_sessionNote != null)
                GUI.Label(new Rect(area.x, area.y + 110f, area.width, 24f),
                    _sessionNote, new GUIStyle(GUI.skin.label)
                    { alignment = TextAnchor.MiddleCenter });
        }

        void DrawCrosshair()
        {
            if (_firstPersonCamera != null && _firstPersonCamera.enabled)
                GUI.Label(new Rect(Screen.width / 2f - 4f, Screen.height / 2f - 8f, 12f, 16f), "·");
        }
    }
}
