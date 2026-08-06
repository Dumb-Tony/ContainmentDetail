using ContainmentDetail.Core.Sim;
using UnityEngine;

namespace ContainmentDetail.Runtime
{
    /// <summary>
    /// The first-person eye: follows the simulated local player's position
    /// at head height, oriented by the input source's yaw and pitch. Reads
    /// simulation state and writes a transform — the same one-way rule every
    /// view obeys; nothing here can shove the player.
    ///
    /// In LateUpdate, so the tick has settled before the eye moves.
    /// </summary>
    public sealed class FirstPersonCameraRig : MonoBehaviour
    {
        const float EyeHeight = 1.6f;
        const float DownedEyeHeight = 0.35f;

        WorldHost _host;
        FirstPersonInputSource _input;

        public void Bind(WorldHost host, FirstPersonInputSource input)
        {
            _host = host;
            _input = input;
        }

        void LateUpdate()
        {
            if (_host == null || _host.World == null || _input == null) return;

            var player = _host.World.PlayerFor(WorldHost.LocalPlayerId);
            if (player == null) return;

            // Downed drops the eye to the floor — the state should be felt
            // before it is read off a HUD line.
            float eye = player.LifeState == PlayerLifeState.Downed ? DownedEyeHeight : EyeHeight;

            transform.position = new Vector3(player.Position.X, eye, player.Position.Z);
            transform.rotation = Quaternion.Euler(
                _input.PitchDegrees, _input.Yaw * Mathf.Rad2Deg, 0f);
        }
    }
}
