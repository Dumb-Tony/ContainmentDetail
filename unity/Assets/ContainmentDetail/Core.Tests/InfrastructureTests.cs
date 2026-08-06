using System;
using System.Numerics;
using ContainmentDetail.Core.Sim;
using NUnit.Framework;

namespace ContainmentDetail.Core.Tests
{
    /// <summary>
    /// Doors and power (GDD 14.5). The seeded world has one door in the
    /// north-east corner on one circuit, closed and unpowered, so "restore
    /// power, then open the door" is the first utilities beat. The door is an
    /// obstacle that can stop being one — which makes this also the first test
    /// of movement colliding with anything but the arena wall.
    /// </summary>
    [TestFixture]
    public class InfrastructureTests
    {
        const string Player = "player-1";
        const float Dt = SimConfig.TickSeconds;

        static WorldState WorldWithPlayer()
        {
            var world = new WorldState();
            world.AddPlayer(Player, "op");
            return world;
        }

        static Vector3 PositionOf(WorldState world, string id)
        {
            foreach (var p in world.Snapshot().Players)
                if (p.Id == id) return p.Position;
            throw new InvalidOperationException($"player {id} missing");
        }

        /// <summary>Walks toward a target until within reach, by distance not duration.</summary>
        static int WalkNear(WorldState world, float targetX, float targetZ, int seq, float stopAt = 1.2f)
        {
            for (int i = 0; i < 400; i++)
            {
                var pos = PositionOf(world, Player);
                float dx = targetX - pos.X;
                float dz = targetZ - pos.Z;
                if (MathF.Sqrt(dx * dx + dz * dz) <= stopAt) return seq;

                float yaw = MathF.Atan2(dx, dz);
                world.SetInput(Player, new InputCommand(seq++, MathF.Sin(yaw), MathF.Cos(yaw), yaw));
                world.Step(Dt);
            }
            Assert.Fail($"never reached ({targetX},{targetZ})");
            return seq;
        }

        static int Push(WorldState world, int ticks, float moveX, float moveZ, int seq)
        {
            float yaw = MathF.Atan2(moveX, moveZ);
            for (int i = 0; i < ticks; i++)
            {
                world.SetInput(Player, new InputCommand(seq++, moveX, moveZ, yaw));
                world.Step(Dt);
            }
            return seq;
        }

        [Test]
        public void TheWorldSeedsOneClosedDoorAndOneDeadCircuit()
        {
            var snapshot = new WorldState().Snapshot();

            Assert.That(snapshot.Doors, Has.Count.EqualTo(1));
            Assert.That(snapshot.Doors[0].Open, Is.False);
            Assert.That(snapshot.Circuits, Has.Count.EqualTo(1));
            Assert.That(snapshot.Circuits[0].On, Is.False);
        }

        [Test]
        public void AClosedDoorBlocksMovement()
        {
            var world = WorldWithPlayer();

            // Stand just west of the door, then push east into it.
            int seq = WalkNear(world, 7.0f, 8f, 1, 0.4f);
            seq = Push(world, 30, 1f, 0f, seq);

            var pos = PositionOf(world, Player);
            Assert.That(pos.X, Is.LessThan(SimConfig.Door1Solid.MinX),
                "the player walked through a closed door");
        }

        [Test]
        public void PushingDiagonallyIntoTheDoorSlidesAlongIt()
        {
            // The door is only 0.4m deep, so a diagonal push slides along its
            // west face for a few ticks, exits the collision band past the
            // north edge, and is then legitimately free to move east — going
            // AROUND a door is allowed; going THROUGH it is not. The
            // properties worth pinning are exactly those two: the free axis
            // keeps moving (sliding, not sticking), and no position along the
            // way is ever inside the solid.
            var world = WorldWithPlayer();

            int seq = WalkNear(world, 7.0f, 8f, 1, 0.4f);
            var before = PositionOf(world, Player);

            for (int i = 0; i < 20; i++)
            {
                float yaw = MathF.Atan2(1f, 1f);
                world.SetInput(Player, new InputCommand(seq++, 1f, 1f, yaw));
                world.Step(Dt);

                Assert.That(
                    SimConfig.Door1Solid.OverlapsCircle(PositionOf(world, Player), SimConfig.PlayerRadius - 0.01f),
                    Is.False, $"tick {i}: the player is inside the door");
            }

            var after = PositionOf(world, Player);
            Assert.That(after.Z, Is.GreaterThan(before.Z + 0.5f),
                "the blocked axis froze the free axis too — sticking, not sliding");
        }

