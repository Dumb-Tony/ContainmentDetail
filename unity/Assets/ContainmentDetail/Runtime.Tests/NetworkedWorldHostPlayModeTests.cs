using System.Collections;
using System.Linq;
using ContainmentDetail.Core.Sim;
using Evidence = ContainmentDetail.Core.Evidence;
using ContainmentDetail.Runtime.Net;
using NUnit.Framework;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.TestTools;

namespace ContainmentDetail.Runtime.Tests
{
    /// <summary>
    /// Host-mode tests for <see cref="NetworkedWorldHost"/>.
    ///
    /// Host mode is server and client in one process, which is what can be
    /// tested headless. It exercises the real path — RPC dispatch, serialisation,
    /// server-side identity — without needing a second machine.
    ///
    /// What it cannot cover: two genuinely separate peers, and latency. Both are
    /// listed as gaps in docs/NETCODE.md rather than quietly assumed.
    /// </summary>
    [TestFixture]
    public class NetworkedWorldHostPlayModeTests
    {
        GameObject _managerObject;
        NetworkManager _manager;
        NetworkedWorldHost _host;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _managerObject = new GameObject("NetworkManager");
            _manager = _managerObject.AddComponent<NetworkManager>();

            var transport = _managerObject.AddComponent<UnityTransport>();
            _manager.NetworkConfig = new NetworkConfig
            {
                NetworkTransport = transport,
                // The host spawns the world itself; no player prefab needed.
                PlayerPrefab = null,
            };

            var hostObject = new GameObject("NetworkedWorldHost");
            hostObject.AddComponent<NetworkObject>();
            _host = hostObject.AddComponent<NetworkedWorldHost>();

            Assert.That(_manager.StartHost(), Is.True, "host failed to start");
            hostObject.GetComponent<NetworkObject>().Spawn();

            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_manager != null && _manager.IsListening) _manager.Shutdown();
            yield return null;

