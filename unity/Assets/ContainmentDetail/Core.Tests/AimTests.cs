using System;
using System.Numerics;
using ContainmentDetail.Core.Items;
using ContainmentDetail.Core.Sim;
using NUnit.Framework;

namespace ContainmentDetail.Core.Tests
{
    /// <summary>
    /// Facing-aware verb targeting (the first-person slice's deferred
    /// promise): among candidates in reach, the faced one wins; facing
    /// nothing falls back to nearest; facing never extends reach. Resolved
    /// from the server's own yaw — the client aims by sending the yaw it
    /// always has, and never names a target.
    /// </summary>
    [TestFixture]
    public class AimTests
    {
        const float Dt = SimConfig.TickSeconds;
        const float North = 0f;
        static readonly float East = MathF.PI / 2f;
        static readonly float West = -MathF.PI / 2f;
        int _seq;

        [SetUp]
        public void SetUp() => _seq = 0;

        /// <summary>
        /// Everything in pairs around the spawn: the FARTHER of each pair
        /// due north, the NEARER due east — so nearest-wins and faced-wins
        /// give different answers, which is the whole point.
        /// </summary>
        static MapDefinition Pairs() => new MapDefinition
        {
            Id = "aim-fixture",
            Spawn = Vector3.Zero,
            ExtractionX = 10f,
            ExtractionZ = 10f,
            ExtractionRadius = 1f,
            AnomalySpawn = new Vector3(11f, 0f, 11f),
            CratePositions = new[]
            {
                new Vector3(0f, 0f, 1.5f),   // crate-1: north, farther
                new Vector3(0.9f, 0f, 0f),   // crate-2: east, nearer
                new Vector3(0f, 0f, -3f),    // crate-3: south, OUT of reach
            },
            StaticSolids = Array.Empty<Aabb>(),
            // No doors here: a closed door is a SOLID, and this fixture's
            // walks and deploys need clear floor. Doors get their own map.
            Doors = Array.Empty<MapDoor>(),
            Circuits = new[]
            {
                new MapCircuit { Id = "circuit-a", SwitchX = 0f, SwitchZ = 1.5f, InitiallyOn = true },
                new MapCircuit { Id = "circuit-b", SwitchX = 0.9f, SwitchZ = 0f, InitiallyOn = true },
            },
        };

        /// <summary>Two powered doors: the farther due north, the nearer due east.</summary>
        static MapDefinition DoorPair() => new MapDefinition
        {
            Id = "aim-doors",
            Spawn = Vector3.Zero,
            ExtractionX = 10f,
            ExtractionZ = 10f,
            ExtractionRadius = 1f,
            AnomalySpawn = new Vector3(11f, 0f, 11f),
            CratePositions = Array.Empty<Vector3>(),
            StaticSolids = Array.Empty<Aabb>(),
            Doors = new[]
            {
                new MapDoor
                {
                    Id = "door-north",
                    Solid = new Aabb(-0.5f, 1.4f, 0.5f, 1.6f),
                    CircuitId = "circuit-a",
                    InitiallyOpen = false,
                },
                new MapDoor
                {
                    Id = "door-east",
                    Solid = new Aabb(0.7f, -0.5f, 0.9f, 0.5f),
                    CircuitId = "circuit-a",
                    InitiallyOpen = false,
                },
            },
            Circuits = new[]
            {
                new MapCircuit { Id = "circuit-a", SwitchX = 5f, SwitchZ = 5f, InitiallyOn = true },
            },
        };

        WorldState WorldFacing(float yaw, out PlayerState player)
        {
            var world = new WorldState(Pairs());
            player = world.AddPlayer("p1", "op");
            Face(world, "p1", yaw);
            return world;
        }

        void Face(WorldState world, string id, float yaw)
        {
            world.SetInput(id, new InputCommand(++_seq, 0f, 0f, yaw));
            world.Step(Dt);
        }

        void Walk(WorldState world, string id, float yaw, int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                world.SetInput(id, new InputCommand(
                    ++_seq, MathF.Sin(yaw), MathF.Cos(yaw), yaw));
                world.Step(Dt);
            }
        }

        // ------------------------------------------------------------------ //

        [Test]
        public void TheFacedCrateBeatsTheNearerOneBehind()
        {
            var world = WorldFacing(North, out var player);

            var result = world.Interact("p1");

            Assert.That(result.Ok, Is.True, result.Reason);
            Assert.That(player.Carrying, Is.EqualTo("crate-1"),
                "facing the far crate must grab the far crate — the near one is off-cone");
        }

        [Test]
        public void FacingNeitherFallsBackToNearest()
        {
            var world = WorldFacing(West, out var player);

            var result = world.Interact("p1");

            Assert.That(result.Ok, Is.True, result.Reason);
            Assert.That(player.Carrying, Is.EqualTo("crate-2"),
                "with nothing in the cone, nearest-in-reach still works — " +
                "facing narrows choice, it never locks you out");
        }

        [Test]
        public void FacingNeverExtendsReach()
        {
            // Due south: crate-3 is dead ahead at 3m, and the in-reach pair
            // sit at 90° and 180° off the cone. Facing a thing beyond reach
            // must not grab it, and must not be reported as "no crate".
            var world = WorldFacing(MathF.PI, out var player);

            var result = world.Interact("p1");

            Assert.That(result.Ok, Is.True,
                "the fallback still finds the in-reach crates");
            Assert.That(player.Carrying, Is.EqualTo("crate-2"),
                "crate-3 is faced but out of reach; nearest-in-reach wins");
        }

