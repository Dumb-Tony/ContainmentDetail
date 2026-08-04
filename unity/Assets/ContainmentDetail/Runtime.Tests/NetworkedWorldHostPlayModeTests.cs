using System.Collections;
using System.Linq;
using ContainmentDetail.Core.Sim;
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
            int expected = _host.ServerWorld.Snapshot().Players.Count
                           + _host.ServerWorld.Snapshot().Crates.Count;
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

            // NaN would poison every later comparison silently if it landed in
            // the simulation, so the server drops it at the boundary.
            _host.MoveIntent = new Vector2(float.NaN, float.NaN);
            yield return WaitForServerTicks(10);

            var after = ServerPositionOf(LocalPlayerId);
            Assert.That(after.x, Is.Not.NaN, "NaN reached the simulation");
            Assert.That(after.z, Is.Not.NaN, "NaN reached the simulation");
            Assert.That(Vector3.Distance(after, before), Is.LessThan(0.001f));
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
    }
}
