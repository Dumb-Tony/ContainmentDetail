using System.Collections.Generic;
using System.Numerics;
using ContainmentDetail.Core.Anomaly;
using ContainmentDetail.Core.Evidence;
using ContainmentDetail.Core.Items;
using ContainmentDetail.Core.Net;
using ContainmentDetail.Core.Sim;
using NUnit.Framework;

namespace ContainmentDetail.Core.Tests
{
    /// <summary>
    /// The injury seed (GDD 9.3): chill-contact as a windowed capability, the
    /// quantized speed law, the treatment channel, and the prediction
    /// contract under a changing law. Keystone list from the design panel's
    /// verdict — these are the tests the slice was designed to pass.
    /// </summary>
    [TestFixture]
    public class InjuryTests
    {
        const float Dt = SimConfig.TickSeconds;

        /// <summary>
        /// A hunter with chill-contact, direct-drive friendly: starts drawn,
        /// speed authored per test. Window 8 / cooldown 90 are the loaded
        /// graybox numbers.
        /// </summary>
        static AnomalyDefinition ChillWisp(
            float drawnSpeed = 0f, int windowTicks = 8, int cooldownTicks = 90, bool compounding = true)
            => new AnomalyDefinition
            {
                Id = "chill-wisp",
                ContentRevision = "test",
                GradientBlockC = 40f,
                States = new List<AnomalyStateDef>
                {
                    new AnomalyStateDef { Id = "drawn", Kind = AnomalyStateKind.Hunting, SpeedMps = drawnSpeed },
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
                        WindowTicks = windowTicks,
                        Compounding = compounding,
                        Applies = new List<ConditionApplication>
                        {
                            new ConditionApplication(ConditionKind.Exposure, ConditionSeverity.Serious),
                            new ConditionApplication(ConditionKind.MobilityInjury, ConditionSeverity.Serious),
                        },
                    },
                },
            };

        static HeatSource PlayerHeat(string id, Vector3 position) =>
            new HeatSource(id, position,
                SimConfig.BodyHeatC, SimConfig.BodyHeatCoreRadius, SimConfig.BodyHeatFalloffRadius,
                isPlayer: true);

        static readonly List<DeployedItemState> NoItems = new List<DeployedItemState>();

        /* -------------------------------------------------------------- *
         * Contact emission — the windowed dwell
         * -------------------------------------------------------------- */

        [Test]
        public void ChillContactLandsExactlyOnTheDwellWindow()
        {
            var anomaly = new AnomalySystem(ChillWisp(), "anomaly-1", Vector3.Zero);
            var pressure = new IncidentPressure();
            var heat = new List<HeatSource> { PlayerHeat("p1", new Vector3(0.5f, 0f, 0f)) };

            for (int t = 1; t <= 7; t++)
            {
                anomaly.Step(t, heat, NoItems, pressure);
                Assert.That(anomaly.ContactsThisTick, Is.Empty, $"contact landed early at tick {t}");
            }

            anomaly.Step(8, heat, NoItems, pressure);
            Assert.That(anomaly.ContactsThisTick, Has.Count.EqualTo(1),
                "the eighth consecutive in-range tick is the window");
            Assert.That(anomaly.ContactsThisTick[0].PlayerId, Is.EqualTo("p1"));
            Assert.That(anomaly.ContactsThisTick[0].CapabilityId, Is.EqualTo("chill-contact"));
        }

        [Test]
        public void AGrazeNeverLandsAndReentryRestartsTheCounter()
        {
            // GDD 8.2 as harm arithmetic: no exact-frame clip exists. Only
            // dwells land, and leaving the ring for one tick is leaving.
            var anomaly = new AnomalySystem(ChillWisp(), "anomaly-1", Vector3.Zero);
            var pressure = new IncidentPressure();
            var inRange = new List<HeatSource> { PlayerHeat("p1", new Vector3(0.5f, 0f, 0f)) };
            var outOfRange = new List<HeatSource> { PlayerHeat("p1", new Vector3(5f, 0f, 0f)) };

            int tick = 0;
            for (int i = 0; i < 7; i++) anomaly.Step(++tick, inRange, NoItems, pressure);
            anomaly.Step(++tick, outOfRange, NoItems, pressure);
            for (int i = 0; i < 7; i++)
            {
                anomaly.Step(++tick, inRange, NoItems, pressure);
                Assert.That(anomaly.ContactsThisTick, Is.Empty,
                    "a broken dwell must restart from zero, not resume");
            }

            anomaly.Step(++tick, inRange, NoItems, pressure);
            Assert.That(anomaly.ContactsThisTick, Has.Count.EqualTo(1),
                "eight consecutive ticks after the re-entry is a fresh window");
        }

        [Test]
        public void TheCooldownHoldsForExactlyNinetyTicks()
        {
            var anomaly = new AnomalySystem(ChillWisp(), "anomaly-1", Vector3.Zero);
            var pressure = new IncidentPressure();
            var heat = new List<HeatSource> { PlayerHeat("p1", new Vector3(0.5f, 0f, 0f)) };

            var contactTicks = new List<int>();
            for (int t = 1; t <= 200; t++)
            {
                anomaly.Step(t, heat, NoItems, pressure);
                if (anomaly.ContactsThisTick.Count > 0) contactTicks.Add(t);
            }

            Assert.That(contactTicks, Is.EqualTo(new[] { 8, 98, 188 }),
                "a continuous dwell lands on the window, then exactly every cooldown");
        }

