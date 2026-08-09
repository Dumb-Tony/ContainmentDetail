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

        void WalkTo(WorldState world, Vector3 target, int budget = 600, string id = Player)
        {
            for (int i = 0; i < budget; i++)
            {
                Vector3 pos = default;
                foreach (var p in world.Snapshot().Players)
                    if (p.Id == id) pos = p.Position;

                float dx = target.X - pos.X;
                float dz = target.Z - pos.Z;
                if (dx * dx + dz * dz <= 0.09f) return;

                float magnitude = MathF.Sqrt(dx * dx + dz * dz);
                world.SetInput(id,
                    new InputCommand(++_seq, dx / magnitude, dz / magnitude, MathF.Atan2(dx, dz)));
                world.Step(Dt);
            }
            Assert.Fail($"{id} never reached ({target.X}, {target.Z})");
        }

        void Face(WorldState world, string id, float yaw)
        {
            world.SetInput(id, new InputCommand(++_seq, 0f, 0f, yaw));
            world.Step(Dt);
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

        /// <summary>
        /// A hunter that can be boxed: InjuryTests' chill-wisp plus a
        /// contained state reachable by enclosing it with the transit case.
        /// Exists so a REAL contact, a REAL kneel and REAL custody can share
        /// one run — the grading arithmetic depends on the true emitter
        /// shapes (2 injury records per contact, 1 treatment per kneel), and
        /// synthetic 1:1 appends once hid a misgrade here.
        /// </summary>
        static AnomalyDefinition BoxableWisp() => new AnomalyDefinition
        {
            Id = "boxable-wisp",
            ContentRevision = "test",
            GradientBlockC = 40f,
            States = new List<AnomalyStateDef>
            {
                new AnomalyStateDef { Id = "drawn", Kind = AnomalyStateKind.Hunting, SpeedMps = 2.0f },
                new AnomalyStateDef { Id = "contained", Kind = AnomalyStateKind.Contained, SpeedMps = 0f },
            },
            Triggers = new List<AnomalyTriggerDef>
            {
                new AnomalyTriggerDef
                {
                    Id = "boxed", FromStateId = "drawn", ToStateId = "contained",
                    When = new SenseParams(SenseKind.EnclosedBy, radiusMetres: 1.5f,
                        itemId: ItemCatalog.ReinforcedTransitCase),
                    WindowTicks = 8,
                },
            },
            Capabilities = new List<AnomalyCapabilityDef>
            {
                new AnomalyCapabilityDef
                {
                    Id = "chill-contact",
                    AvailableInStateIds = new List<string> { "drawn" },
                    RangeMetres = 1.2f,
                    CooldownTicks = 100000,
                    WindowTicks = 8,
                    Compounding = true,
                    Applies = new List<ConditionApplication>
                    {
                        new ConditionApplication(ConditionKind.Exposure, ConditionSeverity.Serious),
                        new ConditionApplication(ConditionKind.MobilityInjury, ConditionSeverity.Serious),
                    },
                },
            },
        };

        /// <summary>
        /// The real thing end to end: the wisp catches p1 (two injury
        /// records from ONE contact), p1 boxes it (custody), and — when
        /// asked — a medic kneels once (one treatment record, everything
        /// stabilized). Both extract.
        /// </summary>
        WorldState RunContactedBoxedMission(bool treat)
        {
            var world = new WorldState();
            world.LoadAnomaly(BoxableWisp());
            var victim = world.AddPlayer(Player, "op");
            world.AddPlayer("p2", "medic");
            world.GiveItem(Player, ItemCatalog.ReinforcedTransitCase);
            world.GiveItem("p2", ItemCatalog.TraumaKit);

            // The medic waits far from the hunt corridor; the victim stands
            // at the spawn as bait until the contact lands.
            WalkTo(world, new Vector3(6f, 0f, -6f), 400, "p2");
            for (int i = 0; i < 900 && victim.Conditions.Count == 0; i++) world.Step(Dt);
            Assert.That(victim.Conditions, Has.Count.EqualTo(2),
                "setup: one contact must land exactly two conditions");

            // Box it where it hovers: the case lands a metre ahead, the wisp
            // is on top of us, and eight sustained ticks later it is custody.
            Face(world, Player, 0f);
            Assert.That(world.Deploy(Player, ItemCatalog.ReinforcedTransitCase).Ok, Is.True,
                "setup: case deploy failed");
            for (int i = 0; i < 60 && world.Anomaly.State.StateId != "contained"; i++)
                world.Step(Dt);
            Assert.That(world.Anomaly.State.StateId, Is.EqualTo("contained"),
                "setup: the box never closed");

            if (treat)
            {
                WalkTo(world, new Vector3(0.8f, 0f, 0f), 400, "p2");
                Assert.That(world.BeginTreat("p2", Player).Ok, Is.True,
                    "setup: kneel refused");
                for (int i = 0; i < SimConfig.TreatChannelTicks + 2; i++) world.Step(Dt);
                Assert.That(HealthSystem.HasUnstabilized(victim), Is.False,
                    "setup: kneel did not stabilize");
            }

            WalkTo(world, new Vector3(SimConfig.ExtractionX, 0f, SimConfig.ExtractionZ), 600, Player);
            Assert.That(world.Extract(Player).Ok, Is.True);
            WalkTo(world, new Vector3(SimConfig.ExtractionX, 0f, SimConfig.ExtractionZ), 600, "p2");
            Assert.That(world.Extract("p2").Ok, Is.True);
            return world;
        }

        [Test]
        public void ARealContactFullyTreatedGradesControlled()
        {
            var report = DebriefReport.Build(RunContactedBoxedMission(treat: true));

            Assert.That(report.Assessment, Is.EqualTo(DebriefAssessment.Controlled),
                "real emitters: 2 injury records, 1 kneel, everything stabilized — handled");
            Assert.That(report.CustodyEstablished, Is.True, "setup: custody must hold");
            Assert.That(VerdictOf(report, "personnel survival"), Is.EqualTo(DimensionVerdict.Clean));
            Assert.That(FactOf(report, "personnel survival"),
                Does.Contain("2 injuries sustained, 2 treated"));
        }

        [Test]
        public void ARealContactLeftUntreatedGradesCostly()
        {
            var report = DebriefReport.Build(RunContactedBoxedMission(treat: false));

            Assert.That(report.Assessment, Is.EqualTo(DebriefAssessment.Costly),
                "custody held, but the harm walked out unhandled");
            Assert.That(VerdictOf(report, "personnel survival"), Is.EqualTo(DimensionVerdict.Degraded));
            Assert.That(FactOf(report, "personnel survival"),
                Does.Contain("2 injuries sustained, 0 treated"));
        }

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
        public void OneTreatmentHandlesEveryEarlierInjuryOnItsVictim()
        {
            // The emitters are not 1:1 — one contact appends one injury
            // record PER CONDITION (the shipped chill-contact applies two),
            // while one completed kneel appends a single treatment that
            // stabilizes everything. Counting events against each other
            // graded every genuinely treated run Costly; pairing is per
            // victim, per clock.
            var world = new WorldState();
            world.AddPlayer(Player, "op");
            AppendInjury(world, Player, "chill-contact", 40);
            AppendInjury(world, Player, "chill-contact", 40);
            AppendTreatment(world, Player, "p2", 130);
            WalkOutAndExtract(world);

            var report = DebriefReport.Build(world);

            Assert.That(report.Assessment, Is.EqualTo(DebriefAssessment.Controlled),
                "two records from one contact, one kneel that stabilized both: handled");
            Assert.That(FactOf(report, "personnel survival"),
                Does.Contain("2 injuries sustained, 2 treated"));
        }

        [Test]
        public void AnInjuryAfterTheLastTreatmentStaysUntreated()
        {
            var world = new WorldState();
            world.AddPlayer(Player, "op");
            AppendTreatment(world, Player, "p2", 30);
            AppendInjury(world, Player, "chill-contact", 40);
            WalkOutAndExtract(world);

            var report = DebriefReport.Build(world);

            Assert.That(report.Assessment, Is.EqualTo(DebriefAssessment.Costly),
                "a kneel cannot stabilize a wound that had not happened yet");
        }

        [Test]
        public void AMissionOverSeatsNobody()
        {
            // Seating a late joiner would flip MissionComplete back to
            // false — un-ending the mission for everyone who already
            // finished it, and wedging every debrief screen over a world
            // that quietly resumed. A completed mission is a closed ledger.
            var world = new WorldState();
            world.AddPlayer(Player, "op");
            WalkOutAndExtract(world);
            Assert.That(world.MissionComplete, Is.True, "setup: mission not complete");

            Assert.That(world.AddPlayer("p9", "late"), Is.Null,
                "a completed mission seats nobody");
            Assert.That(world.MissionComplete, Is.True,
                "the refusal must leave the ending ended");
            Assert.That(world.PlayerCount, Is.Zero);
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
        public void ALongIncidentElidesTheOldestEventsNeverTheEnding()
        {
            // The debrief panel is a fixed box with no scrolling; a long
            // incident logs more events than it holds. The tail — the
            // extractions, the ending — must survive; the elision is stated,
            // same bargain the tablet makes with its evidence list.
            var world = new WorldState();
            world.AddPlayer(Player, "op");
            // Ticks 1..73 — all BEFORE the extraction walk completes, so the
            // extraction genuinely is the timeline's final beat.
            for (int i = 0; i < 25; i++)
                AppendInjury(world, Player, $"burst-{i:00}", 3 * i + 1);
            WalkOutAndExtract(world);

            string text = DebriefFormatter.Render(DebriefReport.Build(world));

            Assert.That(text, Does.Contain("earlier events"),
                "elision must be stated, not silent");
            Assert.That(text, Does.Contain("p1 extracted"),
                "the ending is the part that must never be clipped");
            Assert.That(text, Does.Not.Contain("burst-00"),
                "the oldest beat is the one elided");
            Assert.That(text, Does.Contain("burst-24"),
                "the newest injury still prints");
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
