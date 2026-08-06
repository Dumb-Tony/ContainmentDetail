using System;
using System.Collections.Generic;
using System.Numerics;
using ContainmentDetail.Core.Anomaly;
using ContainmentDetail.Core.Items;
using ContainmentDetail.Core.Sim;
using NUnit.Framework;

namespace ContainmentDetail.Core.Tests
{
    /// <summary>
    /// plant-room-b1: validity, reachability, and the mission beats as
    /// deterministic tests — the map panel's keystone list. Geometry is
    /// compiled data, so connectivity is provable here, headless, which is
    /// the whole argument for it being compiled.
    /// </summary>
    [TestFixture]
    public class PlantRoomMapTests
    {
        const float Dt = SimConfig.TickSeconds;

        /* -------------------------------------------------------------- *
         * Validity and reachability, for every registered map
         * -------------------------------------------------------------- */

        [Test]
        public void EveryMapValidates()
        {
            foreach (var map in Maps.All)
            {
                var solids = ClosedWorldSolids(map);
                var ids = new HashSet<string>();

                foreach (var door in map.Doors)
                    Assert.That(ids.Add(door.Id), Is.True, $"{map.Id}: duplicate id {door.Id}");
                foreach (var circuit in map.Circuits)
                    Assert.That(ids.Add(circuit.Id), Is.True, $"{map.Id}: duplicate id {circuit.Id}");

                AssertClear(map, solids, map.Spawn, "spawn");
                AssertClear(map, solids, map.AnomalySpawn, "anomaly spawn");
                AssertClear(map, solids,
                    new Vector3(map.ExtractionX, 0f, map.ExtractionZ), "extraction centre");
                foreach (var crate in map.CratePositions) AssertClear(map, solids, crate, "crate");
                foreach (var circuit in map.Circuits)
                    AssertClear(map, solids,
                        new Vector3(circuit.SwitchX, 0f, circuit.SwitchZ), "switch");

                // A disc no player can fully enter is a rule drawn wrong: the
                // whole extraction zone must sit inside the movement clamp.
                Assert.That(MathF.Abs(map.ExtractionX) + map.ExtractionRadius,
                    Is.LessThanOrEqualTo(SimConfig.PlayerLimit + 0.01f),
                    $"{map.Id}: extraction disc overhangs the X clamp");
                Assert.That(MathF.Abs(map.ExtractionZ) + map.ExtractionRadius,
                    Is.LessThanOrEqualTo(SimConfig.PlayerLimit + 0.01f),
                    $"{map.Id}: extraction disc overhangs the Z clamp");
            }
        }

        static void AssertClear(MapDefinition map, List<Aabb> solids, Vector3 position, string what)
        {
            foreach (var solid in solids)
                Assert.That(solid.OverlapsCircle(position, SimConfig.PlayerRadius), Is.False,
                    $"{map.Id}: {what} at ({position.X}, {position.Z}) sits inside a solid");
        }

        [Test]
        public void MapReachabilityFloodFill()
        {
            // 0.25m grid, player-radius circle-vs-Aabb, constants fixed here
            // on purpose: the test IS the connectivity guard the compiled-map
            // decision leans on (GDD 14.4: no unwinnable state).
            var map = Maps.PlantRoom;

            // Doors open: everything shares one walkable component.
            var open = Reachable(map, doorsOpen: true, map.Spawn);
            Assert.That(At(open, map.AnomalySpawn), "plant room unreachable with doors open");
            Assert.That(At(open, new Vector3(map.ExtractionX, 0f, map.ExtractionZ)),
                "extraction unreachable");
            foreach (var crate in map.CratePositions)
                Assert.That(At(open, crate), $"crate at ({crate.X}, {crate.Z}) unreachable");
            Assert.That(At(open, new Vector3(map.Circuits[0].SwitchX, 0f, map.Circuits[0].SwitchZ)),
                "switch unreachable");

            // ALL doors closed: the switch is still reachable (the beat is
            // always startable) and so is the plant room, via the stairwell
            // and the vent gap — the designed unpowered long way round.
            var closed = Reachable(map, doorsOpen: false, map.Spawn);
            Assert.That(At(closed, new Vector3(map.Circuits[0].SwitchX, 0f, map.Circuits[0].SwitchZ)),
                "the generator switch must be reachable without power");
            Assert.That(At(closed, map.AnomalySpawn),
                "the plant room must be reachable unpowered, the long way round");
        }

