using System.Numerics;

namespace ContainmentDetail.Core.Evidence
{
    /// <summary>GDD 7.1 evidence types. Byte-backed; serializes lowercase to match anomaly.schema.json.</summary>
    public enum EvidenceType : byte
    {
        Environmental,
        Biological,
        Behavioral,
        Testimonial,
        Instrumental,
        Documentary,
    }

    /// <summary>
    /// GDD 5.3: which belief an observation updates. None is zero so a
    /// forgotten assignment reads as visibly unclassified rather than silently
    /// becoming "presence".
    /// </summary>
    public enum EvidenceDimension : byte
    {
        None = 0,
        Presence,
        Form,
        Trigger,
        Capability,
        Constraint,
        Anchor,
        CustodyRequirement,
    }

    /// <summary>
    /// Instrument integrity, not truth-of-claim: a healthy sensor's "I fired"
    /// is Confirmed even when it was a teammate who tripped it. The false-lead
    /// machinery lives in content and the server-side provenance, never here.
    /// </summary>
    public enum Reliability : byte
    {
        Confirmed,
        Probable,
        Disputed,
        Unreliable,
    }

    /// <summary>GDD 7.2 "integrity and contamination status". This slice only emits Intact.</summary>
    public enum IntegrityStatus : byte
    {
        Intact,
        Degraded,
        Contaminated,
    }

    /// <summary>GDD 7.2 "recording player or device". This slice only emits Instrument.</summary>
    public enum SourceKind : byte
    {
        Instrument,
        PlayerReport,
        Document,
        System,
    }

    /// <summary>Grows one Started/Ended pair per instrument channel.</summary>
    public enum ObservationKind : byte
    {
        MotionStarted,
        MotionEnded,

        /// <summary>A condition landed on a player. The body is the instrument.</summary>
        InjurySustained,

        /// <summary>A treatment channel completed. Debrief data (GDD 6.1 Phase H).</summary>
        TreatmentApplied,
    }

    /// <summary>
    /// One raw fact, as logged. Immutable by construction — every field is
    /// readonly and set once — so snapshots can share references and only copy
    /// the list, and nothing downstream can "improve" the record after the
    /// fact. GDD 7.4 keeps contradictory evidence visible; an editable record
    /// is how it quietly stops being visible.
    ///
    /// Deliberately absent: the mover's identity (GDD 10.2 — a motion sensor
    /// "reports motion, not identity"), any authored-content join key (it would
    /// hand a memory-reading client the false-lead answer sheet), and prose
    /// (rendered client-side from the fields). Position is the SENSOR's
    /// position, never the subject's — a tripped sensor knows where it is, not
    /// where the thing that tripped it went.
    /// </summary>
    public sealed class ObservationRecord
    {
        /// <summary>Dense from 1, stamped by the ledger. Ordering today; the delta cursor later.</summary>
        public readonly int Seq;

        /// <summary>Simulation tick, never wall clock.</summary>
        public readonly int Tick;

        public readonly ObservationKind Kind;
        public readonly EvidenceType Type;
        public readonly EvidenceDimension Dimension;
        public readonly Reliability Reliability;
        public readonly IntegrityStatus Integrity;
        public readonly SourceKind Source;

        /// <summary>The recording device, e.g. "deployed-3". Joins to DeployedItemState.</summary>
        public readonly string SourceId;

        /// <summary>"motion" now; "thermal", "camera" as instruments grow.</summary>
        public readonly string ChannelId;

        /// <summary>Where the instrument stood when it fired.</summary>
        public readonly Vector3 Position;

        /// <summary>Zero on a Started record; observed episode length on an Ended one.</summary>
        public readonly int DurationTicks;

        internal ObservationRecord(int seq, int tick, in ObservationDraft draft)
        {
            Seq = seq;
            Tick = tick;
            Kind = draft.Kind;
            Type = draft.Type;
            Dimension = draft.Dimension;
            Reliability = draft.Reliability;
            Integrity = draft.Integrity;
            Source = draft.Source;
            SourceId = draft.SourceId;
            ChannelId = draft.ChannelId;
            Position = draft.Position;
            DurationTicks = draft.DurationTicks;
        }
    }

    /// <summary>Everything a record carries except what the ledger stamps.</summary>
    public readonly struct ObservationDraft
    {
        public readonly ObservationKind Kind;
        public readonly EvidenceType Type;
        public readonly EvidenceDimension Dimension;
        public readonly Reliability Reliability;
        public readonly IntegrityStatus Integrity;
        public readonly SourceKind Source;
        public readonly string SourceId;
        public readonly string ChannelId;
        public readonly Vector3 Position;
        public readonly int DurationTicks;

        public ObservationDraft(
            ObservationKind kind,
            EvidenceType type,
            EvidenceDimension dimension,
            Reliability reliability,
            IntegrityStatus integrity,
            SourceKind source,
            string sourceId,
            string channelId,
            Vector3 position,
            int durationTicks)
        {
            Kind = kind;
            Type = type;
            Dimension = dimension;
            Reliability = reliability;
            Integrity = integrity;
            Source = source;
            SourceId = sourceId;
            ChannelId = channelId;
            Position = position;
            DurationTicks = durationTicks;
        }
    }

    /// <summary>
    /// Server-only truth about a record: who actually tripped it, and which
    /// authored evidence rule it realises. There is deliberately no wire type
    /// for this — it exists for tests, the debrief, and telemetry (GDD 21.2),
    /// and putting either field on a replicated record would hand clients the
    /// answer key.
    /// </summary>
    public readonly struct ObservationProvenance
    {
        /// <summary>Who tripped it. Empty when ambiguous — more than one candidate.</summary>
        public readonly string SubjectId;

        /// <summary>
        /// Authored join key: the evidenceRules entry this observation
        /// realises, or — on injury records — the capability that landed it.
        /// The two id namespaces are disjoint in content; the record's Kind
        /// says which one this is. Empty when nothing joins.
        /// </summary>
        public readonly string EvidenceRuleId;

        public ObservationProvenance(string subjectId, string evidenceRuleId)
        {
            SubjectId = subjectId;
            EvidenceRuleId = evidenceRuleId;
        }
    }
}
