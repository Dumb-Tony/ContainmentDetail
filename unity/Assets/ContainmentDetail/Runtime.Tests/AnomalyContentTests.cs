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
            string states = null, string triggers = null, string id = "test-wisp")
        {
            states ??= @"[
                { ""id"": ""latent"", ""kind"": ""latent"" },
                { ""id"": ""aware"", ""kind"": ""active"", ""speedMps"": 1.0 } ]";
            triggers ??= @"[
                { ""id"": ""wake"", ""from"": ""latent"", ""to"": ""aware"",
                  ""when"": { ""sense"": ""heat-within"", ""radiusMetres"": 10, ""sustainSeconds"": 2 },
                  ""pressureDelta"": 1 } ]";
            return $@"{{ ""id"": ""{id}"", ""contentRevision"": ""test"",
                        ""states"": {states}, ""triggers"": {triggers} }}";
        }

        [Test]
        public void TheGrayboxDraughtLoadsToTheDefinitionTheCoreTestsProve()
        {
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
            // Prose alone is documentation, not a rule. GDD 5.5: the director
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
        public void FractionalPressureDeltasAreRefused()
        {
            Assert.Throws<ArgumentException>(() => AnomalyContent.Parse(Minimal(
                triggers: @"[ { ""id"": ""wake"", ""from"": ""latent"", ""to"": ""aware"",
                    ""when"": { ""sense"": ""heat-within"", ""radiusMetres"": 10, ""sustainSeconds"": 2 },
                    ""pressureDelta"": 1.5 } ]")));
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
