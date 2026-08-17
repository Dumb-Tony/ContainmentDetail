using System;
using System.Collections.Generic;
using System.Numerics;
using ContainmentDetail.Core.Sim;
using Newtonsoft.Json.Linq;

namespace ContainmentDetail.Runtime.Content
{
    /// <summary>
    /// Parses `content/maps/*.json` into Core map definitions — the
    /// EquipmentContent pattern applied to geometry. Core never learns JSON
    /// exists; everything that can be wrong with the file is wrong HERE,
    /// loudly, and then <see cref="MapValidator"/> demands the same rules of
    /// the parsed map that the compiled maps were built on — including the
    /// flood-fill: a mission you cannot finish is refused before it becomes
    /// anyone's mission.
    ///
    /// Coordinates are XZ pairs ([x, z]); solids are [minX, minZ, maxX,
    /// maxZ]. Y does not exist in authored map data because it does not
    /// exist in the simulation's floor plan.
    /// </summary>
    public static class MapContent
    {
        public static MapDefinition Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new ArgumentException("map content is empty");

            var root = JObject.Parse(json);

            string id = root["id"]?.Value<string>();
            if (string.IsNullOrWhiteSpace(id))
                throw new ArgumentException("map content has no id");

            if (root["contentRevision"]?.Value<string>() is not { Length: > 0 })
                throw new ArgumentException($"map '{id}' has no contentRevision");

            var spawn = Pair(root["spawn"], id, "spawn");

            var extraction = root["extraction"] as JObject
                ?? throw new ArgumentException($"map '{id}' has no extraction");
            float extractionX = Number(extraction["x"], id, "extraction.x");
            float extractionZ = Number(extraction["z"], id, "extraction.z");
            float extractionRadius = Number(extraction["radius"], id, "extraction.radius");
            if (extractionRadius <= 0f)
                throw new ArgumentException($"map '{id}' extraction radius must be positive");

            var anomalySpawn = Pair(root["anomalySpawn"], id, "anomalySpawn");

            var crates = new List<Vector3>();
            foreach (var token in root["crates"] as JArray ?? new JArray())
                crates.Add(Pair(token, id, "crate"));

            var statics = new List<Aabb>();
            foreach (var token in root["statics"] as JArray ?? new JArray())
                statics.Add(Box(token, id, "static"));

            var doors = new List<MapDoor>();
            foreach (var token in root["doors"] as JArray ?? new JArray())
            {
                string doorId = token["id"]?.Value<string>();
                if (string.IsNullOrWhiteSpace(doorId))
                    throw new ArgumentException($"map '{id}' has a door with no id");
                string circuitId = token["circuitId"]?.Value<string>();
                if (string.IsNullOrWhiteSpace(circuitId))
                    throw new ArgumentException($"map '{id}' door '{doorId}' has no circuitId");

                doors.Add(new MapDoor
                {
                    Id = doorId,
                    Solid = Box(token["aabb"], id, $"door '{doorId}'"),
                    CircuitId = circuitId,
                    InitiallyOpen = token["initiallyOpen"]?.Value<bool>() ?? false,
                });
            }

            var circuits = new List<MapCircuit>();
            foreach (var token in root["circuits"] as JArray ?? new JArray())
            {
                string circuitId = token["id"]?.Value<string>();
                if (string.IsNullOrWhiteSpace(circuitId))
                    throw new ArgumentException($"map '{id}' has a circuit with no id");

                var at = Pair(token["switch"], id, $"circuit '{circuitId}' switch");
                circuits.Add(new MapCircuit
                {
                    Id = circuitId,
                    SwitchX = at.X,
                    SwitchZ = at.Z,
                    InitiallyOn = token["initiallyOn"]?.Value<bool>() ?? false,
                });
            }

            return new MapDefinition
            {
                Id = id,
                Spawn = spawn,
                ExtractionX = extractionX,
                ExtractionZ = extractionZ,
                ExtractionRadius = extractionRadius,
                AnomalySpawn = anomalySpawn,
                CratePositions = crates.ToArray(),
                StaticSolids = statics.ToArray(),
                Doors = doors.ToArray(),
                Circuits = circuits.ToArray(),
            };
        }

        /// <summary>
        /// Parses, validates, and registers. The validator's violations are
        /// the refusal — a map that parses but cannot be finished is just a
        /// better-formatted way to be wrong.
        /// </summary>
        public static MapDefinition Apply(string json)
        {
            var map = Parse(json);

            var violations = MapValidator.Validate(map);
            if (violations.Count > 0)
                throw new ArgumentException(
                    $"map '{map.Id}' refused: {string.Join("; ", violations)}");

            Maps.Register(map);
            return map;
        }

        static Vector3 Pair(JToken token, string mapId, string field)
        {
            if (token is not JArray array || array.Count != 2)
                throw new ArgumentException($"map '{mapId}' {field} must be an [x, z] pair");
            float x = Number(array[0], mapId, field);
            float z = Number(array[1], mapId, field);
            return new Vector3(x, 0f, z);
        }

        static Aabb Box(JToken token, string mapId, string field)
        {
            if (token is not JArray array || array.Count != 4)
                throw new ArgumentException(
                    $"map '{mapId}' {field} must be [minX, minZ, maxX, maxZ]");
            return new Aabb(
                Number(array[0], mapId, field),
                Number(array[1], mapId, field),
                Number(array[2], mapId, field),
                Number(array[3], mapId, field));
        }

        static float Number(JToken token, string mapId, string field)
        {
            float value = token?.Value<float>()
                ?? throw new ArgumentException($"map '{mapId}' {field} is missing a number");
            if (float.IsNaN(value) || float.IsInfinity(value))
                throw new ArgumentException($"map '{mapId}' {field} is not finite");
            return value;
        }
    }
}