        [Test]
        public void TheCooldownIsPerVictimNeverShared()
        {
            // One operative cannot soak for the squad. The synchronized case
            // (both hit on the same tick) is necessary but not sufficient —
            // the review showed a shared, end-of-tick-deferred cooldown passes
            // it. The staggered case is the real proof: p2's first contact
            // lands INSIDE p1's cooldown, and each victim's rhythm is their
            // own dwell plus their own cooldown, uncoupled.
            var anomaly = new AnomalySystem(ChillWisp(), "anomaly-1", Vector3.Zero);
            var pressure = new IncidentPressure();

            var p1Only = new List<HeatSource>
            {
                PlayerHeat("p1", new Vector3(0.5f, 0f, 0f)),
                PlayerHeat("p2", new Vector3(6f, 0f, 0f)),
            };
            var both = new List<HeatSource>
            {
                PlayerHeat("p1", new Vector3(0.5f, 0f, 0f)),
                PlayerHeat("p2", new Vector3(-0.5f, 0f, 0f)),
            };

            var p1Contacts = new List<int>();
            var p2Contacts = new List<int>();
            for (int t = 1; t <= 160; t++)
            {
                anomaly.Step(t, t < 50 ? p1Only : both, NoItems, pressure);
                foreach (var contact in anomaly.ContactsThisTick)
                    (contact.PlayerId == "p1" ? p1Contacts : p2Contacts).Add(t);
            }

            Assert.That(p1Contacts, Is.EqualTo(new[] { 8, 98 }),
                "p1's rhythm is their own dwell and cooldown");
            Assert.That(p2Contacts, Is.EqualTo(new[] { 57, 147 }),
                "p2's first contact lands inside p1's cooldown — nobody soaks for the squad");
        }

        [Test]
        public void AKneelingMedicIsStationaryByRule()
        {
            var world = new WorldState();
            var player = world.AddPlayer("p1", "op");
            world.GiveItem("p1", ItemCatalog.TraumaKit);
            player.Conditions.Add(new ConditionState
            {
                Kind = ConditionKind.MobilityInjury,
                Severity = ConditionSeverity.Serious,
                SourceId = "test",
            });
            HealthSystem.Recompute(player);
            Assert.That(world.BeginTreat("p1", "p1").Ok, Is.True);

            // Sub-deadzone intent every tick: below the cancel threshold, so
            // the kneel continues — and the kneel means it must move NOTHING.
            // Without the rule, this crept ~0.8m across the channel while
            // "kneeling", never tripping the movement cancel.
            var start = player.Position;
            int seq = 0;
            for (int i = 0; i < SimConfig.TreatChannelTicks; i++)
            {
                world.SetInput("p1", new InputCommand(++seq, 0.09f, 0f, 0f));
                world.Step(Dt);
            }

            Assert.That(player.Position.X, Is.EqualTo(start.X), "a kneeling medic crept");
            Assert.That(player.Position.Z, Is.EqualTo(start.Z), "a kneeling medic crept");
            Assert.That(player.Conditions[0].Stabilized, Is.True,
                "sub-deadzone intent must not cancel the kneel");

            // And the same intent moves a player who is NOT kneeling.
            var walker = world.AddPlayer("p2", "op");
            world.SetInput("p2", new InputCommand(1, 0.09f, 0f, 0f));
            world.Step(Dt);
            Assert.That(walker.Position.X, Is.GreaterThan(0f),
                "the stationary rule applies to kneeling, not to walking");
        }

        [Test]
        public void OnlyPlayersCanBeWounded()
        {
            // A floodlight inside chill range is a lure doing its job, not a
            // casualty — the IsPlayer gate.
            var anomaly = new AnomalySystem(ChillWisp(), "anomaly-1", Vector3.Zero);
            var pressure = new IncidentPressure();
            var heat = new List<HeatSource>
            {
                new HeatSource("deployed-1", new Vector3(0.5f, 0f, 0f), 60f,
                    SimConfig.FloodlightCoreRadius, SimConfig.FloodlightFalloffRadius),
            };

            for (int t = 1; t <= 50; t++)
            {
                anomaly.Step(t, heat, NoItems, pressure);
                Assert.That(anomaly.ContactsThisTick, Is.Empty);
            }
        }

        [Test]
        public void CapabilitiesEvaluateAfterTriggersOnTheSettledState()
        {
            // The tick the anomaly banks, contact cannot fire: triggers run
            // first, and the capability reads the settled state. The fence
            // rescue is immediate, structurally.
            var definition = ChillWisp(windowTicks: 1, cooldownTicks: 0);
            ((List<AnomalyStateDef>)definition.States).Add(
                new AnomalyStateDef { Id = "banked", Kind = AnomalyStateKind.Vulnerable, SpeedMps = 0f });
            ((List<AnomalyTriggerDef>)definition.Triggers).Add(
                new AnomalyTriggerDef
                {
                    Id = "give-up", FromStateId = "drawn", ToStateId = "banked",
                    When = new SenseParams(SenseKind.HeatWithin, radiusMetres: 100f),
                    WindowTicks = 5, PressureDelta = 0,
                });

            var anomaly = new AnomalySystem(definition, "anomaly-1", Vector3.Zero);
            var pressure = new IncidentPressure();
            var heat = new List<HeatSource> { PlayerHeat("p1", new Vector3(0.5f, 0f, 0f)) };

            var contactTicks = new List<int>();
            for (int t = 1; t <= 10; t++)
            {
                anomaly.Step(t, heat, NoItems, pressure);
                if (anomaly.ContactsThisTick.Count > 0) contactTicks.Add(t);
            }

            Assert.That(anomaly.State.StateId, Is.EqualTo("banked"));
            Assert.That(anomaly.Transitions[0].Tick, Is.EqualTo(5), "setup: the trigger fires at 5");
            Assert.That(contactTicks, Is.EqualTo(new[] { 1, 2, 3, 4 }),
                "contact fired on or after the tick the state left 'drawn'");
        }

