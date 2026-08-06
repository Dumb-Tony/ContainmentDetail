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

        static readonly Color DoorClosedColour = new Color(0.42f, 0.40f, 0.38f);
        static readonly Color DoorOpenColour = new Color(0.35f, 0.62f, 0.38f);
        static readonly Color SwitchOffColour = new Color(0.55f, 0.25f, 0.22f);
        static readonly Color SwitchOnColour = new Color(0.30f, 0.70f, 0.35f);

        /// <summary>Frost pale-blue: a sub-ambient mass on a thermal ramp.</summary>
        static readonly Color AnomalyColour = new Color(0.72f, 0.85f, 0.95f);

        /// <summary>Deeper, colder blue while hunting — the tell the GDD keys off state.</summary>
        static readonly Color AnomalyHuntingColour = new Color(0.35f, 0.55f, 0.90f);

        readonly Transform _root;
        readonly Dictionary<string, Transform> _views = new Dictionary<string, Transform>();

        public WorldViewBinder(Transform root) => _root = root;

        public int ViewCount => _views.Count;

        public Transform Find(string id) =>
            _views.TryGetValue(id, out var view) ? view : null;

        static readonly Color PlayerDownedColour = new Color(0.20f, 0.42f, 0.45f);

        public void SyncPlayer(string id, Vector3 position, float yaw, bool downed = false)
        {
            var view = ViewFor(id, PrimitiveType.Capsule,
                new Vector3(0.7f, 0.9f, 0.7f), PlayerColour);

            // A downed operative reads at a glance: low, flat, dim. Scale is
            // reasserted every sync because the same view flips between
            // standing and down as treatment lands.
            view.localScale = downed
                ? new Vector3(0.7f, 0.25f, 0.7f)
                : new Vector3(0.7f, 0.9f, 0.7f);
            view.position = position + Vector3.up * (downed ? 0.25f : 0.9f);
            view.rotation = Quaternion.Euler(0f, yaw * Mathf.Rad2Deg, 0f);

            var renderer = view.GetComponent<MeshRenderer>();
            if (renderer != null)
                renderer.material.color = downed ? PlayerDownedColour : PlayerColour;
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

        /// <summary>
        /// A door: tall and solid-coloured when closed, a low green threshold
        /// strip when open, so state reads at a glance from the graybox camera.
        /// </summary>
        public void SyncDoor(string id, float centreX, float centreZ, float width, float depth, bool open)
        {
            var view = ViewFor(id, PrimitiveType.Cube, Vector3.one, DoorClosedColour);
            view.position = new Vector3(centreX, open ? 0.05f : 1f, centreZ);
            view.localScale = new Vector3(width, open ? 0.1f : 2f, depth);

            var renderer = view.GetComponent<MeshRenderer>();
            if (renderer != null) renderer.material.color = open ? DoorOpenColour : DoorClosedColour;
        }

        /// <summary>A circuit switch: a small post that reads red-off, green-on.</summary>
        public void SyncSwitch(string id, Vector3 position, bool on)
        {
            var view = ViewFor(id, PrimitiveType.Cube,
                new Vector3(0.3f, 0.8f, 0.3f), SwitchOffColour);
            view.position = position + Vector3.up * 0.4f;

            var renderer = view.GetComponent<MeshRenderer>();
            if (renderer != null) renderer.material.color = on ? SwitchOnColour : SwitchOffColour;
        }

        /// <summary>
        /// The thermal marker: the "coherent sub-ambient mass roughly 1.5m
        /// across" the evidence sheet describes, drawn only while a snapshot
        /// says it is on somebody's thermal. A sphere — the only one in the
        /// graybox, so the silhouette alone says "not equipment, not a
        /// person".
        /// </summary>
        public void SyncAnomaly(string id, Vector3 position, byte stateKind)
        {
            var view = ViewFor(id, PrimitiveType.Sphere,
                Vector3.one * 1.5f, AnomalyColour);
            view.position = position + Vector3.up * 0.75f;

            bool hunting = stateKind ==
                (byte)ContainmentDetail.Core.Anomaly.AnomalyStateKind.Hunting;
            var renderer = view.GetComponent<MeshRenderer>();
            if (renderer != null)
                renderer.material.color = hunting ? AnomalyHuntingColour : AnomalyColour;
        }

        /// <summary>
        /// Drops views for entities no longer present, e.g. a departed player.
        ///
        /// Deliberately no count-comparison early-out: counts match by
        /// coincidence whenever one live id happens to have no view (a circuit
        /// with no authored switch position) while one view has gone stale
        /// (the anomaly marker after coverage was lost) — and then the stale
        /// view survives exactly when it must not. Membership is the truth;
        /// a dozen dictionary lookups per snapshot is not a cost.
        /// </summary>
        public void Retain(ICollection<string> liveIds)
        {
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
