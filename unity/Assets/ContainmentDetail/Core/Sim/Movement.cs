using System;
using System.Collections.Generic;
using System.Numerics;

namespace ContainmentDetail.Core.Sim
{
    /// <summary>
    /// Movement math, shared by the server simulation and client prediction.
    ///
    /// <see cref="System.Numerics.Vector3"/> rather than UnityEngine.Vector3 is
    /// the whole point of this assembly: these rules compile and test without
    /// the engine, headless, in milliseconds.
    /// </summary>
    public static class Movement
    {
        public static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            return value > max ? max : value;
        }

        /// <summary>
        /// Applies one movement intent and returns the resulting position.
        ///
        /// The intent is normalised before it is scaled, so a diagonal cannot
        /// outrun an axis and a client sending (1, 1) gains nothing over one
        /// sending a proper unit vector.
        /// </summary>
        public static Vector3 ApplyMoveIntent(
            Vector3 position,
            float moveX,
            float moveZ,
            float deltaSeconds) =>
            ApplyMoveIntent(position, moveX, moveZ, deltaSeconds, null);

        /// <summary>
        /// Movement against solid obstacles, resolved per axis: the X step and
        /// the Z step are attempted independently and an axis that would end
        /// inside a solid is refused. That is what makes walking diagonally
        /// into a wall slide along it rather than stick — and it is exactly as
        /// deterministic as the clamp it extends, which client prediction
        /// depends on. Both ends must pass the same solids; a door open on the
        /// server and closed in a stale client snapshot mispredicts for one
        /// round trip and reconciles, which is the same bargain every other
        /// predicted quantity makes.
        /// </summary>
        public static Vector3 ApplyMoveIntent(
            Vector3 position,
            float moveX,
            float moveZ,
            float deltaSeconds,
            IReadOnlyList<Aabb> solids,
            byte speedPct = 100)
        {
            float magnitude = MathF.Sqrt(moveX * moveX + moveZ * moveZ);
            if (magnitude <= 0f) return position;

            // speedPct is the injury speed law — a server-authored quantized
            // byte, multiplied identically here on both ends. Quantizing at
            // the source is what makes predicted and confirmed motion
            // bit-identical: there is no server-side float for the wire to
            // approximate.
            float scale = (magnitude > 1f ? 1f / magnitude : 1f)
                          * SimConfig.PlayerSpeed
                          * (speedPct * 0.01f)
                          * deltaSeconds;

            float nextX = Clamp(position.X + moveX * scale, -SimConfig.PlayerLimit, SimConfig.PlayerLimit);
            if (Blocked(new Vector3(nextX, position.Y, position.Z), solids)) nextX = position.X;

            float nextZ = Clamp(position.Z + moveZ * scale, -SimConfig.PlayerLimit, SimConfig.PlayerLimit);
            if (Blocked(new Vector3(nextX, position.Y, nextZ), solids)) nextZ = position.Z;

            return new Vector3(nextX, position.Y, nextZ);
        }

        static bool Blocked(Vector3 position, IReadOnlyList<Aabb> solids)
        {
            if (solids == null) return false;
            for (int i = 0; i < solids.Count; i++)
                if (solids[i].OverlapsCircle(position, SimConfig.PlayerRadius)) return true;
            return false;
        }

        /// <summary>Facing direction for a yaw. World forward at yaw 0 is +Z.</summary>
        public static Vector3 ForwardFromYaw(float yaw)
            => new Vector3(MathF.Sin(yaw), 0f, MathF.Cos(yaw));

        /// <summary>Planar distance, ignoring height.</summary>
        public static float DistanceXZ(Vector3 a, Vector3 b)
        {
            float dx = a.X - b.X;
            float dz = a.Z - b.Z;
            return MathF.Sqrt(dx * dx + dz * dz);
        }
    }
}