        [Test]
        public void ARemovedPlayersContactStateLeavesWithThem()
        {
            var anomaly = new AnomalySystem(ChillWisp(), "anomaly-1", Vector3.Zero);
            var pressure = new IncidentPressure();
            var heat = new List<HeatSource> { PlayerHeat("p1", new Vector3(0.5f, 0f, 0f)) };

            int tick = 0;
            for (int i = 0; i < 7; i++) anomaly.Step(++tick, heat, NoItems, pressure);

            // Leave and rejoin under the same id. Without ForgetPlayer, the
            // rejoiner inherits a seven-tick dwell they never stood.
            anomaly.ForgetPlayer("p1");

            var contactTicks = new List<int>();
            for (int i = 0; i < 8; i++)
            {
                anomaly.Step(++tick, heat, NoItems, pressure);
                if (anomaly.ContactsThisTick.Count > 0) contactTicks.Add(tick);
            }

            Assert.That(contactTicks, Is.EqualTo(new[] { 15 }),
                "the window must refill from zero after a forget");
        }

        /* -------------------------------------------------------------- *
         * Applying contacts — severity, compounding, the speed law
         * -------------------------------------------------------------- */

        static Dictionary<string, PlayerState> OnePlayer(out PlayerState player)
        {
            player = new PlayerState { Id = "p1", Name = "op", Position = Vector3.Zero };
            return new Dictionary<string, PlayerState> { ["p1"] = player };
        }

        [Test]
        public void FirstContactAppliesSeriousExposureAndMobility()
        {
            var players = OnePlayer(out var player);
            var ledger = new EvidenceLedger();
            var pressure = new IncidentPressure();
            var contacts = new List<AnomalyContact> { new AnomalyContact("p1", "chill-contact") };

            HealthSystem.ApplyContacts(100, contacts, ChillWisp(), "anomaly-1", players, ledger, pressure);

            Assert.That(player.Conditions, Has.Count.EqualTo(2));
            Assert.That(player.Conditions[0].Kind, Is.EqualTo(ConditionKind.Exposure));
            Assert.That(player.Conditions[0].Severity, Is.EqualTo(ConditionSeverity.Serious));
            Assert.That(player.Conditions[1].Kind, Is.EqualTo(ConditionKind.MobilityInjury));
            Assert.That(player.Conditions[1].Severity, Is.EqualTo(ConditionSeverity.Serious));
            Assert.That(player.MoveSpeedPct, Is.EqualTo(70), "hurt, felt, still faster than the hunter");
            Assert.That(pressure.Value, Is.EqualTo(SimConfig.ContactPressureDelta));

            var records = ledger.SnapshotAll();
            Assert.That(records, Has.Count.EqualTo(2), "one record per application");
            Assert.That(records[0].Kind, Is.EqualTo(ObservationKind.InjurySustained));
            Assert.That(records[0].Type, Is.EqualTo(EvidenceType.Biological));
            Assert.That(records[0].SourceId, Is.EqualTo("p1"), "the body is the instrument");
            Assert.That(ledger.ProvenanceFor(records[0].Seq).SubjectId, Is.EqualTo("anomaly-1"),
                "who touched them is provenance, server-side, never record");
        }

        [Test]
        public void CompoundingWorsensThenClampsAndRefreshes()
        {
            var players = OnePlayer(out var player);
            var ledger = new EvidenceLedger();
            var pressure = new IncidentPressure();
            var definition = ChillWisp();
            var contacts = new List<AnomalyContact> { new AnomalyContact("p1", "chill-contact") };

            HealthSystem.ApplyContacts(100, contacts, definition, "anomaly-1", players, ledger, pressure);
            Assert.That(player.MoveSpeedPct, Is.EqualTo(70));
            Assert.That(pressure.Value, Is.EqualTo(2));

            // Second contact: survivable once is once. Both conditions worsen
            // a step; the squad's authored abort condition is now mechanical.
            HealthSystem.ApplyContacts(200, contacts, definition, "anomaly-1", players, ledger, pressure);
            Assert.That(player.Conditions[0].Severity, Is.EqualTo(ConditionSeverity.Critical));
            Assert.That(player.Conditions[1].Severity, Is.EqualTo(ConditionSeverity.Critical));
            Assert.That(player.MoveSpeedPct, Is.EqualTo(50), "knife-edge above the hunter");
            Assert.That(pressure.Value, Is.EqualTo(4));

            // Third: the clamp — and the rung where 9.5 attaches. Severity
            // holds, the tick refreshes, pressure spikes harder, and the
            // operative goes down: the speed law reads zero, not fifty.
            HealthSystem.ApplyContacts(300, contacts, definition, "anomaly-1", players, ledger, pressure);
            Assert.That(player.Conditions[0].Severity, Is.EqualTo(ConditionSeverity.Critical));
            Assert.That(player.Conditions[0].AppliedTick, Is.EqualTo(300));
            Assert.That(player.LifeState, Is.EqualTo(PlayerLifeState.Downed));
            Assert.That(player.MoveSpeedPct, Is.Zero);
            Assert.That(pressure.Value, Is.EqualTo(7));
        }

