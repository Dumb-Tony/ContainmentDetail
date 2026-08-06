using System.Collections;
using ContainmentDetail.Core.Items;
using ContainmentDetail.Runtime;
using ContainmentDetail.Runtime.Net;
using NUnit.Framework;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.TestTools;

namespace ContainmentDetail.Runtime.Tests
{
    /// <summary>
    /// The co-op scene's promise, host-mode: press Host and the plant room
    /// session comes up with the first-person seams bound to the networked
    /// host — the same components the single-process scene uses, fed by
    /// prediction and snapshots instead of an owned world.
    /// </summary>
    [TestFixture]
    public class NetworkedGrayboxPlayModeTests
    {
        GameObject _managerObject;
        GameObject _hostObject;
        GameObject _bootstrapObject;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
                NetworkManager.Singleton.Shutdown();
            yield return null;

            foreach (var name in new[]
                { "CoopGraybox", "NetworkedWorldHost", "NetworkManager",
                  "GrayboxArena", "CameraRig", "FirstPersonCamera" })
            {
                var stray = GameObject.Find(name);
                if (stray != null) Object.DestroyImmediate(stray);
            }
            ItemCatalog.ResetToBuiltIns();
        }

        [UnityTest]
        public IEnumerator HostingBringsUpThePlantRoomSessionWithTheSeamsBound()
        {
            _managerObject = new GameObject("NetworkManager");
            var manager = _managerObject.AddComponent<NetworkManager>();
            var transport = _managerObject.AddComponent<UnityTransport>();
            manager.NetworkConfig = new NetworkConfig
            {
                NetworkTransport = transport,
                PlayerPrefab = null,
            };

            _hostObject = new GameObject("NetworkedWorldHost");
            _hostObject.AddComponent<NetworkObject>();
            var host = _hostObject.AddComponent<NetworkedWorldHost>();
            host.ServerMapId = "plant-room-b1";
            host.StartingKit = new[]
            {
                ItemCatalog.MotionSensor,
                ItemCatalog.ThermalImager,
            };

            _bootstrapObject = new GameObject("CoopGraybox");
            var bootstrap = _bootstrapObject.AddComponent<NetworkedGrayboxBootstrap>();
            bootstrap.BindHost(host);
            yield return null;

            bootstrap.StartHostSession();
            _hostObject.GetComponent<NetworkObject>().Spawn();
            yield return null;
            yield return null;

            Assert.That(host.SessionMapId, Is.EqualTo("plant-room-b1"),
                "the co-op session must run the incident site");
            Assert.That(host.ServerWorld.Map.Id, Is.EqualTo("plant-room-b1"));

            var player = host.ServerWorld.PlayerFor(host.LocalPlayerId);
            Assert.That(player, Is.Not.Null, "hosting must seat the host's operative");
            Assert.That(player.Position.X, Is.EqualTo(7.5f).Within(0.01f),
                "the operative spawns on the loading dock");
            Assert.That(player.Inventory.Contains(ItemCatalog.ThermalImager), Is.True,
                "the configured kit must be granted");

            // The seams: the eye follows prediction, so after a few ticks the
            // rig must be standing at the dock, not the origin.
            float deadline = Time.realtimeSinceStartup + 5f;
            var rig = Object.FindAnyObjectByType<FirstPersonCameraRig>();
            Assert.That(rig, Is.Not.Null);
            while (Time.realtimeSinceStartup < deadline &&
                   Mathf.Abs(rig.transform.position.x - 7.5f) > 0.5f)
                yield return null;
            Assert.That(rig.transform.position.x, Is.EqualTo(7.5f).Within(0.5f),
                "the first-person eye must stand where prediction stands");

            Assert.That(_bootstrapObject.GetComponent<NetworkedTabletOverlay>(), Is.Not.Null,
                "the networked tablet must be carried");
        }
    }
}
