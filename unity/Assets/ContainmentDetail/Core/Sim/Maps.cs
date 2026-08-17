using System.Collections.Generic;
using System.Numerics;

namespace ContainmentDetail.Core.Sim
{
    /// <summary>
    /// The compiled map registry. <see cref="Arena"/> is the deterministic
    /// physics fixture every systems test stands on — its fields literally
    /// reference the SimConfig constants rather than copying values, so the
    /// two cannot drift; a guard test welds them anyway.
    /// </summary>
    public static class Maps
    {
        public static readonly MapDefinition Arena = new MapDefinition
        {
            Id = "arena",
            Spawn = Vector3.Zero,
            ExtractionX = SimConfig.ExtractionX,
            ExtractionZ = SimConfig.ExtractionZ,
            ExtractionRadius = SimConfig.ExtractionRadius,
            AnomalySpawn = new Vector3(SimConfig.AnomalySpawnX, 0f, SimConfig.AnomalySpawnZ),
            CratePositions = new[]
            {
                new Vector3(3f, 0f, 2f),
                new Vector3(-4f, 0f, -3f),
                new Vector3(0f, 0f, 6f),
            },
            StaticSolids = System.Array.Empty<Aabb>(),
            Doors = new[]
            {
                new MapDoor
                {
                    Id = SimConfig.Door1Id,
                    Solid = SimConfig.Door1Solid,
                    CircuitId = SimConfig.Circuit1Id,
                    InitiallyOpen = false,
                },
            },
            Circuits = new[]
            {
                new MapCircuit
                {
                    Id = SimConfig.Circuit1Id,
                    SwitchX = SimConfig.Circuit1SwitchX,
                    SwitchZ = SimConfig.Circuit1SwitchZ,
                    InitiallyOn = false,
                },
            },
        };

