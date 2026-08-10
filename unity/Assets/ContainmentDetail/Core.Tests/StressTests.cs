using System;
using System.Collections.Generic;
using System.Numerics;
using ContainmentDetail.Core.Anomaly;
using ContainmentDetail.Core.Items;
using ContainmentDetail.Core.Sim;
using NUnit.Framework;

namespace ContainmentDetail.Core.Tests
{
    /// <summary>
    /// GDD 9.4: stress is a restrained feedback system, not a sanity meter.
    /// Under test: each authored source raises it (darkness on an unpowered
    /// site, isolation in a squad, unstabilized injury, exposure to the
    /// hunter, the contact spike), each authored relief lowers it (calm
    /// recovery, regrouping, the safe ring, power, floodlight glow,
    /// treatment), the clamp holds, downed freezes it, and the ONE
    /// mechanical effect — a HIGH-band medic kneels half again as long —
    /// lands exactly at the band. What it must never do (slow movement,
    /// touch evidence) is pinned by absence.
    /// </summary>
    [TestFixture]
    public class StressTests
    {
        const float Dt = SimConfig.TickSeconds;
        int _seq;

        [SetUp]
        public void SetUp() => _seq = 0;

        /// <summary>An empty flat map whose one circuit starts in the given state.</summary>
        static MapDefinition Flat(bool powered, bool anomalyNear = false) => new MapDefinition
        {
            Id = powered ? "lit-flat" : "dark-flat",
            Spawn = Vector3.Zero,
            ExtractionX = 9f,
            ExtractionZ = 9f,
            ExtractionRadius = 2f,
            AnomalySpawn = anomalyNear ? new Vector3(3f, 0f, 0f) : new Vector3(-11f, 0f, 11f),
            CratePositions = Array.Empty<Vector3>(),
            StaticSolids = Array.Empty<Aabb>(),
            Doors = Array.Empty<MapDoor>(),
            Circuits = new[]
            {
                new MapCircuit { Id = "lights", SwitchX = 5f, SwitchZ = 0f, InitiallyOn = powered },
            },
        };

        static void Run(WorldState world, int ticks)
        {
            for (int i = 0; i < ticks; i++) world.Step(Dt);
        }

        void WalkTo(WorldState world, string id, Vector3 target, int budget = 400)
        {
            for (int i = 0; i < budget; i++)
            {
                var pos = world.PlayerFor(id).Position;
                float dx = target.X - pos.X;
                float dz = target.Z - pos.Z;
                if (dx * dx + dz * dz <= 0.09f) return;
                float magnitude = MathF.Sqrt(dx * dx + dz * dz);
                world.SetInput(id, new InputCommand(
                    ++_seq, dx / magnitude, dz / magnitude, MathF.Atan2(dx, dz)));
                world.Step(Dt);
            }
            Assert.Fail($"{id} never reached ({target.X}, {target.Z})");
        }

        // ------------------------------------------------------------------ //

        [Test]
        public void DarknessOnAnUnpoweredSiteGnaws()
        {
            var world = new WorldState(Flat(powered: false));
            var player = world.AddPlayer("p1", "op");

            Run(world, 300);

            Assert.That(player.StressPct, Is.GreaterThan(0),
                "ten unpowered seconds must register");
            byte at300 = player.StressPct;
            Run(world, 300);
            Assert.That(player.StressPct, Is.GreaterThan(at300), "and keep climbing");
        }

        [Test]
        public void PowerIsTheFirstRelief()
        {
            // The actual transition, not a site that was always lit: the
            // meter climbs in the dark, the operative walks to the switch
            // and throws it, and the climb turns into recovery — the
            // review caught the first version never restoring anything.
            var world = new WorldState(Flat(powered: false));
            var player = world.AddPlayer("p1", "op");

            Run(world, 150);
            Assert.That(player.StressPct, Is.GreaterThan(0), "setup: the dark must push first");

            WalkTo(world, "p1", new Vector3(5f, 0f, 0.9f));
            Assert.That(world.ToggleNearestCircuit("p1").Ok, Is.True,
                "setup: the switch refused");
            byte atRestore = player.StressPct;

            Run(world, 300);
            Assert.That(player.StressPct, Is.LessThan(atRestore),
                "power restored: the darkness source dies and recovery runs");
        }

