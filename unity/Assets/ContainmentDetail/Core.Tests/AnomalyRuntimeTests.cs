using System;
using System.Collections.Generic;
using System.Numerics;
using ContainmentDetail.Core.Anomaly;
using ContainmentDetail.Core.Evidence;
using ContainmentDetail.Core.Items;
using ContainmentDetail.Core.Sim;
using NUnit.Framework;

namespace ContainmentDetail.Core.Tests
{
    /// <summary>
    /// The graybox-draught's runtime: hunt heat, be fenced by floodlights, be
    /// sealed while banked. These are the keystone tests from the design
    /// panel's verdict — the FSM contract, the heat model, the lure, the
    /// fence, the recovery window, and determinism across the whole sequence.
    ///
    /// Definitions are constructed directly: Core trusts validated data, and
    /// Runtime is the only place content is parsed.
    /// </summary>
    [TestFixture]
    public class AnomalyRuntimeTests
    {
        const string Player = "player-1";
        const float Dt = SimConfig.TickSeconds;

        /// <summary>
        /// The authored graybox-draught, as Core sees it after loading.
        /// Windows are WindowTicks = ceil(max(sustain, latencyTolerance)/tick):
        /// wake 4s→120, lock-on 0s but 1.2s tolerance→36, heat-wall 2s→60,
        /// gradient-lost 3s→90, sealed 2.5s tolerance→75.
        ///
        /// These numbers also live in content/anomalies/graybox-draught.json
        /// and in Runtime.Tests' AnomalyContentTests parity literals. This
        /// assembly cannot parse content (Core never learns JSON exists), so
        /// the weld is by hand: change any copy, change all three.
        /// </summary>
        static AnomalyDefinition Draught() => new AnomalyDefinition
        {
            Id = "graybox-draught",
            ContentRevision = "0.1.0",
            GradientBlockC = 40f,
            States = new List<AnomalyStateDef>
            {
                new AnomalyStateDef { Id = "latent", Kind = AnomalyStateKind.Latent, SpeedMps = 0f },
                new AnomalyStateDef { Id = "aware", Kind = AnomalyStateKind.Active, SpeedMps = 1.0f },
                new AnomalyStateDef { Id = "drawn", Kind = AnomalyStateKind.Hunting, SpeedMps = 2.0f },
                new AnomalyStateDef { Id = "banked", Kind = AnomalyStateKind.Vulnerable, SpeedMps = 0f },
                new AnomalyStateDef { Id = "contained", Kind = AnomalyStateKind.Contained, SpeedMps = 0f },
            },
            Triggers = new List<AnomalyTriggerDef>
            {
                new AnomalyTriggerDef
                {
                    Id = "heat-detected", FromStateId = "latent", ToStateId = "aware",
                    When = new SenseParams(SenseKind.HeatWithin, radiusMetres: 12f),
                    WindowTicks = 120, PressureDelta = 1,
                },
                new AnomalyTriggerDef
                {
                    Id = "lock-on", FromStateId = "aware", ToStateId = "drawn",
                    When = new SenseParams(SenseKind.StrongestHeatWithin, radiusMetres: 6f),
                    WindowTicks = 36, PressureDelta = 2,
                },
                new AnomalyTriggerDef
                {
                    Id = "heat-wall", FromStateId = null, ToStateId = "banked",
                    When = new SenseParams(SenseKind.PathBlockedByGradient, thresholdCelsius: 40f),
                    WindowTicks = 60, PressureDelta = -2,
                },
                new AnomalyTriggerDef
                {
                    Id = "gradient-lost", FromStateId = "banked", ToStateId = "drawn",
                    When = new SenseParams(SenseKind.GradientBelow, thresholdCelsius: 40f),
                    WindowTicks = 90, PressureDelta = 3,
                },
                new AnomalyTriggerDef
                {
                    Id = "sealed", FromStateId = "banked", ToStateId = "contained",
                    When = new SenseParams(SenseKind.EnclosedBy, radiusMetres: 1.5f,
                        itemId: ItemCatalog.ReinforcedTransitCase),
                    WindowTicks = 75, PressureDelta = -4,
                },
            },
        };

        static WorldState WorldWithAnomaly(out AnomalySystem anomaly)
        {
            var world = new WorldState();
            world.LoadAnomaly(Draught());
            anomaly = world.Anomaly;
            return world;
        }

        static void RunStill(WorldState world, int ticks)
        {
            for (int i = 0; i < ticks; i++) world.Step(Dt);
        }

        /// <summary>Teleports the test's will into the world: give and place an item at a position.</summary>
        static string DeployAt(WorldState world, string playerId, string itemId, Vector3 nearPosition, int seqStart, out int seqEnd)
        {
            // Walk the player to the position, then deploy. Facing north so the
            // item lands one metre north of where they stand.
            int seq = seqStart;
            for (int i = 0; i < 600; i++)
            {
                Vector3 pos = default;
                foreach (var p in world.Snapshot().Players)
                    if (p.Id == playerId) pos = p.Position;

                float dx = nearPosition.X - pos.X;
                float dz = (nearPosition.Z - 1f) - pos.Z;
                if (MathF.Sqrt(dx * dx + dz * dz) <= 0.15f) break;

                float yaw = MathF.Atan2(dx, dz);
                world.SetInput(playerId, new InputCommand(seq++, MathF.Sin(yaw), MathF.Cos(yaw), yaw));
                world.Step(Dt);
            }

            world.SetInput(playerId, new InputCommand(seq++, 0f, 0f, 0f));
            world.Step(Dt);

            var result = world.Deploy(playerId, itemId);
            Assert.That(result.Ok, Is.True, $"setup: deploy {itemId} failed: {result.Reason}");
            seqEnd = seq;
            return result.Reason;
        }

