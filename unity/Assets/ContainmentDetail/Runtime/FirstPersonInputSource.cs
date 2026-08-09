using ContainmentDetail.Core.Sim;
using UnityEngine;

namespace ContainmentDetail.Runtime
{
    /// <summary>
    /// First-person input: mouse look plus body-relative WASD, handed to
    /// <see cref="WorldHost"/> as the same world-space intent the simulation
    /// has always spoken. Yaw goes to the server (it decides where carried
    /// crates and deployed kit face); pitch never does — nothing simulated
    /// cares where you are looking vertically, so it stays a camera fact.
    ///
    /// Verbs are still proximity-resolved server-side, but the server now
    /// prefers the target inside the facing cone (see Core.Sim.Aim): the
    /// yaw this component has always sent is the aim. Nothing new crosses
    /// the wire, and the client still never names a target.
    /// </summary>
    public sealed class FirstPersonInputSource : MonoBehaviour
    {
        [SerializeField] float mouseSensitivity = 2.5f;

        ILocalOperative _host;
        float _yaw;
        float _pitch;

        /// <summary>Camera pitch in degrees, clamped. Client-only, always.</summary>
        public float PitchDegrees => _pitch;

        /// <summary>Body yaw in radians — the same number the simulation sees.</summary>
        public float Yaw => _yaw;

        /// <summary>Which host carries the intent. Either transport; the keys cannot tell.</summary>
        public void Bind(ILocalOperative host) => _host = host;

        void Awake()
        {
            // The single-process scene co-locates host and input on one
            // object; the networked scene binds explicitly.
            if (_host == null) _host = GetComponent<WorldHost>();
        }

        void Update()
        {
            if (_host == null) return;
            // The cursor belongs to the game while playing; Escape hands it
            // back, a click reclaims it.
            if (Input.GetMouseButtonDown(0) && Cursor.lockState != CursorLockMode.Locked)
                Cursor.lockState = CursorLockMode.Locked;
            if (Input.GetKeyDown(KeyCode.Escape))
                Cursor.lockState = CursorLockMode.None;

            if (Cursor.lockState == CursorLockMode.Locked)
            {
                // Sensitivity is degrees per mouse-axis unit; yaw lives in
                // radians because the simulation's does.
                _yaw += Input.GetAxis("Mouse X") * mouseSensitivity * Mathf.Deg2Rad;
                _pitch = Mathf.Clamp(
                    _pitch - Input.GetAxis("Mouse Y") * mouseSensitivity, -80f, 80f);
            }

            // A released cursor means "I have stepped away" — the review's
            // scenario was an Escape followed by a stray X extracting the
            // operative irreversibly while the player believed they had
            // surrendered control. The captured cursor is the whole hand on
            // the controls: no capture, no movement, no verbs. (The tablet's
            // Q lives in its own component and stays readable — an overlay,
            // not a world mutation.)
            if (Cursor.lockState != CursorLockMode.Locked)
            {
                _host.MoveIntent = Vector2.zero;
                return;
            }

            float forward = 0f;
            float strafe = 0f;
            if (Input.GetKey(KeyCode.W)) forward += 1f;
            if (Input.GetKey(KeyCode.S)) forward -= 1f;
            if (Input.GetKey(KeyCode.D)) strafe += 1f;
            if (Input.GetKey(KeyCode.A)) strafe -= 1f;

            _host.MoveIntent = FirstPersonMath.WorldIntent(_yaw, forward, strafe);
            _host.Yaw = _yaw;

            if (Input.GetKeyDown(KeyCode.E)) _host.Interact();
            if (Input.GetKeyDown(KeyCode.R)) _host.RetrieveNearest();
            if (Input.GetKeyDown(KeyCode.T)) _host.ToggleDoor();
            if (Input.GetKeyDown(KeyCode.G)) _host.ToggleCircuit();
            if (Input.GetKeyDown(KeyCode.H)) _host.TreatSelf();
            if (Input.GetKeyDown(KeyCode.X)) _host.Extract();

            for (int slot = 0; slot < 6; slot++)
                if (Input.GetKeyDown(KeyCode.Alpha1 + slot))
                    DeploySlot(slot);
        }

        void DeploySlot(int slot)
        {
            var items = _host.CarriedItems;
            if (slot >= items.Count) return;
            _host.Deploy(items[slot]);
        }
    }
}
