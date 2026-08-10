using System.Collections;
using ContainmentDetail.Core.Items;
using ContainmentDetail.Runtime;
using ContainmentDetail.Runtime.Net;
using NUnit.Framework;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace ContainmentDetail.Runtime.Tests
{
    /// <summary>
    /// The co-op scene's promises, host-mode: press Host and the plant room
    /// session comes up with the first-person seams bound to the networked
    /// host — the same components the single-process scene uses, fed by
    /// prediction and snapshots instead of an owned world. The committed
    /// scene asset is loaded and spawned through NGO's real in-scene sweep,
    /// and session death hands the menu back.
    ///
    /// The client JOIN path — StartClientSession, the bind against a host
    /// object synchronized from a remote server, the rig on a peer whose
    /// ServerWorld is null — is NOT covered here, because it cannot be: NGO
    /// allows one NetworkManager per process, and two peers of an in-scene
    /// NetworkObject cannot share one loaded scene. It is covered by the
    /// two-process harness instead: NetTestBuild.BuildCoop builds the
    /// committed scene and CoopHarnessDriver (-coopMode) drives host and
    /// joiner over a real socket — the stamped run is in docs/NETCODE.md.
    /// That run is on-demand, not part of this suite; rerun it when the
    /// join path or the scene changes.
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

            var coopScene = SceneManager.GetSceneByName("GrayboxCoop");
            if (coopScene.IsValid() && coopScene.isLoaded)
                yield return SceneManager.UnloadSceneAsync(coopScene);

            foreach (var name in new[]
                { "CoopGraybox", "NetworkedWorldHost", "NetworkManager",
                  "GrayboxArena", "CameraRig", "FirstPersonCamera", "TabletProbe" })
            {
                var stray = GameObject.Find(name);
                if (stray != null) Object.DestroyImmediate(stray);
            }
            ItemCatalog.ResetToBuiltIns();
        }

        void BuildHostSession(out NetworkedWorldHost host, out NetworkedGrayboxBootstrap bootstrap)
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
            host = _hostObject.AddComponent<NetworkedWorldHost>();
            host.ServerMapId = "plant-room-b1";
            host.StartingKit = new[]
            {
                ItemCatalog.MotionSensor,
                ItemCatalog.ThermalImager,
            };

            _bootstrapObject = new GameObject("CoopGraybox");
            bootstrap = _bootstrapObject.AddComponent<NetworkedGrayboxBootstrap>();
            bootstrap.BindHost(host);
        }

        [UnityTest]
        public IEnumerator HostingBringsUpThePlantRoomSessionWithTheSeamsBound()
        {
            BuildHostSession(out var host, out var bootstrap);
            yield return null;

            // Manual Spawn because this host is runtime-created and NGO's
            // in-scene sweep only spawns scene-file objects — the committed
            // asset's sweep path is pinned by
            // TheCommittedSceneSpawnsItsHostThroughTheInSceneSweep below.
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

            // Wait for the seams: prediction seeded, rig standing at the dock.
            float deadline = Time.realtimeSinceStartup + 5f;
            var rig = Object.FindAnyObjectByType<FirstPersonCameraRig>();
            Assert.That(rig, Is.Not.Null);
            while (Time.realtimeSinceStartup < deadline &&
                   Mathf.Abs(rig.transform.position.x - 7.5f) > 0.5f)
                yield return null;
            Assert.That(rig.transform.position.x, Is.EqualTo(7.5f).Within(0.5f),
                "prediction must seed and the rig must reach the dock before the walk " +
                "— an unseeded Predicted reads (0,0,0) and would fake the loop below");

            // "The eye rides prediction" is only distinguishable from "the
            // eye reached the spawn constant" if the body MOVES. Disable the
            // input source (an unlocked cursor makes it zero the intent
            // every frame) and drive the host's intent north across the
            // dock: two clear metres, then stop and let the eye settle.
            _bootstrapObject.GetComponent<FirstPersonInputSource>().enabled = false;
            host.MoveIntent = new Vector2(0f, 1f);

            deadline = Time.realtimeSinceStartup + 8f;
            while (Time.realtimeSinceStartup < deadline &&
                   host.Prediction.Predicted.Z < -5.5f)
                yield return null;
            Assert.That(host.Prediction.Predicted.Z, Is.GreaterThanOrEqualTo(-5.5f),
                "driven intent must walk the predicted body two metres north of the dock");

            host.MoveIntent = Vector2.zero;
            yield return null;
            yield return null;
            yield return null;

            var predicted = host.Prediction.Predicted;
            Assert.That(rig.transform.position.x, Is.EqualTo(predicted.X).Within(1e-3f),
                "the settled eye must stand exactly where prediction stands, not at any constant");
            Assert.That(rig.transform.position.z, Is.EqualTo(predicted.Z).Within(1e-3f),
                "the settled eye must stand exactly where prediction stands, not at any constant");
            Assert.That(rig.transform.position.y, Is.EqualTo(1.6f).Within(1e-3f),
                "a standing operative's eye is at head height");

            // You are the camera, not the capsule: the networked path
            // re-implements the hidden-local-capsule rule, so it gets the
            // same pin the single-process path has.
            var view = host.ViewFor(host.LocalPlayerId);
            Assert.That(view, Is.Not.Null, "snapshots must have built the local view");
            Assert.That(view.GetComponent<MeshRenderer>().enabled, Is.False,
                "in first person the local capsule must be hidden");

            // The networked tablet renders replicated state through the
            // welded formatter — the exact text a raised tablet draws.
            var tablet = _bootstrapObject.GetComponent<NetworkedTabletOverlay>();
            Assert.That(tablet, Is.Not.Null, "the networked tablet must be carried");
            string text = tablet.RenderText();
            Assert.That(text, Does.Contain("plant-room-b1"),
                "the tablet names the session map");
            Assert.That(text, Does.Contain("EVIDENCE"),
                "the tablet carries the evidence scaffold");
            Assert.That(text, Does.Contain("speed 100%"),
                "the tablet reads the local operative's replicated speed");

            // The stress byte's whole replication chain, pinned end to end:
            // seed the SERVER's player, wait for the broadcast to mirror it
            // into LocalStressPct, and require the tablet to print the band
            // that value produces. The review caught the first assert
            // passing on the substring "stress" with the mirror broken.
            ContainmentDetail.Core.Sim.StressSystem.Seed(
                host.ServerWorld.PlayerFor(host.LocalPlayerId), 55);
            deadline = Time.realtimeSinceStartup + 5f;
            while (Time.realtimeSinceStartup < deadline && host.LocalStressPct < 55)
                yield return null;
            Assert.That((int)host.LocalStressPct, Is.InRange(55, 62),
                "the seeded stress byte must cross broadcast and apply");
            Assert.That(tablet.RenderText(), Does.Contain("(elevated)"),
                "the tablet prints the band the replicated byte produces");
        }

        [UnityTest]
        public IEnumerator SessionDeathUnbindsAndReturnsTheMenu()
        {
            BuildHostSession(out var host, out var bootstrap);
            yield return null;

            bootstrap.StartHostSession();
            _hostObject.GetComponent<NetworkObject>().Spawn();

            float deadline = Time.realtimeSinceStartup + 5f;
            while (Time.realtimeSinceStartup < deadline && !bootstrap.SessionBound)
                yield return null;
            Assert.That(bootstrap.SessionBound, Is.True, "hosting must bind the seams");

            // The host dies. The binding must die with it — a seam bound to
            // a despawned host is a HUD that says "joined" over a corpse.
            // (Shutdown DESTROYS this runtime-spawned host; the re-host
            // proof lives in the committed-scene test below, whose in-scene
            // host is the kind that survives.)
            NetworkManager.Singleton.Shutdown();
            deadline = Time.realtimeSinceStartup + 5f;
            while (Time.realtimeSinceStartup < deadline && bootstrap.SessionBound)
                yield return null;
            Assert.That(bootstrap.SessionBound, Is.False,
                "session death must unbind the presentation and hand back the menu");
            Assert.That(Cursor.lockState, Is.EqualTo(CursorLockMode.None),
                "the menu needs the cursor back");
        }

        [UnityTest]
        public IEnumerator TheCommittedSceneSpawnsItsHostThroughTheInSceneSweep()
        {
            // The committed asset, not a hand-built stand-in: load
            // GrayboxCoop.unity and start hosting with NO manual Spawn call.
            // NGO's ServerSpawnSceneObjectsOnStartSweep must find and spawn
            // the in-scene host, which it keys by the serialized
            // GlobalObjectIdHash — a zero there is a null identity no joining
            // peer can match, so the asset must never ship one.
            yield return SceneManager.LoadSceneAsync("GrayboxCoop", LoadSceneMode.Additive);

            var host = Object.FindAnyObjectByType<NetworkedWorldHost>();
            Assert.That(host, Is.Not.Null, "the committed scene must carry the in-scene host");
            var networkObject = host.GetComponent<NetworkObject>();

            var hashField = typeof(NetworkObject).GetField("GlobalObjectIdHash",
                System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic);
            uint hash = (uint)hashField.GetValue(networkObject);
            Assert.That(hash, Is.Not.Zero,
                "the committed scene must serialize a real cross-peer identity " +
                "for its in-scene NetworkObject — 0 soft-sync fails every real join");

            var bootstrap = Object.FindAnyObjectByType<NetworkedGrayboxBootstrap>();
            Assert.That(bootstrap, Is.Not.Null);
            bootstrap.StartHostSession();

            float deadline = Time.realtimeSinceStartup + 5f;
            while (Time.realtimeSinceStartup < deadline && !networkObject.IsSpawned)
                yield return null;
            Assert.That(networkObject.IsSpawned, Is.True,
                "StartHost's in-scene sweep must spawn the committed host — no manual Spawn");
            Assert.That(host.SessionMapId, Is.EqualTo("plant-room-b1"),
                "the committed scene hosts the incident site");

            deadline = Time.realtimeSinceStartup + 5f;
            while (Time.realtimeSinceStartup < deadline && !bootstrap.SessionBound)
                yield return null;
            Assert.That(bootstrap.SessionBound, Is.True,
                "the committed scene's bootstrap must bind against the swept host");

            // Session death, then host AGAIN: the in-scene object survives
            // shutdown despawned-but-alive, so the menu the unbind hands
            // back must be able to bring a whole new session up on it — the
            // respawn re-runs OnNetworkSpawn's reset, remembering nothing.
            NetworkManager.Singleton.Shutdown();
            deadline = Time.realtimeSinceStartup + 5f;
            while (Time.realtimeSinceStartup < deadline && bootstrap.SessionBound)
                yield return null;
            Assert.That(bootstrap.SessionBound, Is.False,
                "session death must hand the menu back");

            deadline = Time.realtimeSinceStartup + 5f;
            while (Time.realtimeSinceStartup < deadline &&
                   (NetworkManager.Singleton.ShutdownInProgress || NetworkManager.Singleton.IsListening))
                yield return null;

            bootstrap.StartHostSession();
            deadline = Time.realtimeSinceStartup + 5f;
            while (Time.realtimeSinceStartup < deadline && !bootstrap.SessionBound)
                yield return null;
            Assert.That(bootstrap.SessionBound, Is.True,
                "a re-host on the surviving in-scene object must rebind");
            Assert.That(host.SessionMapId, Is.EqualTo("plant-room-b1"),
                "the new session must seed fresh, not inherit the old one's ghost");
        }

        [UnityTest]
        public IEnumerator TheTabletIsHonestBeforeTheFirstSnapshot()
        {
            // A tablet raised before any snapshot applies used to draw an
            // empty grey box: the rebuild sentinel (-1) collided with
            // LastAppliedTick's initial -1, and the "no session" text was
            // unreachable. Now the pre-snapshot render says exactly what it
            // knows: nothing yet.
            var probe = new GameObject("TabletProbe");
            probe.AddComponent<NetworkObject>();
            var host = probe.AddComponent<NetworkedWorldHost>();
            var tablet = probe.AddComponent<NetworkedTabletOverlay>();
            tablet.Bind(host);
            yield return null;

            string text = tablet.RenderText();
            Assert.That(text, Does.Contain("no session"),
                "with no session joined, the tablet says so");
            Assert.That(text, Does.Contain("awaiting first snapshot"),
                "with no snapshot applied there is no clock worth printing");
            Assert.That(text, Does.Contain("no observations logged"),
                "an empty ledger reads as empty, not as a blank panel");
        }

        [UnityTest]
        public IEnumerator ExtractionEndsInTheDebriefOverTheMapTable()
        {
            // The whole ending, over the real netcode: walk to the dock's
            // extraction ring, extract, and the mission completing must
            // (a) hand the first-person eye over to the map table with the
            // cursor freed — the co-op review's frozen-frame finding, pinned
            // end to end — and (b) publish the server-built Phase H report.
            BuildHostSession(out var host, out var bootstrap);
            yield return null;

            bootstrap.StartHostSession();
            _hostObject.GetComponent<NetworkObject>().Spawn();
            yield return null;
            yield return null;

            float deadline = Time.realtimeSinceStartup + 5f;
            var rig = Object.FindAnyObjectByType<FirstPersonCameraRig>();
            while (Time.realtimeSinceStartup < deadline &&
                   Mathf.Abs(rig.transform.position.x - 7.5f) > 0.5f)
                yield return null;

            _bootstrapObject.GetComponent<FirstPersonInputSource>().enabled = false;

            // Drive by the SERVER's position — extraction is checked there.
            deadline = Time.realtimeSinceStartup + 15f;
            while (Time.realtimeSinceStartup < deadline)
            {
                var player = host.ServerWorld.PlayerFor(host.LocalPlayerId);
                float dx = 9.5f - player.Position.X;
                float dz = -9.5f - player.Position.Z;
                if (dx * dx + dz * dz <= 1f) break;
                float magnitude = Mathf.Sqrt(dx * dx + dz * dz);
                host.MoveIntent = new Vector2(dx / magnitude, dz / magnitude);
                yield return null;
            }
            host.MoveIntent = Vector2.zero;
            yield return null;

            host.RequestExtract();
            deadline = Time.realtimeSinceStartup + 5f;
            while (Time.realtimeSinceStartup < deadline &&
                   (!host.ServerWorld.MissionComplete || host.DebriefText == null))
                yield return null;

            Assert.That(host.ServerWorld.MissionComplete, Is.True,
                "the sole operative extracted — the mission must complete");
            Assert.That(host.DebriefText, Is.Not.Null, "no debrief published at mission end");
            Assert.That(host.DebriefText, Does.Contain("FIELD DEBRIEF"));
            Assert.That(host.DebriefText, Does.Contain("assessment: COMPROMISED"),
                "the graybox-draught is still latent in the plant room — leaving it is Compromised");
            Assert.That(host.DebriefText, Does.Contain("left uncontained"),
                "the containment dimension names the abandonment");

            // The map-table handoff, observable from the outside.
            deadline = Time.realtimeSinceStartup + 5f;
            var firstPerson = GameObject.Find("FirstPersonCamera").GetComponent<Camera>();
            var overhead = GameObject.Find("CameraRig").GetComponentInChildren<Camera>(true);
            while (Time.realtimeSinceStartup < deadline && firstPerson.enabled)
                yield return null;
            Assert.That(firstPerson.enabled, Is.False,
                "the first-person eye must let go — its body no longer exists");
            Assert.That(overhead.enabled, Is.True, "the map table takes over");
            Assert.That(Cursor.lockState, Is.EqualTo(CursorLockMode.None),
                "an extracted player gets their cursor back");

            // Off the field, the tablet's medical section says recovered —
            // the per-player fields freeze once the player leaves snapshots,
            // and a drag-extracted casualty's would otherwise read DOWN
            // forever after the rescue succeeded.
            Assert.That(host.LocalExtracted, Is.True);
            var tablet = _bootstrapObject.GetComponent<NetworkedTabletOverlay>();
            string medical = tablet.RenderText();
            Assert.That(medical, Does.Contain("EXTRACTED — recovered from the field"));
            Assert.That(medical, Does.Not.Contain("DOWN — awaiting rescue"));

            // And Phase H owns the screen: a tablet raised after the debrief
            // publishes is stowed by the next frame.
            if (!tablet.Visible) tablet.Toggle();
            yield return null;
            yield return null;
            Assert.That(tablet.Visible, Is.False,
                "the tablet must stow under the debrief — the panels overprint");
        }
    }
}
