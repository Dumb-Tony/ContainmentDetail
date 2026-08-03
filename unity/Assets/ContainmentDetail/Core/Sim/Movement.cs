using System;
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
            float deltaSeconds)
        {
            float magnitude = MathF.Sqrt(moveX * moveX + moveZ * moveZ);
            if (magnitude <= 0f) return position;

            float scale = (magnitude > 1f ? 1f / magnitude : 1f)
                          * SimConfig.PlayerSpeed
                          * deltaSeconds;

            return new Vector3(
                Clamp(position.X + moveX * scale, -SimConfig.PlayerLimit, SimConfig.PlayerLimit),
                position.Y,
                Clamp(position.Z + moveZ * scale, -SimConfig.PlayerLimit, SimConfig.PlayerLimit));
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