        [Test]
        public void TreatmentDoesNotResetTheMissionsCount()
        {
            var players = OnePlayer(out var player);
            var ledger = new EvidenceLedger();
            var pressure = new IncidentPressure();
            var definition = ChillWisp();
            var contacts = new List<AnomalyContact> { new AnomalyContact("p1", "chill-contact") };

            HealthSystem.ApplyContacts(100, contacts, definition, "anomaly-1", players, ledger, pressure);
            HealthSystem.StabilizeAll(player);
            Assert.That(player.MoveSpeedPct, Is.EqualTo(85), "stabilized: better, never whole");

            // Re-contact after treatment still compounds — and clears the
            // stabilization, demanding another kit.
            HealthSystem.ApplyContacts(200, contacts, definition, "anomaly-1", players, ledger, pressure);
            Assert.That(player.Conditions[1].Severity, Is.EqualTo(ConditionSeverity.Critical));
            Assert.That(player.Conditions[1].Stabilized, Is.False);
            Assert.That(player.MoveSpeedPct, Is.EqualTo(50));

            HealthSystem.StabilizeAll(player);
            Assert.That(player.MoveSpeedPct, Is.EqualTo(65), "a stabilized Critical walks at 65");
        }

        [Test]
        public void CarryingACrateSlowsTheCarrierAndReleaseRestoresThem()
        {
            // GDD 9.2: bulky items affect movement — the oldest open review
            // finding, closed by the speed law the injury slice built.
            var world = new WorldState();
            var player = world.AddPlayer("p1", "op");
            player.Position = new Vector3(3f, 0f, 1.5f);

            Assert.That(world.Interact("p1").Reason, Is.EqualTo("grabbed"));
            Assert.That(player.MoveSpeedPct, Is.EqualTo(SimConfig.CarrySpeedPct));

            world.SetInput("p1", new InputCommand(1, 0f, -1f, 0f));
            float before = player.Position.Z;
            world.Step(Dt);
            float expected = SimConfig.PlayerSpeed * (SimConfig.CarrySpeedPct * 0.01f) * Dt;
            Assert.That(before - player.Position.Z, Is.EqualTo(expected).Within(1e-5f),
                "the carrier must move at the carry law, not full speed");

            Assert.That(world.Interact("p1").Reason, Is.EqualTo("released"));
            Assert.That(player.MoveSpeedPct, Is.EqualTo((byte)SimConfig.HealthyPct));
        }

        [Test]
        public void CarryAndInjuryTakeTheWorstLawNeverTheProduct()
        {
            var world = new WorldState();
            var player = world.AddPlayer("p1", "op");
            player.Position = new Vector3(3f, 0f, 1.5f);
            Assert.That(world.Interact("p1").Reason, Is.EqualTo("grabbed"));

            // Serious injury (70) while carrying (75): worst wins — 70, not
            // 52. Min keeps every term an escapability floor of its own.
            player.Conditions.Add(new ConditionState
            {
                Kind = ConditionKind.MobilityInjury,
                Severity = ConditionSeverity.Serious,
                SourceId = "test",
            });
            HealthSystem.Recompute(player);
            Assert.That(player.MoveSpeedPct, Is.EqualTo(70));

            // Dropping the crate while hurt: the injury still governs.
            Assert.That(world.Interact("p1").Reason, Is.EqualTo("released"));
            Assert.That(player.MoveSpeedPct, Is.EqualTo(70));
        }

        [Test]
        public void MovementUsesTheQuantizedPct()
        {
            var moved = Movement.ApplyMoveIntent(Vector3.Zero, 0f, 1f, Dt, null, 70);
            float expected = SimConfig.PlayerSpeed * (70 * 0.01f) * Dt;
            Assert.That(moved.Z, Is.EqualTo(expected),
                "both ends must run this exact arithmetic, bit for bit");
        }

        /* -------------------------------------------------------------- *
         * The full world — contact through Step, and the treatment channel
         * -------------------------------------------------------------- */

        [Test]
        public void AChillContactLandsThroughTheFullWorld()
        {
            // The hunter closes on a standing player and catches them; the
            // injuries, the speed law and the ledger all move together.
            // Cooldown authored huge so exactly one contact lands.
            var world = new WorldState();
            world.LoadAnomaly(ChillWisp(drawnSpeed: 2.0f, cooldownTicks: 100000));
            var player = world.AddPlayer("p1", "op");

            for (int i = 0; i < 400; i++) world.Step(Dt);

            Assert.That(player.Conditions, Has.Count.EqualTo(2), "the anomaly never caught them");
            Assert.That(player.MoveSpeedPct, Is.EqualTo(70));
            Assert.That(world.Pressure.Value, Is.EqualTo(SimConfig.ContactPressureDelta));

            var records = world.Evidence.SnapshotAll();
            Assert.That(records, Has.Count.EqualTo(2));
            Assert.That(records[0].Kind, Is.EqualTo(ObservationKind.InjurySustained));
            Assert.That(records[0].Position.X, Is.EqualTo(player.Position.X).Within(0.001f),
                "the record stands where the victim stood");
        }

