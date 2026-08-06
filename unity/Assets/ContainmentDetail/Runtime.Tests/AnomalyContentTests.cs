using System;
using System.IO;
using System.Linq;
using ContainmentDetail.Core.Anomaly;
using ContainmentDetail.Runtime.Content;
using NUnit.Framework;
using UnityEngine;

namespace ContainmentDetail.Runtime.Tests
{
    /// <summary>
    /// The anomaly content pipeline. The keystone here is parity: the Core
    /// runtime tests drive a hand-built definition whose windows, speeds and
    /// senses must be exactly what the authored JSON loads to — otherwise the
    /// fourteen keystone tests are proving a definition nobody ships.
    /// </summary>
    [TestFixture]
    public class AnomalyContentTests
    {
        static string RepoContentPath =>
            Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "..", "content", "anomalies", "graybox-draught.json"));

        /// <summary>A minimal valid two-state document the refusal tests mutate.</summary>
        static string Minimal(
            string states = null, string triggers = null, string id = "test-wisp",
            string capabilities = null)
        {
            states ??= @"[
                { ""id"": ""latent"", ""kind"": ""latent"" },
                { ""id"": ""aware"", ""kind"": ""active"", ""speedMps"": 1.0 } ]";
            triggers ??= @"[
                { ""id"": ""wake"", ""from"": ""latent"", ""to"": ""aware"",
                  ""when"": { ""sense"": ""heat-within"", ""radiusMetres"": 10, ""sustainSeconds"": 2 },
                  ""pressureDelta"": 1 } ]";
            string capabilitiesSection = capabilities == null
                ? string.Empty
                : $@", ""capabilities"": {capabilities}";
            return $@"{{ ""id"": ""{id}"", ""contentRevision"": ""test"",
                        ""states"": {states}, ""triggers"": {triggers}{capabilitiesSection} }}";
        }

        [Test]
        public void TheGrayboxDraughtLoadsToTheDefinitionTheCoreTestsProve()
        {
            // These numbers exist in three places on purpose-with-a-caveat:
            // the JSON, these literals, and Core.Tests' Draught() builder
            // (AnomalyRuntimeTests.cs), which cannot reference content because
            // Core never parses. This test welds JSON to literals; the weld to
            // Draught() is the reciprocal comments on both builders — change
            // any copy, change all three.
            var definition = AnomalyContent.Parse(File.ReadAllText(RepoContentPath));

            Assert.That(definition.Id, Is.EqualTo("graybox-draught"));
            Assert.That(definition.GradientBlockC, Is.EqualTo(40f),
                "derived from the path-blocked-by-gradient trigger");

            Assert.That(definition.States.Select(s => s.Id),
                Is.EqualTo(new[] { "latent", "aware", "drawn", "banked", "contained" }),
                "authored order, and states[0] is where it manifests");
            Assert.That(definition.States.Select(s => s.SpeedMps),
                Is.EqualTo(new[] { 0f, 1.0f, 2.0f, 0f, 0f }));
            Assert.That(definition.States[3].Kind, Is.EqualTo(AnomalyStateKind.Vulnerable));
            Assert.That(definition.States[4].Kind, Is.EqualTo(AnomalyStateKind.Contained));

            // The window arithmetic, against the numbers the Core keystone
            // tests were written to: ceil(max(sustain, latencyTolerance)/tick).
            Assert.That(definition.Triggers.Select(t => t.Id),
                Is.EqualTo(new[] { "heat-detected", "lock-on", "heat-wall", "gradient-lost", "sealed" }));
            Assert.That(definition.Triggers.Select(t => t.WindowTicks),
                Is.EqualTo(new[] { 120, 36, 60, 90, 75 }),
                "windows diverged from the vocabulary the Core tests prove");
            Assert.That(definition.Triggers.Select(t => t.PressureDelta),
                Is.EqualTo(new[] { 1, 2, -2, 3, -4 }));

            Assert.That(definition.Triggers[0].When.Kind, Is.EqualTo(SenseKind.HeatWithin));
            Assert.That(definition.Triggers[0].When.RadiusMetres, Is.EqualTo(12f));
            Assert.That(definition.Triggers[1].When.Kind, Is.EqualTo(SenseKind.StrongestHeatWithin));
            Assert.That(definition.Triggers[1].When.RadiusMetres, Is.EqualTo(6f));
            Assert.That(definition.Triggers[2].FromStateId, Is.Null,
                "'*' loads as the wildcard, whose contained-state exclusion Core enforces");
            Assert.That(definition.Triggers[2].When.Kind, Is.EqualTo(SenseKind.PathBlockedByGradient));
            Assert.That(definition.Triggers[3].When.Kind, Is.EqualTo(SenseKind.GradientBelow));
            Assert.That(definition.Triggers[3].When.ThresholdCelsius, Is.EqualTo(40f));
            Assert.That(definition.Triggers[4].When.Kind, Is.EqualTo(SenseKind.EnclosedBy));
            Assert.That(definition.Triggers[4].When.ItemId, Is.EqualTo("reinforced-transit-case"));
            Assert.That(definition.Triggers[4].When.RadiusMetres, Is.EqualTo(1.5f));
        }

        [Test]
        public void ALoadedDefinitionActuallyRuns()
        {
            // Not a rules re-test — the Core suite owns those. This proves the
            // parsed object is simulation-fit: load it, run the world, and the
            // draught wakes for a close player exactly like the hand-built one.
            var world = new ContainmentDetail.Core.Sim.WorldState();
            world.LoadAnomaly(AnomalyContent.Parse(File.ReadAllText(RepoContentPath)));

            Assert.That(world.Anomaly.State.StateId, Is.EqualTo("latent"));

            world.AddPlayer("p1", "op");
            for (int i = 0; i < 600; i++)
            {
                // Walk north-west toward the spawn; the wake window accrues
                // once the path dips inside 12m.
                world.SetInput("p1", new ContainmentDetail.Core.Sim.InputCommand(
                    i + 1, -0.707f, 0.707f, 0f));
                world.Step(ContainmentDetail.Core.Sim.SimConfig.TickSeconds);
            }

            Assert.That(world.Anomaly.State.StateId, Is.Not.EqualTo("latent"),
                "a sustained close approach must wake the loaded draught");
        }

        [Test]
        public void AnUnknownSenseIsRefusedNotImprovised()
        {
            var ex = Assert.Throws<ArgumentException>(() => AnomalyContent.Parse(Minimal(
                triggers: @"[ { ""id"": ""wake"", ""from"": ""latent"", ""to"": ""aware"",
                    ""when"": { ""sense"": ""smells-fear"", ""radiusMetres"": 10, ""sustainSeconds"": 2 } } ]")));
            Assert.That(ex.Message, Does.Contain("smells-fear"));
        }

        [Test]
        public void AMissingWhenIsRefused()
        {
            // Prose alone is documentation, not a rule. GDD 5.4: the director
            // cannot invent untelegraphed powers — nor can a loader.
            Assert.Throws<ArgumentException>(() => AnomalyContent.Parse(Minimal(
                triggers: @"[ { ""id"": ""wake"", ""from"": ""latent"", ""to"": ""aware"" } ]")));
        }

        [Test]
        public void AQuantityTheSenseDoesNotReadIsRefused()
        {
            // A number that does nothing is a lie the next author believes.
            Assert.Throws<ArgumentException>(() => AnomalyContent.Parse(Minimal(
                triggers: @"[ { ""id"": ""wake"", ""from"": ""latent"", ""to"": ""aware"",
                    ""when"": { ""sense"": ""heat-within"", ""radiusMetres"": 10,
                                ""thresholdCelsius"": 40, ""sustainSeconds"": 2 } } ]")),
                "heat-within does not read thresholdCelsius");

            Assert.Throws<ArgumentException>(() => AnomalyContent.Parse(Minimal(
                triggers: @"[ { ""id"": ""wake"", ""from"": ""latent"", ""to"": ""aware"",
                    ""when"": { ""sense"": ""heat-within"", ""sustainSeconds"": 2 } } ]")),
                "heat-within needs radiusMetres");
        }

        [Test]
        public void AZeroWindowIsRefusedBecauseSpikesMustNotResolveConditions()
        {
            var ex = Assert.Throws<ArgumentException>(() => AnomalyContent.Parse(Minimal(
                triggers: @"[ { ""id"": ""wake"", ""from"": ""latent"", ""to"": ""aware"",
                    ""when"": { ""sense"": ""heat-within"", ""radiusMetres"": 10 } } ]")));
            Assert.That(ex.Message, Does.Contain("single-tick"));
        }

        [Test]
        public void ATriggerPointingAtAMissingStateIsRefused()
        {
            Assert.Throws<ArgumentException>(() => AnomalyContent.Parse(Minimal(
                triggers: @"[ { ""id"": ""wake"", ""from"": ""latent"", ""to"": ""enraged"",
                    ""when"": { ""sense"": ""heat-within"", ""radiusMetres"": 10, ""sustainSeconds"": 2 } } ]")),
                "to-state must exist");

            Assert.Throws<ArgumentException>(() => AnomalyContent.Parse(Minimal(
                triggers: @"[ { ""id"": ""wake"", ""from"": ""dormant"", ""to"": ""aware"",
                    ""when"": { ""sense"": ""heat-within"", ""radiusMetres"": 10, ""sustainSeconds"": 2 } } ]")),
                "from-state must exist unless it is the wildcard");
        }

        [Test]
        public void ConflictingGradientThresholdsAreRefused()
        {
            // One number authors both the movement fence and the bank trigger.
            // Two walls at two temperatures is a question the loader must not
            // answer by picking one.
            var ex = Assert.Throws<ArgumentException>(() => AnomalyContent.Parse(Minimal(
                triggers: @"[
                    { ""id"": ""bank-a"", ""from"": ""aware"", ""to"": ""latent"",
                      ""when"": { ""sense"": ""path-blocked-by-gradient"", ""thresholdCelsius"": 40 },
                      ""latencyToleranceMs"": 1000 },
                    { ""id"": ""bank-b"", ""from"": ""latent"", ""to"": ""aware"",
                      ""when"": { ""sense"": ""path-blocked-by-gradient"", ""thresholdCelsius"": 55 },
                      ""latencyToleranceMs"": 1000 } ]")));
            Assert.That(ex.Message, Does.Contain("conflicting"));
        }

        [Test]
        public void NoGradientTriggerMeansNothingFencesIt()
        {
            var definition = AnomalyContent.Parse(Minimal());
            Assert.That(definition.GradientBlockC, Is.EqualTo(float.MaxValue),
                "an anomaly with no gradient trigger walks through any heat");
        }

        [Test]
        public void DuplicateStateAndTriggerIdsAreRefused()
        {
            Assert.Throws<ArgumentException>(() => AnomalyContent.Parse(Minimal(
                states: @"[
                    { ""id"": ""latent"", ""kind"": ""latent"" },
                    { ""id"": ""latent"", ""kind"": ""active"" } ]")));

            Assert.Throws<ArgumentException>(() => AnomalyContent.Parse(Minimal(
                triggers: @"[
                    { ""id"": ""wake"", ""from"": ""latent"", ""to"": ""aware"",
                      ""when"": { ""sense"": ""heat-within"", ""radiusMetres"": 10, ""sustainSeconds"": 2 } },
                    { ""id"": ""wake"", ""from"": ""aware"", ""to"": ""latent"",
                      ""when"": { ""sense"": ""heat-within"", ""radiusMetres"": 10, ""sustainSeconds"": 2 } } ]")));
        }

        [Test]
        public void SelfTransitionsAreRefused()
        {
            // A self-transition never changes state but fires forever —
            // pressure pumped every window, every other counter reset.
            var ex = Assert.Throws<ArgumentException>(() => AnomalyContent.Parse(Minimal(
                triggers: @"[ { ""id"": ""loop"", ""from"": ""latent"", ""to"": ""latent"",
                    ""when"": { ""sense"": ""heat-within"", ""radiusMetres"": 10, ""sustainSeconds"": 2 } } ]")));
            Assert.That(ex.Message, Does.Contain("self-transition"));
        }

        [Test]
        public void AMisspelledWhenKeyIsRefused()
        {
            // "sustainSecconds" silently zero would collapse a four-second
            // wake to the latency floor with no error. The schema says
            // additionalProperties:false; the parser is where that is real.
            var ex = Assert.Throws<ArgumentException>(() => AnomalyContent.Parse(Minimal(
                triggers: @"[ { ""id"": ""wake"", ""from"": ""latent"", ""to"": ""aware"",
                    ""when"": { ""sense"": ""heat-within"", ""radiusMetres"": 10, ""sustainSecconds"": 4 },
                    ""latencyToleranceMs"": 1200 } ]")));
            Assert.That(ex.Message, Does.Contain("sustainSecconds"));
        }

        [Test]
        public void ASubTickWindowIsRefused()
        {
            // WindowTicks 1 fires on the first satisfied tick, exactly like
            // the zero the loader always refused. The floor is two ticks.
            var ex = Assert.Throws<ArgumentException>(() => AnomalyContent.Parse(Minimal(
                triggers: @"[ { ""id"": ""wake"", ""from"": ""latent"", ""to"": ""aware"",
                    ""when"": { ""sense"": ""heat-within"", ""radiusMetres"": 10 },
                    ""latencyToleranceMs"": 20 } ]")));
            Assert.That(ex.Message, Does.Contain("single-tick"));
        }

        [Test]
        public void AnAbsurdWindowIsRefusedBeforeItOverflows()
        {
            // Without the ceiling, ~7.2e7 sustain seconds overflowed the int
            // cast into a NEGATIVE window — the most patient number an author
            // could type becoming an instant-fire trigger.
            var ex = Assert.Throws<ArgumentException>(() => AnomalyContent.Parse(Minimal(
                triggers: @"[ { ""id"": ""wake"", ""from"": ""latent"", ""to"": ""aware"",
                    ""when"": { ""sense"": ""heat-within"", ""radiusMetres"": 10, ""sustainSeconds"": 1e8 } } ]")));
            Assert.That(ex.Message, Does.Contain("hour"));
        }

        [Test]
        public void FractionalLatencyToleranceIsRefused()
        {
            Assert.Throws<ArgumentException>(() => AnomalyContent.Parse(Minimal(
                triggers: @"[ { ""id"": ""wake"", ""from"": ""latent"", ""to"": ""aware"",
                    ""when"": { ""sense"": ""heat-within"", ""radiusMetres"": 10 },
                    ""latencyToleranceMs"": 1000.5 } ]")));
        }

        [Test]
        public void AReleaseThresholdAboveTheFenceIsRefused()
        {
            // Released above the fence temperature, the release is satisfied
            // at the bank point while the fence fully holds: an unconditional
            // timer, oscillating bank/release forever and pumping pressure
            // against a crew whose containment works perfectly.
            var ex = Assert.Throws<ArgumentException>(() => AnomalyContent.Parse(Minimal(
                triggers: @"[
                    { ""id"": ""heat-wall"", ""from"": ""latent"", ""to"": ""aware"",
                      ""when"": { ""sense"": ""path-blocked-by-gradient"", ""thresholdCelsius"": 40 },
                      ""latencyToleranceMs"": 2000 },
                    { ""id"": ""gradient-lost"", ""from"": ""aware"", ""to"": ""latent"",
                      ""when"": { ""sense"": ""gradient-below"", ""thresholdCelsius"": 45, ""sustainSeconds"": 3 } } ]")));
            Assert.That(ex.Message, Does.Contain("fence"));
        }

        [Test]
        public void FractionalPressureDeltasAreRefused()
        {
            Assert.Throws<ArgumentException>(() => AnomalyContent.Parse(Minimal(
                triggers: @"[ { ""id"": ""wake"", ""from"": ""latent"", ""to"": ""aware"",
                    ""when"": { ""sense"": ""heat-within"", ""radiusMetres"": 10, ""sustainSeconds"": 2 },
                    ""pressureDelta"": 1.5 } ]")));
        }

        [Test]
        public void TheChillContactCapabilityCompilesFromContent()
        {
            var definition = AnomalyContent.Parse(File.ReadAllText(RepoContentPath));

            // Only capabilities with applies[] compile; drain-battery and
            // ice-surface stay authored truth in the ignored set.
            Assert.That(definition.Capabilities, Has.Count.EqualTo(1));

            var chill = definition.Capabilities[0];
            Assert.That(chill.Id, Is.EqualTo("chill-contact"));
            Assert.That(chill.AvailableInStateIds, Is.EqualTo(new[] { "drawn" }));
            Assert.That(chill.RangeMetres, Is.EqualTo(1.2f));
            Assert.That(chill.CooldownTicks, Is.EqualTo(90), "3000ms at 30Hz");
            Assert.That(chill.WindowTicks, Is.EqualTo(8), "250ms tolerance at 30Hz");
            Assert.That(chill.Compounding, Is.True);
            Assert.That(chill.Applies, Has.Count.EqualTo(2));
            Assert.That(chill.Applies[0].Kind,
                Is.EqualTo(ContainmentDetail.Core.Sim.ConditionKind.Exposure));
            Assert.That(chill.Applies[0].Severity,
                Is.EqualTo(ContainmentDetail.Core.Sim.ConditionSeverity.Serious));
            Assert.That(chill.Applies[1].Kind,
                Is.EqualTo(ContainmentDetail.Core.Sim.ConditionKind.MobilityInjury));
        }

        [Test]
        public void CriticalStillOutrunsDrawn()
        {
            // THE ESCAPABILITY INVARIANT, content vs config: while no downed
            // state exists, every reachable severity must leave a player
            // faster than the hunter, or a locked-on solo operative is farmed
            // forever with no failure state to resolve it. This test fails
            // the build if either number drifts.
            var definition = AnomalyContent.Parse(File.ReadAllText(RepoContentPath));
            var drawn = definition.States.Single(s => s.Id == "drawn");

            float critical = ContainmentDetail.Core.Sim.SimConfig.PlayerSpeed
                * (ContainmentDetail.Core.Sim.SimConfig.MobilityCriticalPct * 0.01f);
            Assert.That(critical, Is.GreaterThan(drawn.SpeedMps),
                "a critically injured player must still outrun the drawn anomaly");

            // The carry law is a min-term, so it needs its own floor: a
            // healthy carrier hauling the payload must also outrun it, or
            // the extraction walk becomes a guaranteed catch.
            float carrying = ContainmentDetail.Core.Sim.SimConfig.PlayerSpeed
                * (ContainmentDetail.Core.Sim.SimConfig.CarrySpeedPct * 0.01f);
            Assert.That(carrying, Is.GreaterThan(drawn.SpeedMps),
                "a crate carrier must still outrun the drawn anomaly");
        }

        [Test]
        public void CapabilityRefusals()
        {
            const string state = @"[ { ""id"": ""latent"", ""kind"": ""latent"" },
                { ""id"": ""aware"", ""kind"": ""active"", ""speedMps"": 1.0 } ]";

            Assert.Throws<ArgumentException>(() => AnomalyContent.Parse(Minimal(states: state,
                capabilities: @"[ { ""id"": ""bite"", ""availableInStates"": [""aware""],
                    ""rangeMetres"": 1, ""latencyToleranceMs"": 250,
                    ""applies"": [ { ""condition"": ""tickles"", ""severity"": ""serious"" } ] } ]")),
                "an unknown condition name must refuse");

            Assert.Throws<ArgumentException>(() => AnomalyContent.Parse(Minimal(states: state,
                capabilities: @"[ { ""id"": ""bite"", ""availableInStates"": [""enraged""],
                    ""rangeMetres"": 1, ""latencyToleranceMs"": 250,
                    ""applies"": [ { ""condition"": ""exposure"", ""severity"": ""serious"" } ] } ]")),
                "an unknown state id must refuse");

            Assert.Throws<ArgumentException>(() => AnomalyContent.Parse(Minimal(states: state,
                capabilities: @"[ { ""id"": ""bite"", ""availableInStates"": [""aware""],
                    ""rangeMetres"": 0, ""latencyToleranceMs"": 250,
                    ""applies"": [ { ""condition"": ""exposure"", ""severity"": ""serious"" } ] } ]")),
                "zero range must refuse");

            Assert.Throws<ArgumentException>(() => AnomalyContent.Parse(Minimal(states: state,
                capabilities: @"[ { ""id"": ""bite"", ""availableInStates"": [""aware""],
                    ""rangeMetres"": 1,
                    ""applies"": [ { ""condition"": ""exposure"", ""severity"": ""serious"" } ] } ]")),
                "a capability with no window is the single-tick spike again");

            Assert.Throws<ArgumentException>(() => AnomalyContent.Parse(Minimal(states: state,
                capabilities: @"[ { ""id"": ""bite"", ""availableInStates"": [""aware""],
                    ""rangeMetres"": 1, ""latencyToleranceMs"": 250, ""applies"": [] } ]")),
                "an empty applies must refuse, not silently skip");

            // No applies key at all: authored truth, deliberately not compiled.
            var ignored = AnomalyContent.Parse(Minimal(states: state,
                capabilities: @"[ { ""id"": ""hum"", ""availableInStates"": [""aware""],
                    ""rangeMetres"": 3, ""cooldownMs"": 0 } ]"));
            Assert.That(ignored.Capabilities, Is.Empty);

            // A misspelled key is refused, not silently defaulted: "coolDownMs"
            // would have compiled CooldownTicks 0 and landed a contact every
            // window instead of every three seconds.
            var typo = Assert.Throws<ArgumentException>(() => AnomalyContent.Parse(Minimal(states: state,
                capabilities: @"[ { ""id"": ""bite"", ""availableInStates"": [""aware""],
                    ""rangeMetres"": 1, ""coolDownMs"": 3000, ""latencyToleranceMs"": 250,
                    ""applies"": [ { ""condition"": ""exposure"", ""severity"": ""serious"" } ] } ]")));
            Assert.That(typo.Message, Does.Contain("coolDownMs"));

            // applies present but the wrong type is a mistake wearing the
            // ignored set's coat — refused, never skipped.
            Assert.Throws<ArgumentException>(() => AnomalyContent.Parse(Minimal(states: state,
                capabilities: @"[ { ""id"": ""bite"", ""availableInStates"": [""aware""],
                    ""rangeMetres"": 1, ""latencyToleranceMs"": 250,
                    ""applies"": { ""condition"": ""exposure"", ""severity"": ""serious"" } } ]")),
                "a wrong-type applies silently dropped a wound capability");

            // Two entries with one kind would compound INSIDE a single
            // contact, jumping past the authored severity on first touch.
            var duplicate = Assert.Throws<ArgumentException>(() => AnomalyContent.Parse(Minimal(states: state,
                capabilities: @"[ { ""id"": ""bite"", ""availableInStates"": [""aware""],
                    ""rangeMetres"": 1, ""latencyToleranceMs"": 250, ""compounding"": true,
                    ""applies"": [ { ""condition"": ""mobility-injury"", ""severity"": ""serious"" },
                                  { ""condition"": ""mobility-injury"", ""severity"": ""minor"" } ] } ]")));
            Assert.That(duplicate.Message, Does.Contain("same condition twice"));
        }

        [Test]
        public void ASingleStateAnomalyIsRefused()
        {
            Assert.Throws<ArgumentException>(() => AnomalyContent.Parse(Minimal(
                states: @"[ { ""id"": ""only"", ""kind"": ""latent"" } ]",
                triggers: @"[]")));
        }
    }
}
