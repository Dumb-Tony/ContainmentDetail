using System.Numerics;

namespace ContainmentDetail.Core.Sim
{
    /// <summary>
    /// An axis-aligned solid on the XZ plane. The only collision shape the
    /// simulation has, on purpose: axis-aligned boxes resolved per-axis are
    /// deterministic, cheap, and identical under client prediction — which is
    /// the property that matters, since both ends run this code and any
    /// disagreement reads as rubber-banding at a wall.
    /// </summary>
    public readonly struct Aabb
    {
        public readonly float MinX;
        public readonly float MinZ;
        public readonly float MaxX;
        public readonly float MaxZ;

        public Aabb(float minX, float minZ, float maxX, float maxZ)
        {
            MinX = minX;
            MinZ = minZ;
            MaxX = maxX;
            MaxZ = maxZ;
        }

        public static Aabb Centred(float centreX, float centreZ, float width, float depth) =>
            new Aabb(
                centreX - width / 2f, centreZ - depth / 2f,
                centreX + width / 2f, centreZ + depth / 2f);

        /// <summary>Whether a circle (a player) at <paramref name="position"/> overlaps this box.</summary>
        public bool OverlapsCircle(Vector3 position, float radius)
        {
            float nearestX = Movement.Clamp(position.X, MinX, MaxX);
            float nearestZ = Movement.Clamp(position.Z, MinZ, MaxZ);
            float dx = position.X - nearestX;
            float dz = position.Z - nearestZ;
            return dx * dx + dz * dz < radius * radius;
        }
    }
}
