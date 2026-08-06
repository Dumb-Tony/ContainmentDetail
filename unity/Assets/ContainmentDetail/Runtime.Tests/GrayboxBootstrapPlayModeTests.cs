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
            ItemCatalog.ResetToBuiltIns();
        }

        [UnityTest]
        public IEnumerator TheGrayboxSceneBootsPlayable()
        {
            _bootstrapObject = new GameObject("Graybox");
            _bootstrapObject.AddComponent<GrayboxBootstrap>();

            // One frame for Awake+Start, a few more for the first ticks.
            yield return null;
            yield return null;

            var host = _bootstrapObject.GetComponent<WorldHost>();
            Assert.That(host, Is.Not.Null, "the bootstrap must add its own host");
            Assert.That(host.World, Is.Not.Null);
            Assert.That(_bootstrapObject.GetComponent<LocalInputSource>(), Is.Not.Null);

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
            Assert.That(host.World.AnomalyOnThermal(), Is.True,
                "the imager carrier at spawn is inside thermal range — the marker should show");
        }
    }
}