            if (_host != null && _host.gameObject != null) Object.DestroyImmediate(_host.gameObject);
            if (_managerObject != null) Object.DestroyImmediate(_managerObject);
        }

        IEnumerator WaitForServerTicks(int ticks, float timeoutSeconds = 10f)
        {
            int target = _host.ServerWorld.Tick + ticks;
            float deadline = Time.realtimeSinceStartup + timeoutSeconds;

            while (_host.ServerWorld.Tick < target)
            {
                if (Time.realtimeSinceStartup > deadline)
                    Assert.Fail($"timed out at tick {_host.ServerWorld.Tick}, wanted {target}");
                yield return null;
            }
        }

        string LocalPlayerId => NetworkedWorldHost.PlayerIdFor(_manager.LocalClientId);

        Vector3 ServerPositionOf(string id)
        {
            var p = _host.ServerWorld.Snapshot().Players.First(x => x.Id == id);
            return new Vector3(p.Position.X, p.Position.Y, p.Position.Z);
        }

        [UnityTest]
        public IEnumerator HostStartsAndOwnsTheWorld()
        {
            yield return null;

            Assert.That(_manager.IsHost, Is.True);
            Assert.That(_host.ServerWorld, Is.Not.Null, "server must own a WorldState");
            Assert.That(_host.ServerWorld.Snapshot().Crates.Count, Is.EqualTo(3));
            Assert.That(_host.SessionMapId, Is.EqualTo("arena"),
                "the session must know which map it runs");
        }

        [UnityTest]
        public IEnumerator ConnectedClientGetsAPlayerDerivedFromItsConnection()
        {
            yield return WaitForServerTicks(2);

            var ids = _host.ServerWorld.Snapshot().Players.Select(p => p.Id).ToArray();
            Assert.That(ids, Does.Contain(LocalPlayerId),
                "player id must come from the connection, not from anything the client sent");
        }

        [UnityTest]
        public IEnumerator InputIntentReachesTheServerAndMovesThePlayer()
        {
            yield return WaitForServerTicks(2);
            var start = ServerPositionOf(LocalPlayerId);

            _host.MoveIntent = new Vector2(0f, 1f);
            yield return WaitForServerTicks(12);

            var moved = ServerPositionOf(LocalPlayerId);
            Assert.That(moved.z - start.z, Is.GreaterThan(0.3f),
                "input did not reach the server simulation");
        }

        [UnityTest]
        public IEnumerator ServerBroadcastsSnapshotsThatDriveViews()
        {
            yield return WaitForServerTicks(6);

            Assert.That(_host.LastAppliedTick, Is.GreaterThan(0), "no snapshot was applied");

            var views = _host.GetComponentsInChildren<MeshRenderer>();
            var snapshot = _host.ServerWorld.Snapshot();
            int expected = snapshot.Players.Count
                           + snapshot.Crates.Count
                           + (snapshot.Deployed?.Count ?? 0)
                           + (snapshot.Doors?.Count ?? 0)
                           + (snapshot.Circuits?.Count ?? 0);
            Assert.That(views.Length, Is.EqualTo(expected), "one view per replicated entity");
        }

        [UnityTest]
        public IEnumerator SnapshotViewsCarryNoColliders()
        {
            yield return WaitForServerTicks(6);

            Assert.That(_host.GetComponentsInChildren<Collider>().Length, Is.Zero,
                "replicated views must not be physics bodies");
        }

        [UnityTest]
        public IEnumerator MalformedInputIsRejectedWithoutMovingThePlayer()
        {
            yield return WaitForServerTicks(2);
            var before = ServerPositionOf(LocalPlayerId);

            // NaN would poison every later comparison silently, so it is dropped
            // at both ends. The client guard matters independently: it predicts
            // before the server's guard runs, so trusting the server alone lets
            // a broken input source poison this client's own view while the
            // server stays perfectly correct.
            _host.MoveIntent = new Vector2(float.NaN, float.NaN);
            yield return WaitForServerTicks(10);

            var after = ServerPositionOf(LocalPlayerId);
            Assert.That(after.x, Is.Not.NaN, "NaN reached the simulation");
            Assert.That(after.z, Is.Not.NaN, "NaN reached the simulation");
            Assert.That(Vector3.Distance(after, before), Is.LessThan(0.001f));

            var predicted = _host.Prediction.Predicted;
            Assert.That(float.IsNaN(predicted.X), Is.False, "NaN reached client prediction");
            Assert.That(float.IsNaN(predicted.Z), Is.False, "NaN reached client prediction");
        }

        [UnityTest]
        public IEnumerator ServerRefusesAnOutOfRangeGrab()
        {
            yield return WaitForServerTicks(2);

            // Spawn is the origin; nearest crate is 3.6m away, range is 1.8m.
            LogAssert.Expect(LogType.Log, "[net] interact refused: out of range");
            _host.RequestInteract();
            yield return WaitForServerTicks(4);

            var crates = _host.ServerWorld.Snapshot().Crates;
            Assert.That(crates.All(c => c.HeldBy == null), "a crate was grabbed from out of range");
        }

        [UnityTest]
        public IEnumerator ClientPredictsItsOwnPlayer()
        {
            yield return WaitForServerTicks(4);

            Assert.That(_host.Prediction, Is.Not.Null, "a client must have prediction state");
            Assert.That(_host.Prediction.LastAck, Is.GreaterThan(0),
                "acks are not reaching the client, so reconciliation never runs");
        }

        [UnityTest]
        public IEnumerator InputIsProducedPerTickNotPerFrame()
        {
            // The bug this guards against: driving input from Update means a
            // 144Hz machine queues nearly five times the input of a 60Hz one for
            // the same held key, overflowing the server's bounded queue.
            yield return WaitForServerTicks(2);

            int seqBefore = _host.LocalInputSeq;
            int tickBefore = _host.ServerWorld.Tick;

            _host.MoveIntent = new Vector2(0f, 1f);
            yield return WaitForServerTicks(30);

            int inputs = _host.LocalInputSeq - seqBefore;
            int ticks = _host.ServerWorld.Tick - tickBefore;

            Assert.That(inputs, Is.EqualTo(ticks).Within(6),
                $"produced {inputs} inputs across {ticks} ticks — input is not tick-paced");
        }

        [UnityTest]
        public IEnumerator PredictionTracksTheServerOnAHost()
        {
            // Host mode is zero-RTT, so prediction has nothing to correct and
            // must agree with the server exactly. Divergence here means client
            // and server are running different movement rules, which no amount
            // of latency tuning would fix.
            yield return WaitForServerTicks(2);

            _host.MoveIntent = new Vector2(0f, 1f);
            yield return WaitForServerTicks(20);
            _host.MoveIntent = Vector2.zero;
            // A generous settle: the client's and server's tick accumulators
            // can cross a boundary one frame apart, and an input whose RPC
            // lands just after a server tick leaves that tick consuming
            // nothing (inputs are consumed, never repeated). One skewed
            // input is one extra tick of movement still queued — drain it
            // rather than flake on it; the invariant is agreement AFTER
            // settle, not on a particular frame.
            yield return WaitForServerTicks(10);

            var server = ServerPositionOf(LocalPlayerId);
            var predicted = _host.Prediction.Predicted;

            Assert.That(predicted.Z, Is.EqualTo(server.z).Within(0.05f),
                "prediction and server disagree at zero latency");
            Assert.That(_host.Prediction.LastCorrection, Is.LessThan(0.05f));
        }

        [UnityTest]
        public IEnumerator LocalPlayerViewFollowsPredictionNotTheRawSnapshot()
        {
            yield return WaitForServerTicks(2);

            _host.MoveIntent = new Vector2(0f, 1f);
            yield return WaitForServerTicks(20);

            var view = _host.GetComponentsInChildren<Transform>()
                .FirstOrDefault(t => t.name == LocalPlayerId);
            Assert.That(view, Is.Not.Null, "no view for the local player");

            var predicted = _host.Prediction.Predicted;
            // The binder lifts the capsule by 0.9 so it stands on the floor.
            Assert.That(view.position.z, Is.EqualTo(predicted.Z).Within(0.05f),
                "local view is not being driven by prediction");
        }

        [UnityTest]
        public IEnumerator StartingKitArrivesInTheFirstSnapshots()
        {
            yield return WaitForServerTicks(6);

            Assert.That(_host.LocalInventory, Contains.Item("motion-sensor"),
                "the server-granted kit never reached the client");
            Assert.That(_host.LocalInventory, Contains.Item("remote-camera"));
        }

        [UnityTest]
        public IEnumerator DeployOverRpcPlacesTheItemAndUpdatesInventory()
        {
            yield return WaitForServerTicks(4);

            _host.RequestDeploy("motion-sensor");
            yield return WaitForServerTicks(6);

            Assert.That(_host.ServerWorld.Deployed, Has.Count.EqualTo(1),
                "the deploy RPC never reached the simulation");
            Assert.That(_host.LocalInventory, Does.Not.Contain("motion-sensor"),
                "the snapshot still shows the deployed item as carried");

            var view = _host.GetComponentsInChildren<Transform>()
                .FirstOrDefault(t => t.name.StartsWith("deployed-"));
            Assert.That(view, Is.Not.Null, "no view for the deployed item");
        }

        [UnityTest]
        public IEnumerator DeployingSomethingNotCarriedIsRefused()
        {
            yield return WaitForServerTicks(4);

            LogAssert.Expect(LogType.Log, "[net] interact refused: not carrying that");
            _host.RequestDeploy("floodlight-tripod");
            yield return WaitForServerTicks(4);

            Assert.That(_host.ServerWorld.Deployed, Is.Empty,
                "a claim about carrying something became a deployment");
        }

        [UnityTest]
        public IEnumerator RetrieveNearestBringsTheItemBack()
        {
            yield return WaitForServerTicks(4);

            _host.RequestDeploy("motion-sensor");
            yield return WaitForServerTicks(4);
            Assert.That(_host.ServerWorld.Deployed, Has.Count.EqualTo(1));

            _host.RequestRetrieveNearest();
            yield return WaitForServerTicks(6);

            Assert.That(_host.ServerWorld.Deployed, Is.Empty, "retrieve never landed");
            Assert.That(_host.LocalInventory, Contains.Item("motion-sensor"),
                "the retrieved item never reappeared in the snapshot inventory");
        }

        [UnityTest]
        public IEnumerator PowerThenDoorOverRpcOpensTheWayThrough()
        {
            // GDD 14.5's utilities beat over the wire: an unpowered door
            // refuses, the switch restores the circuit, the door opens, and the
            // door view flattens from wall to threshold.
            yield return WaitForServerTicks(4);

            // From the spawn, both refusals — nothing is in reach.
            LogAssert.Expect(LogType.Log, "[net] interact refused: no door in reach");
            _host.RequestToggleDoor();
            LogAssert.Expect(LogType.Log, "[net] interact refused: no switch in reach");
            _host.RequestToggleCircuit();
            yield return WaitForServerTicks(4);

            // Walk to the switch, by distance.
            _host.Yaw = Mathf.Atan2(SimConfig.Circuit1SwitchX, SimConfig.Circuit1SwitchZ);
            _host.MoveIntent = new Vector2(
                Mathf.Sin(_host.Yaw), Mathf.Cos(_host.Yaw));
            float deadline = Time.realtimeSinceStartup + 15f;
            while (Time.realtimeSinceStartup < deadline)
            {
                var p = ServerPositionOf(LocalPlayerId);
                if (Vector2.Distance(new Vector2(p.x, p.z),
                    new Vector2(SimConfig.Circuit1SwitchX, SimConfig.Circuit1SwitchZ)) < 1.2f) break;
                yield return null;
            }
            _host.MoveIntent = Vector2.zero;
            yield return WaitForServerTicks(3);

            _host.RequestToggleCircuit();
            yield return WaitForServerTicks(4);
            Assert.That(_host.ServerWorld.Snapshot().Circuits[0].On, Is.True,
                "the circuit toggle never landed");

            // Walk to the door stance and open it.
            deadline = Time.realtimeSinceStartup + 15f;
            _host.Yaw = Mathf.PI / 2f;
            _host.MoveIntent = Vector2.zero;
            while (Time.realtimeSinceStartup < deadline)
            {
                var p = ServerPositionOf(LocalPlayerId);
                var to = new Vector2(7.0f - p.x, 8f - p.z);
                if (to.magnitude < 0.5f) break;
                _host.Yaw = Mathf.Atan2(to.x, to.y);
                _host.MoveIntent = to.normalized;
                yield return null;
            }
            _host.MoveIntent = Vector2.zero;
            yield return WaitForServerTicks(3);

            _host.RequestToggleDoor();
            yield return WaitForServerTicks(4);

            Assert.That(_host.ServerWorld.Snapshot().Doors[0].Open, Is.True,
                "the door toggle never landed");

            var view = _host.GetComponentsInChildren<Transform>()
                .FirstOrDefault(t => t.name == "door-1");
            Assert.That(view, Is.Not.Null, "no door view");
            Assert.That(view.localScale.y, Is.LessThan(0.5f),
                "the open door still renders as a wall");
        }

        [UnityTest]
        public IEnumerator ADeployedSensorsObservationsReachTheClient()
        {
            // Milestone 1's sentence, end to end: deploy a sensor, observe
            // synchronized data. Deploy, hold still through the arming window,
            // move within the detection radius, stop — and the episode must
            // arrive back through the snapshot as client-visible observations.
            yield return WaitForServerTicks(4);

            _host.RequestDeploy("motion-sensor");
            yield return WaitForServerTicks(Evidence.MotionSensorSystem.ArmingTicks + 8);

            Assert.That(_host.Observations, Is.Empty,
                "the sensor fired during its arming window, or stillness registered as motion");

            _host.MoveIntent = new Vector2(0f, 1f);
            yield return WaitForServerTicks(12);
            _host.MoveIntent = Vector2.zero;
            yield return WaitForServerTicks(Evidence.MotionSensorSystem.HysteresisTicks + 8);

            Assert.That(_host.Observations, Is.Not.Empty, "the episode never replicated");
            var started = _host.Observations[0];
            Assert.That((Evidence.ObservationKind)started.Kind,
                Is.EqualTo(Evidence.ObservationKind.MotionStarted));
            Assert.That(started.SourceId.ToString(), Does.StartWith("deployed-"));
            Assert.That(started.ChannelId.ToString(), Is.EqualTo("motion"));
        }

        [UnityTest]
        public IEnumerator ExtractionOverRpcEndsTheMission()
        {
            yield return WaitForServerTicks(4);

            // Refused from the spawn — the zone is deliberately elsewhere.
            LogAssert.Expect(LogType.Log, "[net] interact refused: not in the extraction zone");
            _host.RequestExtract();
            yield return WaitForServerTicks(4);
            Assert.That(_host.ServerWorld.PlayerCount, Is.EqualTo(1));

            // Walk into the zone, by distance rather than duration.
            float yaw = Mathf.Atan2(SimConfig.ExtractionX, SimConfig.ExtractionZ);
            _host.Yaw = yaw;
            _host.MoveIntent = new Vector2(Mathf.Sin(yaw), Mathf.Cos(yaw));

            float deadline = Time.realtimeSinceStartup + 15f;
            while (Time.realtimeSinceStartup < deadline)
            {
                bool inside = false;
                foreach (var p in _host.ServerWorld.Snapshot().Players)
                    if (p.Id == LocalPlayerId && WorldState.InExtractionZone(p.Position)) inside = true;
                if (inside) break;
                yield return null;
            }
            _host.MoveIntent = Vector2.zero;
            yield return WaitForServerTicks(3);

            _host.RequestExtract();

            // WaitForServerTicks reads ServerWorld.Tick, which keeps advancing
            // after extraction, so it remains safe to use here.
            yield return WaitForServerTicks(6);

            Assert.That(_host.ServerWorld.PlayerCount, Is.Zero, "the extract RPC never landed");
            Assert.That(_host.MissionComplete, Is.True, "mission completion never replicated");
            Assert.That(_host.ExtractedPlayers, Contains.Item(LocalPlayerId));

            // The view dies when the snapshot CARRYING the extraction
            // applies — a wire interval after the RPC, not the same frame —
            // so sampling a single frame races it. Wait for the death, then
            // hold two more server ticks: a view "resurrected by prediction"
            // is one that comes BACK after Retain removed it, and by two
            // ticks the per-tick draw has had every chance to sin.
            deadline = Time.realtimeSinceStartup + 5f;
            while (Time.realtimeSinceStartup < deadline && FindLocalView() != null)
                yield return null;
            Assert.That(FindLocalView(), Is.Null, "the extracted player's view never died");

            yield return WaitForServerTicks(2);
            Assert.That(FindLocalView(), Is.Null,
                "an extracted player's view was resurrected by prediction");

            Transform FindLocalView() => _host.GetComponentsInChildren<Transform>()
                .FirstOrDefault(t => t.name == LocalPlayerId);
        }

        [UnityTest]
        public IEnumerator GrabSucceedsAfterWalkingIntoRange()
        {
            yield return WaitForServerTicks(2);

            float yaw = Mathf.Atan2(3f, 2f);
            _host.Yaw = yaw;
            _host.MoveIntent = new Vector2(Mathf.Sin(yaw), Mathf.Cos(yaw));
            yield return WaitForServerTicks(28);
            _host.MoveIntent = Vector2.zero;
            yield return WaitForServerTicks(3);

            _host.RequestInteract();
            yield return WaitForServerTicks(4);

            var crate = _host.ServerWorld.Snapshot().Crates.First(c => c.Id == "crate-1");
            Assert.That(crate.HeldBy, Is.EqualTo(LocalPlayerId));
        }

        static string AnomalyContentPath =>
            System.IO.Path.GetFullPath(System.IO.Path.Combine(
                Application.dataPath, "..", "..", "content", "anomalies", "graybox-draught.json"));

        Transform AnomalyMarker() => _host.GetComponentsInChildren<Transform>()
            .FirstOrDefault(t => t.name == "anomaly-thermal");

        /// <summary>
        /// Waits until at least one MORE snapshot has been applied. Absence
        /// assertions after this are proven against an applied snapshot, not
        /// against the defaults of a host that never applied one — the review
        /// caught exactly that vacuity.
        /// </summary>
        IEnumerator WaitForAnotherSnapshot(float timeoutSeconds = 5f)
        {
            int applied = _host.LastAppliedTick;
            float deadline = Time.realtimeSinceStartup + timeoutSeconds;
            while (_host.LastAppliedTick <= applied)
            {
                if (Time.realtimeSinceStartup > deadline)
                    Assert.Fail("no snapshot was applied while waiting");
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator TheAnomalyReplicatesOnlyWhileOnSomebodysThermal()
        {
            yield return WaitForServerTicks(2);

            // The real content file through the real refusing parser — the
            // same file the mission will load.
            _host.LoadAnomaly(System.IO.File.ReadAllText(AnomalyContentPath));
            yield return WaitForAnotherSnapshot();

            // Nobody carries a thermal imager yet: the anomaly exists on the
            // server, and a post-load snapshot has demonstrably been applied
            // saying nothing about it.
            Assert.That(_host.ServerWorld.Anomaly, Is.Not.Null);
            Assert.That(_host.LastAnomaly.Present, Is.False,
                "no imager in the squad, yet the anomaly crossed the wire");
            Assert.That(_host.LastAnomaly.Position, Is.EqualTo(Vector3.zero),
                "absent must mean zeroed, not a leaked position");
            Assert.That(AnomalyMarker(), Is.Null, "a marker exists without coverage");

            // The server hands this player an imager. Spawn is ~12.7m from the
            // anomaly — inside the 15m thermal range, outside the 12m wake
            // radius, so it appears on thermal while staying latent.
            _host.ServerWorld.GiveItem(LocalPlayerId, Core.Items.ItemCatalog.ThermalImager);
            yield return WaitForServerTicks(6);

            Assert.That(_host.LastAnomaly.Present, Is.True,
                "an imager carrier in range must put it on thermal");
            Assert.That(_host.LastAnomaly.Position.x, Is.EqualTo(SimConfig.AnomalySpawnX).Within(0.01f));
            Assert.That(_host.LastAnomaly.Position.z, Is.EqualTo(SimConfig.AnomalySpawnZ).Within(0.01f));
            Assert.That(_host.LastAnomaly.StateKind,
                Is.EqualTo((byte)Core.Anomaly.AnomalyStateKind.Latent));

            var marker = AnomalyMarker();
            Assert.That(marker, Is.Not.Null, "coverage held but no marker was drawn");
            Assert.That(marker.position.x, Is.EqualTo(SimConfig.AnomalySpawnX).Within(0.01f));

            // Revocation: the imager carrier walks to the far corner, out of
            // the 15m thermal range. Coverage is a role — walking off the job
            // takes the marker with it, and the wire goes back to zero.
            float yaw = Mathf.Atan2(1f, -1f);
            _host.Yaw = yaw;
            _host.MoveIntent = new Vector2(Mathf.Sin(yaw), Mathf.Cos(yaw));
            yield return WaitForServerTicks(240);
            _host.MoveIntent = Vector2.zero;
            yield return WaitForServerTicks(4);
            yield return WaitForAnotherSnapshot();

            Assert.That(_host.LastAnomaly.Present, Is.False,
                "the carrier left range and the anomaly stayed on the wire");
            Assert.That(_host.LastAnomaly.Position, Is.EqualTo(Vector3.zero),
                "a revoked anomaly must go back to a zeroed position");
            Assert.That(AnomalyMarker(), Is.Null,
                "coverage was lost but the marker survived Retain");
        }

        [UnityTest]
        public IEnumerator TreatSelfOverRpcStabilizesAndReplicates()
        {
            yield return WaitForServerTicks(2);

            // The server hands out a kit and an injury. Client knowledge of
            // both arrives only via snapshots.
            var player = _host.ServerWorld.PlayerFor(LocalPlayerId);
            _host.ServerWorld.GiveItem(LocalPlayerId, Core.Items.ItemCatalog.TraumaKit);
            player.Conditions.Add(new Core.Sim.ConditionState
            {
                Kind = Core.Sim.ConditionKind.MobilityInjury,
                Severity = Core.Sim.ConditionSeverity.Serious,
                SourceId = "test",
            });
            Core.Sim.HealthSystem.Recompute(player);

            yield return WaitForAnotherSnapshot();
            Assert.That(_host.LocalMoveSpeedPct, Is.EqualTo((byte)70),
                "the speed law never reached the client");
            Assert.That(_host.LocalConditions, Has.Count.EqualTo(1));
            Assert.That(_host.LocalConditions[0].Stabilized, Is.False);

            // The wire-to-prediction seam the review found untested: the law
            // must reach PREDICTION, not just the HUD surface — a client
            // whose prediction still runs at 100 rubber-crawls forever.
            Assert.That(_host.Prediction.SpeedPct, Is.EqualTo((byte)70),
                "the snapshot's speed law never reached prediction");

            _host.RequestTreatSelf();
            yield return WaitForServerTicks(SimConfig.TreatChannelTicks + 8);
            yield return WaitForAnotherSnapshot();

            Assert.That(player.Conditions[0].Stabilized, Is.True, "the kneel never completed");
            Assert.That(_host.LocalMoveSpeedPct, Is.EqualTo((byte)85),
                "stabilized speed never replicated");
            Assert.That(_host.Prediction.SpeedPct, Is.EqualTo((byte)85),
                "prediction did not adopt the stabilized law");
            Assert.That(_host.LocalConditions[0].Stabilized, Is.True);
            Assert.That(_host.LocalInventory, Does.Not.Contain("trauma-kit"),
                "the consumed kit is still shown as carried");
        }

        [Test]
        public void HazardProximityBandsFollowTheContract()
        {
            // The body-tell's whole contract, pinned: nothing for a missing,
            // latent, banked or contained anomaly; 1-3 in thirds of the 4m
            // range for aware/hunting; hard zero beyond it. Before this test
            // the band mapping had no coverage at all — inverting the bands
            // kept every test green.
            var at = new System.Numerics.Vector3(0f, 0f, 0f);
            Core.Anomaly.AnomalyState Anomaly(Core.Anomaly.AnomalyStateKind kind, float distance) =>
                new Core.Anomaly.AnomalyState
                {
                    Id = "anomaly-1", DefinitionId = "test",
                    Position = new System.Numerics.Vector3(distance, 0f, 0f),
                    StateId = "s", Kind = kind,
                };

            Assert.That(NetworkedWorldHost.HazardProximityFor(at, null), Is.EqualTo((byte)0));
            Assert.That(NetworkedWorldHost.HazardProximityFor(
                at, Anomaly(Core.Anomaly.AnomalyStateKind.Latent, 1f)), Is.EqualTo((byte)0),
                "a latent anomaly must not telegraph");
            Assert.That(NetworkedWorldHost.HazardProximityFor(
                at, Anomaly(Core.Anomaly.AnomalyStateKind.Vulnerable, 1f)), Is.EqualTo((byte)0),
                "a banked anomaly must not telegraph");
            Assert.That(NetworkedWorldHost.HazardProximityFor(
                at, Anomaly(Core.Anomaly.AnomalyStateKind.Contained, 1f)), Is.EqualTo((byte)0));

            Assert.That(NetworkedWorldHost.HazardProximityFor(
                at, Anomaly(Core.Anomaly.AnomalyStateKind.Hunting, 1f)), Is.EqualTo((byte)3));
            Assert.That(NetworkedWorldHost.HazardProximityFor(
                at, Anomaly(Core.Anomaly.AnomalyStateKind.Active, 2f)), Is.EqualTo((byte)2));
            Assert.That(NetworkedWorldHost.HazardProximityFor(
                at, Anomaly(Core.Anomaly.AnomalyStateKind.Hunting, 3.5f)), Is.EqualTo((byte)1));
            Assert.That(NetworkedWorldHost.HazardProximityFor(
                at, Anomaly(Core.Anomaly.AnomalyStateKind.Hunting, 4.5f)), Is.EqualTo((byte)0),
                "beyond the range the tell is silent");
        }

        [UnityTest]
        public IEnumerator LoadingABadAnomalyFileFailsTheLoadNotTheMission()
        {
            yield return WaitForServerTicks(2);

            Assert.Throws<System.ArgumentException>(
                () => _host.LoadAnomaly(@"{ ""id"": ""broken"", ""contentRevision"": ""x"",
                    ""states"": [], ""triggers"": [] }"),
                "a bad file must refuse at load, before it is anyone's mission");

            Assert.That(_host.ServerWorld.Anomaly, Is.Null,
                "a refused load left a partial anomaly behind");
        }
    }
}
