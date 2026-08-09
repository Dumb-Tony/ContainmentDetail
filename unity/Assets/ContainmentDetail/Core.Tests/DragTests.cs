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
    /// GDD 9.5's second and third verbs: teammates can DRAG a downed
    /// operative and EXTRACT them. The rules under test: a body outranks a
    /// box in the Interact resolution; the drag law rides the same
    /// replicated speed byte, min-combined; the body trails the dragger and
    /// is guarded out of geometry on release; a dragger who goes down drops
    /// their casualty; a revived casualty stands out of the drag; and a
    /// dragger in the ring sends the casualty through first.
    /// </summary>
    [TestFixture]
    public class DragTests
    {
        const float Dt = SimConfig.TickSeconds;
        int _seq;

        [SetUp]
        public void SetUp() => _seq = 0;

        void Face(WorldState world, string id, float yaw)
        {
            world.SetInput(id, new InputCommand(++_seq, 0f, 0f, yaw));
            world.Step(Dt);
        }

        void WalkTo(WorldState world, string id, Vector3 target, int budget = 500)
        {
            for (int i = 0; i < budget; i++)
            {
                var pos = world.PlayerFor(id).Position;
                float dx = target.X - pos.X;
                float dz = target.Z - pos.Z;
                if (dx * dx + dz * dz <= 0.04f)
                {
                    world.SetInput(id, new InputCommand(++_seq, 0f, 0f, MathF.Atan2(dx, dz)));
                    world.Step(Dt);
                    return;
                }
                float magnitude = MathF.Sqrt(dx * dx + dz * dz);
                world.SetInput(id, new InputCommand(
                    ++_seq, dx / magnitude, dz / magnitude, MathF.Atan2(dx, dz)));
                world.Step(Dt);
            }
            Assert.Fail($"{id} never reached ({target.X}, {target.Z})");
        }

        static void Down(WorldState world, string id)
        {
            var player = world.PlayerFor(id);
            player.LifeState = PlayerLifeState.Downed;
            HealthSystem.Recompute(player);
        }

        /// <summary>InjuryTests' hunter: one drawn state, compounding chill.</summary>
        static AnomalyDefinition ChillWisp() => new AnomalyDefinition
        {
            Id = "chill-wisp",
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
                    CooldownTicks = 90,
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

        // ------------------------------------------------------------------ //

        [Test]
        public void ABodyOutranksABox()
        {
            var world = new WorldState();
            world.AddPlayer("p1", "rescuer");
            world.AddPlayer("p2", "casualty");

            // The DISCRIMINATING arrangement (the review caught the first
            // version placing the casualty nearer, which any rank-free
            // nearest-wins merge would also pass): the rescuer stands north
            // of crate-1 facing south, the CRATE at 0.6m and the casualty
            // beyond it at 1.7m — both in reach, both in the cone, the box
            // strictly nearer. E must still mean rescue.
            WalkTo(world, "p2", new Vector3(3f, 0f, 0.9f));
            Down(world, "p2");
            WalkTo(world, "p1", new Vector3(3f, 0f, 2.6f));
            Face(world, "p1", MathF.PI);

            var result = world.Interact("p1");

            Assert.That(result.Ok, Is.True, result.Reason);
            Assert.That(result.Reason, Is.EqualTo("dragging p2"));
            Assert.That(world.PlayerFor("p1").Dragging, Is.EqualTo("p2"));
            Assert.That(world.PlayerFor("p1").Carrying, Is.Null,
                "the crate is nearer AND faced, and it still waits — rank, not distance");
        }

        [Test]
        public void TheDragLawRidesTheSpeedByteMinCombined()
        {
            var world = new WorldState();
            var rescuer = world.AddPlayer("p1", "rescuer");
            world.AddPlayer("p2", "casualty");
            Down(world, "p2");
            Face(world, "p1", 0f);

            Assert.That(world.Interact("p1").Reason, Is.EqualTo("dragging p2"));
            Assert.That(rescuer.MoveSpeedPct, Is.EqualTo((byte)SimConfig.DragSpeedPct),
                "dragging is a speed-law term like carrying");

            // A Critical mobility injury (50) is worse than the drag law
            // (55): worst wins, never the product.
            rescuer.Conditions.Add(new ConditionState
            {
                Kind = ConditionKind.MobilityInjury,
                Severity = ConditionSeverity.Critical,
                SourceId = "test",
            });
            HealthSystem.Recompute(rescuer);
            Assert.That(rescuer.MoveSpeedPct, Is.EqualTo((byte)SimConfig.MobilityCriticalPct));

            // Released: the injury still governs.
            Assert.That(world.Interact("p1").Reason, Is.EqualTo("released teammate"));
            Assert.That(rescuer.MoveSpeedPct, Is.EqualTo((byte)SimConfig.MobilityCriticalPct));
        }

        [Test]
        public void ADraggerStaysFasterThanTheThingThatDownedTheirTeammate()
        {
            // The escapability invariant, extended to rescues. The
            // graybox-draught's drawn state is authored at 2.0 m/s (content
            // and the AnomalyRuntimeTests literal both carry it — the weld
            // is by hand). A healthy dragger must outrun it, or dragging a
            // teammate out of the hunt is a trap dressed as a mechanic.
            float draggerSpeed = SimConfig.PlayerSpeed * SimConfig.DragSpeedPct / 100f;
            Assert.That(draggerSpeed, Is.GreaterThan(2.0f));
        }

        [Test]
        public void TheBodyTrailsTheDragger()
        {
            var world = new WorldState();
            world.AddPlayer("p1", "rescuer");
            world.AddPlayer("p2", "casualty");
            Down(world, "p2");
            Face(world, "p1", 0f);
            Assert.That(world.Interact("p1").Reason, Is.EqualTo("dragging p2"));

            for (int i = 0; i < 20; i++)
            {
                world.SetInput("p1", new InputCommand(++_seq, 0f, 1f, 0f));
                world.Step(Dt);
            }

            var dragger = world.PlayerFor("p1");
            var body = world.PlayerFor("p2");
            Assert.That(dragger.Position.Z, Is.GreaterThan(0.5f), "the dragger walked");
            Assert.That(body.Position.X, Is.EqualTo(dragger.Position.X).Within(1e-3f));
            Assert.That(body.Position.Z,
                Is.EqualTo(dragger.Position.Z - SimConfig.DragOffset).Within(1e-3f),
                "the body trails one drag-offset behind the hands pulling it");
            Assert.That(body.MoveSpeedPct, Is.Zero, "downed stays downed while dragged");
        }

        [Test]
        public void ReleaseGuardsTheBodyOutOfGeometry()
        {
            var world = new WorldState();
            world.AddPlayer("p1", "rescuer");
            world.AddPlayer("p2", "casualty");
            Down(world, "p2");
            Face(world, "p1", 0f);
            Assert.That(world.Interact("p1").Reason, Is.EqualTo("dragging p2"));

            // Manufacture the failure the guard exists for: the trailing
            // point inside the arena door's band.
            var body = world.PlayerFor("p2");
            body.Position = new Vector3(8.5f, 0f, 8f);

            Assert.That(world.Interact("p1").Reason, Is.EqualTo("released teammate"));

            var dragger = world.PlayerFor("p1");
            Assert.That(body.Position.X, Is.EqualTo(dragger.Position.X).Within(1e-3f),
                "a body that would land in geometry lands at the dragger's feet");
            Assert.That(body.Position.Z, Is.EqualTo(dragger.Position.Z).Within(1e-3f));
        }

        [Test]
        public void ADraggerGoingDownDropsTheBody()
        {
            // Through the full world: the hunter catches a dragger standing
            // in the open. Third contact downs them, and the sweep drops
            // what they drag — both on the floor, side by side.
            var world = new WorldState();
            world.LoadAnomaly(ChillWisp());
            var rescuer = world.AddPlayer("p1", "rescuer");
            world.AddPlayer("p2", "casualty");
            Down(world, "p2");
            Face(world, "p1", 0f);
            Assert.That(world.Interact("p1").Reason, Is.EqualTo("dragging p2"));

            for (int i = 0; i < 900 && rescuer.LifeState != PlayerLifeState.Downed; i++)
                world.Step(Dt);

            Assert.That(rescuer.LifeState, Is.EqualTo(PlayerLifeState.Downed),
                "setup: the hunter never downed the dragger");
            Assert.That(rescuer.Dragging, Is.Null,
                "a downed dragger cannot keep hold of anyone");
            Assert.That(world.PlayerFor("p2").LifeState,
                Is.EqualTo(PlayerLifeState.Downed), "the casualty is still a casualty");
        }

        [Test]
        public void ARevivedCasualtyStandsOutOfTheDrag()
        {
            var world = new WorldState();
            world.AddPlayer("p1", "rescuer");
            world.AddPlayer("p2", "casualty");
            var medic = world.AddPlayer("p3", "medic");
            world.GiveItem("p3", ItemCatalog.TraumaKit);
            Down(world, "p2");
            Face(world, "p1", 0f);
            Assert.That(world.Interact("p1").Reason, Is.EqualTo("dragging p2"));

            Assert.That(world.BeginTreat("p3", "p2").Ok, Is.True,
                "a dragged casualty is still treatable — the kneel is beside the body");
            for (int i = 0; i < SimConfig.TreatChannelTicks + 2; i++) world.Step(Dt);

            Assert.That(world.PlayerFor("p2").LifeState, Is.EqualTo(PlayerLifeState.Active),
                "setup: the kneel never completed");
            Assert.That(world.PlayerFor("p1").Dragging, Is.Null,
                "you drag a casualty, not a colleague");
            Assert.That(medic.Inventory.Contains(ItemCatalog.TraumaKit), Is.False,
                "the kit was consumed on completion");
        }

        [Test]
        public void HandsEmptyInTheOrderTheyFilled()
        {
            var world = new WorldState();
            var player = world.AddPlayer("p1", "rescuer");
            world.AddPlayer("p2", "casualty");

            // Carry a crate first, then stand by the casualty: E releases
            // the crate, and only the NEXT E begins the rescue.
            WalkTo(world, "p1", new Vector3(3f, 0f, 1.5f));
            Assert.That(world.Interact("p1").Reason, Is.EqualTo("grabbed"));

            WalkTo(world, "p2", new Vector3(3f, 0f, 0.9f));
            Down(world, "p2");
            Face(world, "p1", MathF.PI);

            Assert.That(world.Interact("p1").Reason, Is.EqualTo("released"),
                "the crate leaves the hands first");
            Assert.That(world.Interact("p1").Reason, Is.EqualTo("dragging p2"));
            Assert.That(player.Carrying, Is.Null);
            Assert.That(player.Dragging, Is.EqualTo("p2"));
        }

        [Test]
        public void OneDraggerPerCasualty()
        {
            var world = new WorldState();
            world.AddPlayer("p1", "first");
            world.AddPlayer("p2", "casualty");
            world.AddPlayer("p3", "second");
            Down(world, "p2");
            Face(world, "p1", 0f);
            Assert.That(world.Interact("p1").Reason, Is.EqualTo("dragging p2"));

            Face(world, "p3", 0f);
            var second = world.Interact("p3");
            Assert.That(world.PlayerFor("p3").Dragging, Is.Null,
                "a casualty already in someone's grip is not a candidate");
            Assert.That(second.Reason, Does.Not.StartWith("dragging"));
        }

        [Test]
        public void AReviveInAWallBandStandsTheCasualtyUpClear()
        {
            // The review's sharpest drag finding: the revive release skipped
            // ReleaseDragged's geometry guard, and an ACTIVE player standing
            // inside a solid is refused every move forever — untreatable,
            // undraggable, mission permanently incompletable. The trail
            // point sits in the arena door band when the dragger stands just
            // north of it facing north; the medic kneels from the south.
            var world = new WorldState();
            world.AddPlayer("p1", "rescuer");
            world.AddPlayer("p2", "casualty");
            var medic = world.AddPlayer("p3", "medic");
            world.GiveItem("p3", ItemCatalog.TraumaKit);
            Down(world, "p2");
            Face(world, "p1", 0f);
            Assert.That(world.Interact("p1").Reason, Is.EqualTo("dragging p2"));

            // Park the dragger just north of the arena door band
            // (Aabb.Centred(8.5, 8, 1.5, 0.4): z 7.8..8.2), facing north, so
            // the 0.7m trail lands INSIDE the solid — placed directly, like
            // ReleaseGuardsTheBodyOutOfGeometry, because the guard is what
            // is under test, not the walk that gets you there.
            world.PlayerFor("p1").Position = new Vector3(8.5f, 0f, 8.62f);
            Face(world, "p1", 0f);
            var body = world.PlayerFor("p2");
            Assert.That(body.Position.Z, Is.InRange(7.8f, 8.2f),
                "setup: the trail point must sit inside the door band");

            // The medic kneels from the south side of the band.
            medic.Position = new Vector3(8.5f, 0f, 7.15f);
            Assert.That(world.BeginTreat("p3", "p2").Ok, Is.True, "setup: kneel refused");
            for (int i = 0; i < SimConfig.TreatChannelTicks + 2; i++) world.Step(Dt);

            Assert.That(body.LifeState, Is.EqualTo(PlayerLifeState.Active),
                "setup: the kneel never completed");
            Assert.That(world.PlayerFor("p1").Dragging, Is.Null);

            var dragger = world.PlayerFor("p1");
            Assert.That(body.Position.X, Is.EqualTo(dragger.Position.X).Within(1e-3f),
                "a revive in geometry stands the casualty up at the dragger's feet");
            Assert.That(body.Position.Z, Is.EqualTo(dragger.Position.Z).Within(1e-3f));

            // And the stood-up operative can actually walk.
            float before = body.Position.Z;
            for (int i = 0; i < 10; i++)
            {
                world.SetInput("p2", new InputCommand(++_seq, 0f, 1f, 0f));
                world.Step(Dt);
            }
            Assert.That(body.Position.Z, Is.GreaterThan(before + 0.5f),
                "revived clear of the band means revived able to move");
        }

        [Test]
        public void ADraggedCarriersCrateRidesThisTicksBody()
        {
            // The follow order is drag THEN crates, so a downed carrier's
            // crate is positioned from the body's position THIS tick — the
            // review caught the reversed order making the crate lag a tick
            // behind the body dragging it past.
            var world = new WorldState();
            world.AddPlayer("p1", "rescuer");
            var carrier = world.AddPlayer("p2", "casualty");

            WalkTo(world, "p2", new Vector3(3f, 0f, 1.5f));
            Assert.That(world.Interact("p2").Reason, Is.EqualTo("grabbed"));
            Down(world, "p2");

            WalkTo(world, "p1", new Vector3(3f, 0f, 1.2f));
            Face(world, "p1", 0f);
            Assert.That(world.Interact("p1").Reason, Is.EqualTo("dragging p2"));

            for (int i = 0; i < 15; i++)
            {
                world.SetInput("p1", new InputCommand(++_seq, 0f, 1f, 0f));
                world.Step(Dt);
            }

            CrateState held = null;
            foreach (var crate in world.Snapshot().Crates)
                if (crate.HeldBy == "p2") held = crate;
            Assert.That(held, Is.Not.Null, "setup: the downed carrier lost the crate");

            var bodyForward = Movement.ForwardFromYaw(carrier.Yaw);
            Assert.That(held.Position.X,
                Is.EqualTo(carrier.Position.X + bodyForward.X * SimConfig.CarryOffset).Within(1e-3f),
                "the crate must ride THIS tick's body position, not last tick's");
            Assert.That(held.Position.Z,
                Is.EqualTo(carrier.Position.Z + bodyForward.Z * SimConfig.CarryOffset).Within(1e-3f));
        }

        [Test]
        public void TheDraggerExtractsTheCasualtyFirst()
        {
            var world = new WorldState();
            world.AddPlayer("p1", "rescuer");
            world.AddPlayer("p2", "casualty");
            Down(world, "p2");
            Face(world, "p1", 0f);
            Assert.That(world.Interact("p1").Reason, Is.EqualTo("dragging p2"));

            WalkTo(world, "p1",
                new Vector3(SimConfig.ExtractionX, 0f, SimConfig.ExtractionZ), 600);

            // First X: the casualty goes through — alive, downed, counted.
            var first = world.Extract("p1");
            Assert.That(first.Ok, Is.True, first.Reason);
            Assert.That(first.Reason, Is.EqualTo("teammate extracted"));
            Assert.That(world.Extracted, Does.Contain("p2"));
            Assert.That(world.PlayerFor("p2"), Is.Null, "the casualty left the field");
            Assert.That(world.PlayerFor("p1").Dragging, Is.Null);
            Assert.That(world.MissionComplete, Is.False,
                "the rescuer is still in the field");

            // Second X: the rescuer follows, and NOW the mission completes.
            var second = world.Extract("p1");
            Assert.That(second.Ok, Is.True, second.Reason);
            Assert.That(world.Extracted, Is.EqualTo(new[] { "p2", "p1" }),
                "the debrief's timeline gets both beats, in rescue order");
            Assert.That(world.MissionComplete, Is.True);
        }
    }
}
