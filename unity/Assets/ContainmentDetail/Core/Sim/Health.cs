using System.Collections.Generic;
using ContainmentDetail.Core.Anomaly;
using ContainmentDetail.Core.Evidence;

namespace ContainmentDetail.Core.Sim
{
    /// <summary>
    /// GDD 9.3's condition list, verbatim and in order. All six are legal,
    /// serializable data from day one; only MobilityInjury and Exposure have
    /// systems behind them this slice. A future anomaly that cuts or bleeds
    /// authors the same vocabulary with zero schema change.
    /// </summary>
    public enum ConditionKind : byte
    {
        PhysicalTrauma = 0,
        Bleeding = 1,
        MobilityInjury = 2,
        Exposure = 3,
        CognitiveStress = 4,
        AnomalySpecific = 5,
    }

    public enum ConditionSeverity : byte
    {
        None = 0,
        Minor = 1,
        Serious = 2,
        Critical = 3,
    }

    /// <summary>
    /// GDD 9.5's downed state — the socket the injury verdict reserved, now
    /// occupied. Downed is not death: the operative is present, communicable,
    /// and revivable by a teammate's kneel. Missing and Dead wait for the
    /// systems that can do them justice.
    /// </summary>
    public enum PlayerLifeState : byte
    {
        Active = 0,
        Downed = 1,
    }

    /// <summary>
    /// One injury on one player. SourceId ("graybox-draught:chill-contact")
    /// is SERVER-PRIVATE provenance — it never crosses the wire, for the same
    /// reason AnomalySnap withholds the definition id: a memory-reading
    /// client must not learn what hurt it from a struct.
    /// </summary>
    public sealed class ConditionState
    {
        public ConditionKind Kind;
        public ConditionSeverity Severity;

        /// <summary>Server-private provenance. Never replicated.</summary>
        public string SourceId;

        public int AppliedTick;

        /// <summary>
        /// Treatment stabilizes rather than erases (GDD 9.3): a stabilized
        /// condition recovers partial function and persists to the debrief.
        /// </summary>
        public bool Stabilized;

        public ConditionState Copy() => new ConditionState
        {
            Kind = Kind,
            Severity = Severity,
            SourceId = SourceId,
            AppliedTick = AppliedTick,
            Stabilized = Stabilized,
        };
    }

    /// <summary>
    /// Applies anomaly contacts to players and keeps the one replicated law
    /// of motion — <see cref="PlayerState.MoveSpeedPct"/> — true to the
    /// conditions that produced it. Quantized at the source: the byte the
    /// server computes is the byte prediction replays, so no float-vs-wire
    /// divergence can exist anywhere.
    /// </summary>
    public static class HealthSystem
    {
        /// <summary>
        /// One contact, applied. First qualifying contact applies the
        /// authored severity; a repeat with a compounding capability worsens
        /// one step and clears Stabilized (survivable once is once — treated
        /// or not, the mission's count stands); at Critical it only refreshes
        /// the tick. Pressure rises more for a clamped hit — the squad that
        /// keeps getting caught is the incident going wrong.
        /// </summary>
        public static void ApplyContacts(
            int tick,
            IReadOnlyList<AnomalyContact> contacts,
            AnomalyDefinition definition,
            string anomalyInstanceId,
            IReadOnlyDictionary<string, PlayerState> players,
            EvidenceLedger evidence,
            IncidentPressure pressure)
        {
            for (int i = 0; i < contacts.Count; i++)
            {
                var contact = contacts[i];
                if (!players.TryGetValue(contact.PlayerId, out var player)) continue;

                // A downed body cannot get worse — Downed IS the floor. This
                // is also a resource bound: an anomaly camped on a body would
                // otherwise append ledger records and pump pressure every
                // cooldown, forever, into a full-ledger broadcast. The loader
                // refuses exactly this fires-forever shape when authored;
                // the runtime must not simulate it either.
                if (player.LifeState == PlayerLifeState.Downed) continue;

                var capability = CapabilityFor(definition, contact.CapabilityId);
                if (capability == null) continue;

                string sourceId = $"{definition.Id}:{capability.Id}";
                bool anyWorsened = false;

                foreach (var application in capability.Applies)
                {
                    var existing = Find(player, application.Kind, sourceId);
                    if (existing == null)
                    {
                        player.Conditions.Add(new ConditionState
                        {
                            Kind = application.Kind,
                            Severity = application.Severity,
                            SourceId = sourceId,
                            AppliedTick = tick,
                            Stabilized = false,
                        });
                        anyWorsened = true;
                    }
                    else if (capability.Compounding && existing.Severity < ConditionSeverity.Critical)
                    {
                        existing.Severity += 1;
                        existing.Stabilized = false;
                        existing.AppliedTick = tick;
                        anyWorsened = true;
                    }
                    else
                    {
                        // Already at the clamp (or non-compounding): the
                        // mission remembers it happened, nothing deepens.
                        existing.AppliedTick = tick;
                    }

                    // One record per application: the body is the instrument,
                    // and it reports its own state, not who touched it — the
                    // anomaly's identity lives in provenance, server-side.
                    evidence.Append(
                        new ObservationDraft(
                            ObservationKind.InjurySustained,
                            EvidenceType.Biological,
                            EvidenceDimension.Capability,
                            Reliability.Confirmed,
                            IntegrityStatus.Intact,
                            SourceKind.Instrument,
                            player.Id,
                            "injury",
                            player.Position,
                            0),
                        new ObservationProvenance(anomalyInstanceId, capability.Id),
                        tick);
                }

                // The third-contact rung: a compounding capability landing on
                // a victim it can no longer worsen downs them. The injury
                // verdict pinned this exact transition when it ruled Downed
                // out of that slice — the clamp was always where 9.5 attaches.
                if (capability.Compounding && !anyWorsened)
                    player.LifeState = PlayerLifeState.Downed;

                pressure.Add(anyWorsened
                    ? SimConfig.ContactPressureDelta
                    : SimConfig.ClampedContactPressureDelta);

                Recompute(player);

                // The spike lives where contacts LAND, not in the stress
                // tick: the downed-victim skip above already bounds it (a
                // body being camped never accrues terror), and the contact
                // that DOWNS a victim still spikes — they go down scared,
                // and wake that way. The review caught the spike loop in
                // StressSystem running after its own downed skip, silently
                // losing exactly the downing contact.
                StressSystem.Spike(player);
            }
        }

