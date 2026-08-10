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
        static MapDefinition Flat(bool powered) => new MapDefinition
        {
            Id = powered ? "lit-flat" : "dark-flat",
            Spawn = Vector3.Zero,
            ExtractionX = 9f,
            ExtractionZ = 9f,
            ExtractionRadius = 2f,
            AnomalySpawn = new Vector3(-11f, 0f, 11f),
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
            var world = new WorldState(Flat(powered: true));
            var player = world.AddPlayer("p1", "op");
            StressSystem.Seed(player, 30);

            Run(world, 300);

            Assert.That(player.StressPct, Is.LessThan(30),
                "a lit site with nothing pushing must recover");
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
            // Same lit site, both seeded: the pair standing together recovers
            // strictly faster than the solo baseline over the same ticks.
            var solo = new WorldState(Flat(powered: true));
            var alone = solo.AddPlayer("p1", "op");
            StressSystem.Seed(alone, 60);
            Run(solo, 200);

            var duo = new WorldState(Flat(powered: true));
            var a = duo.AddPlayer("p1", "op");
            duo.AddPlayer("p2", "op");
            StressSystem.Seed(a, 60);
            Run(duo, 200);

            Assert.That(a.StressPct, Is.LessThan(alone.StressPct),
                "shoulder to shoulder beats alone at the same clock");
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
        static AnomalyDefinition Hunter() => new AnomalyDefinition
        {
            Id = "hunter",
            ContentRevision = "test",
            GradientBlockC = 40f,
            States = new List<AnomalyStateDef>
            {
                new AnomalyStateDef { Id = "drawn", Kind = AnomalyStateKind.Hunting, SpeedMps = 2.0f },
            },
            Triggers = new List<AnomalyTriggerDef>(),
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
    }
}
