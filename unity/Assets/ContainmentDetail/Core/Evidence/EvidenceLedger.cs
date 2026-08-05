using System.Collections.Generic;

namespace ContainmentDetail.Core.Evidence
{
    /// <summary>
    /// The authoritative record of raw observations (GDD glossary: "Evidence
    /// Ledger").
    ///
    /// Append-only by type surface: there is no Update, Remove, or Clear,
    /// because GDD 7.4's "contradictory evidence remains visible" is a property
    /// the compiler should enforce, not a comment asking nicely. Volume is
    /// bounded at the emitters (edge-triggered sensors), not at the archive —
    /// an eviction policy here would delete evidence, and a mission produces
    /// hundreds of records, not millions.
    ///
    /// Append is called only by simulation systems inside the server's tick.
    /// No client message path reaches it (GDD 20.9).
    /// </summary>
    public sealed class EvidenceLedger
    {
        readonly List<ObservationRecord> _records = new List<ObservationRecord>();
        readonly List<ObservationProvenance> _provenance = new List<ObservationProvenance>();

        /// <summary>Last Seq assigned; 0 when empty.</summary>
        public int HeadSeq => _records.Count;

        public int Count => _records.Count;

        public ObservationRecord Append(in ObservationDraft draft, in ObservationProvenance provenance, int tick)
        {
            var record = new ObservationRecord(_records.Count + 1, tick, draft);
            _records.Add(record);
            _provenance.Add(provenance);
            return record;
        }

        /// <summary>Server, tests and debrief only. Never touched by snapshot or wire code.</summary>
        public ObservationProvenance ProvenanceFor(int seq) => _provenance[seq - 1];

        /// <summary>
        /// A fresh list of shared immutable records — mutating the returned
        /// list cannot touch the ledger, and the records themselves cannot be
        /// mutated by anyone.
        /// </summary>
        public IReadOnlyList<ObservationRecord> SnapshotAll() =>
            new List<ObservationRecord>(_records);

        /// <summary>
        /// Records with Seq greater than <paramref name="afterSeq"/>, ascending.
        /// The pre-paid delta hook: replication ignores it today and switches to
        /// it when bandwidth is measured to matter, without a schema change.
        /// </summary>
        public IReadOnlyList<ObservationRecord> SnapshotSince(int afterSeq)
        {
            int start = afterSeq < 0 ? 0 : afterSeq;
            var slice = new List<ObservationRecord>();
            for (int i = start; i < _records.Count; i++) slice.Add(_records[i]);
            return slice;
        }
    }
}
