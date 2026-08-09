using System.Text;
using ContainmentDetail.Core.Sim;

namespace ContainmentDetail.Core.Debrief
{
    /// <summary>
    /// Renders a <see cref="DebriefReport"/> to the text both front doors
    /// draw. Pure and deterministic so the report a host shows itself and
    /// the one it sends a joiner are the same bytes — the debrief travels
    /// the wire as this rendered text, once, at mission end.
    ///
    /// The design test it answers to (GDD 1.x): does the debrief explain how
    /// the operation unfolded, rather than merely awarding stars?
    /// </summary>
    public static class DebriefFormatter
    {
        /// <summary>
        /// Mission clock, same arithmetic as the tablet's: minutes and
        /// seconds of simulated time at the fixed tick rate. Runtime.Tests
        /// welds the two by value — change one, the weld fails.
        /// </summary>
        public static string Clock(int tick)
        {
            if (tick < 0) tick = 0;
            int seconds = (int)(tick * SimConfig.TickSeconds);
            return $"T+{seconds / 60}:{seconds % 60:00}";
        }

        public static string Render(DebriefReport report)
        {
            var builder = new StringBuilder(1536);

            builder.AppendLine("CONTAINMENT DETAIL — FIELD DEBRIEF");
            builder.AppendLine($"assessment: {AssessmentWord(report.Assessment)}");
            builder.AppendLine($"map: {report.MapId}    duration {Clock(report.MissionTicks)}");
            builder.AppendLine();

            builder.AppendLine("— DIMENSIONS —");
            foreach (var dimension in report.Dimensions)
                builder.AppendLine(
                    $"{dimension.Name,-24} {VerdictWord(dimension.Verdict),-12} {dimension.Fact}");
            builder.AppendLine();

            builder.AppendLine("— HOW IT UNFOLDED —");
            if (report.Timeline.Count == 0)
                builder.AppendLine("nothing was recorded. that is itself a finding.");

            // The panel that draws this is a fixed box with no scrolling, and
            // a long incident logs more events than it can hold — the tail
            // (the extractions, the ending) is the part that must never be
            // clipped. Same bargain the tablet makes with its evidence list:
            // say how much is elided, show the most recent.
            int first = report.Timeline.Count > VisibleEvents
                ? report.Timeline.Count - VisibleEvents
                : 0;
            if (first > 0) builder.AppendLine($"… {first} earlier events");
            for (int i = first; i < report.Timeline.Count; i++)
                builder.AppendLine(
                    $"{Clock(report.Timeline[i].Tick),-8} {EventLine(report.Timeline[i])}");

            return builder.ToString();
        }

        /// <summary>Timeline rows the debrief panel can actually hold.</summary>
        const int VisibleEvents = 18;

        static string AssessmentWord(DebriefAssessment assessment) => assessment switch
        {
            DebriefAssessment.Exemplary => "EXEMPLARY",
            DebriefAssessment.Controlled => "CONTROLLED",
            DebriefAssessment.Costly => "COSTLY",
            DebriefAssessment.Compromised => "COMPROMISED",
            DebriefAssessment.Failed => "FAILED",
            _ => $"UNRECOGNIZED ({(byte)assessment})",
        };

        static string VerdictWord(DimensionVerdict verdict) => verdict switch
        {
            DimensionVerdict.NotAssessed => "NOT ASSESSED",
            DimensionVerdict.Clean => "CLEAN",
            DimensionVerdict.Degraded => "DEGRADED",
            DimensionVerdict.Breached => "BREACHED",
            _ => $"UNRECOGNIZED ({(byte)verdict})",
        };

        static string EventLine(in DebriefEvent entry) => entry.Kind switch
        {
            DebriefEventKind.FirstInstrumentContact =>
                $"first instrument contact: {entry.Subject} on '{entry.Detail}'",
            DebriefEventKind.AnomalyTransition =>
                $"[anomaly] {entry.Detail}",
            DebriefEventKind.InjurySustained =>
                $"{entry.Subject} sustained a condition ({entry.Detail})",
            DebriefEventKind.TreatmentApplied =>
                entry.Subject == entry.Detail
                    ? $"{entry.Subject} stabilized themself"
                    : $"{entry.Subject} stabilized by {entry.Detail}",
            DebriefEventKind.Extraction =>
                $"{entry.Subject} extracted",
            _ => $"UNRECOGNIZED EVENT (kind {(byte)entry.Kind})",
        };
    }
}
