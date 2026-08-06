using System.Collections.Generic;
using UnityEngine;

namespace ContainmentDetail.Runtime
{
    /// <summary>
    /// What first-person presentation needs from whichever host runs the
    /// local operative: somewhere to put intent, verbs to request, and a
    /// body to hang the eye on. The single-process host answers from the
    /// simulation it owns; the networked host answers from prediction and
    /// snapshots — and the components on top cannot tell, which is the
    /// point: one input source, one camera rig, two transports.
    /// </summary>
    public interface ILocalOperative
    {
        /// <summary>World-space movement intent, already rotated by yaw.</summary>
        Vector2 MoveIntent { set; }

        float Yaw { set; }

        void Interact();
        void Deploy(string itemId);
        void RetrieveNearest();
        void ToggleDoor();
        void ToggleCircuit();
        void TreatSelf();
        void Extract();

        /// <summary>Item ids the local operative carries, for slot-key deploys.</summary>
        IReadOnlyList<string> CarriedItems { get; }

        /// <summary>
        /// Where the eye lives and whether it is on the floor. False when
        /// there is no body — extracted, or no session yet.
        /// </summary>
        bool TryGetLocalBody(out Vector3 position, out bool downed);
    }
}
