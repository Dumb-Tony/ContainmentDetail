using System.Collections.Generic;
using ContainmentDetail.Core.Anomaly;
using ContainmentDetail.Core.Items;

namespace ContainmentDetail.Core.Sim
{
    /// <summary>GDD 9.4 bands. Stepwise, like every quantized law here.</summary>
    public enum StressBand : byte
    {
        Calm,
        Elevated,
        High,
    }

    /// <summary>
    /// GDD 9.4: "a restrained feedback system, not a morality or sanity
    /// meter." Sources are the GDD's own list, hooked to systems that
    /// actually exist: DARKNESS (the site is unpowered — active while every
    /// circuit is off, locally suppressed within a deployed floodlight's
    /// light), ISOLATION (no teammate in range; squads only — solo play is
    /// not punished for a squad it does not have), unstabilized INJURY,
    /// EXPOSURE (an aware or hunting anomaly inside the body-tell range),
    /// and a SPIKE per landed contact. Relief is the GDD's list too: calm
    /// recovery, doubled by regrouping or the extraction ring's safety;
    /// restoring power kills darkness; treatment relieves the treated.
    ///
    /// Restraint, enforced by absence: stress never slows movement (it is
    /// not a second injury system), never fabricates or degrades evidence
    /// (the GDD forbids it without a clear indicator, and the graybox does
    /// none), and has exactly ONE mechanical effect — a HIGH-band medic's
    /// kneel runs half again as long ("reduced fine motor steadiness").
    /// Breathing audio, delayed callouts and peripheral presentation are
    /// presentation-layer sockets; there is no audio system to hang them on
    /// yet, and saying so beats faking them.
    ///
    /// Two GDD 9.4 clauses are OPEN SOCKETS, not covered: "anomalous
    /// effects" as a source beyond direct exposure (no authored anomaly has
    /// one yet — a future capability can call <see cref="Spike"/> or add a
    /// rate), and "anomaly-specific countermeasures" as bespoke relief
    /// (today containment or banking ends the exposure source, which is the
    /// implicit version; a dedicated hook waits for content that needs it).
    /// </summary>
    public static class StressSystem
    {
        public static StressBand BandOf(byte pct) =>
            pct >= SimConfig.StressHighPct ? StressBand.High
            : pct >= SimConfig.StressElevatedPct ? StressBand.Elevated
            : StressBand.Calm;

        /// <summary>Band word for HUD and tablet lines. Lowercase; presentation decorates.</summary>
        public static string BandWord(byte pct) => BandOf(pct) switch
        {
            StressBand.High => "high",
            StressBand.Elevated => "elevated",
            _ => "calm",
        };

        /// <summary>
        /// The kneel duration for this medic, by band at channel start
        /// (GDD 9.4 "reduced fine motor steadiness" as mechanism).
        /// </summary>
        public static int TreatChannelTicksFor(PlayerState medic) =>
            BandOf(medic.StressPct) == StressBand.High
                ? SimConfig.ShakenTreatChannelTicks
                : SimConfig.TreatChannelTicks;

        /// <summary>Seed a player's stress. Authoring, tests, future difficulty presets.</summary>
        public static void Seed(PlayerState player, byte pct)
        {
            player.StressAccumulator = pct;
            player.StressPct = pct;
        }

        /// <summary>Instant relief, floored at zero. Treatment completion calls this.</summary>
        public static void Relieve(PlayerState player, float amount)
        {
            player.StressAccumulator -= amount;
            if (player.StressAccumulator < 0f) player.StressAccumulator = 0f;
            player.StressPct = (byte)(player.StressAccumulator + 0.5f);
        }

        /// <summary>
        /// The landed-contact spike, called by HealthSystem where contacts
        /// actually land — after its downed-victim skip, so a camped body
        /// never accrues terror, and the contact that DOWNS a victim still
        /// counts: they go down scared, and wake that way.
        /// </summary>
        public static void Spike(PlayerState player)
        {
            player.StressAccumulator += SimConfig.StressContactSpike;
            if (player.StressAccumulator > 100f) player.StressAccumulator = 100f;
            player.StressPct = (byte)(player.StressAccumulator + 0.5f);
        }

