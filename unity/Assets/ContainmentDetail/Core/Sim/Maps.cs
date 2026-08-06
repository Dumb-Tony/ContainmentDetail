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

        static readonly MapDefinition[] Registry = { Arena };

        public static IReadOnlyList<MapDefinition> All => Registry;

        /// <summary>The map for a session id, or null — an unknown id is refused, never guessed.</summary>
        public static MapDefinition ById(string id)
        {
            for (int i = 0; i < Registry.Length; i++)
                if (Registry[i].Id == id) return Registry[i];
            return null;
        }
    }
}
