using System;
using ContainmentDetail.Core.Items;
using ContainmentDetail.Core.Sim;
using NUnit.Framework;

namespace ContainmentDetail.Core.Tests
{
    /// <summary>
    /// Extraction: the last step of Milestone 1's loop — deploy, observe,
    /// extract. Custody of the mission ends when everyone still standing has
    /// walked out, and the walk is the point: the zone is far from the spawn so
    /// extracting is a decision, not a default.
    /// </summary>
    [TestFixture]
    public class ExtractionTests
    {
        const string Player = "player-1";
        const float Dt = SimConfig.TickSeconds;

        static WorldState WorldWithPlayer()
        {
            var world = new WorldState();
            world.AddPlayer(Player, "op");
            return world;
        }

        /// <summary>Walks a player toward the extraction zone until inside it.</summary>
        static void WalkToZone(WorldState world, string playerId, int startSeq = 1)
        {
            float yaw = MathF.Atan2(SimConfig.ExtractionX, SimConfig.ExtractionZ);
            float moveX = MathF.Sin(yaw);
            float moveZ = MathF.Cos(yaw);

            int seq = startSeq;
            // Origin to (-9,-9) is ~12.7m; ~91 ticks at full speed, ~132 for
            // a crate carrier at the GDD 9.2 carry law (75%). 220 gives both
            // slack, and the loop exits as soon as the zone check passes so
            // overshoot cannot occur.
            for (int i = 0; i < 220; i++)
            {
                world.SetInput(playerId, new InputCommand(seq++, moveX, moveZ, yaw));
                world.Step(Dt);

                foreach (var p in world.Snapshot().Players)
                    if (p.Id == playerId && WorldState.InExtractionZone(p.Position)) return;
            }

            Assert.Fail("never reached the extraction zone");
        }

        [Test]
        public void ExtractionIsRefusedOutsideTheZone()
        {
            var world = WorldWithPlayer();

            var result = world.Extract(Player);

            Assert.That(result.Ok, Is.False);
            Assert.That(result.Reason, Is.EqualTo("not in the extraction zone"));
            Assert.That(world.PlayerCount, Is.EqualTo(1), "a refused extraction removed the player");
        }

        [Test]
        public void WalkingToTheZoneThenExtractingSucceeds()
        {
            var world = WorldWithPlayer();
            WalkToZone(world, Player);

            var result = world.Extract(Player);

            Assert.That(result.Ok, Is.True);
            Assert.That(world.PlayerCount, Is.Zero);
            Assert.That(world.Extracted, Contains.Item(Player));
        }

        [Test]
        public void ExtractionDropsACarriedCrateInTheField()
        {
            // Hauling the payload out is Transfer, a separate phase (GDD 6.1 G).
            // If the crate vanished with the extractor, a mission object would
            // be deleted by walking away with it.
            var world = WorldWithPlayer();

            // Walk to crate-1 at (3, 0, 2) and grab it.
            float yaw = MathF.Atan2(3f, 2f);
            int seq = 1;
            for (int i = 0; i < 26; i++)
            {
                world.SetInput(Player, new InputCommand(seq++, MathF.Sin(yaw), MathF.Cos(yaw), yaw));
                world.Step(Dt);
            }
            Assert.That(world.Interact(Player).Ok, Is.True, "setup: grab failed");

            WalkToZone(world, Player, seq);
            Assert.That(world.Extract(Player).Ok, Is.True);

            var crate = world.Snapshot().Crates[0];
            bool anyHeld = false;
            foreach (var c in world.Snapshot().Crates) anyHeld |= c.HeldBy != null;

            Assert.That(anyHeld, Is.False, "an extracted player still holds a crate");
            Assert.That(world.Snapshot().Crates, Has.Count.EqualTo(3), "a crate was deleted");
        }

        [Test]
        public void ExtractionLeavesDeployedEquipmentInTheField()
        {
            // The debrief's equipment stewardship line is what notices kit that
            // was never recovered — extraction must not tidy it away.
            var world = WorldWithPlayer();
            world.GiveItem(Player, ItemCatalog.MotionSensor);
            world.Deploy(Player, ItemCatalog.MotionSensor);

            WalkToZone(world, Player);
            world.Extract(Player);

            Assert.That(world.Deployed, Has.Count.EqualTo(1));
        }

        [Test]
        public void ExtractedPlayerIgnoresFurtherInput()
        {
            var world = WorldWithPlayer();
            WalkToZone(world, Player);
            world.Extract(Player);

            // Input for a departed player must be a no-op, not a resurrection.
            world.SetInput(Player, new InputCommand(999, 0f, 1f, 0f));
            world.Step(Dt);

            Assert.That(world.PlayerCount, Is.Zero);
            Assert.That(world.AckFor(Player), Is.Zero);
        }

        [Test]
        public void MissionCompletesOnlyWhenEveryoneHasExtracted()
        {
            var world = WorldWithPlayer();
            world.AddPlayer("player-2", "op2");

            Assert.That(world.MissionComplete, Is.False);

            WalkToZone(world, Player);
            world.Extract(Player);
            Assert.That(world.MissionComplete, Is.False,
                "mission completed while a player was still in the field");

            WalkToZone(world, "player-2");
            world.Extract("player-2");
            Assert.That(world.MissionComplete, Is.True);
        }

        [Test]
        public void AnEmptyWorldIsNotACompletedMission()
        {
            var world = new WorldState();
            Assert.That(world.MissionComplete, Is.False,
                "a world nobody ever left counts as a success");

            var withDisconnect = WorldWithPlayer();
            withDisconnect.RemovePlayer(Player);
            Assert.That(withDisconnect.MissionComplete, Is.False,
                "a disconnect counted as an extraction");
        }

        [Test]
        public void ExtractionOrderIsRemembered()
        {
            var world = WorldWithPlayer();
            world.AddPlayer("player-2", "op2");

            WalkToZone(world, "player-2");
            world.Extract("player-2");
            WalkToZone(world, Player);
            world.Extract(Player);

            Assert.That(world.Extracted[0], Is.EqualTo("player-2"));
            Assert.That(world.Extracted[1], Is.EqualTo(Player));
        }

        [Test]
        public void TheZoneIsWhereTheConfigSaysItIs()
        {
            // Guards the constants against a well-meaning "tidy" that moves the
            // zone on top of the spawn and makes extraction free.
            Assert.That(WorldState.InExtractionZone(
                new System.Numerics.Vector3(0f, 0f, 0f)), Is.False,
                "the spawn is inside the extraction zone");
            Assert.That(WorldState.InExtractionZone(
                new System.Numerics.Vector3(SimConfig.ExtractionX, 0f, SimConfig.ExtractionZ)), Is.True);
        }
    }
}