        /// <summary>
        /// "plant-room-b1" — the graybox-draught incident site, from the map
        /// panel's verdict, coordinates verbatim. A loading dock (spawn and
        /// extraction), the dogleg stairwell that cannot be sealed, a 2.6m
        /// service corridor one floodlight's 40C contour seals exactly, the
        /// plant room the crew sealed (and the draught left anyway, through
        /// the vent gap — the designed unpowered long way round), the LP room
        /// whose one switch powers both doors, storage, and the north
        /// gallery. Walls stop people; only fences stop the draught.
        /// </summary>
        public static readonly MapDefinition PlantRoom = new MapDefinition
        {
            Id = "plant-room-b1",
            Spawn = new Vector3(7.5f, 0f, -7.5f),
            // Fully inside the movement clamp (9.5 + 2.0 = 11.5 < 11.65): a
            // disc no player can fully enter is a rule drawn wrong.
            ExtractionX = 9.5f,
            ExtractionZ = -9.5f,
            ExtractionRadius = 2.0f,
            AnomalySpawn = new Vector3(-10.5f, 0f, 6.5f),
            CratePositions = new[]
            {
                new Vector3(5f, 0f, -9f),
                new Vector3(6f, 0f, 7f),
                new Vector3(10f, 0f, 9f),
            },
            StaticSolids = new[]
            {
                // Corridor south wall, three runs; gaps are the stair exit
                // (x -11.5..-9.5) and the freight doorway (x 6.5..8.5).
                new Aabb(-12.0f, -2.2f, -11.5f, -1.8f),   // W1a
                new Aabb(-9.5f, -2.2f, 6.5f, -1.8f),      // W1b
                new Aabb(8.5f, -2.2f, 12.0f, -1.8f),      // W1c
                // The stairwell dogleg: enter from the dock, S-turn past the
                // baffle through the 1.3m channel, exit into the corridor.
                new Aabb(-8.2f, -7.0f, -7.8f, -2.0f),     // S1
                new Aabb(-12.0f, -7.2f, -10.0f, -6.8f),   // S2
                new Aabb(-12.0f, -4.7f, -9.5f, -4.3f),    // Baffle
                // Corridor north wall, four runs; gaps are the plant doorway
                // (x -5..-3), the LP archway (x 4..6) and the east leg
                // (x 9.5..11.5).
                new Aabb(-12.0f, 0.8f, -5.0f, 1.2f),      // W2a
                new Aabb(-3.0f, 0.8f, 4.0f, 1.2f),        // W2b
                new Aabb(6.0f, 0.8f, 9.5f, 1.2f),         // W2c
                new Aabb(11.5f, 0.8f, 12.0f, 1.2f),       // W2d
                // Plant room east wall, and its north wall with the vent gap
                // (x -2..-0.2, always open — the draught's historical escape
                // route, and the crew's unpowered long way in).
                new Aabb(-0.2f, 1.0f, 0.2f, 8.0f),        // W3
                new Aabb(-12.0f, 7.8f, -2.0f, 8.2f),      // W4
                // LP/generator room.
                new Aabb(7.8f, 1.0f, 8.2f, 5.0f),         // W5
                new Aabb(4.0f, 4.8f, 8.0f, 5.2f),         // W6
                new Aabb(3.8f, 1.0f, 4.2f, 5.0f),         // W7
                // Gallery/storage divider; doorway z 9.5..11.5.
                new Aabb(3.8f, 5.0f, 4.2f, 9.5f),         // W8a
                new Aabb(3.8f, 11.5f, 4.2f, 12.0f),       // W8b
                // Props: the cold boiler (the frost-boundary evidence anchor),
                // a gallery pillar, a storage shelf, two dock pallets.
                new Aabb(-9.5f, 3.75f, -6.5f, 6.25f),     // Boiler
                new Aabb(-6.4f, 9.6f, -5.6f, 10.4f),      // Pillar
                new Aabb(7.0f, 7.7f, 11.0f, 8.3f),        // Shelf
                new Aabb(0.5f, -11.1f, 3.5f, -9.9f),      // Pallet1
                new Aabb(-3.75f, -9.75f, -2.25f, -8.25f), // Pallet2
            },
            Doors = new[]
            {
                // The crew sealed the plant room; unpowered means stuck, not
                // locked. The freight door is the carry-out shortcut power
                // opens — the restore-utilities beat pre-authoring the route.
                new MapDoor
                {
                    Id = "door-plant-main",
                    Solid = new Aabb(-5.0f, 0.8f, -3.0f, 1.2f),
                    CircuitId = "circuit-basement",
                    InitiallyOpen = false,
                },
                new MapDoor
                {
                    Id = "door-freight",
                    Solid = new Aabb(6.5f, -2.2f, 8.5f, -1.8f),
                    CircuitId = "circuit-basement",
                    InitiallyOpen = false,
                },
            },
            Circuits = new[]
            {
                new MapCircuit
                {
                    Id = "circuit-basement",
                    SwitchX = 6.5f,
                    SwitchZ = 4.2f,
                    InitiallyOn = false,
                },
            },
        };

        static readonly MapDefinition[] BuiltIns = { Arena, PlantRoom };
        static readonly List<MapDefinition> Registered = new List<MapDefinition>(BuiltIns);

        public static IReadOnlyList<MapDefinition> All => Registered;

        /// <summary>The map for a session id, or null — an unknown id is refused, never guessed.</summary>
        public static MapDefinition ById(string id)
        {
            for (int i = 0; i < Registered.Count; i++)
                if (Registered[i].Id == id) return Registered[i];
            return null;
        }

        /// <summary>
        /// Installs a content map (the ItemCatalog pattern, applied to
        /// geometry). Built-ins are code and cannot be replaced by a file —
        /// the arena is the test fixture and the plant room is the committed
        /// scenes' session map, and a JSON quietly shadowing either would be
        /// every determinism guarantee resting on a file nobody versions
        /// against the binary. Re-registering a CONTENT id replaces it, so
        /// authoring can reload.
        /// </summary>
        public static void Register(MapDefinition map)
        {
            if (map == null || string.IsNullOrEmpty(map.Id))
                throw new System.ArgumentException("a map needs an id to register");

            foreach (var builtIn in BuiltIns)
                if (builtIn.Id == map.Id)
                    throw new System.InvalidOperationException(
                        $"map id '{map.Id}' is compiled-in and cannot be replaced by content");

            for (int i = 0; i < Registered.Count; i++)
                if (Registered[i].Id == map.Id)
                {
                    Registered[i] = map;
                    return;
                }

            Registered.Add(map);
        }

        /// <summary>Drops every content map. Tests use this like ItemCatalog.ResetToBuiltIns.</summary>
        public static void ResetToBuiltIns()
        {
            Registered.Clear();
            Registered.AddRange(BuiltIns);
        }
    }
}
