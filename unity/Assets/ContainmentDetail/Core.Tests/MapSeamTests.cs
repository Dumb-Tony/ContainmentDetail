using System.Collections.Generic;
using System.Numerics;
using ContainmentDetail.Core.Sim;
using NUnit.Framework;

namespace ContainmentDetail.Core.Tests
{
    /// <summary>
    /// The map seam (design-panel verdict, step 1): worlds seed from an
    /// injected MapDefinition, the default is the arena, and the arena is
    /// byte-identical to what every other test in this assembly stands on.
    /// </summary>
    [TestFixture]
    public class MapSeamTests
    {
        [Test]
        public void TheDefaultWorldIsStillTheArena()
        {
            // The weld the other tests stand on: parameterless construction
            // must produce EXACTLY the fixture they were written against.
            var world = new WorldState();
            Assert.That(world.Map.Id, Is.EqualTo("arena"));

            var snapshot = world.Snapshot();
            Assert.That(snapshot.Crates[0].Position, Is.EqualTo(new Vector3(3f, 0f, 2f)));
            Assert.That(snapshot.Crates[1].Position, Is.EqualTo(new Vector3(-4f, 0f, -3f)));
            Assert.That(snapshot.Crates[2].Position, Is.EqualTo(new Vector3(0f, 0f, 6f)));

            Assert.That(snapshot.Doors, Has.Count.EqualTo(1));
            Assert.That(snapshot.Doors[0].Id, Is.EqualTo(SimConfig.Door1Id));
            Assert.That(snapshot.Doors[0].Open, Is.False);
            Assert.That(snapshot.Circuits, Has.Count.EqualTo(1));
            Assert.That(snapshot.Circuits[0].On, Is.False);
            Assert.That(snapshot.Circuits[0].SwitchPosition,
                Is.EqualTo(new Vector3(SimConfig.Circuit1SwitchX, 0f, SimConfig.Circuit1SwitchZ)));

            Assert.That(world.Solids, Has.Count.EqualTo(1), "the arena has no static walls");
            Assert.That(world.Solids[0], Is.EqualTo(SimConfig.Door1Solid));

            var player = world.AddPlayer("p1", "op");
            Assert.That(player.Position, Is.EqualTo(Vector3.Zero), "arena spawn is the origin");

            // The static shim and the instance rule agree on the arena.
            var probe = new Vector3(SimConfig.ExtractionX, 0f, SimConfig.ExtractionZ);
            Assert.That(WorldState.InExtractionZone(probe), Is.True);
            Assert.That(world.Map.InExtractionZone(probe), Is.True);
        }

        [Test]
        public void AMapWallBlocksMovementAndSlidesLikeADoor()
        {
            // A hand-built one-wall map: the per-axis refusal contract the
            // door pinned, re-pinned on map statics. Wide enough that sixty
            // ticks of sliding never clears its east edge.
            var wall = Aabb.Centred(0f, 2f, 8f, 0.4f);
            var map = OneWallMap(wall);
            var world = new WorldState(map);
            var player = world.AddPlayer("p1", "op");

            int seq = 0;
            for (int i = 0; i < 60; i++)
            {
                world.SetInput("p1", new InputCommand(++seq, 0.5f, 0.866f, 0f));
                world.Step(SimConfig.TickSeconds);

                Assert.That(wall.OverlapsCircle(player.Position, SimConfig.PlayerRadius),
                    Is.False, $"stood inside the wall at tick {i}");
            }

            Assert.That(player.Position.X, Is.GreaterThan(2f),
                "the free axis must keep advancing — slide, never stick");
            Assert.That(player.Position.Z, Is.LessThan(2f), "walked through a map wall");
        }

        [Test]
        public void MapDoorsResolveFromTheMapNotSimConfig()
        {
            // A closed door whose id SimConfig has never heard of still
            // collides and toggles — the lookup is the map's, not the shim's.
            var doorSolid = Aabb.Centred(0f, 1.5f, 2f, 0.4f);
            var map = new MapDefinition
            {
                Id = "door-probe",
                Spawn = Vector3.Zero,
                ExtractionX = -9f, ExtractionZ = -9f, ExtractionRadius = 2.5f,
                AnomalySpawn = new Vector3(-9f, 0f, 9f),
                CratePositions = new[] { new Vector3(9f, 0f, 9f) },
                StaticSolids = System.Array.Empty<Aabb>(),
                Doors = new[]
                {
                    new MapDoor { Id = "door-unheard-of", Solid = doorSolid, CircuitId = "c1", InitiallyOpen = false },
                },
                Circuits = new[]
                {
                    new MapCircuit { Id = "c1", SwitchX = 0f, SwitchZ = 1f, InitiallyOn = true },
                },
            };

            Assert.That(SimConfig.DoorSolidFor("door-unheard-of"), Is.EqualTo(default(Aabb)),
                "setup: the shim must not know this door");

            var world = new WorldState(map);
            Assert.That(world.Solids, Contains.Item(doorSolid), "the closed door must collide");

            world.AddPlayer("p1", "op");
            var result = world.ToggleNearestDoor("p1");
            Assert.That(result.Ok, Is.True, $"toggle failed: {result.Reason}");
            Assert.That(world.Solids, Has.No.Member(doorSolid), "an open door still collided");
        }

