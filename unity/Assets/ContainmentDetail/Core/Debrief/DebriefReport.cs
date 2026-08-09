using System.Collections.Generic;
using ContainmentDetail.Core.Anomaly;
using ContainmentDetail.Core.Evidence;
using ContainmentDetail.Core.Sim;

namespace ContainmentDetail.Core.Debrief
{
    /// <summary>
    /// GDD 6.4's overall assessment, in Foundation language. A Costly success
    /// remains progress but generates consequences.
    /// </summary>
    public enum DebriefAssessment : byte
    {
        Exemplary,
        Controlled,
        Costly,
        Compromised,
        Failed,
    }

    /// <summary>
    /// Per-dimension verdict. NotAssessed is zero and explicit: a dimension
    /// the graybox has no systems for says so instead of silently vanishing —
    /// the shape of the full report should be visible before its data exists.
    /// </summary>
    public enum DimensionVerdict : byte
    {
        NotAssessed = 0,
        Clean,
        Degraded,
        Breached,
    }

    /// <summary>One graded dimension: the name, the verdict, and the facts behind it.</summary>
    public readonly struct DebriefDimension
    {
        public readonly string Name;
        public readonly DimensionVerdict Verdict;

        /// <summary>Ids and numbers, not adjectives — the reader judges, the fact reports.</summary>
        public readonly string Fact;

        public DebriefDimension(string name, DimensionVerdict verdict, string fact)
        {
            Name = name;
            Verdict = verdict;
            Fact = fact;
        }
    }

    public enum DebriefEventKind : byte
    {
        FirstInstrumentContact,
        AnomalyTransition,
        InjurySustained,
        TreatmentApplied,
        Extraction,
    }

    /// <summary>One pivotal event on the mission clock.</summary>
    public readonly struct DebriefEvent
    {
        public readonly int Tick;
        public readonly DebriefEventKind Kind;

        /// <summary>Who or what: the victim, the treated, the extractee, the instrument.</summary>
        public readonly string Subject;

        /// <summary>The join detail: a capability id, a "trigger: from -> to", a medic id, a channel.</summary>
        public readonly string Detail;

        public DebriefEvent(int tick, DebriefEventKind kind, string subject, string detail)
        {
            Tick = tick;
            Kind = kind;
            Subject = subject;
            Detail = detail;
        }
    }

    /// <summary>
    /// GDD 6.1 Phase H: "The report grades outcomes, identifies pivotal
    /// events, records discoveries, applies injuries and losses, and
    /// updates the site." The graybox implements the first three clauses;
    /// applying injuries/losses forward and updating the site are
    /// Milestone-2 persistence — there is no campaign state to write to
    /// yet, and this report is where that work will attach.
    ///
    /// Built server-side at mission end from
    /// what the simulation actually recorded — the evidence ledger WITH its
    /// provenance (the debrief is the one reader allowed the answer key,
    /// because the mission is over and explaining how the operation unfolded
    /// is the whole point), the anomaly's own transition log, and the
    /// extraction order. Deterministic: same world, same report.
    /// </summary>
    public sealed class DebriefReport
    {
        public readonly DebriefAssessment Assessment;
        public readonly string MapId;
        public readonly int MissionTicks;

        /// <summary>False when no anomaly was ever on site (fixture worlds).</summary>
        public readonly bool AnomalyPresent;

        /// <summary>True when the anomaly ended the mission in a Contained-kind state.</summary>
        public readonly bool CustodyEstablished;

        /// <summary>Tick custody was established, or -1.</summary>
        public readonly int CustodyTick;

        public readonly IReadOnlyList<DebriefDimension> Dimensions;
        public readonly IReadOnlyList<DebriefEvent> Timeline;