        // ---------------------------------------------------------------- //

        [Test]
        public void LatentAnomalyIgnoresDistantHeat()
        {
            // The spawn at the origin is ~12.7m from the anomaly at (-9,9) —
            // deliberately beyond the 12m wake radius. The absence baseline
            // that keeps every counter honest.
            var world = WorldWithAnomaly(out var anomaly);
            world.AddPlayer(Player, "op");

            RunStill(world, 600);

            Assert.That(anomaly.State.StateId, Is.EqualTo("latent"));
            Assert.That(anomaly.State.Position.X, Is.EqualTo(SimConfig.AnomalySpawnX));
            Assert.That(anomaly.Transitions, Is.Empty);
            Assert.That(world.Pressure.Value, Is.Zero);
        }

        [Test]
        public void SustainedProximityWakesExactlyOnTheWindow()
        {
            // Window exactness needs exact geometry, so this drives the system
            // directly: heat appears at tick 1, and the transition must land on
            // tick 120 — not 119, not 121. (A WorldState walk accrues window
            // ticks during the approach the moment the path dips inside 12m,
            // which is correct behaviour but ruins the arithmetic.)
            var anomaly = new AnomalySystem(Draught(), "anomaly-1", new Vector3(-9f, 0f, 9f));
            var pressure = new IncidentPressure();
            var deployed = new List<DeployedItemState>();
            var near = new List<HeatSource>
            {
                new HeatSource("player-1", new Vector3(-9f, 0f, 1f),
                    SimConfig.BodyHeatC, SimConfig.BodyHeatCoreRadius, SimConfig.BodyHeatFalloffRadius),
            };

            for (int tick = 1; tick <= 119; tick++) anomaly.Step(tick, near, deployed, pressure);
            Assert.That(anomaly.State.StateId, Is.EqualTo("latent"),
                "woke before the 120-tick window elapsed");

            anomaly.Step(120, near, deployed, pressure);
            Assert.That(anomaly.State.StateId, Is.EqualTo("aware"),
                "did not wake exactly on the window");
            Assert.That(anomaly.Transitions, Has.Count.EqualTo(1));
            Assert.That(anomaly.Transitions[0].Tick, Is.EqualTo(120));
            Assert.That(pressure.Value, Is.EqualTo(1));
        }

        [Test]
        public void ApproachAccrualWakesItThroughTheFullWorld()
        {
            // The WorldState integration half: a player who walks inside the
            // radius and stays there wakes it — accrual during the approach
            // counts, exactly one transition fires, and pressure lands at 1.
            var world = WorldWithAnomaly(out var anomaly);
            world.AddPlayer(Player, "op");

            int seq = 1;
            for (int i = 0; i < 300; i++)
            {
                Vector3 pos = default;
                foreach (var p in world.Snapshot().Players) if (p.Id == Player) pos = p.Position;
                float dx = -6f - pos.X, dz = 0.5f - pos.Z;
                if (MathF.Sqrt(dx * dx + dz * dz) <= 0.1f) break;
                float yaw = MathF.Atan2(dx, dz);
                world.SetInput(Player, new InputCommand(seq++, MathF.Sin(yaw), MathF.Cos(yaw), yaw));
                world.Step(Dt);
            }

            RunStill(world, 130);

            Assert.That(anomaly.State.StateId, Is.EqualTo("aware"));
            Assert.That(anomaly.Transitions, Has.Count.EqualTo(1), "more than one transition fired");
            Assert.That(world.Pressure.Value, Is.EqualTo(1));
        }

        [Test]
        public void SustainResetsWhenThePlayerLeaves()
        {
            // Consecutive ticks, never cumulative — a counter that survives
            // absence is a haunted counter. Drive the anomaly directly to keep
            // the geometry exact: heat present 90 ticks, absent 10, present 90.
            var anomaly = new AnomalySystem(Draught(), "anomaly-1", new Vector3(-9f, 0f, 9f));
            var pressure = new IncidentPressure();
            var deployed = new List<DeployedItemState>();
            var near = new List<HeatSource>
            {
                new HeatSource("player-1", new Vector3(-9f, 0f, 1f),
                    SimConfig.BodyHeatC, SimConfig.BodyHeatCoreRadius, SimConfig.BodyHeatFalloffRadius),
            };
            var gone = new List<HeatSource>();

            int tick = 0;
            for (int i = 0; i < 90; i++) anomaly.Step(++tick, near, deployed, pressure);
            for (int i = 0; i < 10; i++) anomaly.Step(++tick, gone, deployed, pressure);
            for (int i = 0; i < 90; i++) anomaly.Step(++tick, near, deployed, pressure);

            Assert.That(anomaly.State.StateId, Is.EqualTo("latent"),
                "two interrupted 90-tick spells summed into one 120-tick window");

            // And 120 uninterrupted ticks from here does wake it.
            for (int i = 0; i < 121; i++) anomaly.Step(++tick, near, deployed, pressure);
            Assert.That(anomaly.State.StateId, Is.EqualTo("aware"));
        }

