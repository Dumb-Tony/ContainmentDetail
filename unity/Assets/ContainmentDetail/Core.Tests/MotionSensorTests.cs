using System;
using System.Collections.Generic;
using ContainmentDetail.Core.Evidence;
using ContainmentDetail.Core.Items;
using ContainmentDetail.Core.Sim;
using NUnit.Framework;

namespace ContainmentDetail.Core.Tests
{
    /// <summary>
    /// The motion sensor's firing discipline, tested through the real
    /// simulation — deploy through WorldState, move through inputs, read the
    /// ledger. Detection is edge-triggered with arming, hysteresis and rearm;
    /// most of these tests exist to prove the *absence* of records, because
    /// the failure mode of a naive detector is spam, and spam in an
    /// append-only archive is forever.
    /// </summary>
    [TestFixture]
    public class MotionSensorTests
    {
        const string Player = "player-1";
        const float Dt = SimConfig.TickSeconds;

        static WorldState WorldWithSensorCarrier()
        {
            var world = new WorldState();
            world.AddPlayer(Player, "op");
            world.GiveItem(Player, ItemCatalog.MotionSensor);
            return world;
        }

        static int Run(WorldState world, string id, int ticks, float moveX, float moveZ, float yaw, int seq)
        {
            for (int i = 0; i < ticks; i++)
            {
                world.SetInput(id, new InputCommand(seq++, moveX, moveZ, yaw));
                world.Step(Dt);
            }
            return seq;
        }

        static void RunStill(WorldState world, int ticks)
        {
            for (int i = 0; i < ticks; i++) world.Step(Dt);
        }

        static List<ObservationKind> Kinds(WorldState world)
        {
            var kinds = new List<ObservationKind>();
            foreach (var record in world.Evidence.SnapshotAll()) kinds.Add(record.Kind);
            return kinds;
        }

        [Test]
        public void StandingInRangeEmitsNothing()
        {
            // The deployer parks a sensor one metre away and never moves again.
            // Presence is not motion; 300 ticks of stillness is zero records.
            var world = WorldWithSensorCarrier();
            world.Deploy(Player, ItemCatalog.MotionSensor);

            RunStill(world, 300);

            Assert.That(world.Evidence.Count, Is.Zero);
        }

        [Test]
        public void TheDeployerWalkingAwayDoesNotTripTheSensor()
        {
            // The arming window exists so that every deployment does not log
            // its own deployer as junk record #1.
            var world = WorldWithSensorCarrier();
            world.Deploy(Player, ItemCatalog.MotionSensor);

            // Walk straight away; by the time the sensor arms (45 ticks,
            // ~6.3m walked) the deployer is far outside the 4m radius.
            Run(world, Player, 60, 0f, -1f, MathF.PI, 1);
            RunStill(world, 60);

            Assert.That(world.Evidence.Count, Is.Zero,
                "the sensor logged the person who placed it");
        }

        [Test]
        public void AWalkThroughEmitsExactlyOneEpisode()
        {
            var world = WorldWithSensorCarrier();
            world.Deploy(Player, ItemCatalog.MotionSensor); // sensor at (0,0,1)

            // Leave, wait out arming at a distance, then walk back through.
            int seq = Run(world, Player, 60, 0f, -1f, MathF.PI, 1); // to z≈-8.4
            RunStill(world, 60);
            Assert.That(world.Evidence.Count, Is.Zero, "armed sensor fired without motion in range");

            seq = Run(world, Player, 100, 0f, 1f, 0f, seq); // through the radius to z≈+5.6
            RunStill(world, 30); // quiet: hysteresis closes the episode

            var kinds = Kinds(world);
            Assert.That(kinds, Is.EqualTo(new[]
            {
                ObservationKind.MotionStarted,
                ObservationKind.MotionEnded,
            }), "a single pass should be a single Started/Ended pair");

            var ended = world.Evidence.SnapshotAll()[1];
            Assert.That(ended.DurationTicks, Is.GreaterThan(20),
                "the episode duration does not reflect a multi-second pass");
            Assert.That(ended.DurationTicks, Is.LessThan(100));
        }