        DebriefReport(
            DebriefAssessment assessment, string mapId, int missionTicks,
            bool anomalyPresent, bool custodyEstablished, int custodyTick,
            IReadOnlyList<DebriefDimension> dimensions, IReadOnlyList<DebriefEvent> timeline)
        {
            Assessment = assessment;
            MapId = mapId;
            MissionTicks = missionTicks;
            AnomalyPresent = anomalyPresent;
            CustodyEstablished = custodyEstablished;
            CustodyTick = custodyTick;
            Dimensions = dimensions;
            Timeline = timeline;
        }

        public static DebriefReport Build(WorldState world)
        {
            var records = world.Evidence.SnapshotAll();

            // Tallies straight off the ledger — extraction removes the player
            // and their conditions with them, but the ledger does not forget.
            //
            // "Untreated" is paired PER VICTIM, not by subtracting event
            // counts: the emitters are not 1:1 (one contact appends one
            // InjurySustained record per applied condition — the shipped
            // chill-contact applies two — while one completed kneel appends a
            // single TreatmentApplied that stabilizes EVERYTHING the target
            // carries). An injury is handled if its victim received any
            // treatment at that tick or later; counting events against each
            // other graded every genuinely treated run Costly, which the
            // review caught because no test drove the real emitters.
            int injuries = 0, treatments = 0, confirmed = 0, shaky = 0;
            var channels = new HashSet<string>();
            var injuryTicks = new Dictionary<string, List<int>>();
            var lastTreatmentTick = new Dictionary<string, int>();
            foreach (var record in records)
            {
                if (record.Kind == ObservationKind.InjurySustained)
                {
                    injuries++;
                    if (!injuryTicks.TryGetValue(record.SourceId, out var ticks))
                        injuryTicks[record.SourceId] = ticks = new List<int>();
                    ticks.Add(record.Tick);
                }
                if (record.Kind == ObservationKind.TreatmentApplied)
                {
                    treatments++;
                    lastTreatmentTick[record.SourceId] = record.Tick;
                }
                if (record.Reliability == Reliability.Confirmed) confirmed++;
                if (record.Reliability == Reliability.Disputed ||
                    record.Reliability == Reliability.Unreliable) shaky++;
                channels.Add(record.ChannelId);
            }

            int untreated = 0;
            foreach (var pair in injuryTicks)
            {
                bool treated = lastTreatmentTick.TryGetValue(pair.Key, out int treatTick);
                foreach (int injuryTick in pair.Value)
                    if (!treated || treatTick < injuryTick) untreated++;
            }
            int handled = injuries - untreated;

            // Custody, from the anomaly's own record.
            bool anomalyPresent = world.Anomaly != null;
            bool custody = anomalyPresent &&
                world.Anomaly.State.Kind == AnomalyStateKind.Contained;
            int custodyTick = -1;
            if (anomalyPresent)
                foreach (var transition in world.Anomaly.Transitions)
                    if (KindOf(world.Anomaly.Definition, transition.ToStateId) ==
                        AnomalyStateKind.Contained)
                        custodyTick = transition.Tick;

            // Equipment left in the field. Extraction deliberately does not
            // gather deployed kit (WorldState.Extract's contract) — this line
            // is where that choice is finally noticed.
            var abandoned = new List<string>();
            foreach (var deployed in world.Deployed.Values)
                abandoned.Add(deployed.DefinitionId);
            abandoned.Sort();

            // Who is still in the field, and how many of them are down.
            var snapshot = world.Snapshot();
            int inField = snapshot.Players.Count;
            int downed = 0;
            foreach (var player in snapshot.Players)
                if (player.LifeState == PlayerLifeState.Downed) downed++;

            var assessment = Grade(
                world.MissionComplete, anomalyPresent, custody, untreated,
                injuries, abandoned.Count);

            var dimensions = BuildDimensions(
                world, anomalyPresent, custody, custodyTick, injuries,
                treatments, handled, untreated, records.Count, confirmed, shaky,
                channels.Count, abandoned, inField, downed);

            var timeline = BuildTimeline(world, records);

            return new DebriefReport(
                assessment, world.Map.Id, world.Tick,
                anomalyPresent, custody, custodyTick,
                dimensions, timeline);
        }