        [Test]
        public void ADeployedFloodlightAloneWakesIt()
        {
            // No players in range — the deployer walks away — but the tripod
            // stays. "Any player OR powered heat source", and HeatField reads
            // item heat data rather than treating players as special.
            var world = WorldWithAnomaly(out var anomaly);
            world.AddPlayer(Player, "op");
            world.GiveItem(Player, ItemCatalog.FloodlightTripod);

            DeployAt(world, Player, ItemCatalog.FloodlightTripod, new Vector3(-6f, 0f, 1f), 1, out int seq);

            // Deployer leaves for the far corner, out of everything.
            for (int i = 0; i < 200; i++)
            {
                world.SetInput(Player, new InputCommand(seq++, 1f, -1f, MathF.PI * 0.75f));
                world.Step(Dt);
            }

            RunStill(world, 130);

            // It wakes via the tripod — and then, correctly, hunts the tripod
            // itself as the hottest thing present and may bank on its own
            // lure. The wake is what this test pins; the trigger log proves
            // the item alone caused it.
            Assert.That(anomaly.State.StateId, Is.Not.EqualTo("latent"),
                "a hot deployed item alone did not wake it");
            Assert.That(anomaly.Transitions[0].TriggerId, Is.EqualTo("heat-detected"));
        }

        [Test]
        public void TheLureHoldsOffLockOn()
        {
            // A player inside 6m, but a hotter floodlight further out: the
            // strongest source is beyond lock-on range, so the anomaly stays
            // aware — the lure works. Direct drive for exact geometry.
            var anomaly = new AnomalySystem(Draught(), "anomaly-1", new Vector3(0f, 0f, 0f));
            var pressure = new IncidentPressure();
            var deployed = new List<DeployedItemState>();

            var withLure = new List<HeatSource>
            {
                new HeatSource("floodlight", new Vector3(0f, 0f, 9f), 60f,
                    SimConfig.FloodlightCoreRadius, SimConfig.FloodlightFalloffRadius),
                new HeatSource("player-1", new Vector3(0f, 0f, -5f),
                    SimConfig.BodyHeatC, SimConfig.BodyHeatCoreRadius, SimConfig.BodyHeatFalloffRadius),
            };

            int tick = 0;
            // First it wakes (both sources are inside the 12m wake radius).
            for (int i = 0; i < 130; i++) anomaly.Step(++tick, withLure, deployed, pressure);
            Assert.That(anomaly.State.StateId, Is.EqualTo("aware"), "setup: never woke");

            // Aware, it drifts toward the LURE (hotter), away from the player —
            // and lock-on never fires because the strongest source stays >6m
            // until the anomaly closes the gap... so hold it in place by
            // stepping few enough ticks that it cannot reach 6m of the lure:
            // drift is 1.0m/s from z=0 toward z=9; 60 ticks moves 2m.
            for (int i = 0; i < 60; i++) anomaly.Step(++tick, withLure, deployed, pressure);

            Assert.That(anomaly.State.StateId, Is.EqualTo("aware"),
                "locked on while the strongest source was outside 6m");
            Assert.That(anomaly.State.Position.Z, Is.GreaterThan(0.5f),
                "did not drift toward the hotter source");

            // Remove the lure: the player becomes strongest. The anomaly has
            // drifted ~2m toward the departed lure, so it must first close back
            // inside 6m of the player (~30 ticks at aware speed) and then hold
            // the 36-tick window — 100 ticks covers both with slack.
            var playerOnly = new List<HeatSource> { withLure[1] };
            for (int i = 0; i < 100; i++) anomaly.Step(++tick, playerOnly, deployed, pressure);
            Assert.That(anomaly.State.StateId, Is.EqualTo("drawn"),
                "did not lock on once the lure was gone");
        }

        [Test]
        public void DriftIsDeterministicWithOrdinalTieBreak()
        {
            AnomalySystem Run()
            {
                var anomaly = new AnomalySystem(Draught(), "anomaly-1", Vector3.Zero);
                var pressure = new IncidentPressure();
                var deployed = new List<DeployedItemState>();
                var sources = new List<HeatSource>
                {
                    new HeatSource("alpha", new Vector3(-4f, 0f, 0f),
                        SimConfig.BodyHeatC, SimConfig.BodyHeatCoreRadius, SimConfig.BodyHeatFalloffRadius),
                    new HeatSource("beta", new Vector3(4f, 0f, 0f),
                        SimConfig.BodyHeatC, SimConfig.BodyHeatCoreRadius, SimConfig.BodyHeatFalloffRadius),
                };
                for (int tick = 1; tick <= 400; tick++) anomaly.Step(tick, sources, deployed, pressure);
                return anomaly;
            }

            var first = Run();
            var second = Run();

            // Equal heat, equal distance: "alpha" wins by ordinal id, twice.
            Assert.That(first.State.Position.X, Is.LessThan(0f), "did not drift toward the ordinal-first source");
            Assert.That(second.State.Position.X, Is.EqualTo(first.State.Position.X), "runs diverged");
            Assert.That(second.State.Position.Z, Is.EqualTo(first.State.Position.Z), "runs diverged");
            Assert.That(second.Transitions.Count, Is.EqualTo(first.Transitions.Count));
        }

