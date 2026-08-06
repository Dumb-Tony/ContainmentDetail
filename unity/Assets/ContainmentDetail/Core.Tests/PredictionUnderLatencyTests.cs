using System;
using System.Numerics;
using ContainmentDetail.Core.Net;
using ContainmentDetail.Core.Sim;
using NUnit.Framework;

namespace ContainmentDetail.Core.Tests
{
    /// <summary>
    /// Prediction and reconciliation under simulated latency, jitter and loss.
    ///
    /// The browser prototype had this algorithm and never tested it under load,
    /// which meant prediction code that did nothing would have looked exactly
    /// like prediction code that worked. This is the harness that tells them
    /// apart.
    ///
    /// Fully deterministic: no clock, no sleeps, seeded randomness. A red run
    /// reproduces.
    /// </summary>
    [TestFixture]
    public class PredictionUnderLatencyTests
    {
        const string PlayerId = "client-1";
        const float Dt = SimConfig.TickSeconds;

        readonly struct InputMessage
        {
            public readonly InputCommand Command;
            public InputMessage(InputCommand command) => Command = command;
        }

        readonly struct SnapshotMessage
        {
            public readonly Vector3 Position;
            public readonly int AckSeq;

            /// <summary>The speed law and its tick — carried like production
            /// PlayerSnap/payload, so tick-gated adoption is exercised through
            /// the same reordering and loss as everything else.</summary>
            public readonly byte MoveSpeedPct;
            public readonly int Tick;

            public SnapshotMessage(Vector3 position, int ackSeq, byte moveSpeedPct, int tick)
            {
                Position = position;
                AckSeq = ackSeq;
                MoveSpeedPct = moveSpeedPct;
                Tick = tick;
            }
        }

        /// <summary>
        /// One client and one server joined by two lossy links, stepped in
        /// lockstep. The server is the real <see cref="WorldState"/>, not a
        /// stand-in — the point is to test against the code that ships.
        /// </summary>
        sealed class Rig
        {
            readonly WorldState _server = new WorldState();
            readonly SimulatedLink<InputMessage> _upstream;
            readonly SimulatedLink<SnapshotMessage> _downstream;

            int _tick;
            int _seq;

            public readonly PredictionClient Client = new PredictionClient();

            public Rig(int latencyTicks = 0, int jitterTicks = 0, double dropRate = 0, uint seed = 0x5eed)
            {
                _upstream = new SimulatedLink<InputMessage>(latencyTicks, jitterTicks, dropRate, seed);
                _downstream = new SimulatedLink<SnapshotMessage>(latencyTicks, jitterTicks, dropRate, seed ^ 0xa5a5);
                _server.AddPlayer(PlayerId, "op");

                // Mirrors production: the client always predicts against the
                // same static geometry the server collides with. Without this,
                // any scripted walk that crosses the seeded door diverges — the
                // server slides, the client sails through.
                Client.SetSolids(new[] { SimConfig.Door1Solid });
            }

            public int UpstreamDropped => _upstream.Dropped;
            public Vector3 ServerPosition => PositionOf(_server, PlayerId);

            /// <summary>Divergence between what the player sees and server truth.</summary>
            public float VisibleError => Movement.DistanceXZ(Client.Predicted, ServerPosition);

            public void Step(float moveX, float moveZ, float yaw = 0f)
            {
                _tick++;

                // Client: predict locally, send upstream.
                _seq++;
                var command = new InputCommand(_seq, moveX, moveZ, yaw);
                Client.RecordInput(command);
                _upstream.Send(new InputMessage(command), _tick);

                // Server: take what has arrived, simulate one tick, reply.
                foreach (var message in _upstream.Receive(_tick))
                    _server.SetInput(PlayerId, message.Command);

                _server.Step(Dt);

                _downstream.Send(
                    new SnapshotMessage(
                        PositionOf(_server, PlayerId),
                        _server.AckFor(PlayerId),
                        _server.PlayerFor(PlayerId).MoveSpeedPct,
                        _server.Tick),
                    _tick);

                // Client: reconcile against whatever came back — position,
                // ack, AND the speed law, exactly the production seam.
                foreach (var snapshot in _downstream.Receive(_tick))
                    Client.ApplySnapshot(
                        snapshot.Position, snapshot.AckSeq, snapshot.MoveSpeedPct, snapshot.Tick);
            }

            /// <summary>A chill contact, server-side: Serious mobility injury, pct 70.</summary>
            public void InjureServerPlayer()
            {
                var player = _server.PlayerFor(PlayerId);
                player.Conditions.Add(new ConditionState
                {
                    Kind = ConditionKind.MobilityInjury,
                    Severity = ConditionSeverity.Serious,
                    SourceId = "test",
                });
                HealthSystem.Recompute(player);
            }

