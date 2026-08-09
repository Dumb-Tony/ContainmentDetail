using System.IO;
using ContainmentDetail.Runtime.Net;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ContainmentDetail.EditorTools
{
    /// <summary>
    /// Generates the two-peer test scene and builds a headless player.
    ///
    /// The scene is built from code rather than committed as a .unity asset, so
    /// there is nothing to drift out of sync with the components it wires. The
    /// build is a development build on purpose: UnityTransport's network
    /// simulator only takes effect in development builds, and simulating
    /// latency is the entire reason this exists.
    ///
    ///   Unity.exe -batchmode -quit -projectPath . \
    ///     -executeMethod ContainmentDetail.EditorTools.NetTestBuild.Build
    /// </summary>
    public static class NetTestBuild
    {
        const string ScenePath = "Assets/Scenes/NetPeer.unity";
        const string OutputDirectory = "Build/NetPeer";
        const string ExecutableName = "ContainmentDetail.exe";

        public static void Build()
        {
            int exitCode = 0;
            try
            {
                CreateScene();
                exitCode = BuildPlayer();
            }
            catch (System.Exception error)
            {
                Debug.LogError($"[build] failed: {error}");
                exitCode = 1;
            }

            EditorApplication.Exit(exitCode);
        }

        static void CreateScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var managerObject = new GameObject("NetworkManager");
            var manager = managerObject.AddComponent<NetworkManager>();
            var transport = managerObject.AddComponent<UnityTransport>();

            manager.NetworkConfig = new NetworkConfig
            {
                NetworkTransport = transport,
                PlayerPrefab = null,
                // Required, not optional. The world host is a scene object, and
                // with scene management off the client never synchronises the
                // scene's NetworkObjects — NGO then tries to resolve it as a
                // prefab, fails to find one, and every RPC afterwards throws
                // "NetworkBehaviour must be spawned".
                EnableSceneManagement = true,
            };
            // The simulator hooks UnityTransport, so it lives on the same object.
            // Only takes effect in the editor and development builds, which is
            // why BuildPlayer sets BuildOptions.Development.
            managerObject.AddComponent<Unity.Multiplayer.Tools.NetworkSimulator.Runtime.NetworkSimulator>();
            managerObject.AddComponent<HeadlessPeer>();

            var hostObject = new GameObject("NetworkedWorldHost");
            hostObject.AddComponent<NetworkObject>();
            hostObject.AddComponent<NetworkedWorldHost>();

            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log($"[build] wrote {ScenePath} with {scene.rootCount} root objects");
        }

        static int BuildPlayer()
        {
            Directory.CreateDirectory(OutputDirectory);

            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = Path.Combine(OutputDirectory, ExecutableName),
                target = BuildTarget.StandaloneWindows64,
                // Deliberately the ordinary Player subtarget, not Server. The
                // Server subtarget needs the "Dedicated Server" Hub module,
                // which is an extra install for no gain here — a normal build
                // launched with -batchmode -nographics is headless enough, and
                // neither peer draws anything.
                subtarget = (int)StandaloneBuildSubtarget.Player,
                options = BuildOptions.Development,
            };

            var report = BuildPipeline.BuildPlayer(options);
            var summary = report.summary;

            Debug.Log($"[build] result={summary.result} " +
                      $"size={summary.totalSize} errors={summary.totalErrors} " +
                      $"time={summary.totalTime}");

            return summary.result == BuildResult.Succeeded ? 0 : 1;
        }

        /* ------------------------------------------------------------------ *
         * The co-op JOIN build: the COMMITTED scene, untouched.
         * ------------------------------------------------------------------ */

        const string CoopScenePath = "Assets/Scenes/GrayboxCoop.unity";
        const string CoopOutputDirectory = "Build/CoopJoin";
        const string CoopExecutableName = "ContainmentDetailCoop.exe";

        /// <summary>
        /// Builds the committed co-op scene as a standalone pair-runner. No
        /// harness scene is generated and nothing is added to the asset — the
        /// point is to run the EXACT bytes a player runs, in-scene identity
        /// hash included; CoopHarnessDriver arms itself from -coopMode on the
        /// command line. Batchmode entry:
        /// -executeMethod ContainmentDetail.EditorTools.NetTestBuild.BuildCoop
        /// </summary>
        public static void BuildCoop()
        {
            int exitCode;
            try
            {
                Directory.CreateDirectory(CoopOutputDirectory);
                var options = new BuildPlayerOptions
                {
                    scenes = new[] { CoopScenePath },
                    locationPathName = Path.Combine(CoopOutputDirectory, CoopExecutableName),
                    target = BuildTarget.StandaloneWindows64,
                    subtarget = (int)StandaloneBuildSubtarget.Player,
                    options = BuildOptions.Development,
                };

                var report = BuildPipeline.BuildPlayer(options);
                var summary = report.summary;
                Debug.Log($"[build] coop result={summary.result} " +
                          $"size={summary.totalSize} errors={summary.totalErrors} " +
                          $"time={summary.totalTime}");
                exitCode = summary.result == BuildResult.Succeeded ? 0 : 1;
            }
            catch (System.Exception error)
            {
                Debug.LogError($"[build] coop failed: {error}");
                exitCode = 1;
            }

            EditorApplication.Exit(exitCode);
        }
    }
}