        [Test]
        public void ClosedDoorBlocksThePlayerNotTheDraught()
        {
            // The crew sealed the plant room and it reached the stairwell
            // anyway: door solids stop players, never the anomaly. If doors
            // trapped it, a two-door pincer would replace the heat fence.
            var anomaly = new AnomalySystem(Draught(), "anomaly-1",
                new Vector3(SimConfig.Door1Solid.MaxX + 1.5f, 0f, 8f));
            var pressure = new IncidentPressure();
            var deployed = new List<DeployedItemState>();

            // A heat source west of the door; the anomaly starts east of it.
            var sources = new List<HeatSource>
            {
                new HeatSource("bait", new Vector3(SimConfig.Door1Solid.MinX - 3f, 0f, 8f),
                    SimConfig.BodyHeatC, SimConfig.BodyHeatCoreRadius, SimConfig.BodyHeatFalloffRadius),
            };

            int tick = 0;
            for (int i = 0; i < 130; i++) anomaly.Step(++tick, sources, deployed, pressure); // wake
            for (int i = 0; i < 200; i++) anomaly.Step(++tick, sources, deployed, pressure); // drift west

            Assert.That(anomaly.State.Position.X, Is.LessThan(SimConfig.Door1Solid.MinX),
                "the closed door stopped the draught — a door pincer would beat the fence");
        }

        [Test]
        public void AFloodlightFenceBanksIt()
        {
            var anomaly = new AnomalySystem(Draught(), "anomaly-1", new Vector3(0f, 0f, 8f));
            var pressure = new IncidentPressure();
            var deployed = new List<DeployedItemState>();

            // Bait south, fence tripod directly on the approach line. The
            // >=40C isotherm around a 60C tripod reaches ~1.8m out.
            var sources = new List<HeatSource>
            {
                new HeatSource("bait", new Vector3(0f, 0f, -6f),
                    SimConfig.BodyHeatC, SimConfig.BodyHeatCoreRadius, SimConfig.BodyHeatFalloffRadius),
                new HeatSource("deployed-9", new Vector3(0f, 0f, 2f), 60f,
                    SimConfig.FloodlightCoreRadius, SimConfig.FloodlightFalloffRadius),
            };

            int tick = 0;
            for (int i = 0; i < 1000; i++)
            {
                anomaly.Step(++tick, sources, deployed, pressure);
                Assert.That(HeatField.SampleC(anomaly.State.Position, sources), Is.LessThan(40f),
                    $"tick {tick}: the anomaly occupies a >=40C position — it crossed the fence");
                if (anomaly.State.StateId == "banked") break;
            }

            Assert.That(anomaly.State.StateId, Is.EqualTo("banked"),
                "the fence never banked it");
            var banked = anomaly.State.Position;

            // Banked means stopped.
            for (int i = 0; i < 60; i++) anomaly.Step(++tick, sources, deployed, pressure);
            Assert.That(anomaly.State.Position, Is.EqualTo(banked), "a banked anomaly kept drifting");
        }

        [Test]
        public void GradientBreachReleasesOnlyAfterTheGraceWindow()
        {
            // The GDD 8.5 recovery window: kill the fence briefly and restore
            // it — still banked. Leave it down past the 90-tick window — drawn.
            var anomaly = new AnomalySystem(Draught(), "anomaly-1", new Vector3(0f, 0f, 8f));
            var pressure = new IncidentPressure();
            var deployed = new List<DeployedItemState>();

            var fence = new HeatSource("deployed-9", new Vector3(0f, 0f, 2f), 60f,
                SimConfig.FloodlightCoreRadius, SimConfig.FloodlightFalloffRadius);
            var bait = new HeatSource("bait", new Vector3(0f, 0f, -6f),
                SimConfig.BodyHeatC, SimConfig.BodyHeatCoreRadius, SimConfig.BodyHeatFalloffRadius);
            var withFence = new List<HeatSource> { bait, fence };
            var without = new List<HeatSource> { bait };

            int tick = 0;
            for (int i = 0; i < 1000 && anomaly.State.StateId != "banked"; i++)
                anomaly.Step(++tick, withFence, deployed, pressure);
            Assert.That(anomaly.State.StateId, Is.EqualTo("banked"), "setup: never banked");

            // Down for 75 ticks (2.5s) — inside the 90-tick grace.
            for (int i = 0; i < 75; i++) anomaly.Step(++tick, without, deployed, pressure);
            Assert.That(anomaly.State.StateId, Is.EqualTo("banked"),
                "released before the grace window elapsed");

            // Restored: the counter must reset fully.
            for (int i = 0; i < 60; i++) anomaly.Step(++tick, withFence, deployed, pressure);
            Assert.That(anomaly.State.StateId, Is.EqualTo("banked"));

            // Down past the window: released, and pressure spikes.
            int before = pressure.Value;
            for (int i = 0; i < 95; i++) anomaly.Step(++tick, without, deployed, pressure);
            Assert.That(anomaly.State.StateId, Is.EqualTo("drawn"),
                "a dead fence held it forever");
            Assert.That(pressure.Value, Is.EqualTo(before + 3));
        }

