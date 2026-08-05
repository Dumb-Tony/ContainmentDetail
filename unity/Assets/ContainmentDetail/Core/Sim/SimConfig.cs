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
    }
}