        const float GridOrigin = -11.5f;
        const float GridStep = 0.25f;
        const int GridSize = 93;

        static bool[,] Reachable(MapDefinition map, bool doorsOpen, Vector3 from) =>
            Distances(map, doorsOpen, from, out _);

        /// <summary>
        /// BFS over the grid. An edge between adjacent cells requires the
        /// MIDPOINT clear too — two clear centres 0.25m apart can straddle a
        /// corner that a real 0.35m mover cannot pass, and a reachability
        /// certificate that a player cannot cash is worse than none.
        /// </summary>
        static bool[,] Distances(MapDefinition map, bool doorsOpen, Vector3 from, out int[,] distance)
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
            var steps = new int[GridSize, GridSize];
            var queue = new Queue<(int i, int j)>();
            var start = Cell(from);
            reached[start.i, start.j] = true;
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var (i, j) = queue.Dequeue();
                Visit(i + 1, j); Visit(i - 1, j); Visit(i, j + 1); Visit(i, j - 1);
                void Visit(int a, int b)
                {
                    if (a < 0 || b < 0 || a >= GridSize || b >= GridSize) return;
                    if (reached[a, b] || !passable[a, b]) return;
                    if (!Clear(
                        GridOrigin + (i + a) * GridStep / 2f,
                        GridOrigin + (j + b) * GridStep / 2f)) return;
                    reached[a, b] = true;
                    steps[a, b] = steps[i, j] + 1;
                    queue.Enqueue((a, b));
                }
            }

