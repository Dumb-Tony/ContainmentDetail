using ContainmentDetail.Core.Sim;
using NUnit.Framework;

namespace ContainmentDetail.Core.Tests
{
    [TestFixture]
    public class TickServiceTests
    {
        const float Dt = SimConfig.TickSeconds;

        [Test]
        public void BanksTimeUntilAFullTickHasElapsed()
        {
            var service = new TickService();

            Assert.That(service.Advance(Dt * 0.5f), Is.EqualTo(0), "half a tick should not fire");
            Assert.That(service.Advance(Dt * 0.5f), Is.EqualTo(1), "the second half completes one");
        }

        [Test]
        public void RunsExactlyOneTickPerInterval()
        {
            var service = new TickService();
            int total = 0;
            for (int i = 0; i < 30; i++) total += service.Advance(Dt);

            Assert.That(total, Is.EqualTo(30));
        }

        [Test]
        public void CatchesUpOnASmallBacklog()
        {
            var service = new TickService();
            Assert.That(service.Advance(Dt * 3f), Is.EqualTo(3));
        }

        [Test]
        public void CapsCatchUpRatherThanSimulatingABurst()
        {
            // A long stall — debugger, GC, laptop sleep. Simulating all of it at
            // once would teleport every player.
            var service = new TickService(Dt, maxTicksPerFrame: 5);

            Assert.That(service.Advance(Dt * 100f), Is.EqualTo(5), "must not run the whole backlog");
            Assert.That(service.DroppedTicks, Is.GreaterThan(0), "dropped ticks should be reported, not swallowed");
        }

        [Test]
        public void DiscardsBacklogSoTheNextFrameIsNotStillCatchingUp()
        {
            var service = new TickService(Dt, maxTicksPerFrame: 5);
            service.Advance(Dt * 100f);

            // The excess was discarded, so a normal frame now yields one tick.
            Assert.That(service.Advance(Dt), Is.EqualTo(1));
        }

        [Test]
        public void IgnoresZeroAndNegativeDeltas()
        {
            var service = new TickService();

            Assert.That(service.Advance(0f), Is.EqualTo(0));
            Assert.That(service.Advance(-1f), Is.EqualTo(0));
            Assert.That(service.Pending, Is.EqualTo(0f), "a negative delta must not rewind the accumulator");
        }

        [Test]
        public void KeepsRemainderRatherThanDroppingIt()
        {
            var service = new TickService();
            service.Advance(Dt * 1.5f);

            // Half a tick is still banked; another half completes it.
            Assert.That(service.Advance(Dt * 0.5f), Is.EqualTo(1));
        }
    }
}