        [Test]
        public void TheRecordSaysWhereTheSensorIsNotWhereTheMoverWent()
        {
            var world = WorldWithSensorCarrier();
            world.Deploy(Player, ItemCatalog.MotionSensor); // sensor at (0,0,1)

            int seq = Run(world, Player, 60, 0f, -1f, MathF.PI, 1);
            RunStill(world, 60);
            Run(world, Player, 60, 0f, 1f, 0f, seq);

            Assert.That(world.Evidence.Count, Is.GreaterThanOrEqualTo(1));
            var started = world.Evidence.SnapshotAll()[0];

            Assert.That(started.Position.X, Is.EqualTo(0f).Within(0.01f));
            Assert.That(started.Position.Z, Is.EqualTo(1f).Within(0.01f),
                "the record leaked the subject's position instead of the instrument's");
            Assert.That(started.SourceId, Is.EqualTo("deployed-1"));
            Assert.That(started.ChannelId, Is.EqualTo("motion"));
            Assert.That(started.Dimension, Is.EqualTo(EvidenceDimension.Presence));
        }

        [Test]
        public void ASingleMoverIsNamedInProvenanceOnly()
        {
            var world = WorldWithSensorCarrier();
            world.Deploy(Player, ItemCatalog.MotionSensor);

            int seq = Run(world, Player, 60, 0f, -1f, MathF.PI, 1);
            RunStill(world, 60);
            Run(world, Player, 60, 0f, 1f, 0f, seq);

            var started = world.Evidence.SnapshotAll()[0];
            Assert.That(world.Evidence.ProvenanceFor(started.Seq).SubjectId, Is.EqualTo(Player),
                "the server-side debrief needs to know who tripped it");
        }

        [Test]
        public void TwoSimultaneousMoversAreOneEpisodeAndNoNamedSubject()
        {
            var world = WorldWithSensorCarrier();
            world.AddPlayer("player-2", "op2");
            world.Deploy(Player, ItemCatalog.MotionSensor); // sensor at (0,0,1)

            // Mirrored walks, symmetric about the sensor's x, so both movers
            // cross the detection boundary on the SAME tick. Asymmetric routes
            // make one mover arrive first, and then naming that mover is the
            // correct answer rather than the bug this test exists to catch.
            int seq = 1;
            for (int i = 0; i < 60; i++)
            {
                world.SetInput(Player, new InputCommand(seq, 1f, 0f, MathF.PI / 2f));
                world.SetInput("player-2", new InputCommand(seq, -1f, 0f, -MathF.PI / 2f));
                seq++;
                world.Step(Dt);
            }
            RunStill(world, 60);
            Assert.That(world.Evidence.Count, Is.Zero);

            for (int i = 0; i < 70; i++)
            {
                world.SetInput(Player, new InputCommand(seq, -1f, 0f, -MathF.PI / 2f));
                world.SetInput("player-2", new InputCommand(seq, 1f, 0f, MathF.PI / 2f));
                seq++;
                world.Step(Dt);
            }
            RunStill(world, 30);

            int started = 0;
            foreach (var kind in Kinds(world))
                if (kind == ObservationKind.MotionStarted) started++;

            Assert.That(started, Is.EqualTo(1),
                "two movers inside one window must be one episode, not one each");

            var record = world.Evidence.SnapshotAll()[0];
            Assert.That(world.Evidence.ProvenanceFor(record.Seq).SubjectId, Is.Empty,
                "ambiguous attribution must stay ambiguous, not pick a favourite");
        }

        [Test]
        public void EpisodeRateIsBoundedByRearmNotByMoverEnthusiasm()
        {
            var world = WorldWithSensorCarrier();
            world.Deploy(Player, ItemCatalog.MotionSensor);

            // Arm from just outside the radius, then pace across the boundary.
            // The out-leg parks at z≈-5.6 (6.6m from the sensor at (0,0,1),
            // outside the 4m radius); each 25-tick in-leg reaches z≈-2.1,
            // 3.1m from the sensor — genuinely inside. The first draft of this
            // test paced between -8.4 and -4.9 and never entered the radius at
            // all, which is worth remembering: a pacing test that never crosses
            // the boundary passes a spam detector with flying colours.
            int seq = Run(world, Player, 40, 0f, -1f, MathF.PI, 1);
            RunStill(world, 60);

            for (int cycle = 0; cycle < 8; cycle++)
            {
                seq = Run(world, Player, 25, 0f, 1f, 0f, seq);
                seq = Run(world, Player, 25, 0f, -1f, MathF.PI, seq);
            }
            RunStill(world, 30);

            int started = 0;
            foreach (var kind in Kinds(world))
                if (kind == ObservationKind.MotionStarted) started++;

            // 400 ticks divided by hysteresis + rearm (~45 ticks minimum per
            // full cycle) caps the possible episodes regardless of pacing.
            Assert.That(started, Is.GreaterThan(0), "pacing across the boundary never registered");
            Assert.That(started, Is.LessThanOrEqualTo(9),
                "episode rate is not bounded — this is spam with extra steps");
        }

