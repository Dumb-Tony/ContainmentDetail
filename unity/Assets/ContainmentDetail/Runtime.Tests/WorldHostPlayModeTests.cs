using System.Collections;
using System.Linq;
using ContainmentDetail.Core.Sim;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace ContainmentDetail.Runtime.Tests
{
    /// <summary>
    /// PlayMode tests for <see cref="WorldHost"/>.
    ///
    /// Core is covered headless by EditMode tests; what is left here is the part
    /// that only exists once a MonoBehaviour is ticking — the frame loop, input
    /// queueing, and the one-way mirror from simulation into GameObjects.
    ///
    /// Waits are condition-based rather than fixed sleeps. A test that waits
    /// "0.9 seconds and hopes" is flaky on a loaded machine; waiting for a tick
    /// count with a timeout is not.
    /// </summary>
    [TestFixture]
    public class WorldHostPlayModeTests
    {
        GameObject _hostObject;
        WorldHost _host;

        [SetUp]
        public void SetUp()
        {
            _hostObject = new GameObject("WorldHost");
            _host = _hostObject.AddComponent<WorldHost>();
        }

        [TearDown]
        public void TearDown()
        {
            if (_hostObject != null) Object.DestroyImmediate(_hostObject);
        }

        /// <summary>Advances real frames until the simulation has run `ticks` more steps.</summary>
        IEnumerator WaitForTicks(int ticks, float timeoutSeconds = 10f)
        {
            int target = _host.World.Tick + ticks;
            float deadline = Time.realtimeSinceStartup + timeoutSeconds;

            while (_host.World.Tick < target)
            {
                if (Time.realtimeSinceStartup > deadline)
                    Assert.Fail($"timed out waiting for {ticks} ticks; reached {_host.World.Tick} of {target}");
                yield return null;
            }
        }

        Vector3 LocalPlayerPosition()
        {
            var player = _host.World.Snapshot().Players
                .First(p => p.Id == WorldHost.LocalPlayerId);
            return new Vector3(player.Position.X, player.Position.Y, player.Position.Z);
        }

        [UnityTest]
        public IEnumerator CreatesALocalPlayerAtTheOrigin()
        {
            yield return null;

            var snapshot = _host.World.Snapshot();
            Assert.That(snapshot.Players.Count, Is.EqualTo(1));
            Assert.That(snapshot.Players[0].Id, Is.EqualTo(WorldHost.LocalPlayerId));
            Assert.That(LocalPlayerPosition(), Is.EqualTo(Vector3.zero));
        }

        [UnityTest]
        public IEnumerator AdvancesTheSimulationOverFrames()
        {
            int start = _host.World.Tick;
            yield return WaitForTicks(5);

            Assert.That(_host.World.Tick, Is.GreaterThanOrEqualTo(start + 5));
        }

        [UnityTest]
        public IEnumerator MoveIntentMovesThePlayer()
        {
            _host.MoveIntent = new Vector2(0f, 1f);
            yield return WaitForTicks(10);

            var pos = LocalPlayerPosition();
            Assert.That(pos.z, Is.GreaterThan(0.5f), "player should have travelled along +Z");
            Assert.That(Mathf.Abs(pos.x), Is.LessThan(0.001f), "and not drifted sideways");
        }

        [UnityTest]
        public IEnumerator StopsWhenIntentStops()
        {
            // The host-level counterpart of the Core rule that inputs are
            // consumed rather than repeated. If a released key kept moving the
            // player, this is where it would show.
            _host.MoveIntent = new Vector2(0f, 1f);
            yield return WaitForTicks(10);

            _host.MoveIntent = Vector2.zero;
            yield return WaitForTicks(2);
            float settled = LocalPlayerPosition().z;

            yield return WaitForTicks(15);

            Assert.That(LocalPlayerPosition().z, Is.EqualTo(settled).Within(0.001f),
                "player kept moving after intent was released");
        }

        [UnityTest]
        public IEnumerator BuildsAViewPerSimulatedEntity()
        {
            yield return WaitForTicks(2);

            var snapshot = _host.World.Snapshot();
            var views = _hostObject.GetComponentsInChildren<MeshRenderer>();

            int expected = snapshot.Players.Count
                           + snapshot.Crates.Count
                           + (snapshot.Deployed?.Count ?? 0)
                           + (snapshot.Doors?.Count ?? 0)
                           + (snapshot.Circuits?.Count ?? 0);
            Assert.That(views.Length, Is.EqualTo(expected),
                "one view per simulated entity, no more");
        }

        [UnityTest]
        public IEnumerator ViewsCarryNoColliders()
        {
            // Deliberate: a collider implies the object is simulated by physics.
            // These are presentation only, and physics must never shove them.
            yield return WaitForTicks(2);

            var colliders = _hostObject.GetComponentsInChildren<Collider>();
            Assert.That(colliders.Length, Is.Zero,
                "views must not be physics bodies");
        }

        [UnityTest]
        public IEnumerator ViewsMirrorSimulatedCratePositions()
        {
            yield return WaitForTicks(2);

            foreach (var crate in _host.World.Snapshot().Crates)
            {
                var view = _hostObject.transform.Find($"Views/{crate.Id}");
                Assert.That(view, Is.Not.Null, $"no view for {crate.Id}");

                var expected = new Vector3(crate.Position.X, crate.Position.Y, crate.Position.Z);
                Assert.That(Vector3.Distance(view.position, expected), Is.LessThan(0.001f));
            }
        }

        [UnityTest]
        public IEnumerator ViewsCannotWriteBackIntoTheSimulation()
        {
            // The architectural rule, made falsifiable: Core decides, Runtime
            // presents. Shoving a view must not move the simulated entity, and
            // the view must be corrected on the next sync.
            yield return WaitForTicks(2);

            var crate = _host.World.Snapshot().Crates[0];
            var view = _hostObject.transform.Find($"Views/{crate.Id}");
            Assert.That(view, Is.Not.Null);

            var simBefore = new Vector3(crate.Position.X, crate.Position.Y, crate.Position.Z);
            view.position = simBefore + new Vector3(50f, 50f, 50f);

            yield return WaitForTicks(2);

            var after = _host.World.Snapshot().Crates.First(c => c.Id == crate.Id);
            var simAfter = new Vector3(after.Position.X, after.Position.Y, after.Position.Z);

            Assert.That(Vector3.Distance(simAfter, simBefore), Is.LessThan(0.001f),
                "moving a view changed the simulation");
            Assert.That(Vector3.Distance(view.position, simBefore), Is.LessThan(0.001f),
                "view was not corrected back to simulated state");
        }

        [UnityTest]
        public IEnumerator ARetrievedItemsViewLeavesTheSceneWithIt()
        {
            // WorldHost must prune views like the networked host does — an
            // entity that left the simulation takes its GameObject with it, or
            // a retrieved sensor haunts the scene forever.
            yield return WaitForTicks(2);

            var deployed = _host.Deploy("motion-sensor");
            Assert.That(deployed.Ok, Is.True, $"setup: deploy failed: {deployed.Reason}");
            yield return WaitForTicks(3);

            Assert.That(_hostObject.transform.Find("Views/deployed-1"), Is.Not.Null,
                "setup: the deployed view never appeared");

            var retrieved = _host.RetrieveNearest();
            Assert.That(retrieved.Ok, Is.True, $"setup: retrieve failed: {retrieved.Reason}");
            yield return WaitForTicks(3);

            Assert.That(_hostObject.transform.Find("Views/deployed-1"), Is.Null,
                "the retrieved item's view ghosted in the scene");
        }

        [UnityTest]
        public IEnumerator RefusesAnOutOfRangeGrab()
        {
            yield return WaitForTicks(2);

            var result = _host.Interact();

            Assert.That(result.Ok, Is.False);
            Assert.That(result.Reason, Is.EqualTo("out of range"));
        }

        [UnityTest]
        public IEnumerator GrabsACrateAfterWalkingToIt()
        {
            // crate-1 sits at (3, 0, 2).
            float yaw = Mathf.Atan2(3f, 2f);
            _host.Yaw = yaw;
            _host.MoveIntent = new Vector2(Mathf.Sin(yaw), Mathf.Cos(yaw));

            yield return WaitForTicks(26);
            _host.MoveIntent = Vector2.zero;
            yield return WaitForTicks(2);

            var result = _host.Interact();
            Assert.That(result.Ok, Is.True, $"grab refused: {result.Reason}");

            yield return WaitForTicks(2);

            var crate = _host.World.Snapshot().Crates.First(c => c.Id == "crate-1");
            Assert.That(crate.HeldBy, Is.EqualTo(WorldHost.LocalPlayerId));
        }

        [UnityTest]
        public IEnumerator CarriedCrateViewFollowsTheCarrier()
        {
            float yaw = Mathf.Atan2(3f, 2f);
            _host.Yaw = yaw;
            _host.MoveIntent = new Vector2(Mathf.Sin(yaw), Mathf.Cos(yaw));

            yield return WaitForTicks(26);
            _host.MoveIntent = Vector2.zero;
            yield return WaitForTicks(2);

            Assert.That(_host.Interact().Ok, Is.True);

            var before = _hostObject.transform.Find("Views/crate-1").position;

            _host.Yaw = Mathf.PI;
            _host.MoveIntent = new Vector2(0f, -1f);
            yield return WaitForTicks(10);
            _host.MoveIntent = Vector2.zero;
            yield return WaitForTicks(2);

            var after = _hostObject.transform.Find("Views/crate-1").position;
            Assert.That(Vector3.Distance(before, after), Is.GreaterThan(1f),
                "the carried crate's view did not follow the carrier");
        }

        [UnityTest]
        public IEnumerator TheAnomalyMarkerObeysTheThermalGateInSingleProcess()
        {
            _host.LoadAnomaly(System.IO.File.ReadAllText(
                System.IO.Path.GetFullPath(System.IO.Path.Combine(
                    Application.dataPath, "..", "..", "content", "anomalies", "graybox-draught.json"))));

            yield return WaitForTicks(3);
            Assert.That(_hostObject.transform.Find("Views/anomaly-thermal"), Is.Null,
                "no imager carried, yet the marker was drawn");

            _host.World.GiveItem(WorldHost.LocalPlayerId,
                ContainmentDetail.Core.Items.ItemCatalog.ThermalImager);
            yield return WaitForTicks(3);

            var marker = _hostObject.transform.Find("Views/anomaly-thermal");
            Assert.That(marker, Is.Not.Null, "coverage held but no marker was drawn");
            Assert.That(marker.position.x, Is.EqualTo(SimConfig.AnomalySpawnX).Within(0.01f));
        }

        [UnityTest]
        public IEnumerator ExtractionPublishesTheDebrief()
        {
            // Walk out for real — intent through the host's own tick, the
            // zone check against the server position — and the completed
            // mission must publish Phase H exactly once.
            var target = new Vector3(SimConfig.ExtractionX, 0f, SimConfig.ExtractionZ);
            float deadline = Time.realtimeSinceStartup + 15f;
            while (Time.realtimeSinceStartup < deadline)
            {
                var player = _host.World.PlayerFor(WorldHost.LocalPlayerId);
                float dx = target.x - player.Position.X;
                float dz = target.z - player.Position.Z;
                if (dx * dx + dz * dz <= 1f) break;

                float magnitude = Mathf.Sqrt(dx * dx + dz * dz);
                _host.MoveIntent = new Vector2(dx / magnitude, dz / magnitude);
                yield return null;
            }
            _host.MoveIntent = Vector2.zero;
            yield return null;

            Assert.That(_host.DebriefText, Is.Null,
                "no debrief before the mission completes");
            var result = _host.World.Extract(WorldHost.LocalPlayerId);
            Assert.That(result.Ok, Is.True, $"setup: extraction failed: {result.Reason}");
            yield return WaitForTicks(2);

            Assert.That(_host.DebriefText, Is.Not.Null,
                "mission complete but no debrief published");
            Assert.That(_host.DebriefText, Does.Contain("FIELD DEBRIEF"));
            Assert.That(_host.DebriefText, Does.Contain("assessment: EXEMPLARY"),
                "one operative walks out clean: nothing lost, nobody hurt");
            Assert.That(_host.DebriefText, Does.Contain("extracted"));
        }
    }
}
