using System.Collections.Generic;
using System.Numerics;
using ContainmentDetail.Core.Evidence;
using NUnit.Framework;

namespace ContainmentDetail.Core.Tests
{
    [TestFixture]
    public class EvidenceLedgerTests
    {
        static ObservationDraft AnyDraft(string sourceId = "deployed-1") =>
            new ObservationDraft(
                ObservationKind.MotionStarted,
                EvidenceType.Instrumental,
                EvidenceDimension.Presence,
                Reliability.Confirmed,
                IntegrityStatus.Intact,
                SourceKind.Instrument,
                sourceId,
                "motion",
                new Vector3(1f, 0f, 2f),
                0);

        [Test]
        public void AppendStampsDenseSeqAndTick()
        {
            var ledger = new EvidenceLedger();

            var first = ledger.Append(AnyDraft(), default, tick: 10);
            var second = ledger.Append(AnyDraft(), default, tick: 25);

            Assert.That(first.Seq, Is.EqualTo(1));
            Assert.That(second.Seq, Is.EqualTo(2));
            Assert.That(first.Tick, Is.EqualTo(10));
            Assert.That(second.Tick, Is.EqualTo(25));
            Assert.That(ledger.HeadSeq, Is.EqualTo(2));
        }

        [Test]
        public void SnapshotMutationCannotTouchTheLedger()
        {
            var ledger = new EvidenceLedger();
            ledger.Append(AnyDraft(), default, 1);

            var snapshot = ledger.SnapshotAll();
            ((List<ObservationRecord>)snapshot).Clear();

            Assert.That(ledger.Count, Is.EqualTo(1),
                "clearing a snapshot list emptied the archive");
        }

        [Test]
        public void SnapshotSinceReturnsOnlyNewerRecords()
        {
            var ledger = new EvidenceLedger();
            for (int i = 0; i < 5; i++) ledger.Append(AnyDraft(), default, i);

            var slice = ledger.SnapshotSince(3);

            Assert.That(slice, Has.Count.EqualTo(2));
            Assert.That(slice[0].Seq, Is.EqualTo(4));
            Assert.That(slice[1].Seq, Is.EqualTo(5));

            Assert.That(ledger.SnapshotSince(0), Has.Count.EqualTo(5), "cursor 0 must mean everything");
            Assert.That(ledger.SnapshotSince(5), Is.Empty, "cursor at head must mean nothing new");
        }

        [Test]
        public void ProvenanceIsKeptBesideTheRecordNotOnIt()
        {
            var ledger = new EvidenceLedger();
            var record = ledger.Append(
                AnyDraft(), new ObservationProvenance("player-1", "frost-bloom"), 7);

            var provenance = ledger.ProvenanceFor(record.Seq);
            Assert.That(provenance.SubjectId, Is.EqualTo("player-1"));
            Assert.That(provenance.EvidenceRuleId, Is.EqualTo("frost-bloom"));

            // The record type itself carries neither field — that is enforced
            // at compile time, which is the point: there is nothing here to
            // forget to strip before replication.
        }
    }
}
