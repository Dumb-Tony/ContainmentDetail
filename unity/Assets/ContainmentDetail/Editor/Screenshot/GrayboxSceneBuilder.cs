using ContainmentDetail.Core.Sim;
using UnityEngine;

namespace ContainmentDetail.EditorTools
{
    /// <summary>
    /// Builds a graybox scene from a live <see cref="WorldState"/>.
    ///
    /// The point is that the geometry is not decorative: crate and player
    /// positions come from the simulation, so a screenshot is a view of what
    /// Core actually computed rather than a picture of a scene someone laid out
    /// by hand. If the sim is wrong, the image is wrong in the same way.
    ///
    /// Uses primitives and their default materials rather than Shader.Find,
    /// which can return null in batchmode when shaders are not preloaded.
    /// </summary>
    public static class GrayboxSceneBuilder
    {
        static readonly Color FloorColour = new Color(0.16f, 0.18f, 0.19f);
        static readonly Color WallColour = new Color(0.30f, 0.33f, 0.35f);
        static readonly Color CrateColour = new Color(0.85f, 0.64f, 0.24f);
        static readonly Color CrateHeldColour = new Color(0.90f, 0.76f, 0.48f);
        static readonly Color PlayerColour = new Color(0.31f, 0.73f, 0.77f);

        /// <summary>Builds the arena and returns the camera that frames it.</summary>
        public static Camera Build(WorldState world)
        {
            var snapshot = world.Snapshot();
            const float extent = SimConfig.WorldHalfExtent;

            var root = new GameObject("GrayboxArena");

            BuildFloor(root, extent);
            BuildWalls(root, extent);

            foreach (var crate in snapshot.Crates)
            {
                var cube = Primitive(
                    PrimitiveType.Cube,
                    root,
                    $"Crate_{crate.Id}",
                    crate.Position.ToUnity(),
                    Vector3.one * 0.5f,
                    crate.HeldBy != null ? CrateHeldColour : CrateColour);

                // Held crates sit off the floor; make that legible from above.
                if (crate.HeldBy != null) cube.transform.localScale = Vector3.one * 0.6f;
            }

            foreach (var player in snapshot.Players)
            {
                var body = Primitive(
                    PrimitiveType.Capsule,
                    root,
                    $"Player_{player.Id}",
                    player.Position.ToUnity() + Vector3.up * 0.9f,
                    new Vector3(0.7f, 0.9f, 0.7f),
                    PlayerColour);

                // A facing marker, so yaw is visible in a top-down shot.
                var forward = Movement.ForwardFromYaw(player.Yaw).ToUnity();
                Primitive(
                    PrimitiveType.Cube,
                    body,
                    "Facing",
                    player.Position.ToUnity() + Vector3.up * 0.9f + forward * 0.6f,
                    new Vector3(0.18f, 0.18f, 0.6f),
                    PlayerColour);
            }

            BuildLighting(root);
            return BuildCamera(root, extent);
        }

        static void BuildFloor(GameObject root, float extent)
        {
            Primitive(
                PrimitiveType.Cube,
                root,
                "Floor",
                new Vector3(0f, -0.1f, 0f),
                new Vector3(extent * 2f, 0.2f, extent * 2f),
                FloorColour);
        }

        static void BuildWalls(GameObject root, float extent)
        {
            const float height = 2f;
            const float thickness = 0.4f;
            float span = extent * 2f;

            Primitive(PrimitiveType.Cube, root, "Wall_N",
                new Vector3(0f, height / 2f, extent),
                new Vector3(span, height, thickness), WallColour);
            Primitive(PrimitiveType.Cube, root, "Wall_S",
                new Vector3(0f, height / 2f, -extent),
                new Vector3(span, height, thickness), WallColour);
            Primitive(PrimitiveType.Cube, root, "Wall_E",
                new Vector3(extent, height / 2f, 0f),
                new Vector3(thickness, height, span), WallColour);
            Primitive(PrimitiveType.Cube, root, "Wall_W",
                new Vector3(-extent, height / 2f, 0f),
                new Vector3(thickness, height, span), WallColour);
        }

        static void BuildLighting(GameObject root)
        {
            var lightObject = new GameObject("KeyLight");
            lightObject.transform.SetParent(root.transform);
            lightObject.transform.rotation = Quaternion.Euler(55f, -30f, 0f);

            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;
            light.color = new Color(1f, 0.96f, 0.9f);
            light.shadows = LightShadows.Soft;

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.22f, 0.24f, 0.26f);
        }

        static Camera BuildCamera(GameObject root, float extent)
        {
            var cameraObject = new GameObject("CaptureCamera");
            cameraObject.transform.SetParent(root.transform);

            // Angled overhead rather than straight down, so height and facing
            // both read. Straight down flattens the capsules into circles.
            cameraObject.transform.position = new Vector3(0f, extent * 1.5f, -extent * 1.35f);
            cameraObject.transform.LookAt(Vector3.zero);

            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.055f, 0.067f, 0.075f);
            camera.fieldOfView = 55f;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 200f;
            return camera;
        }

        static GameObject Primitive(
            PrimitiveType type,
            GameObject parent,
            string name,
            Vector3 position,
            Vector3 scale,
            Color colour)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent.transform);
            go.transform.position = position;
            go.transform.localScale = scale;

            var renderer = go.GetComponent<MeshRenderer>();
            if (renderer != null && renderer.sharedMaterial != null)
            {
                // Instance the material so each object can carry its own colour.
                var material = new Material(renderer.sharedMaterial) { color = colour };
                renderer.material = material;
            }

            return go;
        }
    }
}
