namespace ContainmentDetail.Core.Sim
{
    /// <summary>
    /// Simulation constants, shared by the server tick and client prediction.
    ///
    /// One copy, for the same reason the TypeScript prototype kept one: if the
    /// two ends disagree about speed or bounds, every step produces a
    /// correction and prediction is worse than useless — it looks like a
    /// network fault while being a code duplication fault.
    /// </summary>
    public static class SimConfig
    {
        /// <summary>Fixed server simulation tick (GDD 20.4).</summary>
        public const int TickHz = 30;

        public const float TickSeconds = 1f / TickHz;

        /// <summary>Square arena, metres from centre to edge.</summary>
        public const float WorldHalfExtent = 12f;

        public const float PlayerSpeed = 4.2f;
        public const float PlayerRadius = 0.35f;

        /// <summary>How close a player must be to grab a crate. Server-validated.</summary>
        public const float InteractRange = 1.8f;

        /// <summary>How far in front of the carrier a held crate sits.</summary>
        public const float CarryOffset = 0.9f;

        /// <summary>Players are held one radius clear of the arena wall.</summary>
        public const float PlayerLimit = WorldHalfExtent - PlayerRadius;

        /// <summary>
        /// Roughly a third of a second of banked movement at 30 Hz. Deep enough
        /// to ride out ordinary jitter, shallow enough that a client cannot
        /// save up a burst by going quiet and then flooding.
        /// </summary>
        public const int MaxQueuedInputs = 10;

        /// <summary>
        /// Extraction zone: a circle in the arena's south-west corner. Placed
        /// away from the spawn and the crates so extracting is a deliberate
        /// walk, not something that happens by standing around.
        /// </summary>
        public const float ExtractionX = -9f;
        public const float ExtractionZ = -9f;
        public const float ExtractionRadius = 2.5f;

        /// <summary>
        /// The first infrastructure (GDD 14.5): one door on one powered
        /// circuit, in the north-east corner away from every other system's
        /// geometry. Definitions are static config, not wire data — clients
        /// rebuild collision from (id, open) plus this, so geometry never
        /// crosses the network.
        /// </summary>
        public const string Door1Id = "door-1";
        public static readonly Aabb Door1Solid = Aabb.Centred(8.5f, 8f, 1.5f, 0.4f);

        public const string Circuit1Id = "circuit-1";
        public const float Circuit1SwitchX = 6f;
        public const float Circuit1SwitchZ = 8f;

        public static Aabb DoorSolidFor(string doorId) =>
            doorId == Door1Id ? Door1Solid : default;

        /// <summary>
        /// The heat model. Players are warm; floodlights are hot; only
        /// floodlights clear the 40C gradient an anomaly refuses to cross —
        /// 37 &lt; 40 is a rule, not a tuning accident, or a wall of bodies
        /// would replace the fence as the containment procedure.
        /// </summary>
        public const float AmbientC = 10f;
        public const float BodyHeatC = 37f;
        public const float BodyHeatCoreRadius = 0.3f;
        public const float BodyHeatFalloffRadius = 1.5f;
        public const float FloodlightCoreRadius = 1.0f;
        public const float FloodlightFalloffRadius = 3.0f;

        /// <summary>How close a thermal-imager carrier must be for the anomaly to be on thermal.</summary>
        public const float ThermalRangeMetres = 15f;

        /// <summary>
        /// Where a loaded anomaly manifests. Map data, not anomaly data — the
        /// definition must never know the map. North-west, more than the
        /// 12m wake radius from the spawn at the origin.
        /// </summary>
        public const float AnomalySpawnX = -9f;
        public const float AnomalySpawnZ = 9f;

        public static bool SwitchPositionFor(string circuitId, out float x, out float z)
        {
            if (circuitId == Circuit1Id)
            {
                x = Circuit1SwitchX;
                z = Circuit1SwitchZ;
                return true;
            }
            x = 0f;
            z = 0f;
            return false;
        }
    }
}
