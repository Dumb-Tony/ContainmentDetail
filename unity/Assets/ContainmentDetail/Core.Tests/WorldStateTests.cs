using System;
using System.Numerics;
using ContainmentDetail.Core.Sim;
using NUnit.Framework;

namespace ContainmentDetail.Core.Tests
{
    /// <summary>
    /// Deterministic simulation tests (GDD 21.4), ported from the browser
    /// prototype's world.test.ts. Same 14 cases, same reasoning.
    ///
    /// Tolerances are looser than the TypeScript original's 1e-9.
    /// System.Numerics.Vector3 is single-precision where a JS number is a
    /// double, so 26 accumulated steps carry meaningfully more error. 1e-3 is
    /// far tighter than any behaviour under test and far looser than float
    /// noise.
    /// </summary>
    [TestFixture]
    public class WorldStateTests
    {
        const string Player = "player-1";
        const float Dt = SimConfig.TickSeconds;
        const float Tolerance = 1e-3f;

        /// <summary>
        /// Ticks to walk from the origin onto crate-1 at (3, 0, 2).
        ///
        /// Distance is sqrt(13) ~= 3.606m and a tick covers PlayerSpeed * Dt =
        /// 0.14m, so 25.75 ticks lands on it. 26 overshoots by 3cm, comfortably
        /// inside InteractRange. Overshooting matters: 40 ticks would sail 2.0m
        /// past and put the crate back out of reach.
        /// </summary>
        const int TicksToCrate1 = 26;

        static int Advance(
            WorldState world,
            int ticks,
            float moveX,
            float moveZ,
            float yaw = 0f,
            int startSeq = 1)
        {
            int seq = startSeq;
            for (int i = 0; i < ticks; i++)
            {
                world.SetInput(Player, new InputCommand(seq, moveX, moveZ, yaw));
                world.Step(Dt);
                seq++;
            }
            return seq;
        }

        static Vector3 PositionOf(WorldState world, string id)
        {
            foreach (var player in world.Snapshot().Players)
                if (player.Id == id) return player.Position;

            Assert.Fail($"player {id} missing from snapshot");
            return Vector3.Zero;
        }

        static CrateState CrateById(WorldState world, string id)
        {
            foreach (var crate in world.Snapshot().Crates)
                if (crate.Id == id) return crate;

            Assert.Fail($"crate {id} missing from snapshot");
            return null;
        }

        /// <summary>Walks onto crate-1 and returns the next unused seq.</summary>
        static int WalkToCrate1(WorldState world)
        {
            float yaw = MathF.Atan2(3f, 2f);
            return Advance(world, TicksToCrate1, MathF.Sin(yaw), MathF.Cos(yaw), yaw);
        }

        // ---------------------------------------------------------------- //
        // Movement
        // ---------------------------------------------------------------- //

        [Test]
        public void SpawnsPlayerAtOrigin()
        {
            var world = new WorldState();
            world.AddPlayer(Player, "op");

            var pos = PositionOf(world, Player);
            Assert.That(pos.X, Is.EqualTo(0f));
            Assert.That(pos.Z, Is.EqualTo(0f));
        }

        [Test]
        public void MovesAtConfiguredSpeed()
        {
            var world = new WorldState();
            world.AddPlayer(Player, "op");
            Advance(world, 10, 0f, 1f);

            float expected = SimConfig.PlayerSpeed * Dt * 10f;
            var pos = PositionOf(world, Player);

            Assert.That(pos.Z, Is.EqualTo(expected).Within(Tolerance));
            Assert.That(pos.X, Is.EqualTo(0f));
        }

        [Test]
        public void DiagonalDoesNotOutrunAxis()
        {
            var straight = new WorldState();
            straight.AddPlayer(Player, "op");
            Advance(straight, 20, 0f, 1f);

            var diagonal = new WorldState();
            diagonal.AddPlayer(Player, "op");
            Advance(diagonal, 20, 1f, 1f);

            var straightPos = PositionOf(straight, Player);
            var diagonalPos = PositionOf(diagonal, Player);

            float straightDistance = MathF.Sqrt(
                straightPos.X * straightPos.X + straightPos.Z * straightPos.Z);
            float diagonalDistance = MathF.Sqrt(
                diagonalPos.X * diagonalPos.X + diagonalPos.Z * diagonalPos.Z);

            Assert.That(diagonalDistance, Is.EqualTo(straightDistance).Within(Tolerance));
        }

