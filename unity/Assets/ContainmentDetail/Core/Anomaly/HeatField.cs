using System.Collections.Generic;
using System.Numerics;
using ContainmentDetail.Core.Sim;

namespace ContainmentDetail.Core.Anomaly
{
    /// <summary>One thing that is warm: a player, or a deployed emitter.</summary>
    public readonly struct HeatSource
    {
        public readonly string Id;
        public readonly Vector3 Position;

        /// <summary>Temperature at and inside the core radius.</summary>
        public readonly float CoreC;

        public readonly float CoreRadius;

        /// <summary>Where the contribution has fallen to ambient.</summary>
        public readonly float FalloffRadius;

        /// <summary>
        /// Whether this source is a living player — the only kind a
        /// capability can wound. A floodlight inside chill range is a lure
        /// doing its job, not a casualty.
        /// </summary>
        public readonly bool IsPlayer;

        public HeatSource(string id, Vector3 position, float coreC, float coreRadius, float falloffRadius,
            bool isPlayer = false)
        {
            Id = id;
            Position = position;
            CoreC = coreC;
            CoreRadius = coreRadius;
            FalloffRadius = falloffRadius;
            IsPlayer = isPlayer;
        }
    }

    /// <summary>
    /// Pure heat queries. Contributions MAX-combine, never sum: summing would
    /// make two players hotter than the 40C block threshold (a player-wall
    /// fence, which the authored content forbids — players are 37C and 37 is
    /// less than 40 as a rule, not a tuning accident) and would make sample
    /// results depend on source count rather than the hottest thing present.
    /// </summary>
    public static class HeatField
    {
        /// <summary>Temperature at a point: ambient, or the hottest single contribution.</summary>
        public static float SampleC(Vector3 point, IReadOnlyList<HeatSource> sources)
        {
            float hottest = SimConfig.AmbientC;
            for (int i = 0; i < sources.Count; i++)
            {
                float contribution = ContributionAt(point, sources[i]);
                if (contribution > hottest) hottest = contribution;
            }
            return hottest;
        }

        /// <summary>
        /// The source the anomaly hunts: the HOTTEST source by core
        /// temperature, ties by distance from <paramref name="from"/>, then by
        /// ordinal id so dictionary order never decides.
        ///
        /// Deliberately by CoreC rather than by falloff-weighted contribution
        /// at the anomaly's position: the authored lure mechanic ("came for
        /// the warm one first"; a hotter floodlight beyond lock-on range holds
        /// the anomaly off a closer player) requires the draught to smell the
        /// hottest thing in the world, not the nearest warmth. Contribution-
        /// based targeting would make any source beyond its own falloff radius
        /// invisible, and the lure with it.
        /// </summary>
        public static bool TryStrongest(Vector3 from, IReadOnlyList<HeatSource> sources, out HeatSource strongest)
        {
            strongest = default;
            bool found = false;

            for (int i = 0; i < sources.Count; i++)
            {
                var candidate = sources[i];
                if (!found) { strongest = candidate; found = true; continue; }

                if (candidate.CoreC > strongest.CoreC) { strongest = candidate; continue; }
                if (candidate.CoreC < strongest.CoreC) continue;

                float candidateDistance = Movement.DistanceXZ(from, candidate.Position);
                float strongestDistance = Movement.DistanceXZ(from, strongest.Position);
                if (candidateDistance < strongestDistance) { strongest = candidate; continue; }
                if (candidateDistance > strongestDistance) continue;

                if (string.CompareOrdinal(candidate.Id, strongest.Id) < 0) strongest = candidate;
            }

            return found;
        }

        static float ContributionAt(Vector3 point, in HeatSource source)
        {
            float distance = Movement.DistanceXZ(point, source.Position);
            if (distance <= source.CoreRadius) return source.CoreC;
            if (distance >= source.FalloffRadius) return SimConfig.AmbientC;

            float t = (distance - source.CoreRadius) / (source.FalloffRadius - source.CoreRadius);
            return source.CoreC + (SimConfig.AmbientC - source.CoreC) * t;
        }
    }
}
