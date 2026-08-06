using ContainmentDetail.Core.Sim;
using UnityEngine;

namespace ContainmentDetail.Runtime
{
    /// <summary>
    /// The graybox arena shell: floor, walls, extraction disc, lighting and
    /// the framing camera. One copy, used by the playable scene's bootstrap
    /// and by the Editor screenshot builder — the room a player walks and the
    /// room a screenshot shows must be the same room.
    ///
    /// Only static geometry lives here. Everything that moves or changes
    /// state (players, crates, doors, deployed kit, the anomaly marker) is
    /// drawn by <see cref="WorldViewBinder"/> from simulation state.
    /// </summary>
    public static class GrayboxEnvironment
    {
        static readonly Color FloorColour = new Color(0.16f, 0.18f, 0.19f);
        static readonly Color WallColour = new Color(0.30f, 0.33f, 0.35f);
        static readonly Color ExtractionColour = new Color(0.24f, 0.42f, 0.30f);

        /// <summary>The arena shell — the fixture geometry, no interior walls.</summary>
        public static GameObject BuildShell(float extent = SimConfig.WorldHalfExtent) =>
            BuildShell(Maps.Arena, extent);

        /// <summary>
        /// Builds floor, perimeter, the map's static solids, the extraction
        /// disc and lighting under one root. Walls are drawn FROM
        /// map.StaticSolids — the view and the sim are two renderings of one
        /// definition, never re-typed constants.
        /// </summary>
        public static GameObject BuildShell(MapDefinition map, float extent = SimConfig.WorldHalfExtent)
        {
            var root = new GameObject("GrayboxArena");

            Primitive(PrimitiveType.Cube, root, "Floor",
                new Vector3(0f, -0.1f, 0f),
                new Vector3(extent * 2f, 0.2f, extent * 2f), FloorColour);

            const float height = 2f;
            const float thickness = 0.4f;
            float span = extent * 2f;
            Primitive(PrimitiveType.Cube, root, "Wall_N",
                new Vector3(0f, height / 2f, extent), new Vector3(span, height, thickness), WallColour);
            Primitive(PrimitiveType.Cube, root, "Wall_S",
                new Vector3(0f, height / 2f, -extent), new Vector3(span, height, thickness), WallColour);
            Primitive(PrimitiveType.Cube, root, "Wall_E",
                new Vector3(extent, height / 2f, 0f), new Vector3(thickness, height, span), WallColour);
            Primitive(PrimitiveType.Cube, root, "Wall_W",
                new Vector3(-extent, height / 2f, 0f), new Vector3(thickness, height, span), WallColour);

            for (int i = 0; i < map.StaticSolids.Count; i++)
            {
                var solid = map.StaticSolids[i];
                Primitive(PrimitiveType.Cube, root, $"Static_{i}",
                    new Vector3((solid.MinX + solid.MaxX) / 2f, height / 2f, (solid.MinZ + solid.MaxZ) / 2f),
                    new Vector3(solid.MaxX - solid.MinX, height, solid.MaxZ - solid.MinZ),
                    WallColour);
            }

            // The disc marks a rule, not an obstacle — but its collider is
            // harmless (nothing here is physics-simulated), and keeping it
            // lets this run identically in play mode and editor batchmode.
            Primitive(PrimitiveType.Cylinder, root, "ExtractionZone",
                new Vector3(map.ExtractionX, 0.02f, map.ExtractionZ),
                new Vector3(map.ExtractionRadius * 2f, 0.02f, map.ExtractionRadius * 2f),
                ExtractionColour);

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

            return root;
        }

        /// <summary>
        /// Angled overhead framing rather than straight down, so height and
        /// facing both read — straight down flattens capsules into circles.
        /// </summary>
        public static Camera BuildCamera(GameObject root, float extent = SimConfig.WorldHalfExtent)
        {
            var cameraObject = new GameObject("MainCamera");
            cameraObject.tag = "MainCamera";
            cameraObject.transform.SetParent(root.transform);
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
            PrimitiveType type, GameObject parent, string name,
            Vector3 position, Vector3 scale, Color colour)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent.transform);
            go.transform.position = position;
            go.transform.localScale = scale;

            var renderer = go.GetComponent<MeshRenderer>();
            if (renderer != null && renderer.sharedMaterial != null)
                renderer.material = new Material(renderer.sharedMaterial) { color = colour };

            return go;
        }
    }
}
