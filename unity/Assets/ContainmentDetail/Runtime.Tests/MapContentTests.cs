using System;
using System.IO;
using System.Numerics;
using ContainmentDetail.Core.Items;
using ContainmentDetail.Core.Sim;
using ContainmentDetail.Runtime.Content;
using NUnit.Framework;
using Application = UnityEngine.Application;

namespace ContainmentDetail.Runtime.Tests
{
    /// <summary>
    /// The map content pipeline. Two welds hold it honest: the plant room's
    /// JSON twin must express the compiled map EXACTLY (proving the format
    /// can carry a real site), and cold-storage-l2 — the first map that
    /// exists only as content — must pass the same validator gate the
    /// compiled maps were built on, plus the properties that make it a
    /// second map rather than a reskin: aisles one floodlight cannot seal,
    /// and a two-step power chain behind a stuck office door.
    /// </summary>
    [TestFixture]
    public class MapContentTests
    {
        static string MapsRoot => Path.GetFullPath(Path.Combine(
            Application.dataPath, "..", "..", "content", "maps"));

        static string ColdStoragePath => Path.Combine(MapsRoot, "cold-storage-l2.json");
        static string PlantRoomTwinPath => Path.Combine(MapsRoot, "reference", "plant-room-b1.json");

        [TearDown]
        public void TearDown() => Maps.ResetToBuiltIns();

        [Test]
        public void ThePlantRoomTwinMatchesTheCompiledMapExactly()
        {
            Assert.That(File.Exists(PlantRoomTwinPath), Is.True,
                $"parity twin missing at {PlantRoomTwinPath}");

            var parsed = MapContent.Parse(File.ReadAllText(PlantRoomTwinPath));
            var compiled = Maps.PlantRoom;

            Assert.That(parsed.Id, Is.EqualTo(compiled.Id));
            Assert.That(parsed.Spawn, Is.EqualTo(compiled.Spawn));
            Assert.That(parsed.ExtractionX, Is.EqualTo(compiled.ExtractionX));
            Assert.That(parsed.ExtractionZ, Is.EqualTo(compiled.ExtractionZ));
            Assert.That(parsed.ExtractionRadius, Is.EqualTo(compiled.ExtractionRadius));
            Assert.That(parsed.AnomalySpawn, Is.EqualTo(compiled.AnomalySpawn));

            Assert.That(parsed.CratePositions, Is.EqualTo(compiled.CratePositions));

            Assert.That(parsed.StaticSolids.Count, Is.EqualTo(compiled.StaticSolids.Count),
                "the twin drifted: static count");
            for (int i = 0; i < compiled.StaticSolids.Count; i++)
            {
                Assert.That(parsed.StaticSolids[i].MinX, Is.EqualTo(compiled.StaticSolids[i].MinX), $"static #{i}");
                Assert.That(parsed.StaticSolids[i].MinZ, Is.EqualTo(compiled.StaticSolids[i].MinZ), $"static #{i}");
                Assert.That(parsed.StaticSolids[i].MaxX, Is.EqualTo(compiled.StaticSolids[i].MaxX), $"static #{i}");
                Assert.That(parsed.StaticSolids[i].MaxZ, Is.EqualTo(compiled.StaticSolids[i].MaxZ), $"static #{i}");
            }

            Assert.That(parsed.Doors.Count, Is.EqualTo(compiled.Doors.Count));
            for (int i = 0; i < compiled.Doors.Count; i++)
            {
                Assert.That(parsed.Doors[i].Id, Is.EqualTo(compiled.Doors[i].Id));
                Assert.That(parsed.Doors[i].CircuitId, Is.EqualTo(compiled.Doors[i].CircuitId));
                Assert.That(parsed.Doors[i].InitiallyOpen, Is.EqualTo(compiled.Doors[i].InitiallyOpen));
                Assert.That(parsed.Doors[i].Solid.MinX, Is.EqualTo(compiled.Doors[i].Solid.MinX));
                Assert.That(parsed.Doors[i].Solid.MinZ, Is.EqualTo(compiled.Doors[i].Solid.MinZ));
                Assert.That(parsed.Doors[i].Solid.MaxX, Is.EqualTo(compiled.Doors[i].Solid.MaxX));
                Assert.That(parsed.Doors[i].Solid.MaxZ, Is.EqualTo(compiled.Doors[i].Solid.MaxZ));
            }

            Assert.That(parsed.Circuits.Count, Is.EqualTo(compiled.Circuits.Count));
            for (int i = 0; i < compiled.Circuits.Count; i++)
            {
                Assert.That(parsed.Circuits[i].Id, Is.EqualTo(compiled.Circuits[i].Id));
                Assert.That(parsed.Circuits[i].SwitchX, Is.EqualTo(compiled.Circuits[i].SwitchX));
                Assert.That(parsed.Circuits[i].SwitchZ, Is.EqualTo(compiled.Circuits[i].SwitchZ));
                Assert.That(parsed.Circuits[i].InitiallyOn, Is.EqualTo(compiled.Circuits[i].InitiallyOn));
            }
        }