        [Test]
        public void PlayersCannotFenceIt()
        {
            // A wall of bodies across the approach: 37 < 40 is a rule, not a
            // coincidence of tuning.
            var anomaly = new AnomalySystem(Draught(), "anomaly-1", new Vector3(0f, 0f, 8f));
            var pressure = new IncidentPressure();
            var deployed = new List<DeployedItemState>();

            var sources = new List<HeatSource>
            {
                new HeatSource("bait", new Vector3(0f, 0f, -6f), 39f, 0.3f, 1.5f),
                new HeatSource("wall-a", new Vector3(-1f, 0f, 2f),
                    SimConfig.BodyHeatC, SimConfig.BodyHeatCoreRadius, SimConfig.BodyHeatFalloffRadius),
                new HeatSource("wall-b", new Vector3(0f, 0f, 2f),
                    SimConfig.BodyHeatC, SimConfig.BodyHeatCoreRadius, SimConfig.BodyHeatFalloffRadius),
                new HeatSource("wall-c", new Vector3(1f, 0f, 2f),
                    SimConfig.BodyHeatC, SimConfig.BodyHeatCoreRadius, SimConfig.BodyHeatFalloffRadius),
            };

            int tick = 0;
            for (int i = 0; i < 900; i++) anomaly.Step(++tick, sources, deployed, pressure);

            Assert.That(anomaly.State.StateId, Is.Not.EqualTo("banked"),
                "human bodies banked it — max-combine or the 37<40 rule broke");
            Assert.That(anomaly.State.Position.Z, Is.LessThan(2f),
                "it never pushed through the body wall");
        }

        [Test]
        public void SealedWhileBankedContainsAndStaysContained()
        {
            var anomaly = new AnomalySystem(Draught(), "anomaly-1", new Vector3(0f, 0f, 8f));
            var pressure = new IncidentPressure();

            var fence = new HeatSource("deployed-9", new Vector3(0f, 0f, 2f), 60f,
                SimConfig.FloodlightCoreRadius, SimConfig.FloodlightFalloffRadius);
            var bait = new HeatSource("bait", new Vector3(0f, 0f, -6f),
                SimConfig.BodyHeatC, SimConfig.BodyHeatCoreRadius, SimConfig.BodyHeatFalloffRadius);
            var withFence = new List<HeatSource> { bait, fence };

            int tick = 0;
            for (int i = 0; i < 1000 && anomaly.State.StateId != "banked"; i++)
                anomaly.Step(++tick, withFence, new List<DeployedItemState>(), pressure);
            Assert.That(anomaly.State.StateId, Is.EqualTo("banked"), "setup: never banked");

            // A transit case deployed within 1.5m of where it banked.
            var caseNearby = new List<DeployedItemState>
            {
                new DeployedItemState
                {
                    Id = "deployed-10",
                    DefinitionId = ItemCatalog.ReinforcedTransitCase,
                    Position = anomaly.State.Position + new Vector3(1f, 0f, 0f),
                    DeployedBy = Player,
                },
            };

            int before = pressure.Value;
            for (int i = 0; i < 80; i++) anomaly.Step(++tick, withFence, caseNearby, pressure);
            Assert.That(anomaly.State.StateId, Is.EqualTo("contained"), "the seal never fired");
            Assert.That(pressure.Value, Is.EqualTo(before - 4 < 0 ? 0 : before - 4));

            // Drop the fence entirely: gradient-lost authors from:banked, and
            // the wildcard heat-wall excludes Contained — nothing may yank a
            // contained anomaly back out of its case.
            for (int i = 0; i < 300; i++)
                anomaly.Step(++tick, new List<HeatSource> { bait }, caseNearby, pressure);
            Assert.That(anomaly.State.StateId, Is.EqualTo("contained"),
                "a contained anomaly escaped through a wildcard or from:banked trigger");
        }

        [Test]
        public void TheDraughtTripsAMotionSensorLikeAnyOtherMover()
        {
            // Through the full WorldState: a sensor armed on the anomaly's
            // approach path fires when it drifts past, and the record's wire-
            // visible fields are indistinguishable from a player's. Who tripped
            // it lives in provenance, server-side only.
            var world = WorldWithAnomaly(out var anomaly);
            world.AddPlayer(Player, "op");
            world.GiveItem(Player, ItemCatalog.MotionSensor);
            world.GiveItem(Player, ItemCatalog.FloodlightTripod);

            // Sensor on the line between the anomaly (-9,9) and the bait we
            // will leave behind; then the deployer parks as bait INSIDE the
            // wake radius but keeps still.
            int seq = 1;
            DeployAt(world, Player, ItemCatalog.MotionSensor, new Vector3(-7f, 0f, 6f), seq, out seq);

            // Park at (-6, 0.5): ~10m from the anomaly, in wake range.
            for (int i = 0; i < 300; i++)
            {
                Vector3 pos = default;
                foreach (var p in world.Snapshot().Players) if (p.Id == Player) pos = p.Position;
                float dx = -6f - pos.X, dz = 0.5f - pos.Z;
                if (MathF.Sqrt(dx * dx + dz * dz) <= 0.1f) break;
                float yaw = MathF.Atan2(dx, dz);
                world.SetInput(Player, new InputCommand(seq++, MathF.Sin(yaw), MathF.Cos(yaw), yaw));
                world.Step(Dt);
            }

            int baseline = world.Evidence.Count;

            // Wake (120) then drift toward the player, past the sensor.
            RunStill(world, 130);
            Assert.That(anomaly.State.StateId, Is.Not.EqualTo("latent"), "setup: never woke");
            RunStill(world, 400);

            Assert.That(world.Evidence.Count, Is.GreaterThan(baseline),
                "the drifting anomaly never tripped the sensor");

            var record = world.Evidence.SnapshotAll()[baseline];
            Assert.That(record.ChannelId, Is.EqualTo("motion"));
            Assert.That(world.Evidence.ProvenanceFor(record.Seq).SubjectId, Is.EqualTo("anomaly-1"),
                "provenance should name the anomaly server-side");
        }

