using System.Collections.Generic;
using ContainmentDetail.Core.Items;
using ContainmentDetail.Core.Sim;
using ContainmentDetail.Runtime.Net;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ContainmentDetail.EditorTools
{
    /// <summary>
    /// Writes the playable graybox scene asset. The scene itself is one
    /// GameObject carrying <see cref="Runtime.GrayboxBootstrap"/> — everything
    /// else is built on Play from simulation state, so the scene can never
    /// drift from what Core actually runs. Regenerating it is idempotent.
    /// </summary>
    public static class GrayboxSceneAuthoring
    {
        const string ScenePath = "Assets/Scenes/Graybox.unity";

        [MenuItem("Containment Detail/Create Graybox Scene")]
        public static void CreateFromMenu() => Create();

        /// <summary>Batchmode entry: -executeMethod ContainmentDetail.EditorTools.GrayboxSceneAuthoring.Create</summary>
        public static void Create()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var bootstrap = new GameObject("Graybox");
            bootstrap.AddComponent<Runtime.GrayboxBootstrap>();

            EditorSceneManager.SaveScene(scene, ScenePath);

            // The playable scene leads the build list; the net-harness scene
            // stays behind it.
            var scenes = new List<EditorBuildSettingsScene>
            {
                new EditorBuildSettingsScene(ScenePath, true),
            };
            foreach (var existing in EditorBuildSettings.scenes)
                if (existing.path != ScenePath) scenes.Add(existing);
            EditorBuildSettings.scenes = scenes.ToArray();

            Debug.Log($"[graybox] scene written to {ScenePath}");
        }

        const string CoopScenePath = "Assets/Scenes/GrayboxCoop.unity";

        [MenuItem("Containment Detail/Create Co-op Graybox Scene")]
        public static void CreateCoopFromMenu() => CreateCoop();

        /// <summary>
        /// The co-op scene: NetworkManager + transport and an in-scene
        /// NetworkedWorldHost (the NetPeer pattern — scene NetworkObjects
        /// spawn on session start), plus the bootstrap that draws the menu
        /// and binds the first-person rig. Batchmode entry:
        /// -executeMethod ContainmentDetail.EditorTools.GrayboxSceneAuthoring.CreateCoop
        /// </summary>
        public static void CreateCoop()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var managerObject = new GameObject("NetworkManager");
            var manager = managerObject.AddComponent<NetworkManager>();
            var transport = managerObject.AddComponent<UnityTransport>();
            manager.NetworkConfig = new NetworkConfig
            {
                NetworkTransport = transport,
                PlayerPrefab = null,
            };

            var hostObject = new GameObject("NetworkedWorldHost");
            hostObject.AddComponent<NetworkObject>();
            var host = hostObject.AddComponent<NetworkedWorldHost>();
            host.ServerMapId = Maps.PlantRoom.Id;
            host.StartingKit = new[]
            {
                ItemCatalog.MotionSensor,
                ItemCatalog.RemoteCamera,
                ItemCatalog.ThermalImager,
                ItemCatalog.ReinforcedTransitCase,
                ItemCatalog.FloodlightTripod,
            };

            var bootstrapObject = new GameObject("CoopGraybox");
            var bootstrap = bootstrapObject.AddComponent<NetworkedGrayboxBootstrap>();
            bootstrap.BindHost(host);

            EditorSceneManager.SaveScene(scene, CoopScenePath);

            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            if (!scenes.Exists(s => s.path == CoopScenePath))
            {
                scenes.Add(new EditorBuildSettingsScene(CoopScenePath, true));
                EditorBuildSettings.scenes = scenes.ToArray();
            }

            Debug.Log($"[graybox] co-op scene written to {CoopScenePath}");
        }
    }
}
