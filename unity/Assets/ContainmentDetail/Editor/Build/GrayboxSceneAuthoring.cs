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
        const string ColdStorageScenePath = "Assets/Scenes/GrayboxColdStorage.unity";

        [MenuItem("Containment Detail/Create Graybox Scene")]
        public static void CreateFromMenu() => Create();

        [MenuItem("Containment Detail/Create Cold Storage Scene")]
        public static void CreateColdStorageFromMenu() => CreateColdStorage();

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

        /// <summary>
        /// The second incident site: the same bootstrap pointed at the
        /// content-loaded cold-storage-l2. Batchmode entry:
        /// -executeMethod ContainmentDetail.EditorTools.GrayboxSceneAuthoring.CreateColdStorage
        /// </summary>
        public static void CreateColdStorage()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var bootstrapObject = new GameObject("GrayboxColdStorage");
            var bootstrap = bootstrapObject.AddComponent<Runtime.GrayboxBootstrap>();
            bootstrap.MapId = "cold-storage-l2";

            EditorSceneManager.SaveScene(scene, ColdStorageScenePath);

            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            if (!scenes.Exists(s => s.path == ColdStorageScenePath))
            {
                scenes.Add(new EditorBuildSettingsScene(ColdStorageScenePath, true));
                EditorBuildSettings.scenes = scenes.ToArray();
            }

            Debug.Log($"[graybox] cold storage scene written to {ColdStorageScenePath}");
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
            CommitInSceneIdentity();

            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            if (!scenes.Exists(s => s.path == CoopScenePath))
            {
                scenes.Add(new EditorBuildSettingsScene(CoopScenePath, true));
                EditorBuildSettings.scenes = scenes.ToArray();
            }

            Debug.Log($"[graybox] co-op scene written to {CoopScenePath}");
            Debug.LogWarning(
                "[graybox] regenerating this scene mints a NEW identity for the " +
                "in-scene NetworkObject (fresh fileIDs under the same scene GUID). " +
                "Peers on different generations will not match — everyone joins on " +
                "the same committed scene, always.");
        }

        /// <summary>
        /// An in-scene NetworkObject's GlobalObjectIdHash is its cross-peer
        /// identity, and NGO's OnValidate refuses to compute it for an
        /// unsaved scene — so the first save serializes 0, a null identity a
        /// joining peer can never match (its own editor recomputes a real
        /// hash on load, the lookup misses, and soft-sync fails: the joiner
        /// sits at the menu while the server seats a blind avatar). Reopen
        /// the saved scene, run NGO's own hash generation against the now
        /// persistent object, refuse to ship a zero, and save the real
        /// identity into the asset.
        /// </summary>
        static void CommitInSceneIdentity()
        {
            var reopened = EditorSceneManager.OpenScene(CoopScenePath, OpenSceneMode.Single);

            var hostObject = GameObject.Find("NetworkedWorldHost");
            var networkObject = hostObject.GetComponent<NetworkObject>();
            typeof(NetworkObject)
                .GetMethod("OnValidate",
                    System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.NonPublic)
                ?.Invoke(networkObject, null);

            var serialized = new SerializedObject(networkObject);
            uint hash = serialized.FindProperty("GlobalObjectIdHash").uintValue;
            if (hash == 0)
                throw new System.InvalidOperationException(
                    "GlobalObjectIdHash is still 0 after resave — refusing to " +
                    "write a co-op scene whose host has no network identity.");

            EditorUtility.SetDirty(networkObject);
            EditorSceneManager.SaveScene(reopened, CoopScenePath);
            Debug.Log($"[graybox] in-scene NetworkObject identity committed: {hash:x8}");
        }
    }
}