        [Test]
        public void TheFullFenceSequenceReplaysIdentically()
        {
            // Wake, drift, fence, bank, breach, release — scripted end to end
            // twice from fresh systems: bit-identical positions and identical
            // transition logs. The determinism contract for the whole runtime.
            (Vector3 position, List<AnomalySystem.Transition> log) Run()
            {
                var anomaly = new AnomalySystem(Draught(), "anomaly-1", new Vector3(0f, 0f, 8f));
                var pressure = new IncidentPressure();
                var deployed = new List<DeployedItemState>();

                var bait = new HeatSource("bait", new Vector3(0f, 0f, -6f),
                    SimConfig.BodyHeatC, SimConfig.BodyHeatCoreRadius, SimConfig.BodyHeatFalloffRadius);
                var fence = new HeatSource("deployed-9", new Vector3(0f, 0f, 2f), 60f,
                    SimConfig.FloodlightCoreRadius, SimConfig.FloodlightFalloffRadius);

                int tick = 0;
                for (int i = 0; i < 500; i++) anomaly.Step(++tick, new List<HeatSource> { bait, fence }, deployed, pressure);
                for (int i = 0; i < 100; i++) anomaly.Step(++tick, new List<HeatSource> { bait }, deployed, pressure);
                for (int i = 0; i < 200; i++) anomaly.Step(++tick, new List<HeatSource> { bait, fence }, deployed, pressure);

                return (anomaly.State.Position, new List<AnomalySystem.Transition>(anomaly.Transitions));
            }

            var first = Run();
            var second = Run();

            Assert.That(second.position, Is.EqualTo(first.position), "positions diverged");
            Assert.That(second.log.Count, Is.EqualTo(first.log.Count), "transition counts diverged");
            for (int i = 0; i < first.log.Count; i++)
            {
                Assert.That(second.log[i].Tick, Is.EqualTo(first.log[i].Tick), $"transition {i} tick");
                Assert.That(second.log[i].TriggerId, Is.EqualTo(first.log[i].TriggerId), $"transition {i} trigger");
            }
        }

        [Test]
        public void ANonGradientBankIgnoresStaleRefusalPoints()
        {
            // The review's resurrection scenario: graze a fence early (refusals
            // recorded, wall window never filled), then get trapped by a
            // barrier much later, far away. The bank must anchor where THIS
            // bank happened — a refusal recorded against the long-dead wall
            // would sample ambient forever and self-release the trap on
            // schedule, the exact bug the refused-candidate design fixed.
            var definition = new AnomalyDefinition
            {
                Id = "trap-wisp",
                ContentRevision = "test",
                GradientBlockC = 40f,
                States = new List<AnomalyStateDef>
                {
                    new AnomalyStateDef { Id = "roam", Kind = AnomalyStateKind.Active, SpeedMps = 1.0f },
                    new AnomalyStateDef { Id = "trapped", Kind = AnomalyStateKind.Vulnerable, SpeedMps = 0f },
                },
                Triggers = new List<AnomalyTriggerDef>
                {
                    new AnomalyTriggerDef
                    {
                        Id = "heat-wall", FromStateId = null, ToStateId = "trapped",
                        When = new SenseParams(SenseKind.PathBlockedByGradient, thresholdCelsius: 40f),
                        WindowTicks = 300, PressureDelta = -2,
                    },
                    new AnomalyTriggerDef
                    {
                        Id = "trapped-by-barrier", FromStateId = "roam", ToStateId = "trapped",
                        When = new SenseParams(SenseKind.EnclosedBy, radiusMetres: 2f, itemId: "portable-barrier"),
                        WindowTicks = 30, PressureDelta = -1,
                    },
                    new AnomalyTriggerDef
                    {
                        Id = "gradient-lost", FromStateId = "trapped", ToStateId = "roam",
                        When = new SenseParams(SenseKind.GradientBelow, thresholdCelsius: 40f),
                        WindowTicks = 90, PressureDelta = 3,
                    },
                },
            };

            var anomaly = new AnomalySystem(definition, "anomaly-1", new Vector3(0f, 0f, 4.5f));
            var pressure = new IncidentPressure();
            var noItems = new List<DeployedItemState>();
            int tick = 0;

            // Phase 1: graze the fence. The 60C floodlight is the strongest
            // source, so it drifts south into the 40C isotherm and is refused
            // for a few dozen ticks — far short of the 300-tick wall window.
            var bait = new HeatSource("bait", new Vector3(0f, 0f, -6f),
                SimConfig.BodyHeatC, SimConfig.BodyHeatCoreRadius, SimConfig.BodyHeatFalloffRadius);
            var fence = new HeatSource("deployed-9", new Vector3(0f, 0f, 2f), 60f,
                SimConfig.FloodlightCoreRadius, SimConfig.FloodlightFalloffRadius);
            for (int i = 0; i < 50; i++)
                anomaly.Step(++tick, new List<HeatSource> { bait, fence }, noItems, pressure);
            Assert.That(anomaly.State.StateId, Is.EqualTo("roam"),
                "setup: the graze must not fill the wall window");

            // Phase 2: fence gone; it drifts toward the bait, then all heat
            // dies and it rests far from the old wall.
            for (int i = 0; i < 240; i++)
                anomaly.Step(++tick, new List<HeatSource> { bait }, noItems, pressure);
            for (int i = 0; i < 10; i++)
                anomaly.Step(++tick, new List<HeatSource>(), noItems, pressure);
            var restPosition = anomaly.State.Position;

            // Phase 3: a barrier beside it springs the trap.
            var barrier = new List<DeployedItemState>
            {
                new DeployedItemState
                {
                    Id = "deployed-1", DefinitionId = "portable-barrier",
                    Position = new Vector3(restPosition.X + 1f, 0f, restPosition.Z),
                    DeployedBy = "p1",
                },
            };
            for (int i = 0; i < 31; i++)
                anomaly.Step(++tick, new List<HeatSource>(), barrier, pressure);
            Assert.That(anomaly.State.StateId, Is.EqualTo("trapped"));
            Assert.That(anomaly.Transitions[0].TriggerId, Is.EqualTo("trapped-by-barrier"));

            // Phase 4: the crew keeps the trap site itself hot. If the bank
            // point is here, gradient-lost never counts and the trap holds; if
            // it is the stale phase-1 wall, ambient there fills the release
            // window and the trap self-releases while being maintained
            // perfectly.
            var warm = new List<HeatSource>
            {
                new HeatSource("deployed-2", restPosition, 60f,
                    SimConfig.FloodlightCoreRadius, SimConfig.FloodlightFalloffRadius),
            };
            for (int i = 0; i < 200; i++)
                anomaly.Step(++tick, warm, barrier, pressure);

            Assert.That(anomaly.State.StateId, Is.EqualTo("trapped"),
                "the bank sampled a stale refusal point from a long-dead wall");
        }