        [Test]
        public void ADeployIntoAWallIsRefusedWithoutCostingTheItem()
        {
            // The panel's ride-along finding: nothing solid was ever a metre
            // in front of anyone until interior walls existed.
            var wall = Aabb.Centred(0f, 1f, 4f, 0.4f);
            var world = new WorldState(OneWallMap(wall));
            world.AddPlayer("p1", "op");
            world.GiveItem("p1", Items.ItemCatalog.MotionSensor);

            // Facing north: the deploy point (0, 1) is inside the wall band.
            var result = world.Deploy("p1", Items.ItemCatalog.MotionSensor);
            Assert.That(result.Reason, Is.EqualTo("blocked"));
            Assert.That(world.Deployed, Is.Empty);
            Assert.That(world.PlayerFor("p1").Inventory.Contains(Items.ItemCatalog.MotionSensor),
                Is.True, "a refusal must never cost equipment");
        }

        [Test]
        public void InteriorWallsStopPlayersButNeverTheAnomaly()
        {
            // The wall-passing ruling as executable law: at the same wall, a
            // player is refused and the hunting draught crosses. Fence-only
            // containment is load-bearing — doors route people.
            var wall = Aabb.Centred(0f, 2f, 8f, 0.4f);
            var map = OneWallMap(wall);
            var world = new WorldState(map);

            world.LoadAnomaly(new ContainmentDetail.Core.Anomaly.AnomalyDefinition
            {
                Id = "wisp", ContentRevision = "test", GradientBlockC = 40f,
                States = new List<ContainmentDetail.Core.Anomaly.AnomalyStateDef>
                {
                    new ContainmentDetail.Core.Anomaly.AnomalyStateDef
                    {
                        Id = "drawn",
                        Kind = ContainmentDetail.Core.Anomaly.AnomalyStateKind.Hunting,
                        SpeedMps = 2f,
                    },
                },
                Triggers = new List<ContainmentDetail.Core.Anomaly.AnomalyTriggerDef>(),
            });

            // The player pushes north into the wall; the anomaly hunts the
            // player southward from beyond it.
            var player = world.AddPlayer("p1", "op");
            int seq = 0;
            for (int i = 0; i < 150; i++)
            {
                world.SetInput("p1", new InputCommand(++seq, 0f, 1f, 0f));
                world.Step(SimConfig.TickSeconds);
            }

            Assert.That(player.Position.Z, Is.LessThan(2f), "the wall must stop the player");
            Assert.That(world.Anomaly.State.Position.Z, Is.LessThan(1.8f),
                "the draught must have crossed the wall band hunting its prey");
        }

        [Test]
        public void AReleasedCrateIsNeverPostedThroughAWall()
        {
            // The carried offset (0.9m) is deeper than a wall band plus a
            // player radius, so a carrier pressed against sealed geometry
            // could deposit the mission object on the far side. It must land
            // at the carrier's feet instead.
            var world = new WorldState();
            var player = world.AddPlayer("p1", "op");

            player.Position = new System.Numerics.Vector3(3f, 0f, 1.5f);
            Assert.That(world.Interact("p1").Reason, Is.EqualTo("grabbed"), "setup");

            // Pressed against the closed arena door, facing it: the held
            // crate rides past the band.
            player.Position = new System.Numerics.Vector3(8.5f, 0f, 7.45f);
            player.Yaw = 0f;
            world.Step(SimConfig.TickSeconds);

            Assert.That(world.Interact("p1").Reason, Is.EqualTo("released"));
            var crate = world.Snapshot().Crates[0];
            Assert.That(crate.Position.Z, Is.LessThan(7.8f),
                "the crate was posted through the closed door");
            Assert.That(SimConfig.Door1Solid.OverlapsCircle(crate.Position, 0.2f), Is.False,
                "the crate came to rest inside the door band");
        }

        static MapDefinition OneWallMap(Aabb wall) => new MapDefinition
        {
            Id = "one-wall",
            Spawn = Vector3.Zero,
            ExtractionX = -9f, ExtractionZ = -9f, ExtractionRadius = 2.5f,
            AnomalySpawn = new Vector3(0f, 0f, 9f),
            CratePositions = new[] { new Vector3(9f, 0f, 9f) },
            StaticSolids = new[] { wall },
            Doors = System.Array.Empty<MapDoor>(),
            Circuits = System.Array.Empty<MapCircuit>(),
        };
    }
}