        [Test]
        public void TheTreatChannelCompletesOnlyWhenStill()
        {
            var world = new WorldState();
            var player = world.AddPlayer("p1", "op");
            world.GiveItem("p1", ItemCatalog.TraumaKit);
            player.Conditions.Add(new ConditionState
            {
                Kind = ConditionKind.MobilityInjury,
                Severity = ConditionSeverity.Serious,
                SourceId = "test",
                AppliedTick = 0,
            });
            HealthSystem.Recompute(player);
            Assert.That(player.MoveSpeedPct, Is.EqualTo(70));

            Assert.That(world.BeginTreat("p1", "p1").Ok, Is.True);

            // 89 still ticks: channeling, not done.
            for (int i = 0; i < 89; i++) world.Step(Dt);
            Assert.That(player.TreatTicksRemaining, Is.EqualTo(1));
            Assert.That(player.Conditions[0].Stabilized, Is.False);

            // Flinch on the last tick: the channel cancels, the kit survives,
            // nothing was half-applied.
            world.SetInput("p1", new InputCommand(1, 0f, 1f, 0f));
            world.Step(Dt);
            Assert.That(player.TreatingTargetId, Is.Null, "moving must cancel the kneel");
            Assert.That(player.Conditions[0].Stabilized, Is.False);
            Assert.That(player.Inventory.Contains(ItemCatalog.TraumaKit), Is.True,
                "a cancel costs time, never supplies");

            // Kneel again, properly this time.
            Assert.That(world.BeginTreat("p1", "p1").Ok, Is.True);
            for (int i = 0; i < 90; i++) world.Step(Dt);

            Assert.That(player.Conditions[0].Stabilized, Is.True);
            Assert.That(player.Conditions, Has.Count.EqualTo(1), "stabilized, never erased");
            Assert.That(player.MoveSpeedPct, Is.EqualTo(85));
            Assert.That(player.Inventory.Contains(ItemCatalog.TraumaKit), Is.False,
                "the kit is consumed on completion");

            var records = world.Evidence.SnapshotAll();
            Assert.That(records, Has.Count.EqualTo(1));
            Assert.That(records[0].Kind, Is.EqualTo(ObservationKind.TreatmentApplied));
            Assert.That(records[0].DurationTicks, Is.EqualTo(SimConfig.TreatChannelTicks));
        }

        [Test]
        public void TreatRefusesEveryInvalidClaim()
        {
            var world = new WorldState();
            var medic = world.AddPlayer("p1", "medic");

            Assert.That(world.BeginTreat("ghost", "p1").Reason, Is.EqualTo("unknown player"));
            Assert.That(world.BeginTreat("p1", "p1").Reason, Is.EqualTo("no trauma kit"));

            world.GiveItem("p1", ItemCatalog.TraumaKit);
            Assert.That(world.BeginTreat("p1", "ghost").Reason, Is.EqualTo("unknown target"));
            Assert.That(world.BeginTreat("p1", "p1").Reason, Is.EqualTo("nothing to stabilize"));

            // A hurt teammate out of reach: kneeling happens beside people.
            var far = world.AddPlayer("p2", "op");
            far.Conditions.Add(new ConditionState
            {
                Kind = ConditionKind.Exposure, Severity = ConditionSeverity.Serious, SourceId = "test",
            });
            far.Position = new Vector3(8f, 0f, 0f);
            Assert.That(world.BeginTreat("p1", "p2").Reason, Is.EqualTo("out of range"));

            // In range, valid — and a second begin while kneeling is refused.
            far.Position = new Vector3(1f, 0f, 0f);
            Assert.That(world.BeginTreat("p1", "p2").Ok, Is.True);
            Assert.That(world.BeginTreat("p1", "p2").Reason, Is.EqualTo("already treating"));

            Assert.That(medic.Inventory.Contains(ItemCatalog.TraumaKit), Is.True,
                "no refusal may cost a kit");
        }

        [Test]
        public void ADepartedTargetCancelsTheKneel()
        {
            var world = new WorldState();
            world.AddPlayer("p1", "medic");
            var target = world.AddPlayer("p2", "op");
            world.GiveItem("p1", ItemCatalog.TraumaKit);
            target.Conditions.Add(new ConditionState
            {
                Kind = ConditionKind.Exposure, Severity = ConditionSeverity.Serious, SourceId = "test",
            });

            Assert.That(world.BeginTreat("p1", "p2").Ok, Is.True);
            world.RemovePlayer("p2");

            var medic = world.PlayerFor("p1");
            Assert.That(medic.TreatingTargetId, Is.Null,
                "the channel names a person, and the person is gone");
            Assert.That(medic.Inventory.Contains(ItemCatalog.TraumaKit), Is.True);
        }

        /* -------------------------------------------------------------- *
         * Downed and rescue (GDD 9.5)
         * -------------------------------------------------------------- */

