using UnityEngine;

namespace ContainmentDetail.Runtime
{
    /// <summary>
    /// The one piece of first-person movement that is arithmetic rather than
    /// input plumbing: rotating body-relative WASD into the world-space
    /// intent the simulation speaks. Pure and static so it is testable —
    /// the whole first-person slice hangs on these two lines being right.
    ///
    /// The server is deliberately untouched by first-person: it always took
    /// world-space intent plus a yaw, so "first person" is a client-side
    /// change of basis, and prediction records the exact command it sends.
    /// </summary>
    public static class FirstPersonMath
    {
        /// <summary>
        /// World-space (x, z) intent for a body-relative push. Forward at
        /// yaw 0 is +Z, matching <c>Movement.ForwardFromYaw</c>; strafe right
        /// is the perpendicular. Magnitude is preserved; the server
        /// normalises anything over one, so a diagonal gains nothing.
        /// </summary>
        public static Vector2 WorldIntent(float yaw, float forward, float strafe)
        {
            float sin = Mathf.Sin(yaw);
            float cos = Mathf.Cos(yaw);
            return new Vector2(
                sin * forward + cos * strafe,
                cos * forward - sin * strafe);
        }
    }
}