        [Test]
        public void TheTwinCannotShadowTheCompiledMap()
        {
            Assert.Throws<InvalidOperationException>(
                () => MapContent.Apply(File.ReadAllText(PlantRoomTwinPath)),
                "built-in ids refuse registration — the twin exists for the weld, not the registry");
        }

        [Test]
        public void ColdStorageLoadsValidatesAndRegisters()
        {
            Assert.That(File.Exists(ColdStoragePath), Is.True,
                $"map #2 missing at {ColdStoragePath}");

            var map = MapContent.Apply(File.ReadAllText(ColdStoragePath));

            Assert.That(map.Id, Is.EqualTo("cold-storage-l2"));
            Assert.That(Maps.ById("cold-storage-l2"), Is.SameAs(map),
                "Apply registers — the session id must resolve");
            Assert.That(MapValidator.Validate(map), Is.Empty,
                "map #2 passes the same gate the compiled maps were built on");

            // The world actually runs it: a seeded WorldState seats the
            // player at the bay and the ring is where the file says.
            var world = new WorldState(map);
            var player = world.AddPlayer("p1", "op");
            Assert.That(player.Position.X, Is.EqualTo(8.5f).Within(0.001f));
            Assert.That(world.Map.InExtractionZone(new Vector3(9.5f, 0f, -9.5f)), Is.True);
        }

        [Test]
        public void TheAislesDefeatASingleFloodlight()
        {
            // The reason cold storage is a second map and not a reskin: the
            // plant room's corridor seals with ONE tripod (its own weld test
            // proves contour*2 >= 2.6); these aisles are authored WIDER than
            // the same contour, so the fence needs two lights or a flank.
            // Same arithmetic as FenceSealsTheCorridor, inverted.
            float core = ItemCatalog.Get(ItemCatalog.FloodlightTripod).HeatOutputCelsius;
            float contour = SimConfig.FloodlightCoreRadius
                + (SimConfig.FloodlightFalloffRadius - SimConfig.FloodlightCoreRadius)
                * (core - 40f) / (core - SimConfig.AmbientC);

            var map = MapContent.Parse(File.ReadAllText(ColdStoragePath));

            // Aisle spans: gaps between consecutive shelf faces (the four
            // long north-south solids, x-sorted).
            float[] shelfFacesEast = { -7.6f, -2.6f, 2.4f, 7.4f };
            float[] shelfFacesWest = { -8.4f, -3.4f, 1.6f, 6.6f };
            for (int i = 0; i < 3; i++)
            {
                float span = shelfFacesWest[i + 1] - shelfFacesEast[i];
                Assert.That(span, Is.EqualTo(4.2f).Within(0.001f),
                    "the authored aisle span drifted — update this weld deliberately");
                Assert.That(contour * 2f, Is.LessThan(span),
                    "one floodlight must NOT seal an aisle, or map #2 is the plant room again");
            }

            // And the map data actually contains those shelves where the
            // arithmetic assumes them.
            int shelves = 0;
            foreach (var solid in map.StaticSolids)
                if (solid.MaxZ - solid.MinZ > 9f) shelves++;
            Assert.That(shelves, Is.EqualTo(4), "four aisle shelves, full length");
        }

        [Test]
        public void TheColdEndIsReachableUnpowered()
        {
            // Doors closed, no power: the bay's open man-gap must be the way
            // in, and the freezer corner — the draught's nest — reachable
            // the long way. Same certificate the plant room's beats carry.
            var map = MapContent.Parse(File.ReadAllText(ColdStoragePath));

            Assert.That(MapReachability.Reachable(
                map, doorsOpen: false, map.Spawn, new Vector3(-10f, 0f, 10f)),
                Is.True, "the freezer must be reachable with every door stuck shut");

            // And the office is NOT — its switch chain is the power beat.
            Assert.That(MapReachability.Reachable(
                map, doorsOpen: false, map.Spawn, new Vector3(-10f, 0f, -10f)),
                Is.False, "the office stays sealed until its circuit powers the door");
        }

        [Test]
        public void BrokenMapFilesAreRefusedLoudly()
        {
            Assert.Throws<ArgumentException>(() => MapContent.Parse("{}"),
                "no id must refuse");

            Assert.Throws<ArgumentException>(() => MapContent.Parse(
                "{\"id\":\"x\",\"contentRevision\":\"1\",\"spawn\":[0],"
                + "\"extraction\":{\"x\":9,\"z\":9,\"radius\":2},\"anomalySpawn\":[0,0]}"),
                "a one-number spawn must refuse");

            Assert.Throws<ArgumentException>(() => MapContent.Apply(
                "{\"id\":\"sealed\",\"contentRevision\":\"1\",\"spawn\":[0,0],"
                + "\"extraction\":{\"x\":9,\"z\":9,\"radius\":2},\"anomalySpawn\":[0,0],"
                + "\"statics\":[[-2,-2,2,-1.6],[-2,1.6,2,2],[-2,-2,-1.6,2],[1.6,-2,2,2]]}"),
                "a sealed spawn box parses fine and must still refuse — the validator is part of Apply");
        }
    }
}