        [Test]
        public void AThirdContactDownsTheOperativeAndZeroesTheLaw()
        {
            var players = OnePlayer(out var player);
            var ledger = new EvidenceLedger();
            var pressure = new IncidentPressure();
            var definition = ChillWisp();
            var contacts = new List<AnomalyContact> { new AnomalyContact("p1", "chill-contact") };

            HealthSystem.ApplyContacts(100, contacts, definition, "anomaly-1", players, ledger, pressure);
            HealthSystem.ApplyContacts(200, contacts, definition, "anomaly-1", players, ledger, pressure);
            Assert.That(player.LifeState, Is.EqualTo(PlayerLifeState.Active),
                "two contacts hurt; they do not down");

            HealthSystem.ApplyContacts(300, contacts, definition, "anomaly-1", players, ledger, pressure);
            Assert.That(player.LifeState, Is.EqualTo(PlayerLifeState.Downed),
                "the third-contact clamp is where 9.5 attaches");
            Assert.That(player.MoveSpeedPct, Is.Zero, "downed is absolute");
        }

        [Test]
        public void ANonCompoundingCapabilityNeverDowns()
        {
            var players = OnePlayer(out var player);
            var ledger = new EvidenceLedger();
            var pressure = new IncidentPressure();
            var definition = ChillWisp(compounding: false);
            var contacts = new List<AnomalyContact> { new AnomalyContact("p1", "chill-contact") };

            for (int i = 0; i < 5; i++)
                HealthSystem.ApplyContacts(100 * (i + 1), contacts, definition, "anomaly-1", players, ledger, pressure);

            Assert.That(player.LifeState, Is.EqualTo(PlayerLifeState.Active),
                "a capability that cannot worsen cannot down");
        }

        [Test]
        public void ADownedOperativeMovesNowhereAndEveryVerbRefuses()
        {
            var world = new WorldState();
            var player = world.AddPlayer("p1", "op");
            world.GiveItem("p1", ItemCatalog.TraumaKit);
            player.Conditions.Add(new ConditionState
            {
                Kind = ConditionKind.MobilityInjury, Severity = ConditionSeverity.Critical,
                SourceId = "test",
            });
            player.LifeState = PlayerLifeState.Downed;
            HealthSystem.Recompute(player);

            var start = player.Position;
            world.SetInput("p1", new InputCommand(1, 0f, 1f, 0f));
            world.Step(Dt);
            Assert.That(player.Position.Z, Is.EqualTo(start.Z),
                "the zero law makes downed movement a no-op, prediction-free");

            Assert.That(world.Interact("p1").Reason, Is.EqualTo("you are down"));
            Assert.That(world.Deploy("p1", ItemCatalog.MotionSensor).Reason, Is.EqualTo("you are down"));
            Assert.That(world.Extract("p1").Reason, Is.EqualTo("you are down"));
            Assert.That(world.ToggleNearestDoor("p1").Reason, Is.EqualTo("you are down"));
            Assert.That(world.ToggleNearestCircuit("p1").Reason, Is.EqualTo("you are down"));
            Assert.That(world.BeginTreat("p1", "p1").Reason, Is.EqualTo("you are down"),
                "a downed medic cannot kneel over themselves — rescue is a teammate's verb");
        }

        [Test]
        public void AClampContactPreservesStabilizationWhileItDowns()
        {
            // The premise the revive-eligibility gate exists for, pinned by
            // the REAL path: worsen clears stabilization, but the clamp does
            // not — so the third contact produces exactly the downed-and-
            // fully-stabilized state that a naive treat gate would refuse
            // forever.
            var players = OnePlayer(out var player);
            var ledger = new EvidenceLedger();
            var pressure = new IncidentPressure();
            var definition = ChillWisp();
            var contacts = new List<AnomalyContact> { new AnomalyContact("p1", "chill-contact") };

            HealthSystem.ApplyContacts(100, contacts, definition, "anomaly-1", players, ledger, pressure);
            HealthSystem.ApplyContacts(200, contacts, definition, "anomaly-1", players, ledger, pressure);
            HealthSystem.StabilizeAll(player);

            HealthSystem.ApplyContacts(300, contacts, definition, "anomaly-1", players, ledger, pressure);
            Assert.That(player.LifeState, Is.EqualTo(PlayerLifeState.Downed));
            foreach (var condition in player.Conditions)
                Assert.That(condition.Stabilized, Is.True,
                    "the clamp refreshes the tick; it must not undo treatment");
        }

        [Test]
        public void AContactOnADownedBodyAppliesNothing()
        {
            // Downed IS the floor — and the bound: an anomaly camped on a
            // body must not append ledger records and pump pressure every
            // cooldown forever into a full-ledger broadcast.
            var players = OnePlayer(out var player);
            var ledger = new EvidenceLedger();
            var pressure = new IncidentPressure();
            var definition = ChillWisp();
            var contacts = new List<AnomalyContact> { new AnomalyContact("p1", "chill-contact") };

            for (int i = 0; i < 3; i++)
                HealthSystem.ApplyContacts(100 * (i + 1), contacts, definition, "anomaly-1", players, ledger, pressure);
            Assert.That(player.LifeState, Is.EqualTo(PlayerLifeState.Downed), "setup");

            int recordsAtDown = ledger.SnapshotAll().Count;
            int pressureAtDown = pressure.Value;
            for (int i = 0; i < 10; i++)
                HealthSystem.ApplyContacts(400 + i * 90, contacts, definition, "anomaly-1", players, ledger, pressure);

            Assert.That(ledger.SnapshotAll().Count, Is.EqualTo(recordsAtDown),
                "a camped anomaly must not farm the ledger");
            Assert.That(pressure.Value, Is.EqualTo(pressureAtDown),
                "a camped anomaly must not pump pressure");
        }