        [Test]
        public void ClampsToArenaOneRadiusClearOfWall()
        {
            var world = new WorldState();
            world.AddPlayer(Player, "op");
            Advance(world, 500, 0f, 1f);

            Assert.That(PositionOf(world, Player).Z, Is.EqualTo(SimConfig.PlayerLimit));
        }

        [Test]
        public void ConsumesEachInputOnceRatherThanRepeatingIt()
        {
            var world = new WorldState();
            world.AddPlayer(Player, "op");

            world.SetInput(Player, new InputCommand(1, 0f, 1f, 0f));
            world.Step(Dt);
            float afterFirst = PositionOf(world, Player).Z;

            // No new input. A repeating implementation would keep moving.
            world.Step(Dt);
            world.Step(Dt);

            Assert.That(PositionOf(world, Player).Z, Is.EqualTo(afterFirst));
        }

        [Test]
        public void IgnoresReplayedAndOutOfOrderInput()
        {
            var world = new WorldState();
            world.AddPlayer(Player, "op");

            world.SetInput(Player, new InputCommand(5, 0f, 1f, 0f));
            world.Step(Dt);
            float afterFive = PositionOf(world, Player).Z;

            world.SetInput(Player, new InputCommand(3, 0f, 1f, 0f));
            world.SetInput(Player, new InputCommand(5, 0f, 1f, 0f));
            world.Step(Dt);

            Assert.That(PositionOf(world, Player).Z, Is.EqualTo(afterFive));
            Assert.That(world.AckFor(Player), Is.EqualTo(5));
        }

        [Test]
        public void CapsInputQueueSoMovementCannotBeBanked()
        {
            var world = new WorldState();
            world.AddPlayer(Player, "op");

            // Flood far beyond the cap without stepping.
            for (int seq = 1; seq <= 100; seq++)
                world.SetInput(Player, new InputCommand(seq, 0f, 1f, 0f));

            // Drain generously; only the capped amount should have survived.
            for (int i = 0; i < 100; i++) world.Step(Dt);

            float travelled = PositionOf(world, Player).Z;

            // Asserted against the actual configured cap, not a round number —
            // the first draft allowed 20 ticks of travel against a cap of 10,
            // so a 2x cap regression would have passed unnoticed.
            float cappedMax = SimConfig.PlayerSpeed * Dt * (SimConfig.MaxQueuedInputs + 1);

            Assert.That(travelled, Is.LessThanOrEqualTo(cappedMax),
                "travelled further than the queue cap allows");
        }

        [Test]
        public void NonFiniteInputIsRefusedBeforeItReachesTheSimulation()
        {
            // The RPC layer guards too, but this is the guard deterministic
            // tests can reach — and one NaN yaw would cascade into NaN crate
            // and sensor positions and phantom ledger records, permanently.
            var world = new WorldState();
            world.AddPlayer(Player, "op");

            world.SetInput(Player, new InputCommand(1, float.NaN, 1f, 0f));
            world.SetInput(Player, new InputCommand(2, 0f, float.PositiveInfinity, 0f));
            world.SetInput(Player, new InputCommand(3, 0f, 1f, float.NaN));
            world.Step(Dt);
            world.Step(Dt);
            world.Step(Dt);

            var pos = PositionOf(world, Player);
            Assert.That(pos.X, Is.EqualTo(0f), "non-finite input moved the player");
            Assert.That(pos.Z, Is.EqualTo(0f), "non-finite input moved the player");
            Assert.That(world.AckFor(Player), Is.Zero,
                "a refused input must not be acknowledged");

            // Refusal is per-command, not a poisoned connection.
            world.SetInput(Player, new InputCommand(4, 0f, 1f, 0f));
            world.Step(Dt);
            Assert.That(PositionOf(world, Player).Z, Is.GreaterThan(0f));
        }

        // ---------------------------------------------------------------- //
        // Crate handling
        // ---------------------------------------------------------------- //

        [Test]
        public void RefusesGrabThatIsOutOfRange()
        {
            var world = new WorldState();
            world.AddPlayer(Player, "op");

            // Spawn is at the origin; the nearest crate is at (3, 0, 2).
            var result = world.Interact(Player);

            Assert.That(result.Ok, Is.False);
            Assert.That(result.Reason, Is.EqualTo("out of range"));
        }

