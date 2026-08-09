using System.Collections;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

namespace ContainmentDetail.Runtime.Net
{
    /// <summary>
    /// Arms the co-op join harness — but only in a process launched with
    /// -coopMode. The committed GrayboxCoop scene stays byte-identical for
    /// players and tests; the driver invites itself in from the command line,
    /// exactly so the scene never has to carry harness code.
    /// </summary>
    public static class CoopHarnessBoot
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Arm()
        {
            var args = System.Environment.GetCommandLineArgs();
            foreach (var arg in args)
                if (arg == "-coopMode")
                {
                    new GameObject("CoopHarnessDriver").AddComponent<CoopHarnessDriver>();
                    return;
                }
        }
    }

    /// <summary>
    /// Drives one peer of the two-process co-op JOIN test, against the REAL
    /// front door: the committed scene, its in-scene NetworkedWorldHost (the
    /// soft-sync identity the authoring commits), and the same
    /// NetworkedGrayboxBootstrap.StartClientSession the Join button calls.
    ///
    ///   ContainmentDetailCoop.exe -coopMode host -coopPort 7788 -coopSeconds 50
    ///   ContainmentDetailCoop.exe -coopMode join -coopPort 7788 -coopSeconds 45
    ///
    /// This exists because the join path cannot be tested in one process: NGO
    /// allows one NetworkManager, and two peers of an in-scene NetworkObject
    /// cannot share one loaded scene. Everything it learns goes to stdout
    /// prefixed [coop]; the verdict is the last RESULT line and the exit code.
    /// </summary>
    public sealed class CoopHarnessDriver : MonoBehaviour
    {
        string _mode = "host";
        ushort _port = 7788;
        float _seconds = 50f;

        NetworkedGrayboxBootstrap _bootstrap;
        NetworkedWorldHost _host;

        void Start()
        {
            ParseArguments();

            _bootstrap = FindAnyObjectByType<NetworkedGrayboxBootstrap>();
            _host = FindAnyObjectByType<NetworkedWorldHost>();
            var manager = FindAnyObjectByType<NetworkManager>();

            if (_bootstrap == null || _host == null || manager == null)
            {
                Log($"FATAL scene incomplete: bootstrap={_bootstrap == null} " +
                    $"host={_host == null} manager={manager == null}");
                Quit(2);
                return;
            }

            var transport = manager.GetComponent<UnityTransport>();
            transport.SetConnectionData("127.0.0.1", _port);

            // The input source zeroes MoveIntent every frame while the cursor
            // is uncaptured — correct for a person, fatal for a scripted walk.
            var input = FindAnyObjectByType<FirstPersonInputSource>();
            if (input != null) input.enabled = false;

            StartCoroutine(_mode == "host" ? RunHost() : RunJoin());
        }

        IEnumerator RunHost()
        {
            _bootstrap.StartHostSession();
            Log("hosting started");

            // The joiner seats when it connects; the server is the authority
            // on whether that actually happened.
            float deadline = Time.realtimeSinceStartup + _seconds;
            string joiner = null;
            while (Time.realtimeSinceStartup < deadline && joiner == null)
            {
                var world = _host.ServerWorld;
                if (world != null)
                    foreach (var player in world.Snapshot().Players)
                        if (player.Id != _host.LocalPlayerId) joiner = player.Id;
                yield return null;
            }
            if (joiner == null) { Fail("no joiner ever seated"); yield break; }
            Log($"RESULT joiner={joiner} seated tick={_host.ServerWorld.Tick}");

            // Then the joiner walks out. Extraction is server truth.
            while (Time.realtimeSinceStartup < deadline &&
                   !Has(_host.ServerWorld.Extracted, joiner))
                yield return null;
            if (!Has(_host.ServerWorld.Extracted, joiner))
            {
                Fail("joiner never extracted");
                yield break;
            }
            Log($"RESULT joiner extracted tick={_host.ServerWorld.Tick}");

            // The host is still in the field, so the mission must NOT be
            // complete — one operative leaving is not everyone leaving.
            if (_host.ServerWorld.MissionComplete)
            {
                Fail("mission completed with the host still in the field");
                yield break;
            }
            Log("RESULT missionComplete=False with host in the field (correct)");

            // Grace so the last snapshots reach the joiner before we vanish.
            yield return new WaitForSeconds(2f);
            Log("RESULT verdict=PASS");
            Quit(0);
        }

        IEnumerator RunJoin()
        {
            // A beat so the host process is listening before we knock.
            yield return new WaitForSeconds(2f);
            _bootstrap.StartClientSession("127.0.0.1");
            Log("join requested");

            // SessionBound flipping true IS the finding's headline: the
            // in-scene host synchronized from a remote server (the committed
            // GlobalObjectIdHash matched), spawned locally, and the bootstrap
            // bound the seams against it.
            float deadline = Time.realtimeSinceStartup + 15f;
            while (Time.realtimeSinceStartup < deadline && !_bootstrap.SessionBound)
                yield return null;
            if (!_bootstrap.SessionBound) { Fail("never bound — soft-sync or connect failed"); yield break; }
            Log("RESULT bound=True (in-scene host synchronized and seams bound)");

            if (_host.ServerWorld != null) { Fail("a JOINER has a server world"); yield break; }
            Log("RESULT serverWorld=null on the client (correct)");

            // The session handshake can land a beat AFTER binding: the
            // SessionRpc is sent the moment the server seats the client, and
            // NGO defers it until the target object finishes spawning here.
            // Asserting it instantly races the deferral queue.
            deadline = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < deadline && _host.SessionMapId == null)
                yield return null;
            if (_host.SessionMapId != "plant-room-b1")
            {
                Fail($"session map '{_host.SessionMapId}' is not the incident site");
                yield break;
            }
            Log($"RESULT sessionMap={_host.SessionMapId}");

            // Snapshots must seed prediction and deliver the scene's kit.
            deadline = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < deadline &&
                   !_host.TryGetLocalBody(out _, out _))
                yield return null;
            if (!_host.TryGetLocalBody(out var body, out _))
            {
                Fail("prediction never seeded from snapshots");
                yield break;
            }
            // The gate matches the claim: the scene's authored StartingKit is
            // serialized into this build's own copy of the asset, so the
            // joiner can state exactly how many items the wire owed it —
            // "non-empty" would let a half-delivered kit pass.
            int expectedKit = _host.StartingKit != null ? _host.StartingKit.Length : 0;
            Log($"RESULT seeded at {body.x:F2},{body.z:F2} " +
                $"kit={_host.LocalInventory.Count}/{expectedKit} items");
            if (_host.LocalInventory.Count != expectedKit || expectedKit == 0)
            {
                Fail($"kit mismatch: {_host.LocalInventory.Count} arrived, scene authors {expectedKit}");
                yield break;
            }

            var tablet = FindAnyObjectByType<NetworkedTabletOverlay>();
            string tabletText = tablet != null ? tablet.RenderText() : string.Empty;
            if (!tabletText.Contains("plant-room-b1"))
            {
                Fail("the joiner's tablet does not name the session map");
                yield break;
            }
            Log("RESULT tablet renders the replicated session");

            // Walk to the dock's extraction ring the way a real client does:
            // steering by its own prediction, corrected by snapshots.
            deadline = Time.realtimeSinceStartup + 20f;
            while (Time.realtimeSinceStartup < deadline)
            {
                if (!_host.TryGetLocalBody(out var at, out _)) break;
                float dx = 9.5f - at.x;
                float dz = -9.5f - at.z;
                if (dx * dx + dz * dz <= 1f) break;
                float magnitude = Mathf.Sqrt(dx * dx + dz * dz);
                _host.MoveIntent = new Vector2(dx / magnitude, dz / magnitude);
                yield return null;
            }
            _host.MoveIntent = Vector2.zero;

            // Ask to leave until the server agrees. Prediction can be a step
            // ahead of the server's truth, and the server is the one checking
            // the ring — retrying is the honest client behaviour.
            deadline = Time.realtimeSinceStartup + 12f;
            bool extracted = false;
            while (Time.realtimeSinceStartup < deadline && !extracted)
            {
                _host.RequestExtract();
                yield return new WaitForSeconds(0.5f);
                extracted = Has(_host.ExtractedPlayers, _host.LocalPlayerId ?? string.Empty);
            }
            if (!extracted) { Fail("extraction never confirmed through snapshots"); yield break; }
            Log("RESULT extracted=True (round trip: intent up, snapshots back, verb honoured)");

            Log("RESULT verdict=PASS");
            Quit(0);
        }

        void Fail(string reason)
        {
            Log($"RESULT verdict=FAIL {reason}");
            Quit(1);
        }

        static bool Has(System.Collections.Generic.IReadOnlyList<string> list, string id)
        {
            for (int i = 0; i < list.Count; i++)
                if (list[i] == id) return true;
            return false;
        }

        void ParseArguments()
        {
            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                switch (args[i])
                {
                    case "-coopMode": _mode = args[i + 1]; break;
                    case "-coopPort": ushort.TryParse(args[i + 1], out _port); break;
                    case "-coopSeconds": float.TryParse(args[i + 1], out _seconds); break;
                }
            }
        }

        static void Log(string message) => Debug.Log($"[coop] {message}");

        static void Quit(int code)
        {
            var manager = NetworkManager.Singleton;
            if (manager != null && manager.IsListening) manager.Shutdown();
            Application.Quit(code);
        }
    }
}