            public void Run(int ticks, float moveX, float moveZ, float yaw = 0f)
            {
                for (int i = 0; i < ticks; i++) Step(moveX, moveZ, yaw);
            }

            /// <summary>Holds still long enough for the server to catch up and the client to settle.</summary>
            public void Settle(int ticks = 60) => Run(ticks, 0f, 0f);

            static Vector3 PositionOf(WorldState world, string id)
            {
                foreach (var player in world.Snapshot().Players)
                    if (player.Id == id) return player.Position;
                throw new InvalidOperationException($"player {id} missing");
            }
        }

        // ------------------------------------------------------------------ //

        [Test]
        public void WithNoLatencyPredictionIsExact()
        {
            var rig = new Rig();
            rig.Run(60, 0f, 1f);

            Assert.That(rig.Client.LastCorrection, Is.LessThan(1e-3f),
                "with zero RTT the client should never need correcting");
        }

        [Test]
        public void AnInjuryUnderLatencyIsABoundedTransientThenAgreementAgain()
        {
            // The speed law travelling the same lossy pipe as everything else
            // — the seam the review found untested end to end. Six ticks each
            // way (~400ms RTT), mid-run injury: for one round trip the client
            // predicts at the old law, then adopts the byte and converges.
            var rig = new Rig(latencyTicks: 6);
            rig.Run(60, 0f, 1f);
            Assert.That(rig.Client.SpeedPct, Is.EqualTo(100), "healthy law adopted");

            rig.InjureServerPlayer();
            rig.Run(60, 0f, 1f);

            Assert.That(rig.Client.SpeedPct, Is.EqualTo(70),
                "the injured law never made it through the link");
            Assert.That(rig.VisibleError, Is.LessThan(0.6f),
                "the injury transient must stay a nudge even at 400ms RTT");

            rig.Settle();
            Assert.That(rig.VisibleError, Is.LessThan(0.01f),
                "after settling, client and server agree under the new law");
        }

        [Test]
        public void UnderLatencyThePlayerStillSeesThemselvesInTheRightPlace()
        {
            // 6 ticks each way at 30Hz is roughly a 400ms round trip — bad, but
            // the point of prediction is that the local player cannot tell.
            var rig = new Rig(latencyTicks: 6);
            rig.Run(90, 0f, 1f);
            rig.Settle();

            Assert.That(rig.VisibleError, Is.LessThan(0.05f),
                $"predicted and server positions diverged by {rig.VisibleError}m after settling");
        }

        [Test]
        public void PendingInputsStayBoundedByTheRoundTrip()
        {
            var rig = new Rig(latencyTicks: 6);
            rig.Run(90, 0f, 1f);

            // Unacknowledged inputs should track RTT, not grow without limit.
            Assert.That(rig.Client.PendingCount, Is.LessThanOrEqualTo(20),
                "pending inputs grew beyond the round trip, so acks are not clearing them");
        }

        [Test]
        public void JitterAndReorderingStillConverge()
        {
            var rig = new Rig(latencyTicks: 5, jitterTicks: 4);
            rig.Run(120, 0f, 1f);
            rig.Settle();

            Assert.That(rig.VisibleError, Is.LessThan(0.05f),
                $"did not converge under jitter: {rig.VisibleError}m");
        }

        [Test]
        public void PacketLossSelfHealsRatherThanDiverging()
        {
            // A lost input is never acknowledged on its own. Convergence relies
            // on ack being a high-water mark, so a later ack clears it and the
            // client stops replaying a movement the server never applied.
            var rig = new Rig(latencyTicks: 4, jitterTicks: 2, dropRate: 0.15);
            rig.Run(150, 0f, 1f);
            rig.Settle(90);

            Assert.That(rig.UpstreamDropped, Is.GreaterThan(0), "the test dropped nothing, so it proves nothing");
            Assert.That(rig.VisibleError, Is.LessThan(0.05f),
                $"packet loss left a permanent divergence of {rig.VisibleError}m");
        }