        [Test]
        public void AFloodlightIsALocalLight()
        {
            var world = new WorldState(Flat(powered: false));
            var player = world.AddPlayer("p1", "op");
            world.GiveItem("p1", ItemCatalog.FloodlightTripod);
            Assert.That(world.Deploy("p1", ItemCatalog.FloodlightTripod).Ok, Is.True);
            StressSystem.Seed(player, 30);

            Run(world, 300);

            Assert.That(player.StressPct, Is.LessThan(30),
                "inside the glow, the dark is somewhere else — recovery runs");
        }

        [Test]
        public void IsolationNeedsASquad()
        {
            // Solo on a LIT site: no isolation source (there is no squad to
            // regroup with), so nothing pushes and stress recovers.
            var solo = new WorldState(Flat(powered: true));
            var alone = solo.AddPlayer("p1", "op");
            StressSystem.Seed(alone, 20);
            Run(solo, 200);
            Assert.That(alone.StressPct, Is.LessThan(20),
                "solo play is not punished for a squad it does not have");

            // A squad of two, far apart on the same lit site: both isolated.
            var duo = new WorldState(Flat(powered: true));
            var a = duo.AddPlayer("p1", "op");
            var b = duo.AddPlayer("p2", "op");
            b.Position = new Vector3(-11f, 0f, -11f);
            Run(duo, 300);
            Assert.That(a.StressPct, Is.GreaterThan(0), "split up, the meter climbs");
            Assert.That(b.StressPct, Is.GreaterThan(0));
        }

        [Test]
        public void RegroupingDoublesTheRecovery()
        {
            // Exact, not directional: 200 ticks of base recovery from 60 is
            // 60 - 200*(1.2/30) = 52; doubled by a shoulder within six
            // metres it is 44. The review caught the direction-only assert
            // passing at any multiplier above ~1.1.
            var solo = new WorldState(Flat(powered: true));
            var alone = solo.AddPlayer("p1", "op");
            StressSystem.Seed(alone, 60);
            Run(solo, 200);
            Assert.That((int)alone.StressPct, Is.EqualTo(52).Within(1),
                "base recovery is the authored 1.2/s");

            var duo = new WorldState(Flat(powered: true));
            var a = duo.AddPlayer("p1", "op");
            duo.AddPlayer("p2", "op");
            StressSystem.Seed(a, 60);
            Run(duo, 200);
            Assert.That((int)a.StressPct, Is.EqualTo(44).Within(1),
                "regrouped recovery is exactly double, not merely faster");
        }

        [Test]
        public void TheSafeRingDoublesRecovery()
        {
            // The extraction ring's clause of the same doubling — the review
            // caught it with zero coverage: deleting it left every test
            // green while the docs promised it.
            var world = new WorldState(Flat(powered: true));
            var player = world.AddPlayer("p1", "op");
            player.Position = new Vector3(9f, 0f, 9f);
            StressSystem.Seed(player, 60);

            Run(world, 200);

            Assert.That((int)player.StressPct, Is.EqualTo(44).Within(1),
                "inside the ring, recovery runs at exactly double");
        }

        [Test]
        public void AbandonmentIsNotRelief()
        {
            // Two operatives split past the isolation radius; the teammate
            // extracts. The live count would read that as relief — the
            // review caught the source shutting off at the moment of
            // maximum abandonment. Sticky had-a-squad keeps it honest.
            var world = new WorldState(Flat(powered: true));
            var left = world.AddPlayer("p1", "left-behind");
            var leaver = world.AddPlayer("p2", "leaver");
            leaver.Position = new Vector3(9f, 0f, 9f);
            Run(world, 60);
            Assert.That(left.StressPct, Is.GreaterThan(0), "setup: split accrues");

            Assert.That(world.Extract("p2").Ok, Is.True, "setup: extraction failed");
            byte atAbandonment = left.StressPct;
            Run(world, 200);

            Assert.That(left.StressPct, Is.GreaterThan(atAbandonment),
                "alone on the site after the squad left, the meter keeps climbing");
        }

