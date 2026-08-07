using System;
using System.Collections.Generic;
using System.Numerics;
using ContainmentDetail.Core.Anomaly;
using ContainmentDetail.Core.Debrief;
using ContainmentDetail.Core.Evidence;
using ContainmentDetail.Core.Items;
using ContainmentDetail.Core.Sim;
using NUnit.Framework;

namespace ContainmentDetail.Core.Tests
{
    /// <summary>
    /// GDD 6.1 Phase H / 6.4: the debrief grades outcomes on dimensions (not
    /// a single opaque rank), identifies pivotal events, and explains how
    /// the operation unfolded. These tests pin the grading rules and the
    /// timeline as a READER of the ledger — records are appended directly
    /// where the emitters' own suites already prove the emitting. The full
    /// real run lives in AnomalyRuntimeTests'
    /// TheDebriefRemembersTheWholeContainmentRun.
    /// </summary>
    [TestFixture]
    public class DebriefTests
    {
        const string Player = "p1";
        const float Dt = SimConfig.TickSeconds;
        int _seq;

        [SetUp]
        public void SetUp() => _seq = 0;

        void WalkTo(WorldState world, Vector3 target, int budget = 600)
        {
            for (int i = 0; i < budget; i++)
            {
                Vector3 pos = default;
                foreach (var p in world.Snapshot().Players)
                    if (p.Id == Player) pos = p.Position;

                float dx = target.X - pos.X;
                float dz = target.Z - pos.Z;
                if (dx * dx + dz * dz <= 0.09f) return;

                float magnitude = MathF.Sqrt(dx * dx + dz * dz);
                world.SetInput(Player,
                    new InputCommand(++_seq, dx / magnitude, dz / magnitude, MathF.Atan2(dx, dz)));
                world.Step(Dt);
            }
            Assert.Fail($"never reached ({target.X}, {target.Z})");
        }

        void WalkOutAndExtract(WorldState world)
        {
            WalkTo(world, new Vector3(SimConfig.ExtractionX, 0f, SimConfig.ExtractionZ));
            var result = world.Extract(Player);
            Assert.That(result.Ok, Is.True, $"setup: extraction failed: {result.Reason}");
        }

        static void AppendInjury(WorldState world, string victim, string capability, int tick) =>
            world.Evidence.Append(
                new ObservationDraft(
                    ObservationKind.InjurySustained, EvidenceType.Biological,
                    EvidenceDimension.Capability, Reliability.Confirmed,
                    IntegrityStatus.Intact, SourceKind.Instrument,
                    victim, "injury", Vector3.Zero, 0),
                new ObservationProvenance("anomaly-1", capability), tick);

        static void AppendTreatment(WorldState world, string target, string medic, int tick) =>
            world.Evidence.Append(
                new ObservationDraft(
                    ObservationKind.TreatmentApplied, EvidenceType.Biological,
                    EvidenceDimension.None, Reliability.Confirmed,
                    IntegrityStatus.Intact, SourceKind.Instrument,
                    target, "treatment", Vector3.Zero, SimConfig.TreatChannelTicks),
                new ObservationProvenance(medic, string.Empty), tick);

        /// <summary>A latent-only anomaly: present, never contained, never moving.</summary>
        static AnomalyDefinition LatentLump() => new AnomalyDefinition
        {
            Id = "latent-lump",
            ContentRevision = "0.0.1",
            GradientBlockC = 40f,
            States = new List<AnomalyStateDef>
            {
                new AnomalyStateDef { Id = "latent", Kind = AnomalyStateKind.Latent, SpeedMps = 0f },
            },
            Triggers = new List<AnomalyTriggerDef>(),
        };

        // ------------------------------------------------------------------ //

        [Test]
        public void AnUnfinishedMissionGradesFailed()
        {
            var world = new WorldState();
            world.AddPlayer(Player, "op");
            for (int i = 0; i < 30; i++) world.Step(Dt);

            var report = DebriefReport.Build(world);

            Assert.That(report.Assessment, Is.EqualTo(DebriefAssessment.Failed),
                "a mission nobody finished is Failed, not blank");
            Assert.That(report.MapId, Is.EqualTo("arena"));

            string survival = FactOf(report, "personnel survival");
            Assert.That(survival, Does.Contain("1 still in the field"),
                "the report must say who was left behind");

            string text = DebriefFormatter.Render(report);
            Assert.That(text, Does.Contain("assessment: FAILED"));
            Assert.That(text, Does.Contain("nothing was recorded. that is itself a finding."),
                "an empty timeline is stated, not skipped");
        }

        [Test]
        public void WalkingOutCleanGradesExemplary()
        {
            var world = new WorldState();
            world.AddPlayer(Player, "op");
            WalkOutAndExtract(world);

            var report = DebriefReport.Build(world);

            Assert.That(report.Assessment, Is.EqualTo(DebriefAssessment.Exemplary),
                "no injuries, nothing abandoned, everyone out — the clean sweep");
            Assert.That(VerdictOf(report, "personnel survival"), Is.EqualTo(DimensionVerdict.Clean));
            Assert.That(VerdictOf(report, "containment integrity"),
                Is.EqualTo(DimensionVerdict.NotAssessed),
                "no anomaly on site — the dimension says so instead of inventing a grade");

            // The extraction is a timeline beat with the real tick on it.
            var last = report.Timeline[report.Timeline.Count - 1];
            Assert.That(last.Kind, Is.EqualTo(DebriefEventKind.Extraction));
            Assert.That(last.Subject, Is.EqualTo(Player));
            Assert.That(last.Tick, Is.EqualTo(world.ExtractedTicks[0]));
            Assert.That(last.Tick, Is.GreaterThan(0), "the walk took real ticks");
        }