        [Test]
        public void NothingInReachIsOutOfRangeHoweverHardYouStare()
        {
            var world = new WorldState(new MapDefinition
            {
                Id = "far-crate",
                Spawn = Vector3.Zero,
                ExtractionX = 10f,
                ExtractionZ = 10f,
                ExtractionRadius = 1f,
                AnomalySpawn = new Vector3(11f, 0f, 11f),
                CratePositions = new[] { new Vector3(0f, 0f, 2.5f) },
                StaticSolids = Array.Empty<Aabb>(),
                Doors = Array.Empty<MapDoor>(),
                Circuits = Array.Empty<MapCircuit>(),
            });
            world.AddPlayer("p1", "op");
            Face(world, "p1", North);

            var result = world.Interact("p1");

            Assert.That(result.Ok, Is.False);
            Assert.That(result.Reason, Is.EqualTo("out of range"),
                "a faced crate beyond reach refuses exactly as before");
        }

        [Test]
        public void TheFacedDoorBeatsTheNearerDoorBehind()
        {
            var world = new WorldState(DoorPair());
            world.AddPlayer("p1", "op");
            Face(world, "p1", North);

            var result = world.ToggleNearestDoor("p1");
            Assert.That(result.Ok, Is.True, result.Reason);

            bool northOpen = false, eastOpen = false;
            foreach (var door in world.Snapshot().Doors)
            {
                if (door.Id == "door-north") northOpen = door.Open;
                if (door.Id == "door-east") eastOpen = door.Open;
            }
            Assert.That(northOpen, Is.True, "the faced door must be the one toggled");
            Assert.That(eastOpen, Is.False, "the nearer, unfaced door must not move");
        }

        [Test]
        public void TheFacedSwitchBeatsTheNearerSwitchBehind()
        {
            var world = WorldFacing(North, out _);

            var result = world.ToggleNearestCircuit("p1");
            Assert.That(result.Ok, Is.True, result.Reason);

            bool aOn = true, bOn = true;
            foreach (var circuit in world.Snapshot().Circuits)
            {
                if (circuit.Id == "circuit-a") aOn = circuit.On;
                if (circuit.Id == "circuit-b") bOn = circuit.On;
            }
            Assert.That(aOn, Is.False, "the faced switch (north, farther) must be the one thrown");
            Assert.That(bOn, Is.True, "the nearer, unfaced switch must be untouched");
        }

        [Test]
        public void RetrieveFavorsTheFacedDeployment()
        {
            var world = WorldFacing(North, out _);
            world.GiveItem("p1", ItemCatalog.MotionSensor);
            world.GiveItem("p1", ItemCatalog.RemoteCamera);

            // Deploy places one metre ahead of facing: north first, then
            // east. Then STEP BACK south so the east item is strictly
            // nearer — the review caught the equal-distance version passing
            // on the tie-break alone, proving nothing about the cone.
            Assert.That(world.Deploy("p1", ItemCatalog.MotionSensor).Ok, Is.True);
            Face(world, "p1", East);
            Assert.That(world.Deploy("p1", ItemCatalog.RemoteCamera).Ok, Is.True);
            Walk(world, "p1", MathF.PI, 3);

            Face(world, "p1", North);
            var faced = world.NearestDeployed("p1");
            Assert.That(faced, Is.Not.Null);
            Assert.That(faced.DefinitionId, Is.EqualTo(ItemCatalog.MotionSensor),
                "the faced-but-farther deployment beats the nearer one off-cone");
        }

        [Test]
        public void AimPickBreaksExactTiesByOrdinalIdNeverOfferOrder()
        {
            // Three of the five scans feed AimPick from Dictionary
            // enumeration, whose order is removal-history dependent — the
            // determinism rule says no resolution may ride on it. Offered
            // worst-order on purpose: the higher ordinal arrives first.
            var pick = AimPick<string>.WithinReach();
            pick.Offer("second", "deployed-2", 1.0f, true);
            pick.Offer("first", "deployed-1", 1.0f, true);
            Assert.That(pick.Best, Is.EqualTo("first"),
                "an exact in-cone tie must resolve by ordinal id, not offer order");

            var fallback = AimPick<string>.WithinReach();
            fallback.Offer("second", "crate-2", 1.2f, false);
            fallback.Offer("first", "crate-1", 1.2f, false);
            Assert.That(fallback.Best, Is.EqualTo("first"),
                "the fallback tier obeys the same tie law");

            // And the tie law never outranks distance.
            var nearer = AimPick<string>.WithinReach();
            nearer.Offer("far-but-low-id", "a-1", 1.5f, true);
            nearer.Offer("near-but-high-id", "z-9", 0.5f, true);
            Assert.That(nearer.Best, Is.EqualTo("near-but-high-id"));
        }

        [Test]
        public void TheMedicKneelsTowardTheFacedCasualty()
        {
            var world = new WorldState(Pairs());
            world.AddPlayer("p1", "medic");
            world.AddPlayer("p2", "north");
            world.AddPlayer("p3", "east");

            // p2 walks 1.26m north; p3 walks 0.84m east — the east body is
            // nearer. Both get an unstabilized condition.
            Walk(world, "p2", North, 9);
            Walk(world, "p3", East, 6);
            foreach (var id in new[] { "p2", "p3" })
            {
                var casualty = world.PlayerFor(id);
                casualty.Conditions.Add(new ConditionState
                {
                    Kind = ConditionKind.Exposure,
                    Severity = ConditionSeverity.Serious,
                    Stabilized = false,
                });
            }

            Face(world, "p1", North);
            Assert.That(world.NearestTreatablePlayer("p1"), Is.EqualTo("p2"),
                "with two hurt bodies in reach, the medic kneels to the faced one");

            Face(world, "p1", West);
            Assert.That(world.NearestTreatablePlayer("p1"), Is.EqualTo("p3"),
                "facing neither falls back to the nearest casualty");
        }
    }
}
