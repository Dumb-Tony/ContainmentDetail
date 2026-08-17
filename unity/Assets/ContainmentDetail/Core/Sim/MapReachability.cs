using System;
using System.Collections.Generic;
using System.Numerics;

namespace ContainmentDetail.Core.Sim
{
    /// <summary>
    /// Grid BFS over a map's walkable space, at player radius. Grew up in
    /// PlantRoomMapTests and moved into Core when maps became content: the
    /// same certificate the tests use is what the validator now demands of
    /// every authored file — a mission you cannot finish is refused before
    /// it becomes anyone's mission.
    ///
    /// An edge between adjacent cells requires the MIDPOINT clear too — two
    /// clear centres 0.25m apart can straddle a corner a real 0.35m mover
    /// cannot pass, and a reachability certificate a player cannot cash is
    /// worse than none.
    /// </summary>
    public static class MapReachability
    {
        public const float GridOrigin = -11.5f;
        public const float GridStep = 0.25f;
        public const int GridSize = 93;

        /// <summary>True when `to` is reachable from `from` at player radius.</summary>
        public static bool Reachable(MapDefinition map, bool doorsOpen, Vector3 from, Vector3 to)
        {
            var reached = Flood(map, doorsOpen, from, out _);
            var cell = Cell(to);
            if (cell.i < 0 || cell.j < 0 || cell.i >= GridSize || cell.j >= GridSize)
                return false;
            return reached[cell.i, cell.j];
        }

        /// <summary>The full reach map plus per-cell step counts, for tests that assert route length.</summary>
        public static bool[,] Flood(MapDefinition map, bool doorsOpen, Vector3 from, out int[,] steps)
        {
            var solids = new List<Aabb>(map.StaticSolids);
            if (!doorsOpen) foreach (var door in map.Doors) solids.Add(door.Solid);

            bool Clear(float x, float z)
            {
                var p = new Vector3(x, 0f, z);
                foreach (var solid in solids)
                    if (solid.OverlapsCircle(p, SimConfig.PlayerRadius)) return false;
                return true;
            }

            var passable = new bool[GridSize, GridSize];
            for (int i = 0; i < GridSize; i++)
                for (int j = 0; j < GridSize; j++)
                    passable[i, j] = Clear(GridOrigin + i * GridStep, GridOrigin + j * GridStep);

            var reached = new bool[GridSize, GridSize];
            var stepGrid = new int[GridSize, GridSize];
            var queue = new Queue<(int i, int j)>();
            var start = Cell(from);
            if (start.i >= 0 && start.j >= 0 && start.i < GridSize && start.j < GridSize &&
                passable[start.i, start.j])
            {
                reached[start.i, start.j] = true;
                queue.Enqueue(start);
            }

            while (queue.Count > 0)
            {
                var (i, j) = queue.Dequeue();
                Visit(i + 1, j);
                Visit(i - 1, j);
                Visit(i, j + 1);
                Visit(i, j - 1);

                void Visit(int a, int b)
                {
                    if (a < 0 || b < 0 || a >= GridSize || b >= GridSize) return;
                    if (reached[a, b] || !passable[a, b]) return;
                    if (!Clear(
                        GridOrigin + (i + a) * GridStep / 2f,
                        GridOrigin + (j + b) * GridStep / 2f)) return;
                    reached[a, b] = true;
                    stepGrid[a, b] = stepGrid[i, j] + 1;
                    queue.Enqueue((a, b));
                }
            }

            steps = stepGrid;
            return reached;
        }

        public static (int i, int j) Cell(Vector3 position) => (
            (int)MathF.Round((position.X - GridOrigin) / GridStep),
            (int)MathF.Round((position.Z - GridOrigin) / GridStep));
    }
}