        [Test]
        public void LeavingAnAnomalyUncontainedGradesCompromised()
        {
            var world = new WorldState();
            world.LoadAnomaly(LatentLump());
            world.AddPlayer(Player, "op");
            WalkOutAndExtract(world);

            var report = DebriefReport.Build(world);

            Assert.That(report.Assessment, Is.EqualTo(DebriefAssessment.Compromised),
                "walking away from a live anomaly is Compromised no matter how tidy the exit");
            Assert.That(report.AnomalyPresent, Is.True);
            Assert.That(report.CustodyEstablished, Is.False);
            Assert.That(VerdictOf(report, "containment integrity"),
                Is.EqualTo(DimensionVerdict.Breached));
            Assert.That(FactOf(report, "containment integrity"), Does.Contain("latent"),
                "the report names the state it was abandoned in");
            Assert.That(VerdictOf(report, "time to stabilization"),
                Is.EqualTo(DimensionVerdict.Breached));
        }

        [Test]
        public void UntreatedHarmCarriedOutGradesCostly()
        {
            var world = new WorldState();
            world.AddPlayer(Player, "op");
            AppendInjury(world, Player, "chill-contact", 40);
            WalkOutAndExtract(world);

            var report = DebriefReport.Build(world);

            Assert.That(report.Assessment, Is.EqualTo(DebriefAssessment.Costly),
                "an injury nobody treated left the field inside somebody");
            Assert.That(VerdictOf(report, "personnel survival"),
                Is.EqualTo(DimensionVerdict.Degraded));

            string text = DebriefFormatter.Render(report);
            Assert.That(text, Does.Contain("p1 sustained a condition (chill-contact)"),
                "post-mission, the capability that landed it is on the page");
        }

        [Test]
        public void TreatedInjuriesGradeControlled()
        {
            var world = new WorldState();
            world.AddPlayer(Player, "op");
            AppendInjury(world, Player, "chill-contact", 40);
            AppendTreatment(world, Player, "p2", 130);
            WalkOutAndExtract(world);

            var report = DebriefReport.Build(world);

            Assert.That(report.Assessment, Is.EqualTo(DebriefAssessment.Controlled),
                "harm happened and was handled — Controlled, not Exemplary");

            string text = DebriefFormatter.Render(report);
            Assert.That(text, Does.Contain("p1 stabilized by p2"));
        }

        [Test]
        public void SelfTreatmentReadsAsThemself()
        {
            var world = new WorldState();
            world.AddPlayer(Player, "op");
            AppendInjury(world, Player, "chill-contact", 40);
            AppendTreatment(world, Player, Player, 130);
            WalkOutAndExtract(world);

            string text = DebriefFormatter.Render(DebriefReport.Build(world));
            Assert.That(text, Does.Contain("p1 stabilized themself"));
        }

        [Test]
        public void AbandonedEquipmentForfeitsExemplary()
        {
            var world = new WorldState();
            world.AddPlayer(Player, "op");
            world.GiveItem(Player, ItemCatalog.MotionSensor);
            var deployed = world.Deploy(Player, ItemCatalog.MotionSensor);
            Assert.That(deployed.Ok, Is.True, "setup: deploy failed");
            WalkOutAndExtract(world);

            var report = DebriefReport.Build(world);

            Assert.That(report.Assessment, Is.EqualTo(DebriefAssessment.Controlled),
                "kit left in the field costs the clean sweep");
            Assert.That(VerdictOf(report, "equipment stewardship"),
                Is.EqualTo(DimensionVerdict.Degraded));
            Assert.That(FactOf(report, "equipment stewardship"),
                Does.Contain(ItemCatalog.MotionSensor),
                "the stewardship line names what was abandoned");
        }

        [Test]
        public void TheTimelineIsInTickOrderRegardlessOfSourceOrder()
        {
            var world = new WorldState();
            world.AddPlayer(Player, "op");
            // Appended out of clock order on purpose: the ledger's order is
            // append order, the timeline's order is the mission clock.
            AppendInjury(world, Player, "chill-contact", 50);
            AppendTreatment(world, Player, "p2", 30);
            WalkOutAndExtract(world);

            var report = DebriefReport.Build(world);

            for (int i = 1; i < report.Timeline.Count; i++)
                Assert.That(report.Timeline[i].Tick,
                    Is.GreaterThanOrEqualTo(report.Timeline[i - 1].Tick),
                    "timeline out of clock order");
            Assert.That(report.Timeline[0].Kind, Is.EqualTo(DebriefEventKind.TreatmentApplied),
                "tick 30 beats tick 50 wherever they sat in the ledger");
        }

        [Test]
        public void TheClockSpeaksMissionTime()
        {
            Assert.That(DebriefFormatter.Clock(0), Is.EqualTo("T+0:00"));
            Assert.That(DebriefFormatter.Clock(5400), Is.EqualTo("T+3:00"),
                "5400 ticks at 30Hz is three minutes");
            Assert.That(DebriefFormatter.Clock(-5), Is.EqualTo("T+0:00"),
                "a pre-mission tick clamps rather than inventing negative time");
        }

        // ------------------------------------------------------------------ //

        static DimensionVerdict VerdictOf(DebriefReport report, string name)
        {
            foreach (var dimension in report.Dimensions)
                if (dimension.Name == name) return dimension.Verdict;
            Assert.Fail($"no dimension named '{name}'");
            return default;
        }

        static string FactOf(DebriefReport report, string name)
        {
            foreach (var dimension in report.Dimensions)
                if (dimension.Name == name) return dimension.Fact;
            Assert.Fail($"no dimension named '{name}'");
            return null;
        }
    }
}