        [Test]
        public void TheWildcardRespectsItsExclusions()
        {
            // The wildcard's two exclusions — its own target, and any
            // Contained state — with a sense that is TRUE in the excluded
            // states, so the exclusion is the only thing standing between
            // the anomaly and the transition. The shipped draught cannot
            // exercise this (its wildcard sense needs movement, and the
            // excluded states cannot move), which is exactly why this probe
            // definition exists.
            AnomalySystem Probe(params AnomalyStateDef[] states)
            {
                var definition = new AnomalyDefinition
                {
                    Id = "wildcard-probe",
                    ContentRevision = "test",
                    GradientBlockC = 40f,
                    States = new List<AnomalyStateDef>(states),
                    Triggers = new List<AnomalyTriggerDef>
                    {
                        new AnomalyTriggerDef
                        {
                            Id = "always", FromStateId = null, ToStateId = "snap",
                            When = new SenseParams(SenseKind.HeatWithin, radiusMetres: 100f),
                            WindowTicks = 5, PressureDelta = 1,
                        },
                    },
                };
                return new AnomalySystem(definition, "anomaly-1", Vector3.Zero);
            }

            var heat = new List<HeatSource>
            {
                new HeatSource("p1", Vector3.Zero,
                    SimConfig.BodyHeatC, SimConfig.BodyHeatCoreRadius, SimConfig.BodyHeatFalloffRadius),
            };
            var noItems = new List<DeployedItemState>();

            // Control: from an ordinary state the same sense and window fire
            // on schedule — proving the two refusals below are the
            // exclusions, not a dead sense.
            var pressure = new IncidentPressure();
            var control = Probe(
                new AnomalyStateDef { Id = "idle", Kind = AnomalyStateKind.Latent, SpeedMps = 0f },
                new AnomalyStateDef { Id = "snap", Kind = AnomalyStateKind.Vulnerable, SpeedMps = 0f });
            for (int t = 1; t <= 5; t++) control.Step(t, heat, noItems, pressure);
            Assert.That(control.State.StateId, Is.EqualTo("snap"), "control never fired");

            // Exclusion 1: already in the target state.
            pressure = new IncidentPressure();
            var atTarget = Probe(
                new AnomalyStateDef { Id = "snap", Kind = AnomalyStateKind.Vulnerable, SpeedMps = 0f });
            for (int t = 1; t <= 50; t++) atTarget.Step(t, heat, noItems, pressure);
            Assert.That(atTarget.Transitions, Is.Empty,
                "the wildcard fired into its own target");
            Assert.That(pressure.Value, Is.Zero);

            // Exclusion 2: contained. Nothing may yank it back out of the case.
            pressure = new IncidentPressure();
            var contained = Probe(
                new AnomalyStateDef { Id = "locked", Kind = AnomalyStateKind.Contained, SpeedMps = 0f },
                new AnomalyStateDef { Id = "snap", Kind = AnomalyStateKind.Vulnerable, SpeedMps = 0f });
            for (int t = 1; t <= 50; t++) contained.Step(t, heat, noItems, pressure);
            Assert.That(contained.State.StateId, Is.EqualTo("locked"),
                "a wildcard pulled a contained anomaly out of its case");
            Assert.That(contained.Transitions, Is.Empty);
        }

        [Test]
        public void ThermalCoverageIsARoleSomeoneHolds()
        {
            // The policy that decides whether the anomaly replicates at all.
            // Spawn at the origin is ~12.7m from the anomaly: inside the 15m
            // thermal range, outside the 12m wake radius — visible and latent
            // at once, which is what makes the detect verb a job.
            var world = WorldWithAnomaly(out _);
            world.AddPlayer(Player, "op");

            Assert.That(world.AnomalyOnThermal(), Is.False, "no imager, no coverage");

            world.GiveItem(Player, ItemCatalog.ThermalImager);
            Assert.That(world.AnomalyOnThermal(), Is.True,
                "an imager carrier inside 15m is coverage");

            world.RemovePlayer(Player);
            Assert.That(world.AnomalyOnThermal(), Is.False,
                "the carrier left, and coverage left with them");
        }

