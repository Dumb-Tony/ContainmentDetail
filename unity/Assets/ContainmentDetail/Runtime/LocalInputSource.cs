using UnityEngine;

namespace ContainmentDetail.Runtime
{
    /// <summary>
    /// Reads keyboard input and hands an intent to <see cref="WorldHost"/>.
    ///
    /// An intent, not a position — the same contract the browser client honours.
    /// The player says which way they are pushing; the simulation decides what
    /// that achieves. Nothing here may move a view directly.
    ///
    /// Uses the legacy Input axes deliberately: the Input System package is not
    /// a dependency yet, and adding one to satisfy a graybox motor would be the
    /// wrong order. Swapping this file is the whole migration.
    /// </summary>
    [RequireComponent(typeof(WorldHost))]
    public sealed class LocalInputSource : MonoBehaviour
    {
        WorldHost _host;
        float _yaw;

        void Awake() => _host = GetComponent<WorldHost>();

        void Update()
        {
            float moveX = 0f;
            float moveZ = 0f;

            if (Input.GetKey(KeyCode.W)) moveZ += 1f;
            if (Input.GetKey(KeyCode.S)) moveZ -= 1f;
            if (Input.GetKey(KeyCode.D)) moveX += 1f;
            if (Input.GetKey(KeyCode.A)) moveX -= 1f;

            // Facing follows movement. With no mouse look yet, a stationary
            // player keeps facing wherever they last moved — which matters,
            // because yaw decides where a carried crate sits.
            if (moveX != 0f || moveZ != 0f) _yaw = Mathf.Atan2(moveX, moveZ);

            _host.MoveIntent = new Vector2(moveX, moveZ);
            _host.Yaw = _yaw;

            if (Input.GetKeyDown(KeyCode.E)) _host.Interact();
        }
    }
}
