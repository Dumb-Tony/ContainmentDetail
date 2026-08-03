using UnityEngine;
using SysVec3 = System.Numerics.Vector3;

namespace ContainmentDetail.Runtime
{
    /// <summary>
    /// The single crossing point between Core's <see cref="System.Numerics.Vector3"/>
    /// and Unity's.
    ///
    /// Funnelled through one file on purpose: every conversion is a place where
    /// engine types could leak inward, and one auditable file beats casts
    /// scattered across the codebase. If this file starts growing, the boundary
    /// is being pushed on and it is worth asking why.
    /// </summary>
    public static class CoreVectors
    {
        public static Vector3 ToUnity(this SysVec3 v) => new Vector3(v.X, v.Y, v.Z);

        public static SysVec3 ToCore(this Vector3 v) => new SysVec3(v.x, v.y, v.z);
    }
}
