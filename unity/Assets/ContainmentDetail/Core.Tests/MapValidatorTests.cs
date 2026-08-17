using System;
using System.Numerics;
using ContainmentDetail.Core.Sim;
using NUnit.Framework;

namespace ContainmentDetail.Core.Tests
{
    /// <summary>
    /// The gate every map passes before it may become anyone's mission —
    /// including the flood-fill: a well-formed file describing an
    /// unfinishable site is just a better-formatted way to be wrong. The
    /// compiled maps must pass their own gate, and the registry must refuse
    /// content shadowing the compiled ids.
    /// </summary>
    [TestFixture]
    public class MapValidatorTests
    {
        [TearDown]
        public void TearDown() => Maps.ResetToBuiltIns();

        static MapDefinition Minimal() => new MapDefinition
        {
            Id = "test-map",
            Spawn = Vector3.Zero,
            ExtractionX = 9f,
            ExtractionZ = 9f,
            ExtractionRadius = 2f,
            AnomalySpawn = new Vector3(-10f, 0f, -10f),
            CratePositions = Array.Empty<Vector3>(),
            StaticSolids = Array.Empty<Aabb>(),
            Doors = Array.Empty<MapDoor>(),
            Circuits = Array.Empty<MapCircuit>(),
        };

        [Test]
        public void TheCompiledMapsPassTheirOwnGate()
        {
            Assert.That(MapValidator.Validate(Maps.Arena), Is.Empty,
                "the arena fixture must satisfy the rules it seeded");
            Assert.That(MapValidator.Validate(Maps.PlantRoom), Is.Empty,
                "the plant room must satisfy the rules it taught");
        }

        [Test]
        public void AnExtractionRingOutsideTheClampIsRefused()
        {
            var map = Minimal();
            map.ExtractionX = 10.5f;   // 10.5 + 2.0 = 12.5 > 11.65
            Assert.That(MapValidator.Validate(map),
                Has.Some.Contains("extraction disc"),
                "the plant-room lesson, codified: the disc sits fully inside the clamp");
        }

        [Test]
        public void AnInvertedSolidIsRefused()
        {
            var map = Minimal();
            map.StaticSolids = new[] { new Aabb(3f, 3f, 1f, 5f) };
            Assert.That(MapValidator.Validate(map), Has.Some.Contains("inverted"));
        }

        [Test]
        public void AnUnfinishableSiteIsRefused()
        {
            // A box of walls around the spawn: everything parses, nothing
            // can ever reach the ring. The flood-fill is the refusal.
            var map = Minimal();
            map.StaticSolids = new[]
            {
                new Aabb(-2f, -2f, 2f, -1.6f),
                new Aabb(-2f, 1.6f, 2f, 2f),
                new Aabb(-2f, -2f, -1.6f, 2f),
                new Aabb(1.6f, -2f, 2f, 2f),
            };
            Assert.That(MapValidator.Validate(map),
                Has.Some.Contains("not reachable"),
                "a mission you cannot finish is refused before it becomes anyone's mission");
        }

        [Test]
        public void ADoorNeedsItsCircuit()
        {
            var map = Minimal();
            map.Doors = new[]
            {
                new MapDoor
                {
                    Id = "door-x",
                    Solid = new Aabb(4f, 4f, 5f, 4.4f),
                    CircuitId = "circuit-ghost",
                    InitiallyOpen = false,
                },
            };
            Assert.That(MapValidator.Validate(map), Has.Some.Contains("circuit-ghost"));
        }

        [Test]
        public void ASwitchInsideAWallIsRefused()
        {
            var map = Minimal();
            map.StaticSolids = new[] { new Aabb(4f, 4f, 6f, 6f) };
            map.Circuits = new[]
            {
                new MapCircuit { Id = "circuit-x", SwitchX = 5f, SwitchZ = 5f, InitiallyOn = false },
            };
            Assert.That(MapValidator.Validate(map), Has.Some.Contains("inside geometry"));
        }

        [Test]
        public void AnUnreachableSwitchIsRefused()
        {
            // The switch lives in a sealed vault with no door at all: even
            // doors-open flood cannot stand at it — dead content, refused.
            var map = Minimal();
            map.StaticSolids = new[]
            {
                new Aabb(4f, 4f, 8f, 4.4f),
                new Aabb(4f, 7.6f, 8f, 8f),
                new Aabb(4f, 4f, 4.4f, 8f),
                new Aabb(7.6f, 4f, 8f, 8f),
            };
            map.Circuits = new[]
            {
                new MapCircuit { Id = "circuit-vault", SwitchX = 6f, SwitchZ = 6f, InitiallyOn = false },
            };
            Assert.That(MapValidator.Validate(map), Has.Some.Contains("unreachable"));
        }

        [Test]
        public void TheRegistryRefusesContentShadowingCompiledIds()
        {
            var impostor = Minimal();
            impostor.Id = "plant-room-b1";
            Assert.Throws<InvalidOperationException>(() => Maps.Register(impostor),
                "a JSON quietly shadowing a compiled map would put determinism " +
                "at the mercy of a file nobody versions against the binary");
        }

        [Test]
        public void ContentMapsRegisterResolveAndReset()
        {
            var map = Minimal();
            Maps.Register(map);
            Assert.That(Maps.ById("test-map"), Is.SameAs(map));

            // Re-registering a content id replaces (authoring reload).
            var revised = Minimal();
            Maps.Register(revised);
            Assert.That(Maps.ById("test-map"), Is.SameAs(revised));

            Maps.ResetToBuiltIns();
            Assert.That(Maps.ById("test-map"), Is.Null,
                "reset drops content and keeps the compiled maps");
            Assert.That(Maps.ById("plant-room-b1"), Is.Not.Null);
        }
    }
}
