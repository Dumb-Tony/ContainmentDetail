using System.Collections;
using ContainmentDetail.Core.Items;
using ContainmentDetail.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace ContainmentDetail.Runtime.Tests
{
    /// <summary>
    /// The playable scene's whole promise: drop GrayboxBootstrap into an
    /// empty scene, press Play, get a walkable world with the real content
    /// loaded. If this fixture is green, opening Graybox.unity works.
    /// </summary>
    [TestFixture]
    public class GrayboxBootstrapPlayModeTests
    {
        GameObject _bootstrapObject;

        [TearDown]
        public void TearDown()
        {
            if (_bootstrapObject != null) Object.DestroyImmediate(_bootstrapObject);
            var arena = GameObject.Find("GrayboxArena");
            if (arena != null) Object.DestroyImmediate(arena);
            var rig = GameObject.Find("CameraRig");
            if (rig != null) Object.DestroyImmediate(rig);
            var eye = GameObject.Find("FirstPersonCamera");
            if (eye != null) Object.DestroyImmediate(eye);
            ItemCatalog.ResetToBuiltIns();
            ContainmentDetail.Core.Sim.Maps.ResetToBuiltIns();
        }

        [UnityTest]
        public IEnumerator TheColdStorageSceneBootsOnMapTwo()
        {
            // The bootstrap loads map content in Awake and resolves its
            // serialized map id against it — so a scene naming the JSON map
            // boots the JSON map. Inactive-object pattern: the id must land
            // before Awake fires.
            _bootstrapObject = new GameObject("Graybox");
            _bootstrapObject.SetActive(false);
            var bootstrap = _bootstrapObject.AddComponent<GrayboxBootstrap>();
            bootstrap.MapId = "cold-storage-l2";
            _bootstrapObject.SetActive(true);
            yield return null;
            yield return null;

            var host = _bootstrapObject.GetComponentInChildren<WorldHost>();
            Assert.That(host.World.Map.Id, Is.EqualTo("cold-storage-l2"),
                "the scene must run the content-loaded second site");

            var player = host.World.PlayerFor(WorldHost.LocalPlayerId);
            Assert.That(player.Position.X, Is.EqualTo(8.5f).Within(0.01f),
                "the operative spawns on the cold-storage loading bay");
        }

        [UnityTest]
        public IEnumerator TheDebriefOwnsTheScreenAndStowsTheTablet()
        {
            _bootstrapObject = new GameObject("Graybox");
            _bootstrapObject.AddComponent<GrayboxBootstrap>();
            yield return null;
            yield return null;

            var host = _bootstrapObject.GetComponentInChildren<WorldHost>();
            var tablet = _bootstrapObject.GetComponentInChildren<TabletOverlay>();

            // Teleport-extract: the debrief flow is under test here, not the
            // walk (WorldHostPlayModeTests walks the real ring).
            var player = host.World.PlayerFor(WorldHost.LocalPlayerId);
            player.Position = new System.Numerics.Vector3(9.5f, 0f, -9.5f);
            var result = host.World.Extract(WorldHost.LocalPlayerId);
            Assert.That(result.Ok, Is.True, $"setup: extraction failed: {result.Reason}");

            float deadline = Time.realtimeSinceStartup + 5f;
            while (Time.realtimeSinceStartup < deadline && host.DebriefText == null)
                yield return null;
            Assert.That(host.DebriefText, Is.Not.Null, "mission complete, no debrief");
            Assert.That(host.DebriefText, Does.Contain("FIELD DEBRIEF"));

            // Phase H owns the screen: a tablet raised now is stowed by the
            // bootstrap on the next frame — the panels overprint otherwise.
            if (!tablet.Visible) tablet.Toggle();
            yield return null;
            yield return null;
            Assert.That(tablet.Visible, Is.False,
                "the tablet must stow under the debrief");
        }

        [UnityTest]
        public IEnumerator TheGrayboxSceneBootsPlayable()
        {
            _bootstrapObject = new GameObject("Graybox");
            _bootstrapObject.AddComponent<GrayboxBootstrap>();

            // One frame for Awake+Start, a few more for the first ticks.
            yield return null;
            yield return null;

            var host = _bootstrapObject.GetComponentInChildren<WorldHost>();
            Assert.That(host, Is.Not.Null, "the bootstrap must add its own host");
            Assert.That(host.World, Is.Not.Null);
            Assert.That(host.World.Map.Id, Is.EqualTo("plant-room-b1"),
                "the playable scene runs the incident site, not the fixture");
            Assert.That(_bootstrapObject.GetComponentInChildren<FirstPersonInputSource>(), Is.Not.Null);
            Assert.That(Object.FindAnyObjectByType<FirstPersonCameraRig>(), Is.Not.Null,
                "the first-person eye must exist");

            var tablet = _bootstrapObject.GetComponentInChildren<TabletOverlay>();
            Assert.That(tablet, Is.Not.Null, "the field tablet must be carried");
            Assert.That(tablet.Visible, Is.False, "the tablet starts stowed");
            tablet.Toggle();
            Assert.That(tablet.Visible, Is.True, "Q must raise it");
            tablet.Toggle();

            // First person is the DEFAULT eye, and in it you are the camera,
            // not the capsule — both were re-asserted every frame and pinned
            // by nothing until the review said so.
            yield return null;
            Assert.That(Camera.main.name, Is.EqualTo("FirstPersonCamera"),
                "the scene must open in first person");
            var localView = host.ViewFor(WorldHost.LocalPlayerId);
            Assert.That(localView, Is.Not.Null, "the local player view must exist");
            Assert.That(localView.GetComponent<MeshRenderer>().enabled, Is.False,
                "the local capsule must be hidden while the eye is first-person");

            Assert.That(host.World.Anomaly, Is.Not.Null,
                "the graybox-draught must load through the real content path");

            var items = host.World.Snapshot().Inventories[WorldHost.LocalPlayerId];
            Assert.That(items, Contains.Item(ItemCatalog.ThermalImager),
                "eyes for the thermal gate");
            Assert.That(items, Contains.Item(ItemCatalog.FloodlightTripod),
                "the lure for the fence");
            Assert.That(items, Contains.Item(ItemCatalog.ReinforcedTransitCase),
                "the case for the seal");

            Assert.That(GameObject.Find("GrayboxArena"), Is.Not.Null, "no arena shell");
            Assert.That(Camera.main, Is.Not.Null, "no camera frames the arena");
            Assert.That(host.World.AnomalyOnThermal(), Is.False,
                "the dock spawn is 22.8m out — coverage is a walk, not a given");
        }
    }
}