        /// <summary>
        /// The grading rules, smallest defensible set:
        /// no completion is Failed; leaving an anomaly uncontained is
        /// Compromised (the squad walked away without custody); carrying
        /// untreated harm out is Costly (progress with consequences, GDD
        /// 6.4's own words); a mission with injuries all treated or kit left
        /// behind is Controlled; a clean sweep is Exemplary.
        /// </summary>
        static DebriefAssessment Grade(
            bool missionComplete, bool anomalyPresent, bool custody,
            int untreated, int injuries, int abandonedCount)
        {
            if (!missionComplete) return DebriefAssessment.Failed;
            if (anomalyPresent && !custody) return DebriefAssessment.Compromised;
            if (untreated > 0) return DebriefAssessment.Costly;
            if (injuries == 0 && abandonedCount == 0) return DebriefAssessment.Exemplary;
            return DebriefAssessment.Controlled;
        }

        static IReadOnlyList<DebriefDimension> BuildDimensions(
            WorldState world, bool anomalyPresent, bool custody, int custodyTick,
            int injuries, int treatments, int handled, int untreated,
            int recordCount, int confirmed, int shaky, int channelCount,
            List<string> abandoned, int inField, int downed)
        {
            var dimensions = new List<DebriefDimension>(9);

            // GDD 6.4 order. Dimensions with no graybox systems say NOT
            // ASSESSED with the reason, rather than inventing a grade or
            // hiding the row.
            if (!anomalyPresent)
                dimensions.Add(new DebriefDimension("containment integrity",
                    DimensionVerdict.NotAssessed, "no anomaly on site"));
            else if (custody)
                dimensions.Add(new DebriefDimension("containment integrity",
                    DimensionVerdict.Clean, $"custody established, state '{world.Anomaly.State.StateId}'"));
            else if (world.Anomaly.State.Kind == AnomalyStateKind.Vulnerable)
                dimensions.Add(new DebriefDimension("containment integrity",
                    DimensionVerdict.Degraded, "fenced but never sealed — the anomaly outlasted the squad"));
            else
                dimensions.Add(new DebriefDimension("containment integrity",
                    DimensionVerdict.Breached, $"left uncontained, state '{world.Anomaly.State.StateId}'"));

            var survival = inField > 0 ? DimensionVerdict.Breached
                : untreated > 0 ? DimensionVerdict.Degraded
                : DimensionVerdict.Clean;
            string survivalFact = inField > 0
                ? $"{world.Extracted.Count} extracted; {inField} still in the field ({downed} down)"
                : $"{world.Extracted.Count} extracted; {injuries} injuries sustained, {handled} treated";
            dimensions.Add(new DebriefDimension("personnel survival", survival, survivalFact));

            dimensions.Add(new DebriefDimension("civilian outcome",
                DimensionVerdict.NotAssessed, "no civilians in the graybox"));

            dimensions.Add(recordCount == 0
                ? new DebriefDimension("evidence quality",
                    DimensionVerdict.Degraded, "no observations logged — nothing to hand research")
                : new DebriefDimension("evidence quality",
                    DimensionVerdict.Clean,
                    $"{recordCount} records on {channelCount} channels; {confirmed} confirmed, {shaky} disputed/unreliable"));

            dimensions.Add(new DebriefDimension("secrecy and exposure",
                DimensionVerdict.NotAssessed, "not modelled yet"));

            dimensions.Add(abandoned.Count == 0
                ? new DebriefDimension("equipment stewardship",
                    DimensionVerdict.Clean,
                    $"all deployed equipment recovered; {treatments} trauma kits consumed")
                : new DebriefDimension("equipment stewardship",
                    DimensionVerdict.Degraded,
                    $"{abandoned.Count} deployed items left in the field: {string.Join(", ", abandoned)}"));

            dimensions.Add(new DebriefDimension("infrastructure damage",
                DimensionVerdict.NotAssessed, "not modelled yet"));

            dimensions.Add(new DebriefDimension("research completion",
                DimensionVerdict.NotAssessed, "not modelled yet"));

            if (!anomalyPresent)
                dimensions.Add(new DebriefDimension("time to stabilization",
                    DimensionVerdict.NotAssessed, "no anomaly on site"));
            else if (custody)
                dimensions.Add(new DebriefDimension("time to stabilization",
                    DimensionVerdict.Clean,
                    $"custody at {DebriefFormatter.Clock(custodyTick)} of {DebriefFormatter.Clock(world.Tick)}"));
            else
                dimensions.Add(new DebriefDimension("time to stabilization",
                    DimensionVerdict.Breached, "never stabilized"));

            return dimensions;
        }