        /// <summary>
        /// The severity-to-speed law. Worst wins — min, never multiplicative,
        /// so two Serious injuries are not worse than one Critical. A
        /// stabilized condition recovers a flat step, capped at healthy:
        /// better, never whole, never faster. Carrying a mission object is
        /// one more min-term (GDD 9.2), dragging a downed teammate another
        /// (GDD 9.5) — which is why every place that flips
        /// <see cref="PlayerState.Carrying"/> or
        /// <see cref="PlayerState.Dragging"/> must call this.
        /// </summary>
        public static void Recompute(PlayerState player)
        {
            // Downed is absolute: the operative is on the floor. Zero is what
            // makes the state prediction-free — the client predicts movement
            // for their inputs and the speed law makes every one a no-op,
            // identically on both ends.
            if (player.LifeState == PlayerLifeState.Downed)
            {
                player.MoveSpeedPct = 0;
                return;
            }

            int pct = SimConfig.HealthyPct;
            if (player.Carrying != null) pct = SimConfig.CarrySpeedPct;
            if (player.Dragging != null && SimConfig.DragSpeedPct < pct)
                pct = SimConfig.DragSpeedPct;
            foreach (var condition in player.Conditions)
            {
                if (condition.Kind != ConditionKind.MobilityInjury) continue;

                int basePct = condition.Severity switch
                {
                    ConditionSeverity.Minor => SimConfig.MobilityMinorPct,
                    ConditionSeverity.Serious => SimConfig.MobilitySeriousPct,
                    ConditionSeverity.Critical => SimConfig.MobilityCriticalPct,
                    _ => SimConfig.HealthyPct,
                };

                if (condition.Stabilized) basePct += SimConfig.StabilizeRecoverPct;
                if (basePct > SimConfig.HealthyPct) basePct = SimConfig.HealthyPct;
                if (basePct < pct) pct = basePct;
            }

            player.MoveSpeedPct = (byte)pct;
        }

        /// <summary>
        /// Treatment completion: every condition stabilizes, none is removed.
        /// GDD 9.3's "stabilizes rather than erases" as mechanism — the
        /// injuries ride to extraction and the debrief reads them.
        /// </summary>
        public static void StabilizeAll(PlayerState player)
        {
            foreach (var condition in player.Conditions) condition.Stabilized = true;
            Recompute(player);
        }

        /// <summary>
        /// A completed kneel over a downed operative stands them back up —
        /// stabilized, never whole: every condition persists at its severity
        /// and the speed law lands wherever the stabilized tiers put it.
        /// Idempotent on the already-standing.
        /// </summary>
        public static void Revive(PlayerState player)
        {
            player.LifeState = PlayerLifeState.Active;
            StabilizeAll(player);
        }

        public static bool HasUnstabilized(PlayerState player)
        {
            foreach (var condition in player.Conditions)
                if (!condition.Stabilized) return true;
            return false;
        }

        static ConditionState Find(PlayerState player, ConditionKind kind, string sourceId)
        {
            foreach (var condition in player.Conditions)
                if (condition.Kind == kind && condition.SourceId == sourceId) return condition;
            return null;
        }

        static AnomalyCapabilityDef CapabilityFor(AnomalyDefinition definition, string capabilityId)
        {
            for (int i = 0; i < definition.Capabilities.Count; i++)
                if (definition.Capabilities[i].Id == capabilityId) return definition.Capabilities[i];
            return null;
        }
    }
}
