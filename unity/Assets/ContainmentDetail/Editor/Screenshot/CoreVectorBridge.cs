using UnityEngine;
using SysVec3 = System.Numerics.Vector3;

namespace ContainmentDetail.EditorTools
{
    /// <summary>
    /// Converts between Core's <see cref="System.Numerics.Vector3"/> and
    /// Unity's.
    ///
    /// This friction is the cost of the Core boundary, and it is deliberate.
    /// Every conversion is a place where engine types could leak inward, so
    /// they are funnelled through one file that is easy to audit rather than
    /// scattered as inline casts.
    /// </summary>
    public static class CoreVectorBridge
    {
        public static Vector3 ToUnity(this SysVec3 v) => new Vector3(v.X, v.Y, v.Z);

        public static SysVec3 ToCore(this Vector3 v) => new SysVec3(v.x, v.y, v.z);
    }
}
