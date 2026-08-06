using ContainmentDetail.Core.Evidence;
using ContainmentDetail.Core.Sim;

namespace ContainmentDetail.Runtime
{
    /// <summary>
    /// Turns observation records into field-log lines. Pure and static —
    /// the tablet's whole contract lives here, testable without a screen.
    ///
    /// GDD 7.2's rule is the style guide: raw facts, never interpretations.
    /// "deployed-3 (motion) — movement ended after 0.7s" is evidence;
    /// "something passed sensor 3" is a conclusion the players get to draw.
    /// And what the record deliberately lacks, the line must lack too: no
    /// subject identity, ever — a motion sensor reports motion, not who.
    /// </summary>
    public static class TabletFormatter
    {
        /// <summary>Mission clock from a simulation tick: "T+m:ss".</summary>
        public static string Clock(int tick)
        {
            int totalSeconds = tick / SimConfig.TickHz;
            return $"T+{totalSeconds / 60}:{totalSeconds % 60:00}";
        }

        /// <summary>Seconds with one decimal, from ticks: "0.7s".</summary>
        public static string Span(int ticks) =>
            $"{ticks / (float)SimConfig.TickHz:0.0}s";

        /// <summary>
        /// The reliability tag, always shown: how much an observation can be
        /// leaned on is half of what it is (GDD 7.1).
        /// </summary>
        public static string Tag(Reliability reliability) => reliability switch
        {
            Reliability.Confirmed => "[CONFIRMED]",
            Reliability.Probable => "[PROBABLE]",
            Reliability.Disputed => "[DISPUTED]",
            Reliability.Unreliable => "[UNRELIABLE]",
            _ => "[?]",
        };

        public static string ObservationLine(
            ObservationKind kind,
            Reliability reliability,
            int tick,
            string sourceId,
            string channelId,
            int durationTicks)
        {
            string what = kind switch
            {
                ObservationKind.MotionStarted => "movement began",
                ObservationKind.MotionEnded => $"movement ended after {Span(durationTicks)}",
                ObservationKind.InjurySustained => "condition sustained",
                ObservationKind.TreatmentApplied => $"stabilized after {Span(durationTicks)}",
                // An unknown kind must LOOK unknown. Widening a stray byte
                // into a plausible fact would put fiction on an evidence
                // surface whose whole contract is that it never invents.
                _ => $"UNRECOGNIZED RECORD (kind {(byte)kind})",
            };

            return $"{Clock(tick)}  {sourceId} ({channelId}) — {what}  {Tag(reliability)}";
        }

        /// <summary>The wire shape's bytes, widened back to the enums.</summary>
        public static string ObservationLine(
            byte kind, byte reliability, int tick,
            string sourceId, string channelId, int durationTicks) =>
            ObservationLine(
                (ObservationKind)kind, (Reliability)reliability,
                tick, sourceId, channelId, durationTicks);

        public static string ConditionLine(
            ConditionKind kind, ConditionSeverity severity, bool stabilized)
        {
            string name = kind switch
            {
                ConditionKind.PhysicalTrauma => "physical trauma",
                ConditionKind.Bleeding => "bleeding",
                ConditionKind.MobilityInjury => "mobility injury",
                ConditionKind.Exposure => "exposure",
                ConditionKind.CognitiveStress => "cognitive stress",
                ConditionKind.AnomalySpecific => "anomalous condition",
                _ => "condition",
            };

            string grade = severity switch
            {
                ConditionSeverity.Minor => "minor",
                ConditionSeverity.Serious => "serious",
                ConditionSeverity.Critical => "CRITICAL",
                _ => "?",
            };

            return $"{name} — {grade}{(stabilized ? " (stabilized)" : "")}";
        }
    }
}
