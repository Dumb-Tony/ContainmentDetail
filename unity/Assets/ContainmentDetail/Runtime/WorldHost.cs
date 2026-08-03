using System.Collections.Generic;
using ContainmentDetail.Core.Sim;
using UnityEngine;

namespace ContainmentDetail.Runtime
{
    /// <summary>
    /// Owns the authoritative <see cref="WorldState"/>, drives it on a fixed
    /// tick, and mirrors the result into GameObjects.
    ///
    /// The direction of that last sentence matters. Core decides; this presents.
    /// Nothing here ever writes a position back into the simulation — a view
    /// that could shove the sim is a client that can teleport itself.
    ///
    /// This is the single-process stand-in for the authoritative session server
    /// the browser prototype runs. When netcode lands it takes over the role of
    /// deciding *when* to tick and *who* may send input; the ownership rule
    /// below does not change.
    /// </summary>
    public sealed class WorldHost : MonoBehaviour
    {
        public const string LocalPlayerId = "local";

        [Header("Simulation")]
        [Tooltip("Ticks the world even with no input, so remote motion keeps running.")]
        [SerializeField] bool runWhenIdle = true;

        [Header("Presentation")]
        [SerializeField] Transform viewRoot;

        readonly Dictionary<string, Transform> _playerViews = new Dictionary<string, Transform>();
        readonly Dictionary<string, Transform> _crateViews = new Dictionary<string, Transform>();

        TickService _tick;
        int _inputSeq;

        public WorldState World { get; private set; }

        /// <summary>Set by whatever is producing input this frame.</summary>
        public Vector2 MoveIntent { get; set; }
        public float Yaw { get; set; }

        void Awake()
        {
            World = new WorldState();
            _tick = new TickService();
            World.AddPlayer(LocalPlayerId, "operative");

            if (viewRoot == null)
            {
                var root = new GameObject("Views");
                root.transform.SetParent(transform, false);
                viewRoot = root.transform;
            }
        }

        void Update()
        {
            int ticks = _tick.Advance(Time.deltaTime);
            for (int i = 0; i < ticks; i++)
            {
                QueueLocalInput();
                World.Step(SimConfig.TickSeconds);
            }

            if (ticks > 0 || runWhenIdle) SyncViews();
        }

        /// <summary>
        /// One input per tick, never per frame.
        ///
        /// Sending per frame would mean a 144Hz machine queued more inputs for
        /// the same held key than a 60Hz one — refresh rate buying movement.
        /// The browser prototype learned this the same way.
        /// </summary>
        void QueueLocalInput()
        {
            _inputSeq++;
            World.SetInput(LocalPlayerId, new InputCommand(
                _inputSeq, MoveIntent.x, MoveIntent.y, Yaw));
        }

        /// <summary>Requests a grab or release. The server decides whether it happens.</summary>
        public InteractResult Interact()
        {
            var result = World.Interact(LocalPlayerId);
            if (!result.Ok) Debug.Log($"[world] interact refused: {result.Reason}");
            return result;
        }

        void SyncViews()
        {
            var snapshot = World.Snapshot();

            foreach (var player in snapshot.Players)
            {
                var view = ViewFor(_playerViews, player.Id, PrimitiveType.Capsule,
                    new Vector3(0.7f, 0.9f, 0.7f), new Color(0.31f, 0.73f, 0.77f));
                view.position = player.Position.ToUnity() + Vector3.up * 0.9f;
                view.rotation = Quaternion.Euler(0f, player.Yaw * Mathf.Rad2Deg, 0f);
            }

            foreach (var crate in snapshot.Crates)
            {
                var view = ViewFor(_crateViews, crate.Id, PrimitiveType.Cube,
                    Vector3.one * 0.5f, new Color(0.85f, 0.64f, 0.24f));
                view.position = crate.Position.ToUnity();
            }
        }

        Transform ViewFor(
            IDictionary<string, Transform> cache,
            string id,
            PrimitiveType type,
            Vector3 scale,
            Color colour)
        {
            if (cache.TryGetValue(id, out var existing) && existing != null) return existing;

            var go = GameObject.CreatePrimitive(type);
            go.name = id;
            go.transform.SetParent(viewRoot, false);
            go.transform.localScale = scale;

            // Views are presentation only; colliders would let physics push them
            // and imply they are simulated, which they are not.
            var collider = go.GetComponent<Collider>();
            if (collider != null) Destroy(collider);

            var renderer = go.GetComponent<MeshRenderer>();
            if (renderer != null && renderer.sharedMaterial != null)
                renderer.material = new Material(renderer.sharedMaterial) { color = colour };

            cache[id] = go.transform;
            return go.transform;
        }
    }
}
