using System.Numerics;

namespace ContainmentDetail.Core.Anomaly
{
    /// <summary>
    /// The anomaly's replicable truth, and nothing else. Sustain counters,
    /// target selection, the bank-contact point and the transition log are
    /// all server-private inside <see cref="AnomalySystem"/> — the same
    /// runtime/replicated split the motion sensors established, and for the
    /// same reason: internals a client could see are internals a client could
    /// predict around.
    /// </summary>
    public sealed class AnomalyState
    {
        public string Id;
        public string DefinitionId;
        public Vector3 Position;
        public string StateId;
        public AnomalyStateKind Kind;

        public AnomalyState Copy() => new AnomalyState
        {
            Id = Id,
            DefinitionId = DefinitionId,
            Position = Position,
            StateId = StateId,
            Kind = Kind,
        };
    }
}
