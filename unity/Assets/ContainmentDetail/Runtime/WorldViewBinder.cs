using System.Collections.Generic;
using UnityEngine;

namespace ContainmentDetail.Runtime
{
    /// <summary>
    /// Mirrors simulated entities into GameObjects, one way only.
    ///
    /// Shared by the single-process host and the networked one so there is a
    /// single place where presentation is created. It reads positions and
    /// writes transforms; it has no path back into a simulation and no
    /// reference to one.
    ///
    /// Views carry no colliders. A collider implies the object is physics-
    /// simulated, and these are presentation only — physics must never shove
    /// something whose position is decided elsewhere.
    /// </summary>
    public sealed class WorldViewBinder
    {
        static readonly Color PlayerColour = new Color(0.31f, 0.73f, 0.77f);
        static readonly Color CrateColour = new Color(0.85f, 0.64f, 0.24f);
        static readonly Color CrateHeldColour = new Color(0.90f, 0.76f, 0.48f);

        /// <summary>Cyan, per GDD 18.5: cyan marks an instrument or data source.</summary>
        static readonly Color DeployedColour = new Color(0.36f, 0.86f, 0.92f);

        readonly Transform _root;
        readonly Dictionary<string, Transform> _views = new Dictionary<string, Transform>();

        public WorldViewBinder(Transform root) => _root = root;

        public int ViewCount => _views.Count;

        public Transform Find(string id) =>
            _views.TryGetValue(id, out var view) ? view : null;

        public void SyncPlayer(string id, Vector3 position, float yaw)
        {
            var view = ViewFor(id, PrimitiveType.Capsule,
                new Vector3(0.7f, 0.9f, 0.7f), PlayerColour);
            view.position = position + Vector3.up * 0.9f;
            view.rotation = Quaternion.Euler(0f, yaw * Mathf.Rad2Deg, 0f);
        }

        public void SyncCrate(string id, Vector3 position, bool held)
        {
            var view = ViewFor(id, PrimitiveType.Cube,
                Vector3.one * 0.5f, held ? CrateHeldColour : CrateColour);
            view.position = position;
        }

        /// <summary>
        /// A placed instrument. Small cylinder rather than a cube so it cannot
        /// be mistaken for a crate in the graybox — silhouette is doing the
        /// work that a model will do later.
        /// </summary>
        public void SyncDeployed(string id, Vector3 position)
        {
            var view = ViewFor(id, PrimitiveType.Cylinder,
                new Vector3(0.25f, 0.3f, 0.25f), DeployedColour);
            view.position = position + Vector3.up * 0.3f;
        }

        /// <summary>Drops views for entities no longer present, e.g. a departed player.</summary>
        public void Retain(ICollection<string> liveIds)
        {
            if (_views.Count == liveIds.Count) return;

            var stale = new List<string>();
            foreach (var pair in _views)
                if (!liveIds.Contains(pair.Key)) stale.Add(pair.Key);

            foreach (var id in stale)
            {
                if (_views[id] != null) Object.Destroy(_views[id].gameObject);
                _views.Remove(id);
            }
        }

        Transform ViewFor(string id, PrimitiveType type, Vector3 scale, Color colour)
        {
            if (_views.TryGetValue(id, out var existing) && existing != null) return existing;

            var go = GameObject.CreatePrimitive(type);
            go.name = id;
            go.transform.SetParent(_root, false);
            go.transform.localScale = scale;

            var collider = go.GetComponent<Collider>();
            if (collider != null) Object.Destroy(collider);

            var renderer = go.GetComponent<MeshRenderer>();
            if (renderer != null && renderer.sharedMaterial != null)
                renderer.material = new Material(renderer.sharedMaterial) { color = colour };

            _views[id] = go.transform;
            return go.transform;
        }
    }
}
