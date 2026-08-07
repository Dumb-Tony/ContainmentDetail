using ContainmentDetail.Core.Evidence;
using ContainmentDetail.Core.Sim;
using ContainmentDetail.Runtime;
using NUnit.Framework;

namespace ContainmentDetail.Runtime.Tests
{
    /// <summary>
    /// The tablet's whole contract: raw facts rendered legibly, reliability
    /// always visible, and — the negative space that matters — no subject
    /// identity anywhere, because the records deliberately carry none.
    /// </summary>
    [TestFixture]
    public class TabletFormatterTests
    {
        [Test]
        public void TheMissionClockReadsMinutesAndSeconds()
        {
            Assert.That(TabletFormatter.Clock(0), Is.EqualTo("T+0:00"));
            Assert.That(TabletFormatter.Clock(1950), Is.EqualTo("T+1:05"),
                "1950 ticks at 30Hz is 65 seconds");
            Assert.That(TabletFormatter.Clock(30 * 600), Is.EqualTo("T+10:00"));
        }

        [Test]
        public void TheTabletAndTheDebriefTellTheSameTime()
        {
            // Two clocks, one mission: the tablet's (Runtime) and the
            // debrief's (Core, which cannot reference this assembly). The
            // weld is by value — if either changes its arithmetic, a T+ on
            // the tablet would disagree with the same tick on the report.
            foreach (int tick in new[] { 0, 1, 29, 30, 1950, 5400, 30 * 600, 123456 })
                Assert.That(
                    ContainmentDetail.Core.Debrief.DebriefFormatter.Clock(tick),
                    Is.EqualTo(TabletFormatter.Clock(tick)),
                    $"the two mission clocks disagree at tick {tick}");
        }

        [Test]
        public void AMotionEpisodeReadsAsRawFact()
        {
            string started = TabletFormatter.ObservationLine(
                ObservationKind.MotionStarted, Reliability.Confirmed,
                1234, "deployed-3", "motion", 0);
            Assert.That(started, Does.Contain("deployed-3"));
            Assert.That(started, Does.Contain("(motion)"));
            Assert.That(started, Does.Contain("movement began"));
            Assert.That(started, Does.Contain("[CONFIRMED]"));

            string ended = TabletFormatter.ObservationLine(
                ObservationKind.MotionEnded, Reliability.Confirmed,
                1300, "deployed-3", "motion", 21);
            Assert.That(ended, Does.Contain("movement ended after 0.7s"),
                "21 ticks at 30Hz is 0.7 seconds — the arithmetic the tablet must not fudge");
        }

        [Test]
        public void ReliabilityIsAlwaysOnTheLine()
        {
            foreach (Reliability reliability in System.Enum.GetValues(typeof(Reliability)))
            {
                string line = TabletFormatter.ObservationLine(
                    ObservationKind.MotionStarted, reliability, 100, "s", "motion", 0);
                Assert.That(line, Does.Contain("["),
                    $"reliability {reliability} must be tagged — how far to trust it is half of what it is");
            }
        }

        [Test]
        public void InjuryAndTreatmentLinesReadFromTheBody()
        {
            string injury = TabletFormatter.ObservationLine(
                ObservationKind.InjurySustained, Reliability.Confirmed,
                5400, "client-1", "injury", 0);
            Assert.That(injury, Does.Contain("client-1"));
            Assert.That(injury, Does.Contain("condition sustained"));
            Assert.That(injury, Does.Contain("T+3:00"));

            string treatment = TabletFormatter.ObservationLine(
                ObservationKind.TreatmentApplied, Reliability.Confirmed,
                6000, "p1", "treatment", SimConfig.TreatChannelTicks);
            Assert.That(treatment, Does.Contain("stabilized after 3.0s"));
        }

        [Test]
        public void TheWireBytesWidenToTheSameLine()
        {
            string fromEnums = TabletFormatter.ObservationLine(
                ObservationKind.MotionEnded, Reliability.Probable, 900, "d-1", "motion", 15);
            string fromBytes = TabletFormatter.ObservationLine(
                (byte)1, (byte)1, 900, "d-1", "motion", 15);
            Assert.That(fromBytes, Is.EqualTo(fromEnums),
                "the networked tablet and the local one must read identically");
        }

        [Test]
        public void AnUnknownRecordLooksUnknownNeverPlausible()
        {
            // The byte overload exists for the networked tablet, where schema
            // drift delivers out-of-range bytes. Widening one into a
            // plausible fact would put fiction on an evidence surface whose
            // whole contract is that it never invents.
            string line = TabletFormatter.ObservationLine(
                (byte)99, (byte)99, 100, "d-1", "motion", 0);
            Assert.That(line, Does.Contain("UNRECOGNIZED RECORD (kind 99)"));
            Assert.That(line, Does.Contain("[?]"),
                "an unknown reliability byte must not wear a real tag");
        }

        [Test]
        public void AZeroDurationEpisodeReadsAsZeroSeconds()
        {
            // Reachable today: a sensor retrieved on the same tick its
            // episode opened flushes a zero-length episode.
            string line = TabletFormatter.ObservationLine(
                ObservationKind.MotionEnded, Reliability.Confirmed, 500, "d-1", "motion", 0);
            Assert.That(line, Does.Contain("movement ended after 0.0s"));
        }

        [Test]
        public void ConditionLinesNameTheKindAndShoutOnlyAtCritical()
        {
            Assert.That(
                TabletFormatter.ConditionLine(ConditionKind.MobilityInjury, ConditionSeverity.Serious, false),
                Is.EqualTo("mobility injury — serious"));
            Assert.That(
                TabletFormatter.ConditionLine(ConditionKind.Exposure, ConditionSeverity.Critical, true),
                Is.EqualTo("exposure — CRITICAL (stabilized)"));
        }
    }
}
