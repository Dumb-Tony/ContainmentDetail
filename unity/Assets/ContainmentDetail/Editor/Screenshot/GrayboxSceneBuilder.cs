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
        static readonly Color CrateColour = new Color(0.85f, 0.64f, 0.24f);
        static readonly Color CrateHeldColour = new Color(0.90f, 0.76f, 0.48f);
        static readonly Color PlayerColour = new Color(0.31f, 0.73f, 0.77f);
        static readonly Color DeployedColour = new Color(0.36f, 0.86f, 0.92f);
        static readonly Color DoorClosedColour = new Color(0.42f, 0.40f, 0.38f);
        static readonly Color DoorOpenColour = new Color(0.35f, 0.62f, 0.38f);
        static readonly Color SwitchOffColour = new Color(0.55f, 0.25f, 0.22f);
        static readonly Color SwitchOnColour = new Color(0.30f, 0.70f, 0.35f);

        /// <summary>Builds the arena and returns the camera that frames it.</summary>
        public static Camera Build(WorldState world)
        {
            var snapshot = world.Snapshot();
            const float extent = SimConfig.WorldHalfExtent;

            // The same shell the playable scene builds — the room a player
            // walks and the room a screenshot shows must be the same room.
            var root = Runtime.GrayboxEnvironment.BuildShell(world.Map, extent);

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

            foreach (var item in snapshot.Deployed)
                Primitive(PrimitiveType.Cylinder, root, $"Deployed_{item.Id}",
                    item.Position.ToUnity() + Vector3.up * 0.3f,
                    new Vector3(0.25f, 0.3f, 0.25f), DeployedColour);

            foreach (var door in snapshot.Doors)
            {
                var solid = world.Map.DoorSolidFor(door.Id);
                Primitive(PrimitiveType.Cube, root, $"Door_{door.Id}",
                    new Vector3((solid.MinX + solid.MaxX) / 2f, door.Open ? 0.05f : 1f, (solid.MinZ + solid.MaxZ) / 2f),
                    new Vector3(solid.MaxX - solid.MinX, door.Open ? 0.1f : 2f, solid.MaxZ - solid.MinZ),
                    door.Open ? DoorOpenColour : DoorClosedColour);
            }

            foreach (var circuit in snapshot.Circuits)
                Primitive(PrimitiveType.Cube, root, $"Switch_{circuit.Id}",
                    circuit.SwitchPosition.ToUnity() + Vector3.up * 0.4f,
                    new Vector3(0.3f, 0.8f, 0.3f),
                    circuit.On ? SwitchOnColour : SwitchOffColour);

            return Runtime.GrayboxEnvironment.BuildCamera(root, extent);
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