        [Test]
        public void GrabsCrateOnceWithinRange()
        {
            var world = new WorldState();
            world.AddPlayer(Player, "op");
            WalkToCrate1(world);

            var pos = PositionOf(world, Player);
            float distance = MathF.Sqrt((pos.X - 3f) * (pos.X - 3f) + (pos.Z - 2f) * (pos.Z - 2f));
            Assert.That(distance, Is.LessThanOrEqualTo(SimConfig.InteractRange),
                "walked to the wrong place, so the grab test proves nothing");

            Assert.That(world.Interact(Player).Ok, Is.True);
            Assert.That(CrateById(world, "crate-1").HeldBy, Is.EqualTo(Player));
        }

        [Test]
        public void HeldCrateFollowsCarrier()
        {
            var world = new WorldState();
            world.AddPlayer(Player, "op");
            int seq = WalkToCrate1(world);

            Assert.That(world.Interact(Player).Ok, Is.True);

            Advance(world, 10, 0f, -1f, MathF.PI, seq);

            var player = PositionOf(world, Player);
            var crate = CrateById(world, "crate-1");
            float offset = MathF.Sqrt(
                (crate.Position.X - player.X) * (crate.Position.X - player.X) +
                (crate.Position.Z - player.Z) * (crate.Position.Z - player.Z));

            Assert.That(offset, Is.EqualTo(SimConfig.CarryOffset).Within(Tolerance));
        }

        [Test]
        public void ReleasesCarriedCrateAndLeavesItBehind()
        {
            var world = new WorldState();
            world.AddPlayer(Player, "op");
            WalkToCrate1(world);

            Assert.That(world.Interact(Player).Ok, Is.True);

            var released = world.Interact(Player);
            Assert.That(released.Ok, Is.True);
            Assert.That(released.Reason, Is.EqualTo("released"));
            Assert.That(CrateById(world, "crate-1").HeldBy, Is.Null);
            Assert.That(CrateById(world, "crate-1").Position.Y, Is.EqualTo(0f));
        }

        [Test]
        public void DropsCarriedCrateWhenCarrierDisconnects()
        {
            var world = new WorldState();
            world.AddPlayer(Player, "op");
            WalkToCrate1(world);

            Assert.That(world.Interact(Player).Ok, Is.True);

            world.RemovePlayer(Player);

            Assert.That(CrateById(world, "crate-1").HeldBy, Is.Null);
        }

        [Test]
        public void DoesNotStrandCrateWhenCarrierIsRenamed()
        {
            // Regression: an earlier join handler called AddPlayer again, which
            // reset Carrying to null while the crate kept HeldBy, stranding it.
            var world = new WorldState();
            world.AddPlayer(Player, "op");
            WalkToCrate1(world);

            Assert.That(world.Interact(Player).Ok, Is.True);

            Assert.That(world.RenamePlayer(Player, "renamed"), Is.True);

            PlayerState renamed = null;
            foreach (var p in world.Snapshot().Players)
                if (p.Id == Player) renamed = p;

            Assert.That(renamed, Is.Not.Null);
            Assert.That(renamed.Name, Is.EqualTo("renamed"));
            Assert.That(renamed.Carrying, Is.EqualTo("crate-1"));

            Assert.That(world.Interact(Player).Ok, Is.True);
            Assert.That(CrateById(world, "crate-1").HeldBy, Is.Null);
        }

        [Test]
        public void DoesNotLetTwoPlayersHoldTheSameCrate()
        {
            var world = new WorldState();
            world.AddPlayer(Player, "op");
            world.AddPlayer("player-2", "op2");

            float yaw = MathF.Atan2(3f, 2f);
            float moveX = MathF.Sin(yaw);
            float moveZ = MathF.Cos(yaw);

            for (int seq = 1; seq <= TicksToCrate1; seq++)
            {
                world.SetInput(Player, new InputCommand(seq, moveX, moveZ, yaw));
                world.SetInput("player-2", new InputCommand(seq, moveX, moveZ, yaw));
                world.Step(Dt);
            }

            Assert.That(world.Interact(Player).Ok, Is.True);

            // player-2 is co-located, so the only free crates are the distant ones.
            var second = world.Interact("player-2");
            Assert.That(second.Ok, Is.False);
            Assert.That(CrateById(world, "crate-1").HeldBy, Is.EqualTo(Player));
        }
    }
}