        /// <summary>
        /// One tick for every standing player. Contact spikes live in
        /// <see cref="HealthSystem.ApplyContacts"/>, where contacts land —
        /// that placement is what lets the contact that DOWNS a victim
        /// still spike (this loop skips the downed, and the review caught
        /// the spike silently dying with them).
        /// </summary>
        public static void Step(
            Dictionary<string, PlayerState> players,
            AnomalySystem anomaly,
            List<CircuitState> circuits,
            Dictionary<string, DeployedItemState> deployed,
            MapDefinition map,
            bool hadSquad)
        {
            bool anyPower = false;
            foreach (var circuit in circuits)
                if (circuit.On) { anyPower = true; break; }

            foreach (var pair in players)
            {
                var player = pair.Value;

                // Downed is frozen: the operative has larger problems, and a
                // revive should not stand them up into a maxed meter they
                // accrued while helpless.
                if (player.LifeState == PlayerLifeState.Downed) continue;

                float rate = 0f;
                bool pushed = false;

                if (!anyPower && !InFloodlightGlow(player, deployed))
                {
                    rate += SimConfig.StressDarknessPerSecond;
                    pushed = true;
                }

                // Sticky: a mission that EVER had a squad keeps the source —
                // the live count would read the last teammate extracting (or
                // disconnecting) as relief, shutting isolation off at the
                // moment of maximum abandonment. A mission that started solo
                // never grows the source; solo play is still not punished
                // for a squad it never had.
                if (hadSquad && !TeammateWithin(
                        player, players, SimConfig.StressIsolationRadius))
                {
                    rate += SimConfig.StressIsolationPerSecond;
                    pushed = true;
                }

                if (HealthSystem.HasUnstabilized(player))
                {
                    rate += SimConfig.StressInjuryPerSecond;
                    pushed = true;
                }

                if (ExposureActive(player, anomaly))
                {
                    rate += SimConfig.StressExposurePerSecond;
                    pushed = true;
                }

                if (pushed)
                {
                    player.StressAccumulator += rate * SimConfig.TickSeconds;
                }
                else
                {
                    float recover = SimConfig.StressRecoverPerSecond;
                    if (map.InExtractionZone(player.Position) ||
                        TeammateWithin(player, players, SimConfig.StressRegroupRadius))
                        recover *= SimConfig.StressSafeRecoverMultiplier;
                    player.StressAccumulator -= recover * SimConfig.TickSeconds;
                }

                if (player.StressAccumulator > 100f) player.StressAccumulator = 100f;
                if (player.StressAccumulator < 0f) player.StressAccumulator = 0f;
                player.StressPct = (byte)(player.StressAccumulator + 0.5f);
            }
        }

        /// <summary>
        /// Company means a CONSCIOUS teammate: a downed body suppresses
        /// nothing and doubles nothing — an inert casualty is not a group
        /// re-forming, and the slice's own downed semantics (the meter
        /// freezes because "the operative has larger problems") say a body
        /// is not participating in anyone's calm.
        /// </summary>
        static bool TeammateWithin(
            PlayerState player, Dictionary<string, PlayerState> players, float radius)
        {
            foreach (var pair in players)
            {
                if (pair.Key == player.Id) continue;
                if (pair.Value.LifeState == PlayerLifeState.Downed) continue;
                if (Movement.DistanceXZ(player.Position, pair.Value.Position) <= radius)
                    return true;
            }
            return false;
        }

        static bool InFloodlightGlow(
            PlayerState player, Dictionary<string, DeployedItemState> deployed)
        {
            foreach (var item in deployed.Values)
            {
                if (item.DefinitionId != ItemCatalog.FloodlightTripod) continue;
                if (Movement.DistanceXZ(player.Position, item.Position) <=
                    SimConfig.StressFloodlightLightRadius)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// The same fact the replicated body-tell states: an aware or
        /// hunting anomaly inside the proximity range. Same constants, so
        /// what the player FEELS (breath fogs, stress climbs) and what the
        /// wire tells them agree by construction.
        /// </summary>
        static bool ExposureActive(PlayerState player, AnomalySystem anomaly)
        {
            if (anomaly == null) return false;
            var kind = anomaly.State.Kind;
            if (kind != AnomalyStateKind.Active && kind != AnomalyStateKind.Hunting)
                return false;
            return Movement.DistanceXZ(player.Position, anomaly.State.Position) <=
                   SimConfig.HazardProximityRangeMetres;
        }
    }
}