            distance = steps;
            return reached;
        }

        static (int i, int j) Cell(Vector3 position) => (
            (int)MathF.Round((position.X - GridOrigin) / GridStep),
            (int)MathF.Round((position.Z - GridOrigin) / GridStep));

        static bool At(bool[,] reached, Vector3 position)
        {
            var (i, j) = Cell(position);
            return reached[i, j];
        }

        static List<Aabb> ClosedWorldSolids(MapDefinition map)
        {
            var solids = new List<Aabb>(map.StaticSolids);
            foreach (var door in map.Doors) if (!door.InitiallyOpen) solids.Add(door.Solid);
            return solids;
        }

        [Test]
        public void FenceSealsTheCorridor()
        {
            // The content-vs-config weld, honestly scoped: the width clause
            // proves a centred floodlight's 40C disc covers the corridor's
            // walkable span — which matters to PLAYERS routing around the
            // fence. The draught ignores walls, so what actually banks it is
            // the lure clause: the floodlight must be the hottest thing in
            // the world, forcing a radial approach onto its own rim. Both
            // clauses here, so neither can drift silently.
            float core = ItemCatalog.Get(ItemCatalog.FloodlightTripod).HeatOutputCelsius;
            float contour = SimConfig.FloodlightCoreRadius
                + (SimConfig.FloodlightFalloffRadius - SimConfig.FloodlightCoreRadius)
                * (core - 40f) / (core - SimConfig.AmbientC);

            Assert.That(contour * 2f, Is.GreaterThanOrEqualTo(2.6f),
                "one centred floodlight must cover the corridor's clear span");
            Assert.That(contour * 2f, Is.GreaterThanOrEqualTo(2.0f),
                "one floodlight must cover every doorway gap");

            Assert.That(core, Is.GreaterThan(SimConfig.BodyHeatC),
                "the lure must outrank every body, or the draught hunts players past the fence");
            Assert.That(core, Is.GreaterThan(40f),
                "the lure must clear its own fence threshold, or nothing ever banks");
        }

        [Test]
        public void TheCorridorIsSealedFromTheDockUntilPowerOpensTheFreightDoor()
        {
            // Separation, not just connection: with doors closed, reaching
            // the corridor from the dock must be the LONG way (the stairwell
            // dogleg), and opening the freight door must collapse it to a
            // doorway's walk. Delete the corridor's south wall and this
            // fails — the first test in the suite for which a wall is
            // load-bearing.
            var map = Maps.PlantRoom;
            var corridorProbe = new Vector3(7.5f, 0f, -0.7f);

            Distances(map, doorsOpen: false, map.Spawn, out var closedDistance);
            Distances(map, doorsOpen: true, map.Spawn, out var openDistance);

            var cell = Cell(corridorProbe);
            int closedSteps = closedDistance[cell.i, cell.j];
            int openSteps = openDistance[cell.i, cell.j];

            Assert.That(closedSteps * GridStep, Is.GreaterThan(25f),
                "with doors closed, the corridor must only be reachable the long way round");
            Assert.That(openSteps * GridStep, Is.LessThan(12f),
                "with the freight door open, the dock connects almost directly");
        }

        /* -------------------------------------------------------------- *
         * The beats
         * -------------------------------------------------------------- */

        static int _seq;

        static void WalkTo(WorldState world, PlayerState player, Vector3 target,
            int budget = 500, bool assertNeverInside = true)
        {
            for (int i = 0; i < budget; i++)
            {
                float dx = target.X - player.Position.X;
                float dz = target.Z - player.Position.Z;
                if (dx * dx + dz * dz <= 0.09f) return;

                float magnitude = MathF.Sqrt(dx * dx + dz * dz);
                world.SetInput(player.Id,
                    new InputCommand(++_seq, dx / magnitude, dz / magnitude, MathF.Atan2(dx, dz)));
                world.Step(Dt);

                if (assertNeverInside)
                    foreach (var solid in world.Solids)
                        Assert.That(solid.OverlapsCircle(player.Position, SimConfig.PlayerRadius),
                            Is.False, "stood inside a solid mid-walk");
            }

            Assert.Fail($"never reached ({target.X}, {target.Z}); " +
                $"stopped at ({player.Position.X:F2}, {player.Position.Z:F2})");
        }

        [SetUp]
        public void ResetSeq() => _seq = 0;

        [Test]
        public void TheStairwellReachesTheCorridorWithoutPower()
        {
            var world = new WorldState(Maps.PlantRoom);
            var player = world.AddPlayer("p1", "op");

            WalkTo(world, player, new Vector3(0f, 0f, -8f));
            WalkTo(world, player, new Vector3(-9f, 0f, -7.6f));
            WalkTo(world, player, new Vector3(-8.85f, 0f, -5.5f));
            WalkTo(world, player, new Vector3(-8.85f, 0f, -3.5f));
            WalkTo(world, player, new Vector3(-10.5f, 0f, -2.8f));
            WalkTo(world, player, new Vector3(-10.5f, 0f, -1f));

            Assert.That(player.Position.Z, Is.GreaterThan(-1.5f),
                "the dogleg must deliver the operative into the corridor");
        }

        [Test]
        public void DoorsRefuseUntilTheGeneratorSwitchIsThrown()
        {
            var world = new WorldState(Maps.PlantRoom);
            var player = world.AddPlayer("p1", "op");
            Assert.That(world.Solids, Has.Count.EqualTo(24), "22 statics + 2 closed doors");

            player.Position = new Vector3(-4f, 0f, -0.3f);
            Assert.That(world.ToggleNearestDoor("p1").Reason, Is.EqualTo("door has no power"));

            player.Position = new Vector3(6.5f, 0f, 3.5f);
            Assert.That(world.ToggleNearestCircuit("p1").Reason, Is.EqualTo("powered"));

            player.Position = new Vector3(-4f, 0f, -0.3f);
            Assert.That(world.ToggleNearestDoor("p1").Reason, Is.EqualTo("opened"));
            Assert.That(world.Solids, Has.Count.EqualTo(23));

            player.Position = new Vector3(7.5f, 0f, -3f);
            Assert.That(world.ToggleNearestDoor("p1").Reason, Is.EqualTo("opened"));
            Assert.That(world.Solids, Has.Count.EqualTo(22),
                "both doors open: only the statics remain");
        }

        [Test]
        public void TheLongWayRoundReachesThePlantRoomUnpowered()
        {
            // Corridor -> east leg -> storage -> gallery -> vent gap -> plant
            // room, doors never touched: GDD 14.4's redundant route, walked.
            var world = new WorldState(Maps.PlantRoom);
            var player = world.AddPlayer("p1", "op");
            player.Position = new Vector3(-10.5f, 0f, -0.5f);

            WalkTo(world, player, new Vector3(10.5f, 0f, -0.5f));
            WalkTo(world, player, new Vector3(10.5f, 0f, 3f));
            WalkTo(world, player, new Vector3(10.5f, 0f, 6f));
            WalkTo(world, player, new Vector3(6f, 0f, 6.5f));
            WalkTo(world, player, new Vector3(6f, 0f, 9f));
            WalkTo(world, player, new Vector3(2.5f, 0f, 10.5f));
            WalkTo(world, player, new Vector3(-1.1f, 0f, 10.5f));
            WalkTo(world, player, new Vector3(-1.1f, 0f, 8.6f));
            WalkTo(world, player, new Vector3(-1.1f, 0f, 7f));
            WalkTo(world, player, new Vector3(-4f, 0f, 5f));

            var snapshot = world.Snapshot();
            Assert.That(snapshot.Doors[0].Open, Is.False, "the long way must not need doors");
            Assert.That(snapshot.Doors[1].Open, Is.False);
        }

        static AnomalyDefinition DraughtLite(
            int wakeWindow = 120, int lockWindow = 36, int wallWindow = 60, int sealWindow = 75)
            => new AnomalyDefinition
            {
                Id = "draught-lite",
                ContentRevision = "test",
                GradientBlockC = 40f,
                States = new List<AnomalyStateDef>
                {
                    new AnomalyStateDef { Id = "latent", Kind = AnomalyStateKind.Latent, SpeedMps = 0f },
                    new AnomalyStateDef { Id = "aware", Kind = AnomalyStateKind.Active, SpeedMps = 1.0f },
                    new AnomalyStateDef { Id = "drawn", Kind = AnomalyStateKind.Hunting, SpeedMps = 2.0f },
                    new AnomalyStateDef { Id = "banked", Kind = AnomalyStateKind.Vulnerable, SpeedMps = 0f },
                    new AnomalyStateDef { Id = "contained", Kind = AnomalyStateKind.Contained, SpeedMps = 0f },
                },
                Triggers = new List<AnomalyTriggerDef>
                {
                    new AnomalyTriggerDef
                    {
                        Id = "wake", FromStateId = "latent", ToStateId = "aware",
                        When = new SenseParams(SenseKind.HeatWithin, radiusMetres: 12f),
                        WindowTicks = wakeWindow, PressureDelta = 1,
                    },
                    new AnomalyTriggerDef
                    {
                        Id = "lock-on", FromStateId = "aware", ToStateId = "drawn",
                        When = new SenseParams(SenseKind.StrongestHeatWithin, radiusMetres: 6f),
                        WindowTicks = lockWindow, PressureDelta = 2,
                    },
                    new AnomalyTriggerDef
                    {
                        Id = "heat-wall", FromStateId = null, ToStateId = "banked",
                        When = new SenseParams(SenseKind.PathBlockedByGradient, thresholdCelsius: 40f),
                        WindowTicks = wallWindow, PressureDelta = -2,
                    },
                    new AnomalyTriggerDef
                    {
                        Id = "sealed", FromStateId = "banked", ToStateId = "contained",
                        When = new SenseParams(SenseKind.EnclosedBy, radiusMetres: 1.5f,
                            itemId: ItemCatalog.ReinforcedTransitCase),
                        WindowTicks = sealWindow, PressureDelta = -4,
                    },
                },
            };

        [Test]
        public void EnteringTheCorridorWakesTheDraughtThroughTheWall()
        {
            // Through-wall sensing is this map's explicit contract: heat has
            // no occlusion, so standing at the stair exit — 7.5m from the
            // anomaly with two wall bands between — starts the wake clock.
            // Any future occlusion change must come argue with this test.
            var world = new WorldState(Maps.PlantRoom);
            world.LoadAnomaly(DraughtLite());
            var player = world.AddPlayer("p1", "op");

            for (int i = 0; i < 130; i++) world.Step(Dt);
            Assert.That(world.Anomaly.State.StateId, Is.EqualTo("latent"),
                "the dock spawn is 22.8m out — safe");

            player.Position = new Vector3(-10.5f, 0f, -1f);
            for (int i = 0; i < 130; i++) world.Step(Dt);

            Assert.That(world.Anomaly.State.StateId, Is.Not.EqualTo("latent"),
                "lingering at the stair exit must wake it through the walls");
        }

        [Test]
        public void ACorridorFloodlightBanksThePursuitAndTheCaseSeals()
        {
            // The whole fence-and-seal loop, in the choke the corridor was
            // sized for: the lure draws it out of the plant room and through
            // the wall, the 40C rim banks it, the case closes the incident.
            var world = new WorldState(Maps.PlantRoom);
            world.LoadAnomaly(DraughtLite(wakeWindow: 2, lockWindow: 2, wallWindow: 30));
            var player = world.AddPlayer("p1", "op");
            world.GiveItem("p1", ItemCatalog.FloodlightTripod);
            world.GiveItem("p1", ItemCatalog.ReinforcedTransitCase);

            // Plant the lure at (-1, -0.5), then stand clear to the east.
            player.Position = new Vector3(0f, 0f, -0.5f);
            player.Yaw = MathF.Atan2(-1f, 0f);
            var deployed = world.Deploy("p1", ItemCatalog.FloodlightTripod);
            Assert.That(deployed.Ok, Is.True, $"floodlight refused: {deployed.Reason}");
            player.Position = new Vector3(3f, 0f, -0.5f);

            for (int i = 0; i < 600 && world.Anomaly.State.StateId != "banked"; i++) world.Step(Dt);
            Assert.That(world.Anomaly.State.StateId, Is.EqualTo("banked"),
                "the lure must draw it through the wall onto the 40C rim");
            Assert.That(Movement.DistanceXZ(
                world.Anomaly.State.Position, new Vector3(-1f, 0f, -0.5f)),
                Is.GreaterThan(1.5f), "banked outside the contour, never inside it");

            // Kneel-adjacent work: step up to the banked mass and close the
            // case just south of it — the banked point sits near the north
            // wall band, and a tripod cannot stand inside a wall.
            var banked = world.Anomaly.State.Position;
            player.Position = new Vector3(banked.X, 0f, banked.Z - 1.2f);
            player.Yaw = 0f;
            var sealResult = world.Deploy("p1", ItemCatalog.ReinforcedTransitCase);
            Assert.That(sealResult.Ok, Is.True, $"case refused: {sealResult.Reason}");

            for (int i = 0; i < 200 && world.Anomaly.State.StateId != "contained"; i++) world.Step(Dt);
            Assert.That(world.Anomaly.State.StateId, Is.EqualTo("contained"),
                "custody: the case must close over the banked mass");
        }

        [Test]
        public void TheCarryOutLoopExtractsEveryone()
        {
            // Power on, freight door open, the storage crate carried out to
            // the dock and the operative extracted: the whole shift, walked.
            var world = new WorldState(Maps.PlantRoom);
            var player = world.AddPlayer("p1", "op");

            player.Position = new Vector3(6.5f, 0f, 3.5f);
            Assert.That(world.ToggleNearestCircuit("p1").Ok, Is.True);
            player.Position = new Vector3(7.5f, 0f, -3f);
            Assert.That(world.ToggleNearestDoor("p1").Reason, Is.EqualTo("opened"));

            player.Position = new Vector3(6f, 0f, 6.2f);
            Assert.That(world.Interact("p1").Reason, Is.EqualTo("grabbed"));

            WalkTo(world, player, new Vector3(10.5f, 0f, 6f));
            WalkTo(world, player, new Vector3(10.5f, 0f, 3f));
            WalkTo(world, player, new Vector3(10.5f, 0f, -0.5f));
            WalkTo(world, player, new Vector3(7.5f, 0f, -0.7f));
            WalkTo(world, player, new Vector3(7.5f, 0f, -4f));
            WalkTo(world, player, new Vector3(9.5f, 0f, -9.5f));

            Assert.That(world.Extract("p1").Ok, Is.True);
            Assert.That(world.MissionComplete, Is.True);

            foreach (var crate in world.Snapshot().Crates)
                Assert.That(crate.HeldBy, Is.Null, "the crate stays in the field (Phase G)");
        }
    }
}