        [Test]
        public void ABodyIsNotCompany()
        {
            // A downed teammate suppresses nothing: within arm's reach of a
            // casualty, the operative is ISOLATED — an inert body is not a
            // group re-forming, and the meter should say so.
            var world = new WorldState(Flat(powered: true));
            var upright = world.AddPlayer("p1", "upright");
            var casualty = world.AddPlayer("p2", "casualty");
            casualty.LifeState = PlayerLifeState.Downed;
            HealthSystem.Recompute(casualty);

            Run(world, 300);

            Assert.That(upright.StressPct, Is.GreaterThan(0),
                "standing over a downed teammate is isolation, not regrouping");
        }

        [Test]
        public void TheDowningContactStillSpikes()
        {
            // The spike lives where contacts land (ApplyContacts), so the
            // contact that DOWNS a victim still registers — the review
            // caught the old spike loop running after its own downed skip,
            // silently losing exactly that contact. They go down scared.
            var world = new WorldState(Flat(powered: true));
            var player = world.AddPlayer("p1", "op");
            world.LoadAnomaly(Hunter(cooldownTicks: 90));

            byte before = 0;
            for (int i = 0; i < 2000 && player.LifeState != PlayerLifeState.Downed; i++)
            {
                before = player.StressPct;
                world.Step(Dt);
            }

            Assert.That(player.LifeState, Is.EqualTo(PlayerLifeState.Downed),
                "setup: the hunter never downed them");
            Assert.That(player.StressPct, Is.GreaterThanOrEqualTo(
                Math.Min(100, before + 20)),
                "the contact that downed them spiked the meter on its own tick");
        }

        [Test]
        public void ExposureAloneRaisesTheMeter()
        {
            // A hunting anomaly parked three metres away — inside the
            // body-tell range, outside contact reach, on a lit site, solo:
            // the ONLY live source is exposure. The review caught the old
            // hunter test passing with the exposure source deleted (its
            // assert fired after the contact spike had already landed).
            var world = new WorldState(Flat(powered: true, anomalyNear: true));
            var player = world.AddPlayer("p1", "op");
            world.LoadAnomaly(Hunter(speed: 0f));

            Run(world, 300);

            Assert.That(player.Conditions, Is.Empty,
                "setup: no contact may land — exposure must stand alone");
            Assert.That(player.StressPct, Is.GreaterThan(0),
                "the thing being RIGHT THERE pushes, all by itself");
        }

        [Test]
        public void ATreatmentRecordTellsTheTruthAboutAShakenKneel()
        {
            // The review's HIGH: the completion record hard-coded the
            // 90-tick constant while a HIGH-band medic's channel runs 135 —
            // a 4.5s kneel published to every tablet as 3.0s, the exact
            // "never fabricate evidence" red line the slice claims to pin.
            var world = new WorldState(Flat(powered: true));
            var medic = world.AddPlayer("p1", "medic");
            var target = world.AddPlayer("p2", "hurt");
            world.GiveItem("p1", ItemCatalog.TraumaKit);
            target.Conditions.Add(new ConditionState
            {
                Kind = ConditionKind.Exposure,
                Severity = ConditionSeverity.Serious,
                SourceId = "test",
            });
            StressSystem.Seed(medic, SimConfig.StressHighPct);

            Assert.That(world.BeginTreat("p1", "p2").Ok, Is.True);
            Run(world, SimConfig.ShakenTreatChannelTicks + 2);

            var records = world.Evidence.SnapshotAll();
            ContainmentDetail.Core.Evidence.ObservationRecord treatment = null;
            foreach (var record in records)
                if (record.Kind == ContainmentDetail.Core.Evidence.ObservationKind.TreatmentApplied)
                    treatment = record;
            Assert.That(treatment, Is.Not.Null, "setup: the kneel never completed");
            Assert.That(treatment.DurationTicks, Is.EqualTo(SimConfig.ShakenTreatChannelTicks),
                "the record states the kneel that actually happened — 135 ticks, not the constant");
        }