        static IReadOnlyList<DebriefEvent> BuildTimeline(
            WorldState world, IReadOnlyList<ObservationRecord> records)
        {
            var timeline = new List<DebriefEvent>();

            // The first instrument record is a beat of its own — the moment
            // the site started talking back. The remaining motion episodes
            // are evidence volume, not pivotal events, and would drown the
            // page; the tablet already renders them all.
            bool firstSeen = false;
            foreach (var record in records)
            {
                if (!firstSeen &&
                    (record.Kind == ObservationKind.MotionStarted ||
                     record.Kind == ObservationKind.MotionEnded))
                {
                    firstSeen = true;
                    timeline.Add(new DebriefEvent(record.Tick,
                        DebriefEventKind.FirstInstrumentContact,
                        record.SourceId, record.ChannelId));
                }

                if (record.Kind == ObservationKind.InjurySustained)
                {
                    // Post-mission, provenance is allowed on the page: the
                    // capability that landed it is the discovery being
                    // recorded.
                    var provenance = world.Evidence.ProvenanceFor(record.Seq);
                    string detail = provenance.EvidenceRuleId ?? string.Empty;
                    timeline.Add(new DebriefEvent(record.Tick,
                        DebriefEventKind.InjurySustained,
                        record.SourceId,
                        detail.Length > 0 ? detail : "contact"));
                }

                if (record.Kind == ObservationKind.TreatmentApplied)
                {
                    var provenance = world.Evidence.ProvenanceFor(record.Seq);
                    timeline.Add(new DebriefEvent(record.Tick,
                        DebriefEventKind.TreatmentApplied,
                        record.SourceId, provenance.SubjectId ?? string.Empty));
                }
            }

            if (world.Anomaly != null)
                foreach (var transition in world.Anomaly.Transitions)
                    timeline.Add(new DebriefEvent(transition.Tick,
                        DebriefEventKind.AnomalyTransition,
                        string.Empty,
                        $"{transition.TriggerId}: {transition.FromStateId} -> {transition.ToStateId}"));

            for (int i = 0; i < world.Extracted.Count; i++)
                timeline.Add(new DebriefEvent(world.ExtractedTicks[i],
                    DebriefEventKind.Extraction, world.Extracted[i], string.Empty));

            // Stable by construction: sort on (tick, original position) so
            // same-tick events keep their source order and the report is
            // byte-identical across runs of the same world.
            var indexed = new List<(DebriefEvent Event, int Index)>(timeline.Count);
            for (int i = 0; i < timeline.Count; i++) indexed.Add((timeline[i], i));
            indexed.Sort((a, b) => a.Event.Tick != b.Event.Tick
                ? a.Event.Tick.CompareTo(b.Event.Tick)
                : a.Index.CompareTo(b.Index));

            var sorted = new List<DebriefEvent>(indexed.Count);
            foreach (var entry in indexed) sorted.Add(entry.Event);
            return sorted;
        }

        static AnomalyStateKind KindOf(AnomalyDefinition definition, string stateId)
        {
            foreach (var state in definition.States)
                if (state.Id == stateId) return state.Kind;
            return AnomalyStateKind.Special;
        }
    }
}