        [Test]
        public void TheDebriefRemembersTheWholeContainmentRun()
        {
            // The Phase H capstone, end to end through the real world: lure,
            // fence, bank, seal, recover the kit, walk out — then ask the
            // debrief what happened and check it against what we just did.
            // Every beat below is proven in isolation by an earlier test in
            // this suite; this run is the story they add up to.
            var world = WorldWithAnomaly(out var anomaly);
            world.AddPlayer(Player, "op");
            world.GiveItem(Player, ItemCatalog.FloodlightTripod);
            world.GiveItem(Player, ItemCatalog.ReinforcedTransitCase);

            // The lure IS the fence: a 60C floodlight on the anomaly's side
            // of the arena outranks every body (FenceSealsTheCorridor's lure
            // clause), so the draught wakes, locks onto the tripod, and
            // banks on the rim of its own 40C contour.
            int seq = 1000;
            DeployAt(world, Player, ItemCatalog.FloodlightTripod,
                new Vector3(-9f, 0f, 2f), seq, out seq);

            // Deployer steps well clear of the hunt corridor (and of the
            // arena crate parked at (-4,-3)).
            WalkPlayerTo(world, new Vector3(-5f, 0f, -5f), ref seq);

            for (int i = 0; i < 1500 && anomaly.State.StateId != "banked"; i++)
                world.Step(Dt);
            Assert.That(anomaly.State.StateId, Is.EqualTo("banked"),
                "setup: the lure never banked it");
            var banked = anomaly.State.Position;

            // Seal: the case within 1.5m of wherever it actually banked. A
            // banked anomaly has no contact capability, so the approach is
            // safe by the rules, not by luck.
            DeployAt(world, Player, ItemCatalog.ReinforcedTransitCase,
                new Vector3(banked.X, 0f, banked.Z - 1f), seq, out seq);
            for (int i = 0; i < 200 && anomaly.State.StateId != "contained"; i++)
                world.Step(Dt);
            Assert.That(anomaly.State.StateId, Is.EqualTo("contained"),
                "setup: the seal never fired");

            // Recover the kit: the tripod, then the case — the payload rides
            // out in hand. Deploy order makes these deployed-1 and
            // deployed-2.
            WalkPlayerTo(world, new Vector3(-9f, 0f, 1.2f), ref seq);
            Assert.That(world.Retrieve(Player, "deployed-1").Ok, Is.True,
                "setup: tripod retrieval failed");
            WalkPlayerTo(world, new Vector3(banked.X, 0f, banked.Z - 0.8f), ref seq);
            Assert.That(world.Retrieve(Player, "deployed-2").Ok, Is.True,
                "setup: case retrieval failed");

            WalkPlayerTo(world, new Vector3(SimConfig.ExtractionX, 0f, SimConfig.ExtractionZ), ref seq);
            Assert.That(world.Extract(Player).Ok, Is.True, "setup: extraction failed");

            // ---- the debrief reads it all back ---- //
            var report = Debrief.DebriefReport.Build(world);

            Assert.That(report.Assessment, Is.EqualTo(Debrief.DebriefAssessment.Exemplary),
                "custody, no injuries, every item recovered, everyone out");
            Assert.That(report.CustodyEstablished, Is.True);
            Assert.That(report.CustodyTick, Is.GreaterThan(0));
            Assert.That(report.CustodyTick, Is.LessThanOrEqualTo(world.Tick));

            // The anomaly's whole arc, in order, from its own transition log.
            var arc = new List<string>();
            foreach (var entry in report.Timeline)
                if (entry.Kind == Debrief.DebriefEventKind.AnomalyTransition)
                    arc.Add(entry.Detail);
            Assert.That(arc.Count, Is.GreaterThanOrEqualTo(4), "the arc is missing beats");
            Assert.That(arc[0], Does.StartWith("heat-detected"));
            Assert.That(arc[arc.Count - 1],
                Is.EqualTo("sealed: banked -> contained"),
                "the story must end in the case");

            var last = report.Timeline[report.Timeline.Count - 1];
            Assert.That(last.Kind, Is.EqualTo(Debrief.DebriefEventKind.Extraction),
                "the final beat is walking out");

            string text = Debrief.DebriefFormatter.Render(report);
            Assert.That(text, Does.Contain("assessment: EXEMPLARY"));
            Assert.That(text, Does.Contain("custody established"));
            Assert.That(text, Does.Contain("all deployed equipment recovered"));
        }

        /// <summary>WalkTo without a deploy at the end, same drive as DeployAt's.</summary>
        static void WalkPlayerTo(WorldState world, Vector3 target, ref int seq)
        {
            for (int i = 0; i < 900; i++)
            {
                Vector3 pos = default;
                foreach (var p in world.Snapshot().Players)
                    if (p.Id == Player) pos = p.Position;

                float dx = target.X - pos.X;
                float dz = target.Z - pos.Z;
                if (MathF.Sqrt(dx * dx + dz * dz) <= 0.15f)
                {
                    world.SetInput(Player, new InputCommand(seq++, 0f, 0f, 0f));
                    world.Step(Dt);
                    return;
                }

                float yaw = MathF.Atan2(dx, dz);
                world.SetInput(Player, new InputCommand(seq++, MathF.Sin(yaw), MathF.Cos(yaw), yaw));
                world.Step(Dt);
            }
            Assert.Fail($"never reached ({target.X}, {target.Z})");
        }
    }
}