        [Test]
        public void AMedicDownedMidKneelCancelsAndKeepsTheKit()
        {
            var world = new WorldState();
            var medic = world.AddPlayer("medic", "m");
            var target = world.AddPlayer("p2", "op");
            world.GiveItem("medic", ItemCatalog.TraumaKit);
            target.Conditions.Add(new ConditionState
            {
                Kind = ConditionKind.Exposure, Severity = ConditionSeverity.Serious, SourceId = "test",
            });
            target.Position = new Vector3(1f, 0f, 0f);

            Assert.That(world.BeginTreat("medic", "p2").Ok, Is.True);
            for (int i = 0; i < 30; i++) world.Step(Dt);

            // The anomaly takes the medic mid-kneel. The channel must die
            // with their consciousness — the review proved the alternative:
            // an unconscious medic completing a revive, and a solo operative
            // self-reviving through a channel that outlived their fall.
            medic.LifeState = PlayerLifeState.Downed;
            HealthSystem.Recompute(medic);
            world.Step(Dt);

            Assert.That(medic.TreatingTargetId, Is.Null, "the kneel must cancel on a down");
            Assert.That(target.Conditions[0].Stabilized, Is.False);
            Assert.That(medic.Inventory.Contains(ItemCatalog.TraumaKit), Is.True,
                "a cancel costs time, never supplies");
        }

        [Test]
        public void AHuntDownsAnOperativeAndATeammateKneelsThemBack()
        {
            // The whole 9.5 loop through the REAL path: the hunter catches a
            // standing operative three times, downs them, camps the body —
            // and a teammate kneels into chill range, pays for it in their
            // own skin, and stands them back up.
            var world = new WorldState();
            world.LoadAnomaly(ChillWisp(drawnSpeed: 2.0f));
            var victim = world.AddPlayer("p1", "op");

            for (int i = 0; i < 420 && victim.LifeState != PlayerLifeState.Downed; i++) world.Step(Dt);
            Assert.That(victim.LifeState, Is.EqualTo(PlayerLifeState.Downed),
                "three cooldown cycles must down the standing victim");

            // Camped: the body keeps the anomaly close, and the ledger stops.
            int recordsAtDown = world.Evidence.SnapshotAll().Count;
            for (int i = 0; i < 200; i++) world.Step(Dt);
            Assert.That(world.Evidence.SnapshotAll().Count, Is.EqualTo(recordsAtDown),
                "the camped anomaly farmed the ledger through the full world");

            // The rescue. The medic kneels inside chill range and takes a
            // contact of their own before the channel completes.
            var medic = world.AddPlayer("medic", "m");
            world.GiveItem("medic", ItemCatalog.TraumaKit);
            medic.Position = new Vector3(victim.Position.X + 0.8f, 0f, victim.Position.Z);
            Assert.That(world.BeginTreat("medic", "p1").Ok, Is.True);
            for (int i = 0; i < SimConfig.TreatChannelTicks; i++) world.Step(Dt);

            Assert.That(victim.LifeState, Is.EqualTo(PlayerLifeState.Active), "the kneel must revive");
            Assert.That(victim.MoveSpeedPct, Is.EqualTo(65));
            Assert.That(medic.Conditions, Is.Not.Empty,
                "kneeling in chill range has a price, and the medic paid it");
            Assert.That(medic.Inventory.Contains(ItemCatalog.TraumaKit), Is.False);
        }

        [Test]
        public void AKneelingTeammateRevivesTheDowned()
        {
            var world = new WorldState();
            world.AddPlayer("medic", "m");
            var target = world.AddPlayer("p2", "op");
            world.GiveItem("medic", ItemCatalog.TraumaKit);

            // Downed with every condition STABILIZED — the nastiest case: a
            // third contact clamps without clearing stabilization, and a
            // treat gate that only looks for unstabilized conditions would
            // make them unrevivable forever.
            target.Conditions.Add(new ConditionState
            {
                Kind = ConditionKind.MobilityInjury, Severity = ConditionSeverity.Critical,
                SourceId = "test", Stabilized = true,
            });
            target.LifeState = PlayerLifeState.Downed;
            HealthSystem.Recompute(target);
            target.Position = new Vector3(1f, 0f, 0f);

            Assert.That(world.BeginTreat("medic", "p2").Ok, Is.True,
                "a downed teammate is always treatable");
            for (int i = 0; i < SimConfig.TreatChannelTicks; i++) world.Step(Dt);

            Assert.That(target.LifeState, Is.EqualTo(PlayerLifeState.Active), "the kneel must revive");
            Assert.That(target.MoveSpeedPct, Is.EqualTo(65),
                "revived means stabilized-Critical, not healthy");
            Assert.That(world.PlayerFor("medic").Inventory.Contains(ItemCatalog.TraumaKit), Is.False,
                "a revive consumes the kit like any treatment");
        }

