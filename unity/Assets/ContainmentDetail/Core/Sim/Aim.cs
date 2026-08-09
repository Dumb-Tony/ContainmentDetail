using System;
using System.Numerics;

namespace ContainmentDetail.Core.Sim
{
    /// <summary>
    /// Facing-aware target preference for the proximity verbs — the
    /// first-person slice's deferred promise, landed server-side. The rule:
    /// among candidates in reach, one inside the facing cone beats every one
    /// outside it; within either group, nearest wins. Facing NARROWS choice,
    /// it never extends reach; and no candidate in the cone falls back to
    /// nearest-in-reach, because an operative reaching for the crate at
    /// their feet should not be refused for looking at the horizon.
    ///
    /// Resolved from the server's own yaw and position for the player (GDD
    /// 20.9: never trust client claims for hits) — the client aims by
    /// sending the same yaw it always has; it never names a target.
    /// </summary>
    public static class Aim
    {
        /// <summary>
        /// True when the target lies within the facing cone. A target at
        /// (or under) the player's own feet counts as faced — there is no
        /// meaningful bearing to a thing you are standing on.
        /// </summary>
        public static bool InCone(Vector3 position, float yaw, Vector3 target)
        {
            float dx = target.X - position.X;
            float dz = target.Z - position.Z;
            float length = MathF.Sqrt(dx * dx + dz * dz);
            if (length < 0.05f) return true;

            var forward = Movement.ForwardFromYaw(yaw);
            float dot = (dx * forward.X + dz * forward.Z) / length;
            return dot >= SimConfig.AimConeCos;
        }
    }

    /// <summary>
    /// Accumulates one verb resolution: nearest-in-cone preferred,
    /// nearest-in-reach as the fallback. Exact-distance ties break by
    /// ordinal id within each tier, never by offer order — three of the
    /// five scans feed this from Dictionary enumeration, whose order is
    /// removal-history dependent, and the determinism rule is that no
    /// resolution may depend on it (the review caught the first version
    /// keeping first-offered, which was exactly that).
    /// </summary>
    public struct AimPick<T> where T : class
    {
        T _inCone;
        string _inConeId;
        float _inConeDistance;
        T _fallback;
        string _fallbackId;
        float _fallbackDistance;

        public static AimPick<T> WithinReach() => new AimPick<T>
        {
            _inConeDistance = SimConfig.InteractRange,
            _fallbackDistance = SimConfig.InteractRange,
        };

        public void Offer(T candidate, string id, float distance, bool inCone)
        {
            if (Wins(distance, id, _fallback, _fallbackDistance, _fallbackId))
            {
                _fallbackDistance = distance;
                _fallbackId = id;
                _fallback = candidate;
            }

            if (inCone && Wins(distance, id, _inCone, _inConeDistance, _inConeId))
            {
                _inConeDistance = distance;
                _inConeId = id;
                _inCone = candidate;
            }
        }

        static bool Wins(float distance, string id, T best, float bestDistance, string bestId) =>
            distance < bestDistance ||
            (distance == bestDistance &&
             (best == null || string.CompareOrdinal(id, bestId) < 0));

        public T Best => _inCone ?? _fallback;
    }
}
