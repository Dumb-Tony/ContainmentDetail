using System.Collections.Generic;
using System.Numerics;
using ContainmentDetail.Core.Sim;

namespace ContainmentDetail.Core.Anomaly
{
    /// <summary>Everything a sense may look at, built by the system each tick.</summary>
    public readonly struct AnomalySenseContext
    {
        /// <summary>Sorted by id, built once per tick.</summary>
        public readonly IReadOnlyList<HeatSource> Heat;

        public readonly IReadOnlyList<DeployedItemState> Deployed;

        /// <summary>Movement was refused by a hot sample this tick.</summary>
        public readonly bool AdvanceRefusedThisTick;

        /// <summary>
        /// Where the WALL was when it banked — the movement candidate the
        /// gradient refused, not the anomaly's own position, which necessarily
        /// samples below the block threshold and would self-release the fence
        /// on schedule. Only when banking happened without a same-tick refusal
        /// (a non-gradient sense) is this its standing position.
        /// GradientBelow samples here.
        /// </summary>
        public readonly Vector3 BankContactPoint;

        public AnomalySenseContext(
            IReadOnlyList<HeatSource> heat,
            IReadOnlyList<DeployedItemState> deployed,
            bool advanceRefusedThisTick,
            Vector3 bankContactPoint)
        {
            Heat = heat;
            Deployed = deployed;
            AdvanceRefusedThisTick = advanceRefusedThisTick;
            BankContactPoint = bankContactPoint;
        }
    }

    /// <summary>
    /// The five sense predicates, one pure function each behind a switch — not
    /// a delegate dictionary, because there is nothing to register at runtime
    /// and nothing for content to inject.
    /// </summary>
    public static class TriggerSenses
    {
        public static bool Evaluate(in SenseParams sense, AnomalyState anomaly, in AnomalySenseContext context)
        {
            switch (sense.Kind)
            {
                case SenseKind.HeatWithin:
                    for (int i = 0; i < context.Heat.Count; i++)
                        if (Movement.DistanceXZ(anomaly.Position, context.Heat[i].Position) <= sense.RadiusMetres)
                            return true;
                    return false;

                case SenseKind.StrongestHeatWithin:
                    return HeatField.TryStrongest(anomaly.Position, context.Heat, out var strongest)
                           && Movement.DistanceXZ(anomaly.Position, strongest.Position) <= sense.RadiusMetres;

                case SenseKind.PathBlockedByGradient:
                    // The threshold itself lives in GradientBlockC and was
                    // applied during movement; the sense reports the refusal.
                    return context.AdvanceRefusedThisTick;

                case SenseKind.GradientBelow:
                    return HeatField.SampleC(context.BankContactPoint, context.Heat) < sense.ThresholdCelsius;

                case SenseKind.EnclosedBy:
                    for (int i = 0; i < context.Deployed.Count; i++)
                    {
                        var item = context.Deployed[i];
                        if (item.DefinitionId != sense.ItemId) continue;
                        if (Movement.DistanceXZ(anomaly.Position, item.Position) <= sense.RadiusMetres)
                            return true;
                    }
                    return false;

                default:
                    return false;
            }
        }
    }
}