        [Test]
        public void AnUnstabilizedInjuryGnawsUntilTreated()
        {
            var world = new WorldState(Flat(powered: true));
            var player = world.AddPlayer("p1", "op");
            player.Conditions.Add(new ConditionState
            {
                Kind = ConditionKind.Exposure,
                Severity = ConditionSeverity.Serious,
                SourceId = "test",
            });

            Run(world, 300);
            Assert.That(player.StressPct, Is.GreaterThan(0), "pain pushes");
            byte hurt = player.StressPct;

            HealthSystem.StabilizeAll(player);
            Run(world, 300);
            Assert.That(player.StressPct, Is.LessThan(hurt),
                "stabilized, the source stops and recovery runs");
        }

        [Test]
        public void TheHunterNearbyIsExposure()
        {
            var world = new WorldState(Flat(powered: true));
            var player = world.AddPlayer("p1", "op");
            world.LoadAnomaly(Hunter());

            // The hunter spawns 15.5m out and closes at 2 m/s; exposure
            // begins when it crosses the 4m body-tell range. Long before it
            // arrives, nothing pushes on a lit site.
            Run(world, 30);
            Assert.That(player.StressPct, Is.Zero, "distance is calm");

            Run(world, 400);
            Assert.That(player.StressPct, Is.GreaterThan(10),
                "the thing being RIGHT THERE is the loudest slow source " +
                "(and its contact spiked on landing)");
        }

        [Test]
        public void AContactSpikes()
        {
            var world = new WorldState(Flat(powered: true));
            var player = world.AddPlayer("p1", "op");
            world.LoadAnomaly(Hunter());

            byte before = 0;
            for (int i = 0; i < 900 && player.Conditions.Count == 0; i++)
            {
                before = player.StressPct;
                world.Step(Dt);
            }
            Assert.That(player.Conditions, Is.Not.Empty, "setup: no contact landed");
            Assert.That(player.StressPct, Is.GreaterThanOrEqualTo(before + 20),
                "a landed contact is terrifying NOW, not gradually");
        }

        [Test]
        public void TheClampHoldsBothEnds()
        {
            var world = new WorldState(Flat(powered: false));
            var player = world.AddPlayer("p1", "op");
            StressSystem.Seed(player, 100);
            world.LoadAnomaly(Hunter());
            Run(world, 900);
            Assert.That(player.StressPct, Is.LessThanOrEqualTo(100), "the top clamp");

            var lit = new WorldState(Flat(powered: true));
            var calm = lit.AddPlayer("p1", "op");
            Run(lit, 300);
            Assert.That(calm.StressPct, Is.Zero, "the floor clamp");
        }

        [Test]
        public void DownedFreezesTheMeter()
        {
            var world = new WorldState(Flat(powered: false));
            var player = world.AddPlayer("p1", "op");
            StressSystem.Seed(player, 50);
            player.LifeState = PlayerLifeState.Downed;
            HealthSystem.Recompute(player);

            Run(world, 300);

            Assert.That(player.StressPct, Is.EqualTo(50),
                "a downed operative's meter neither climbs in the dark nor recovers");
        }