        [Test]
        public void RetrievingMidEpisodeFlushesTheEnd()
        {
            var world = WorldWithSensorCarrier();
            world.Deploy(Player, ItemCatalog.MotionSensor); // sensor at (0,0,1)

            int seq = Run(world, Player, 60, 0f, -1f, MathF.PI, 1);
            RunStill(world, 60);

            // Walk back in and stop next to the sensor, mid-episode.
            seq = Run(world, Player, 62, 0f, 1f, 0f, seq);
            Assert.That(Kinds(world), Contains.Item(ObservationKind.MotionStarted));
            Assert.That(Kinds(world), Has.No.Member(ObservationKind.MotionEnded),
                "setup: the episode should still be open");

            var result = world.Retrieve(Player, "deployed-1");
            Assert.That(result.Ok, Is.True, $"setup: retrieve failed: {result.Reason}");

            Assert.That(Kinds(world), Contains.Item(ObservationKind.MotionEnded),
                "a retrieved instrument abandoned its open episode");
        }

        [Test]
        public void ARemovedAndReAddedPlayerDoesNotFabricatePhantomMotion()
        {
            // Without an explicit forget on removal, a same-id re-add is
            // compared against the pre-departure position: one tick of
            // fabricated displacement, one phantom record, forever.
            var world = WorldWithSensorCarrier();
            world.Deploy(Player, ItemCatalog.MotionSensor); // sensor at (0,0,1)

            // Walk the deployer somewhere else within radius, arm, then
            // remove them and re-add the same id back at the spawn.
            int seq = Run(world, Player, 10, 1f, 0f, MathF.PI / 2f, 1);
            RunStill(world, 120);
            Assert.That(world.Evidence.Count, Is.Zero, "setup: nothing should have fired yet");

            world.RemovePlayer(Player);
            world.AddPlayer(Player, "op");

            RunStill(world, 60);

            Assert.That(world.Evidence.Count, Is.Zero,
                "a reconnect fabricated motion out of a stale last-position");
        }

        [Test]
        public void IdenticalScriptsProduceIdenticalLedgers()
        {
            EvidenceLedger RunScript()
            {
                var world = WorldWithSensorCarrier();
                world.AddPlayer("player-2", "op2");
                world.GiveItem("player-2", ItemCatalog.MotionSensor);
                world.Deploy(Player, ItemCatalog.MotionSensor);
                world.Deploy("player-2", ItemCatalog.MotionSensor);

                int seq = 1;
                for (int i = 0; i < 60; i++)
                {
                    world.SetInput(Player, new InputCommand(seq, 0f, -1f, MathF.PI));
                    world.SetInput("player-2", new InputCommand(seq, 1f, 1f, MathF.PI / 4f));
                    seq++;
                    world.Step(Dt);
                }
                for (int i = 0; i < 60; i++) world.Step(Dt);
                for (int i = 0; i < 70; i++)
                {
                    world.SetInput(Player, new InputCommand(seq, 0f, 1f, 0f));
                    world.SetInput("player-2", new InputCommand(seq, -1f, -1f, -MathF.PI * 3f / 4f));
                    seq++;
                    world.Step(Dt);
                }
                for (int i = 0; i < 40; i++) world.Step(Dt);
                return world.Evidence;
            }

            var first = RunScript().SnapshotAll();
            var second = RunScript().SnapshotAll();

            Assert.That(second.Count, Is.EqualTo(first.Count), "record counts diverged");
            for (int i = 0; i < first.Count; i++)
            {
                Assert.That(second[i].Seq, Is.EqualTo(first[i].Seq));
                Assert.That(second[i].Tick, Is.EqualTo(first[i].Tick), $"record {i} tick diverged");
                Assert.That(second[i].Kind, Is.EqualTo(first[i].Kind), $"record {i} kind diverged");
                Assert.That(second[i].SourceId, Is.EqualTo(first[i].SourceId), $"record {i} source diverged");
                Assert.That(second[i].DurationTicks, Is.EqualTo(first[i].DurationTicks), $"record {i} duration diverged");
            }
        }
    }
}
