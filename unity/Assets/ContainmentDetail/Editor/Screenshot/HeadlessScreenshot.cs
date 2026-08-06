using System;
using System.IO;
using ContainmentDetail.Core.Sim;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ContainmentDetail.EditorTools
{
    /// <summary>
    /// Renders the simulated world to a PNG from batchmode, with no editor
    /// window and no human present.
    ///
    /// Exists because a headless agent cannot otherwise tell whether a scene
    /// looks right, and "run it and see" is not available. It doubles as the
    /// mechanism for catching visual regressions in CI later.
    ///
    /// IMPORTANT: run WITHOUT -nographics. Rendering needs a graphics device;
    /// -nographics produces a black or empty image. Do not pass -quit either —
    /// this method exits deliberately once the file is written.
    ///
    ///   Unity.exe -batchmode -projectPath . \
    ///     -executeMethod ContainmentDetail.EditorTools.HeadlessScreenshot.Capture \
    ///     -cdOut shot.png -cdTicks 26 -cdGrab -logFile shot.log
    /// </summary>
    public static class HeadlessScreenshot
    {
        const string PlayerId = "capture-player";

        public static void Capture()
        {
            int exitCode = 0;
            try
            {
                string output = Arg("-cdOut", "screenshot.png");
                int width = int.Parse(Arg("-cdWidth", "1280"));
                int height = int.Parse(Arg("-cdHeight", "720"));
                int ticks = int.Parse(Arg("-cdTicks", "0"));
                bool grab = HasFlag("-cdGrab");

                Debug.Log($"[screenshot] out={output} {width}x{height} ticks={ticks} grab={grab}");

                var world = BuildWorld(ticks, grab);
                Render(world, output, width, height);

                Debug.Log($"[screenshot] wrote {output}");
            }
            catch (Exception error)
            {
                Debug.LogError($"[screenshot] failed: {error}");
                exitCode = 1;
            }

            EditorApplication.Exit(exitCode);
        }

        /// <summary>
        /// Drives the real simulation rather than posing objects by hand, so
        /// the render reflects computed state. Walks toward crate-1 at (3, 0, 2)
        /// exactly as the tests do.
        /// </summary>
        static WorldState BuildWorld(int ticks, bool grab)
        {
            var world = new WorldState();
            world.AddPlayer(PlayerId, "capture");

            // Same kit the hosts grant, and a sensor placed at the spawn, so a
            // capture shows the world's current vocabulary rather than the
            // flat arena it had in Milestone 0.
            world.GiveItem(PlayerId, ContainmentDetail.Core.Items.ItemCatalog.MotionSensor);
            world.GiveItem(PlayerId, ContainmentDetail.Core.Items.ItemCatalog.RemoteCamera);
            world.Deploy(PlayerId, ContainmentDetail.Core.Items.ItemCatalog.MotionSensor);

            float yaw = Mathf.Atan2(3f, 2f);
            float moveX = Mathf.Sin(yaw);
            float moveZ = Mathf.Cos(yaw);

            for (int seq = 1; seq <= ticks; seq++)
            {
                world.SetInput(PlayerId, new InputCommand(seq, moveX, moveZ, yaw));
                world.Step(SimConfig.TickSeconds);
            }

            if (grab)
            {
                var result = world.Interact(PlayerId);
                Debug.Log($"[screenshot] interact: ok={result.Ok} reason={result.Reason}");
                // One more step so a grabbed crate is moved to the carry offset
                // before the frame is taken.
                world.Step(SimConfig.TickSeconds);
            }

            return world;
        }

        static void Render(WorldState world, string outputPath, int width, int height)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var camera = GrayboxSceneBuilder.Build(world);

            var renderTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
            {
                antiAliasing = 4,
            };

            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            var previous = RenderTexture.active;

            try
            {
                camera.targetTexture = renderTexture;
                camera.Render();

                RenderTexture.active = renderTexture;
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                texture.Apply();

                string directory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

                File.WriteAllBytes(outputPath, texture.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                camera.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(texture);
                renderTexture.Release();
                UnityEngine.Object.DestroyImmediate(renderTexture);
            }
        }

        static string Arg(string name, string fallback)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == name) return args[i + 1];
            return fallback;
        }

        static bool HasFlag(string name)
        {
            foreach (var arg in Environment.GetCommandLineArgs())
                if (arg == name) return true;
            return false;
        }
    }
}
