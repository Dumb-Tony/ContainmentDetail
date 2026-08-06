using System.Collections.Generic;

namespace ContainmentDetail.Core.Anomaly
{
    /// <summary>Mirrors the anomaly schema's state kinds, byte-backed like the evidence enums.</summary>
    public enum AnomalyStateKind : byte
    {
        Latent,
        Active,
        Hunting,
        Vulnerable,
        Contained,
        Special,
    }

    /// <summary>
    /// The closed sense vocabulary: five compiled, individually-tested
    /// predicates, selected and parameterised from content by id.
    ///
    /// This is the condition-model ruling (three design proposals, judged): a
    /// JSON key may name a QUANTITY, never an OPERATOR. No boolean
    /// combinators, no expression trees, no per-anomaly modules — the
    /// graybox-draught keeps behaviourModule null, deliberately proving the
    /// vocabulary suffices for anomaly #1. A new sense is new simulation
    /// physics and should cost an engineering conversation with tests; a new
    /// anomaly recombining existing senses with new numbers is pure content.
    /// </summary>
    public enum SenseKind : byte
    {
        /// <summary>Any heat source inside the radius, sustained.</summary>
        HeatWithin,

        /// <summary>The field's strongest source is inside the radius, sustained.</summary>
        StrongestHeatWithin,

        /// <summary>Movement was refused by a hot sample this tick, sustained.</summary>
        PathBlockedByGradient,

        /// <summary>The gradient at the stored bank-contact point has cooled, sustained.</summary>
        GradientBelow,

        /// <summary>A deployed item of the given definition is within range, sustained.</summary>
        EnclosedBy,
    }

    /// <summary>One trigger's sense selection plus its numbers. Quantities only.</summary>
    public readonly struct SenseParams
    {
        public readonly SenseKind Kind;

        /// <summary>HeatWithin, StrongestHeatWithin, EnclosedBy.</summary>
        public readonly float RadiusMetres;

        /// <summary>PathBlockedByGradient, GradientBelow.</summary>
        public readonly float ThresholdCelsius;

        /// <summary>EnclosedBy only.</summary>
        public readonly string ItemId;

        public SenseParams(SenseKind kind, float radiusMetres = 0f, float thresholdCelsius = 0f, string itemId = null)
        {
            Kind = kind;
            RadiusMetres = radiusMetres;
            ThresholdCelsius = thresholdCelsius;
            ItemId = itemId;
        }
    }

    public sealed class AnomalyStateDef
    {
        public string Id;
        public AnomalyStateKind Kind;

        /// <summary>Drift speed in this state. Latent, banked and contained author zero.</summary>
        public float SpeedMps;
    }

    public sealed class AnomalyTriggerDef
    {
        public string Id;

        /// <summary>
        /// Null is the wildcard: any state EXCEPT the target state and
        /// Contained-kind states. Without the exclusion, gradient-lost or
        /// heat-wall could yank a contained anomaly back out of its case.
        /// </summary>
        public string FromStateId;

        public string ToStateId;
        public SenseParams When;

        /// <summary>
        /// Consecutive satisfied ticks required to fire. Computed ONCE at load:
        /// ceil(max(sustainSeconds*1000, latencyToleranceMs) / tickMs) — GDD
        /// 8.2's fair-under-latency as load-time arithmetic. Integer ticks at
        /// runtime; no float division per evaluation; no single-tick spike
        /// ever resolves a condition.
        /// </summary>
        public int WindowTicks;

        public int PressureDelta;
    }

    /// <summary>
    /// A validated anomaly definition. Core trusts these completely — Runtime
    /// is the only place content is parsed, and everything that can be wrong
    /// with a file is wrong there, loudly. Core tests construct these
    /// directly.
    /// </summary>
    public sealed class AnomalyDefinition
    {
        public string Id;
        public string ContentRevision;

        /// <summary>Authored order.</summary>
        public IReadOnlyList<AnomalyStateDef> States;

        /// <summary>Authored order — which is evaluation priority.</summary>
        public IReadOnlyList<AnomalyTriggerDef> Triggers;

        /// <summary>
        /// Derived at load from the path-blocked-by-gradient trigger's
        /// threshold: movement refusal and the bank trigger must agree, so one
        /// number authors both.
        /// </summary>
        public float GradientBlockC;
    }
}