        [Test]
        public void AnUnpoweredDoorRefusesToOperate()
        {
            var world = WorldWithPlayer();
            WalkNear(world, 7.0f, 8f, 1, 0.4f);

            var result = world.ToggleNearestDoor(Player);

            Assert.That(result.Ok, Is.False);
            Assert.That(result.Reason, Is.EqualTo("door has no power"));
            Assert.That(world.Snapshot().Doors[0].Open, Is.False);
        }

        [Test]
        public void DoorToggleIsRefusedOutOfReach()
        {
            var world = WorldWithPlayer();

            var result = world.ToggleNearestDoor(Player);

            Assert.That(result.Ok, Is.False);
            Assert.That(result.Reason, Is.EqualTo("no door in reach"));
        }

        [Test]
        public void CircuitToggleIsRefusedAwayFromTheSwitch()
        {
            var world = WorldWithPlayer();

            var result = world.ToggleNearestCircuit(Player);

            Assert.That(result.Ok, Is.False);
            Assert.That(result.Reason, Is.EqualTo("no switch in reach"));
        }

        [Test]
        public void PowerThenDoorThenWalkThrough()
        {
            // The whole beat: restore the circuit at its switch, open the door,
            // pass through a gap that was solid a moment ago.
            var world = WorldWithPlayer();

            int seq = WalkNear(world, SimConfig.Circuit1SwitchX, SimConfig.Circuit1SwitchZ, 1);
            var powered = world.ToggleNearestCircuit(Player);
            Assert.That(powered.Ok, Is.True, $"switch: {powered.Reason}");

            seq = WalkNear(world, 7.0f, 8f, seq, 0.4f);
            var opened = world.ToggleNearestDoor(Player);
            Assert.That(opened.Ok, Is.True, $"door: {opened.Reason}");
            Assert.That(world.Snapshot().Doors[0].Open, Is.True);

            seq = Push(world, 40, 1f, 0f, seq);
            Assert.That(PositionOf(world, Player).X, Is.GreaterThan(SimConfig.Door1Solid.MaxX),
                "the open door still blocked passage");
        }

        [Test]
        public void ClosingTheDoorBehindYouMakesItSolidAgain()
        {
            var world = WorldWithPlayer();

            int seq = WalkNear(world, SimConfig.Circuit1SwitchX, SimConfig.Circuit1SwitchZ, 1);
            world.ToggleNearestCircuit(Player);
            seq = WalkNear(world, 7.0f, 8f, seq, 0.4f);
            world.ToggleNearestDoor(Player);
            seq = Push(world, 40, 1f, 0f, seq);
            Assert.That(PositionOf(world, Player).X, Is.GreaterThan(SimConfig.Door1Solid.MaxX),
                "setup: never got through");

            // Step back within reach on the east side, then close it. The
            // stance is tight because reach is measured to the door's centre,
            // and a slack stop can drift past the 1.8m interact range.
            seq = WalkNear(world, 9.7f, 8f, seq, 0.3f);
            var closed = world.ToggleNearestDoor(Player);
            Assert.That(closed.Ok, Is.True, $"close: {closed.Reason}");

            seq = Push(world, 30, -1f, 0f, seq);
            Assert.That(PositionOf(world, Player).X, Is.GreaterThan(SimConfig.Door1Solid.MaxX),
                "a re-closed door did not regain its solid");
        }

        [Test]
        public void KillingThePowerDoesNotSlamTheOpenDoor()
        {
            // Losing power freezes a door in its current state; it does not
            // teleport it shut. An open door with a dead circuit stays open —
            // and refuses to close until power returns.
            var world = WorldWithPlayer();

            int seq = WalkNear(world, SimConfig.Circuit1SwitchX, SimConfig.Circuit1SwitchZ, 1);
            world.ToggleNearestCircuit(Player);
            seq = WalkNear(world, 7.0f, 8f, seq, 0.4f);
            world.ToggleNearestDoor(Player);
            Assert.That(world.Snapshot().Doors[0].Open, Is.True, "setup: door never opened");

            seq = WalkNear(world, SimConfig.Circuit1SwitchX, SimConfig.Circuit1SwitchZ, seq);
            world.ToggleNearestCircuit(Player); // power off

            Assert.That(world.Snapshot().Doors[0].Open, Is.True,
                "cutting power slammed the door");

            seq = WalkNear(world, 7.0f, 8f, seq, 0.4f);
            var close = world.ToggleNearestDoor(Player);
            Assert.That(close.Ok, Is.False);
            Assert.That(close.Reason, Is.EqualTo("door has no power"));
        }
    }
}