        [Test]
        public void AShakenMedicKneelsSlower()
        {
            var world = new WorldState(Flat(powered: true));
            var medic = world.AddPlayer("p1", "medic");
            var target = world.AddPlayer("p2", "hurt");
            world.GiveItem("p1", ItemCatalog.TraumaKit);
            target.Conditions.Add(new ConditionState
            {
                Kind = ConditionKind.Exposure,
                Severity = ConditionSeverity.Serious,
                SourceId = "test",
            });

            StressSystem.Seed(medic, SimConfig.StressHighPct);
            Assert.That(world.BeginTreat("p1", "p2").Ok, Is.True);
            Assert.That(medic.TreatTicksRemaining, Is.EqualTo(SimConfig.ShakenTreatChannelTicks),
                "HIGH band: the hands take half again as long");

            // And the band is stepwise: one point below is the normal kneel.
            medic.TreatingTargetId = null;
            StressSystem.Seed(medic, (byte)(SimConfig.StressHighPct - 1));
            Assert.That(world.BeginTreat("p1", "p2").Ok, Is.True);
            Assert.That(medic.TreatTicksRemaining, Is.EqualTo(SimConfig.TreatChannelTicks),
                "one point under the band is the ordinary three seconds");
        }

        [Test]
        public void TreatmentRelievesTheTreated()
        {
            var world = new WorldState(Flat(powered: true));
            var medic = world.AddPlayer("p1", "medic");
            var target = world.AddPlayer("p2", "hurt");
            world.GiveItem("p1", ItemCatalog.TraumaKit);
            target.Conditions.Add(new ConditionState
            {
                Kind = ConditionKind.Exposure,
                Severity = ConditionSeverity.Serious,
                SourceId = "test",
            });
            StressSystem.Seed(target, 60);

            Assert.That(world.BeginTreat("p1", "p2").Ok, Is.True);
            Run(world, SimConfig.TreatChannelTicks + 2);

            Assert.That(HealthSystem.HasUnstabilized(target), Is.False,
                "setup: the kneel never completed");
            Assert.That(target.StressPct, Is.LessThanOrEqualTo(60 - 15),
                "being cared for is instant relief on top of the source stopping");
        }

        [Test]
        public void StressNeverTouchesTheSpeedLawOrTheLedger()
        {
            // The restraint clauses, pinned by absence: a maxed meter moves
            // at full speed and writes nothing to evidence.
            var world = new WorldState(Flat(powered: false));
            var player = world.AddPlayer("p1", "op");
            StressSystem.Seed(player, 100);
            int recordsBefore = world.Evidence.Count;

            Run(world, 60);

            Assert.That(player.MoveSpeedPct, Is.EqualTo(100),
                "stress is not a second injury system");
            Assert.That(world.Evidence.Count, Is.EqualTo(recordsBefore),
                "stress must never fabricate evidence (GDD 9.4's red line)");
        }

        [Test]
        public void TheBandsAreStepwise()
        {
            Assert.That(StressSystem.BandOf(0), Is.EqualTo(StressBand.Calm));
            Assert.That(StressSystem.BandOf((byte)(SimConfig.StressElevatedPct - 1)),
                Is.EqualTo(StressBand.Calm));
            Assert.That(StressSystem.BandOf(SimConfig.StressElevatedPct),
                Is.EqualTo(StressBand.Elevated));
            Assert.That(StressSystem.BandOf((byte)(SimConfig.StressHighPct - 1)),
                Is.EqualTo(StressBand.Elevated));
            Assert.That(StressSystem.BandOf(SimConfig.StressHighPct),
                Is.EqualTo(StressBand.High));
            Assert.That(StressSystem.BandOf(100), Is.EqualTo(StressBand.High));
        }

        /// <summary>A one-state hunter with the standard chill contact.</summary>
        static AnomalyDefinition Hunter(float speed = 2.0f, int cooldownTicks = 100000)
            => new AnomalyDefinition
        {
            Id = "hunter",
            ContentRevision = "test",
            GradientBlockC = 40f,
            States = new List<AnomalyStateDef>
            {
                new AnomalyStateDef { Id = "drawn", Kind = AnomalyStateKind.Hunting, SpeedMps = speed },
            },
            Triggers = new List<AnomalyTriggerDef>(),
            Capabilities = new List<AnomalyCapabilityDef>
            {
                new AnomalyCapabilityDef
                {
                    Id = "chill-contact",
                    AvailableInStateIds = new List<string> { "drawn" },
                    RangeMetres = 1.2f,
                    CooldownTicks = cooldownTicks,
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
    }
}
