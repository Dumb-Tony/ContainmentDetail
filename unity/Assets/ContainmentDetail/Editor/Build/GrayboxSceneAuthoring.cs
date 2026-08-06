using System.Collections.Generic;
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
    }
}