        [Test]
        public void LostInputCostsDistanceRatherThanCorrectness()
        {
            // Dropped input means movement the server never applied. The client
            // must end up behind, not ahead — arriving further than the server
            // agrees to would be prediction inventing progress.
            //
            // 60 ticks covers 8.4m against an 11.65m arena. Longer runs clamp at
            // the wall, which erases exactly the difference being measured and
            // makes the test pass or fail for the wrong reason.
            const int TicksShortOfTheWall = 60;

            var clean = new Rig();
            clean.Run(TicksShortOfTheWall, 0f, 1f);

            var lossy = new Rig(dropRate: 0.25, seed: 0xbeef);
            lossy.Run(TicksShortOfTheWall, 0f, 1f);
            lossy.Settle();

            Assert.That(clean.ServerPosition.Z, Is.LessThan(SimConfig.PlayerLimit - 1f),
                "the clean run reached the wall, so this test measures clamping rather than loss");

            Assert.That(lossy.UpstreamDropped, Is.GreaterThan(0));
            Assert.That(lossy.ServerPosition.Z, Is.LessThan(clean.ServerPosition.Z),
                "loss should cost distance");
            Assert.That(lossy.VisibleError, Is.LessThan(0.05f),
                "but the client must still agree with the server about where it ended up");
        }

        [Test]
        public void PredictionMatchesTheServerWhenNothingIsLost()
        {
            // Same inputs, no loss: prediction must reproduce the authoritative
            // result exactly, or the two are running different rules.
            var rig = new Rig(latencyTicks: 3);
            rig.Run(90, 0f, 1f);
            rig.Settle();

            Assert.That(rig.Client.Predicted.Z, Is.EqualTo(rig.ServerPosition.Z).Within(0.01f));
            Assert.That(rig.Client.Predicted.X, Is.EqualTo(rig.ServerPosition.X).Within(0.01f));
        }

        [Test]
        public void ArenaClampAgreesOnBothSides()
        {
            // A wall is where client and server most easily disagree: one clamps
            // and the other does not, and the player sticks to it rubber-banding.
            var rig = new Rig(latencyTicks: 5, jitterTicks: 2);
            rig.Run(400, 0f, 1f);
            rig.Settle();

            Assert.That(rig.ServerPosition.Z, Is.EqualTo(SimConfig.PlayerLimit).Within(1e-3f));
            Assert.That(rig.VisibleError, Is.LessThan(0.05f),
                "client and server disagree at the wall");
        }

        [Test]
        public void DiagonalMovementConvergesToo()
        {
            var rig = new Rig(latencyTicks: 5, jitterTicks: 3, dropRate: 0.1);
            rig.Run(120, 1f, 1f);
            rig.Settle(90);

            Assert.That(rig.VisibleError, Is.LessThan(0.05f));
        }

        [Test]
        public void PredictionAgreesWhileSlidingAlongAClosedDoor()
        {
            // The first obstacle beyond the arena wall. The server collides
            // with the seeded closed door; the client must run the same solids
            // or every approach to a door rubber-bands. Diagonal into the
            // door's corner is the harshest case: one axis blocked, one free.
            var rig = new Rig(latencyTicks: 5, jitterTicks: 2);
            rig.Client.SetSolids(new[] { SimConfig.Door1Solid });

            rig.Run(150, 1f, 1f);
            rig.Settle();

            Assert.That(rig.VisibleError, Is.LessThan(0.05f),
                $"client and server disagree at the door: {rig.VisibleError}m");
        }

        [Test]
        public void AStaleSnapshotCannotDragConfirmedBackwards()
        {
            // Reordering is the exact condition SimulatedLink models; this
            // pins the direct contract: a snapshot older than one already
            // applied must change nothing, or the local player regresses to a
            // stale position and replays pending inputs on top of it.
            var client = new PredictionClient();

            client.RecordInput(new InputCommand(1, 0f, 1f, 0f));
            client.RecordInput(new InputCommand(2, 0f, 1f, 0f));

            client.ApplySnapshot(new Vector3(0f, 0f, 5f), ackSeq: 10);
            var confirmedAfterNewer = client.Confirmed;
            var predictedAfterNewer = client.Predicted;

            // The older snapshot arrives late.
            client.ApplySnapshot(new Vector3(0f, 0f, 3f), ackSeq: 7);

            Assert.That(client.Confirmed, Is.EqualTo(confirmedAfterNewer),
                "a stale snapshot overwrote a newer confirmed position");
            Assert.That(client.Predicted, Is.EqualTo(predictedAfterNewer),
                "a stale snapshot moved the predicted player");
            Assert.That(client.LastAck, Is.EqualTo(10));
        }

        [Test]
        public void ResetClearsPredictionStateOnReconnect()
        {
            var rig = new Rig(latencyTicks: 4);
            rig.Run(40, 0f, 1f);
            Assert.That(rig.Client.PendingCount, Is.GreaterThan(0));

            rig.Client.Reset(Vector3.Zero);

            Assert.That(rig.Client.PendingCount, Is.Zero);
            Assert.That(rig.Client.Predicted, Is.EqualTo(Vector3.Zero));
            Assert.That(rig.Client.LastAck, Is.Zero,
                "a stale ack would silently discard the new session's inputs");
        }
    }
}
