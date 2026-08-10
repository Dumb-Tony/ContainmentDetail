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

        /// <summary>
        /// Half-angle of the facing cone the proximity verbs prefer targets
        /// inside (see <see cref="Aim"/>). Wide on purpose: this is
        /// disambiguation between things already in reach, not marksmanship —
        /// at 60° a player roughly looking at a thing has named it, and
        /// anything behind the shoulder line has not.
        /// </summary>
        public const float AimConeHalfAngleDegrees = 60f;

        /// <summary>Cos of the half-angle; the comparison the hot path uses.</summary>
        public static readonly float AimConeCos =
            (float)System.Math.Cos(AimConeHalfAngleDegrees * System.Math.PI / 180.0);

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

        /// <summary>
        /// The injury speed law (GDD 9.3). Percentages of PlayerSpeed,
        /// quantized as bytes. THE ESCAPABILITY INVARIANT: while no downed
        /// state exists (GDD 9.5 is a later slice), every reachable severity
        /// must leave a player faster than the drawn anomaly's 2.0 m/s — a
        /// locked-on solo operative slower than the hunter would be farmed
        /// every cooldown forever with no failure state to resolve it.
        /// Critical 50% of 4.2 = 2.10 m/s: knife-edge above the hunter, and
        /// a content-vs-config test fails the build if either number drifts.
        /// </summary>
        public const int HealthyPct = 100;
        public const int MobilityMinorPct = 85;
        public const int MobilitySeriousPct = 70;
        public const int MobilityCriticalPct = 50;

        /// <summary>Stabilizing lifts a mobility tier this much. Better, never whole.</summary>
        public const int StabilizeRecoverPct = 15;

        /// <summary>
        /// Carrying a mission object in hands slows the carrier (GDD 9.2:
        /// "bulky items affect movement"). Min-combined with the injury law,
        /// never multiplied — worst wins, same as conditions. 75% = 3.15 m/s
        /// keeps a healthy carrier comfortably above the drawn anomaly, and
        /// the escapability floor stays MobilityCriticalPct because min never
        /// goes below its worst term.
        /// </summary>
        public const int CarrySpeedPct = 75;

        /// <summary>
        /// Dragging a downed teammate (GDD 9.5: "teammates can stabilize,
        /// drag, or extract them"). Heavier than a crate, so slower than the
        /// carry law — but 55% = 2.31 m/s stays above the drawn anomaly's
        /// 2.0, because a rescue that cannot outrun the thing that caused it
        /// is not a mechanic, it is a trap. Min-combined like every other
        /// speed term.
        /// </summary>
        public const int DragSpeedPct = 55;

        /// <summary>How far behind the dragger the dragged body trails.</summary>
        public const float DragOffset = 0.7f;

        /// <summary>Treatment channel: three seconds of kneeling, tick-counted (GDD 20.4).</summary>
        public const int TreatChannelTicks = 90;

        /* ---------------------------------------------------------------- *
         * Stress (GDD 9.4) — a restrained feedback system, not a sanity
         * meter. Rates are per SECOND of simulated time (multiplied by
         * TickSeconds at the accumulator). The honest arithmetic, since a
         * comment once rounded it flattering: darkness alone (0.4/s)
         * reaches Elevated (40) at 100s and the 100 ceiling at 250s;
         * isolation alone at ~167s; injury alone at 125s. No lone source is
         * capped short of the ceiling — the clamp is the only cap — but the
         * restore-utilities beat killing darkness inside the first two
         * minutes is what keeps a competent squad off it.
         * ---------------------------------------------------------------- */

        /// <summary>No teammate within this range is isolation (squads only).</summary>
        public const float StressIsolationRadius = 12f;

        /// <summary>A teammate this close doubles recovery — regrouping (GDD 9.4).</summary>
        public const float StressRegroupRadius = 6f;

        /// <summary>A deployed floodlight lights this far: local darkness relief.</summary>
        public const float StressFloodlightLightRadius = 5f;

        public const float StressDarknessPerSecond = 0.4f;
        public const float StressIsolationPerSecond = 0.6f;
        public const float StressInjuryPerSecond = 0.8f;
        public const float StressExposurePerSecond = 1.5f;

        /// <summary>A landed contact is terrifying: instant, once per contact record.</summary>
        public const float StressContactSpike = 25f;

        /// <summary>Recovery per second when no source is pushing.</summary>
        public const float StressRecoverPerSecond = 1.2f;

        /// <summary>Regrouped or in the extraction ring: recovery runs at double.</summary>
        public const float StressSafeRecoverMultiplier = 2f;

        /// <summary>Being treated is being cared for: instant relief on kneel completion.</summary>
        public const float StressTreatRelief = 20f;

        /// <summary>Band thresholds: below Elevated is calm.</summary>
        public const byte StressElevatedPct = 40;
        public const byte StressHighPct = 70;

        /// <summary>
        /// The one mechanical effect (GDD 9.4 "reduced fine motor
        /// steadiness"): a HIGH-band medic's kneel channel runs half again
        /// as long. Stepwise by band, like every replicated law — no ramps.
        /// </summary>
        public const int ShakenTreatChannelTicks = 135;

        /// <summary>Move intent above this cancels a treatment channel.</summary>
        public const float TreatStillnessDeadzone = 0.1f;

        /// <summary>
        /// Range of the coarse replicated body-tell (breath fogs, cold bites)
        /// near an aware or hunting anomaly. Directionless and 3-banded so it
        /// keeps contact fair when thermal coverage lapses without ever
        /// replacing the imager.
        /// </summary>
        public const float HazardProximityRangeMetres = 4f;

        /// <summary>Incident pressure per landed contact; more when the victim is already at the clamp.</summary>
        public const int ContactPressureDelta = 2;
        public const int ClampedContactPressureDelta = 3;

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
