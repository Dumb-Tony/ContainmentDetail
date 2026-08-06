using System.Collections.Generic;
using System.Numerics;

namespace ContainmentDetail.Core.Sim
{
    /// <summary>A door as map data: an obstacle, its circuit, and how it starts.</summary>
    public sealed class MapDoor
    {
        public string Id;
        public Aabb Solid;
        public string CircuitId;
        public bool InitiallyOpen;
    }

    /// <summary>A circuit as map data: one switch somewhere, and how it starts.</summary>
    public sealed class MapCircuit
    {
        public string Id;
        public float SwitchX;
        public float SwitchZ;
        public bool InitiallyOn;
    }

    /// <summary>
    /// A map: everything the simulation needs to seed a world, as immutable
    /// plain data compiled into Core. Deliberately NOT authored JSON yet —
    /// map geometry fails as bad connectivity, not bad values, and the right
    /// guard for connectivity is deterministic reachability tests, which
    /// Core.Tests can run against compiled data and a Runtime parser cannot.
    /// The shape is exactly what a future parser would fill; the revisit
    /// trigger is the second map, or the first non-programmer author.
    ///
    /// Geometry never crosses the wire: both ends compile this assembly, so
    /// a session carries only a map ID, and prediction-exactness holds by
    /// construction (the design-panel ruling).
    /// </summary>
    public sealed class MapDefinition
    {
        public string Id;

        /// <summary>Where players manifest. One spawn point, this slice.</summary>
        public Vector3 Spawn;

        public float ExtractionX;
        public float ExtractionZ;
        public float ExtractionRadius;

        /// <summary>Where a loaded anomaly manifests. Map data, never anomaly data.</summary>
        public Vector3 AnomalySpawn;

        /// <summary>Seeded as crate-1..N, in order.</summary>
        public IReadOnlyList<Vector3> CratePositions;

        /// <summary>
        /// Walls and props. Written once as the solids-list prefix; doors
        /// append behind it when closed. Players collide; the anomaly does
        /// not — fence-only containment is load-bearing.
        /// </summary>
        public IReadOnlyList<Aabb> StaticSolids;

        public IReadOnlyList<MapDoor> Doors;
        public IReadOnlyList<MapCircuit> Circuits;

        public Aabb DoorSolidFor(string doorId)
        {
            for (int i = 0; i < Doors.Count; i++)
                if (Doors[i].Id == doorId) return Doors[i].Solid;
            return default;
        }

        public bool SwitchPositionFor(string circuitId, out float x, out float z)
        {
            for (int i = 0; i < Circuits.Count; i++)
            {
                if (Circuits[i].Id != circuitId) continue;
                x = Circuits[i].SwitchX;
                z = Circuits[i].SwitchZ;
                return true;
            }
            x = 0f;
            z = 0f;
            return false;
        }

        public bool InExtractionZone(Vector3 position)
        {
            float dx = position.X - ExtractionX;
            float dz = position.Z - ExtractionZ;
            return dx * dx + dz * dz <= ExtractionRadius * ExtractionRadius;
        }
    }
}
