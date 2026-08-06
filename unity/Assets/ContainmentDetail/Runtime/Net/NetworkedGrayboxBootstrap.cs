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

        FirstPersonInputSource _input;
        FirstPersonCameraRig _rig;
        NetworkedTabletOverlay _tablet;
        Camera _overheadCamera;
        Camera _firstPersonCamera;
        string _address = "127.0.0.1";
        string _contentNote;
        bool _bound;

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

                if (host.IsServer) LoadContent();
            }

            if (!_bound) return;

            if (Input.GetKeyDown(KeyCode.Tab))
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

            if (_tablet != null && _tablet.Visible)
            {
                DrawCrosshair();
                return;
            }

            var builder = new System.Text.StringBuilder(256);
            builder.AppendLine("CONTAINMENT DETAIL — co-op graybox");
            builder.AppendLine(host.IsServer ? "hosting" : "joined");
            builder.AppendLine("Mouse look (click to capture, Esc to release)   WASD move   Tab overhead map");
            builder.AppendLine("Q tablet   E grab   1-6 deploy   R retrieve   T door   G switch   H treat   X extract");
            builder.AppendLine();
            builder.AppendLine($"speed {host.LocalMoveSpeedPct}%" + (host.LocalDowned ? "   DOWN" : ""));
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
        }

        void DrawCrosshair()
        {
            if (_firstPersonCamera != null && _firstPersonCamera.enabled)
                GUI.Label(new Rect(Screen.width / 2f - 4f, Screen.height / 2f - 8f, 12f, 16f), "·");
        }
    }
}
