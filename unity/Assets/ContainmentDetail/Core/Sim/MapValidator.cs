using System.Collections.Generic;
using System.Numerics;

namespace ContainmentDetail.Core.Sim
{
    /// <summary>
    /// Every rule a map must satisfy before it may become anyone's mission.
    /// Pure and engine-free so the loader and the tests demand the same
    /// things. Returns violations rather than throwing: the caller decides
    /// whether a broken map is an exception (the content loader) or a
    /// failing assert (a test).
    ///
    /// The rules are the lessons the compiled maps were built on:
    /// - The extraction disc sits FULLY inside the movement clamp — a ring a
    ///   player cannot fully enter is a rule drawn wrong (plant-room lesson).
    /// - The extraction is reachable from the spawn with every door CLOSED —
    ///   an unpowered site must still be finishable, because power is a
    ///   mission beat, never a mission gate.
    /// - Every switch is reachable with doors OPEN — a switch nobody can
    ///   ever stand at makes its circuit dead content.
    /// - Nothing spawns inside geometry. The anomaly is exempt from solids
    ///   (walls are not its problem) but not from the world's edge.
    /// </summary>
    public static class MapValidator
    {
        public static List<string> Validate(MapDefinition map)
        {
            var violations = new List<string>();

            if (string.IsNullOrWhiteSpace(map.Id))
                violations.Add("map has no id");

            var closedSolids = new List<Aabb>(map.StaticSolids ?? System.Array.Empty<Aabb>());
            foreach (var door in map.Doors ?? System.Array.Empty<MapDoor>())
                closedSolids.Add(door.Solid);

            // Geometry well-formedness first: everything else assumes it.
            int index = 0;
            foreach (var solid in map.StaticSolids ?? System.Array.Empty<Aabb>())
            {
                if (!WellFormed(solid))
                    violations.Add($"static solid #{index} is inverted or non-finite " +
                        $"({solid.MinX},{solid.MinZ})..({solid.MaxX},{solid.MaxZ})");
                index++;
            }

            if (!InsideClamp(map.Spawn.X, map.Spawn.Z))
                violations.Add("spawn is outside the movement clamp");
            else if (InsideAny(closedSolids, map.Spawn))
                violations.Add("spawn is inside geometry");

            // The plant-room lesson, codified: 9.5 + 2.0 = 11.5 < 11.65.
            if (System.MathF.Abs(map.ExtractionX) + map.ExtractionRadius > SimConfig.PlayerLimit ||
                System.MathF.Abs(map.ExtractionZ) + map.ExtractionRadius > SimConfig.PlayerLimit)
                violations.Add(
                    "extraction disc is not fully inside the movement clamp — " +
                    "a ring a player cannot fully enter is a rule drawn wrong");

            if (!InsideClamp(map.AnomalySpawn.X, map.AnomalySpawn.Z))
                violations.Add("anomaly spawn is outside the world");

            var doorIds = new HashSet<string>();
            foreach (var door in map.Doors ?? System.Array.Empty<MapDoor>())
            {
                if (string.IsNullOrWhiteSpace(door.Id))
                    violations.Add("a door has no id");
                else if (!doorIds.Add(door.Id))
                    violations.Add($"duplicate door id '{door.Id}'");

                if (!WellFormed(door.Solid))
                    violations.Add($"door '{door.Id}' has an inverted or non-finite solid");

                bool circuitExists = false;
                foreach (var circuit in map.Circuits ?? System.Array.Empty<MapCircuit>())
                    if (circuit.Id == door.CircuitId) circuitExists = true;
                if (!circuitExists)
                    violations.Add(
                        $"door '{door.Id}' references circuit '{door.CircuitId}', which does not exist");
            }

            var circuitIds = new HashSet<string>();
            foreach (var circuit in map.Circuits ?? System.Array.Empty<MapCircuit>())
            {
                if (string.IsNullOrWhiteSpace(circuit.Id))
                    violations.Add("a circuit has no id");
                else if (!circuitIds.Add(circuit.Id))
                    violations.Add($"duplicate circuit id '{circuit.Id}'");

                var at = new Vector3(circuit.SwitchX, 0f, circuit.SwitchZ);
                if (!InsideClamp(circuit.SwitchX, circuit.SwitchZ))
                    violations.Add($"circuit '{circuit.Id}' switch is outside the movement clamp");
                else if (InsideAny(closedSolids, at))
                    violations.Add($"circuit '{circuit.Id}' switch is inside geometry");
            }

            index = 0;
            foreach (var crate in map.CratePositions ?? System.Array.Empty<Vector3>())
            {
                if (!InsideClamp(crate.X, crate.Z))
                    violations.Add($"crate #{index} is outside the movement clamp");
                else if (InsideAny(closedSolids, crate))
                    violations.Add($"crate #{index} is inside geometry");
                index++;
            }

            // Reachability last, and only over sane geometry — flooding an
            // inverted solid would report garbage with a straight face.
            if (violations.Count == 0)
            {
                var extraction = new Vector3(map.ExtractionX, 0f, map.ExtractionZ);
                if (!MapReachability.Reachable(map, doorsOpen: false, map.Spawn, extraction))
                    violations.Add(
                        "extraction is not reachable from the spawn with every door closed — " +
                        "an unpowered site must still be finishable");

                foreach (var circuit in map.Circuits ?? System.Array.Empty<MapCircuit>())
                {
                    var at = new Vector3(circuit.SwitchX, 0f, circuit.SwitchZ);
                    if (!MapReachability.Reachable(map, doorsOpen: true, map.Spawn, at))
                        violations.Add(
                            $"circuit '{circuit.Id}' switch is unreachable even with every " +
                            "door open — its circuit is dead content");
                }
            }

            return violations;
        }

        static bool WellFormed(Aabb solid) =>
            solid.MinX < solid.MaxX && solid.MinZ < solid.MaxZ &&
            float.IsFinite(solid.MinX) && float.IsFinite(solid.MaxX) &&
            float.IsFinite(solid.MinZ) && float.IsFinite(solid.MaxZ);

        static bool InsideClamp(float x, float z) =>
            float.IsFinite(x) && float.IsFinite(z) &&
            System.MathF.Abs(x) <= SimConfig.PlayerLimit &&
            System.MathF.Abs(z) <= SimConfig.PlayerLimit;

        static bool InsideAny(List<Aabb> solids, Vector3 position)
        {
            foreach (var solid in solids)
                if (solid.OverlapsCircle(position, SimConfig.PlayerRadius)) return true;
            return false;
        }
    }
}