        /* -------------------------------------------------------------- *
         * The prediction contract under a changing law
         * -------------------------------------------------------------- */

        [Test]
        public void PredictionAgreesBitForBitOnceTheLawArrives()
        {
            var world = new WorldState();
            var player = world.AddPlayer("p1", "op");
            var client = new PredictionClient();

            int seq = 0;

            void TickBoth(bool applySnapshot)
            {
                var command = new InputCommand(++seq, 0f, 1f, 0f);
                client.RecordInput(command);
                world.SetInput("p1", command);
                world.Step(Dt);
                if (applySnapshot)
                    client.ApplySnapshot(player.Position, world.AckFor("p1"),
                        player.MoveSpeedPct, world.Tick);
            }

            // Healthy steady state: exact agreement.
            for (int i = 0; i < 10; i++) TickBoth(applySnapshot: true);
            Assert.That(client.LastCorrection, Is.Zero, "healthy prediction must be exact");

            // The injury lands server-side. For one simulated round trip the
            // client keeps predicting at the old law.
            player.Conditions.Add(new ConditionState
            {
                Kind = ConditionKind.MobilityInjury,
                Severity = ConditionSeverity.Serious,
                SourceId = "test",
            });
            HealthSystem.Recompute(player);
            for (int i = 0; i < 3; i++) TickBoth(applySnapshot: false);

            // The law arrives: the transient is bounded far under the snap
            // threshold, then eases out.
            client.ApplySnapshot(player.Position, world.AckFor("p1"), player.MoveSpeedPct, world.Tick);
            Assert.That(client.SpeedPct, Is.EqualTo(70));
            Assert.That(client.LastCorrection, Is.GreaterThan(0f));
            Assert.That(client.LastCorrection, Is.LessThan(0.2f),
                "the injury transient must be a nudge, not a snap");

            for (int i = 0; i < 40; i++) TickBoth(applySnapshot: true);
            Assert.That(client.LastCorrection, Is.LessThan(0.001f),
                "with the law adopted, prediction converges back to agreement");
        }

        [Test]
        public void AReorderedSnapshotCannotRegressTheSpeedLaw()
        {
            // An injury can land on a tick that consumed no input, so two
            // snapshots can carry EQUAL acks and different laws — only the
            // snapshot tick can order the byte. The panel pinned this exact
            // bug in a rejected proposal.
            var client = new PredictionClient();

            client.ApplySnapshot(new Vector3(0f, 0f, 1f), 5, 70, 100);
            Assert.That(client.SpeedPct, Is.EqualTo(70));

            client.ApplySnapshot(new Vector3(0f, 0f, 1f), 5, 100, 90);
            Assert.That(client.SpeedPct, Is.EqualTo(70),
                "an older snapshot regressed the speed law");

            client.ApplySnapshot(new Vector3(0f, 0f, 1f), 5, 85, 110);
            Assert.That(client.SpeedPct, Is.EqualTo(85), "a newer snapshot must win");
        }

        /* -------------------------------------------------------------- *
         * Determinism
         * -------------------------------------------------------------- */

        [Test]
        public void TwoWorldsProduceIdenticalConditionTimelines()
        {
            WorldState Run()
            {
                var world = new WorldState();
                world.LoadAnomaly(ChillWisp(drawnSpeed: 2.0f));
                world.AddPlayer("p1", "op");

                int seq = 0;
                // Walk toward the hunter, then freeze and get caught twice.
                for (int i = 0; i < 120; i++)
                {
                    world.SetInput("p1", new InputCommand(++seq, -0.707f, 0.707f, 0f));
                    world.Step(Dt);
                }
                for (int i = 0; i < 400; i++) world.Step(Dt);
                return world;
            }

            var first = Run();
            var second = Run();

            var p1 = first.PlayerFor("p1");
            var p2 = second.PlayerFor("p1");
            Assert.That(p2.MoveSpeedPct, Is.EqualTo(p1.MoveSpeedPct));
            Assert.That(p2.Conditions.Count, Is.EqualTo(p1.Conditions.Count));
            for (int i = 0; i < p1.Conditions.Count; i++)
            {
                Assert.That(p2.Conditions[i].Kind, Is.EqualTo(p1.Conditions[i].Kind), $"condition {i}");
                Assert.That(p2.Conditions[i].Severity, Is.EqualTo(p1.Conditions[i].Severity), $"condition {i}");
                Assert.That(p2.Conditions[i].AppliedTick, Is.EqualTo(p1.Conditions[i].AppliedTick), $"condition {i}");
            }

            var firstLedger = first.Evidence.SnapshotAll();
            var secondLedger = second.Evidence.SnapshotAll();
            Assert.That(secondLedger.Count, Is.EqualTo(firstLedger.Count));
            for (int i = 0; i < firstLedger.Count; i++)
            {
                Assert.That(secondLedger[i].Tick, Is.EqualTo(firstLedger[i].Tick), $"record {i}");
                Assert.That(secondLedger[i].Kind, Is.EqualTo(firstLedger[i].Kind), $"record {i}");
            }
            Assert.That(second.Pressure.Value, Is.EqualTo(first.Pressure.Value));
        }
    }
}
