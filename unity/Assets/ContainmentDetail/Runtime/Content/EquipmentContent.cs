using System;
using System.Collections.Generic;
using ContainmentDetail.Core.Items;
using Newtonsoft.Json.Linq;

namespace ContainmentDetail.Runtime.Content
{
    /// <summary>
    /// Parses `content/equipment/items.json` into Core item definitions.
    ///
    /// This lives in Runtime rather than Core on purpose: Core must stay free
    /// of any JSON library so its tests run without one. Core's catalog
    /// receives already-validated data through
    /// <see cref="ItemCatalog.ReplaceAll"/>; everything that can be wrong with
    /// the file is wrong *here*, loudly, before it gets near the simulation.
    ///
    /// Every failure is a thrown exception rather than a skipped item. GDD 20.8
    /// step 2 validates references and ranges in authored data — this is that
    /// gate at load, and a roster that silently loaded four of six items would
    /// be worse than one that refused to load.
    /// </summary>
    public static class EquipmentContent
    {
        public static IReadOnlyList<ItemDefinition> Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new ArgumentException("equipment content is empty");

            var root = JObject.Parse(json);

            if (root["contentRevision"]?.Value<string>() is not { Length: > 0 })
                throw new ArgumentException("equipment content has no contentRevision");

            if (root["items"] is not JArray items || items.Count == 0)
                throw new ArgumentException("equipment content has no items");

            var seen = new HashSet<string>();
            var definitions = new List<ItemDefinition>(items.Count);

            foreach (var token in items)
            {
                string id = ContentParsing.RequireId(token["id"]?.Value<string>(), "item");

                if (!seen.Add(id))
                    throw new ArgumentException($"duplicate item id '{id}'");

                string displayName = token["displayName"]?.Value<string>();
                if (string.IsNullOrWhiteSpace(displayName))
                    throw new ArgumentException($"item '{id}' has no displayName");

                float heat = token["heatOutputCelsius"]?.Value<float>() ?? 0f;
                if (float.IsNaN(heat) || float.IsInfinity(heat) || heat < 0f)
                    throw new ArgumentException(
                        $"item '{id}' has invalid heatOutputCelsius '{heat}' — zero or a positive temperature");

                definitions.Add(new ItemDefinition(
                    id,
                    displayName,
                    ParseEnum<ItemBulk>(token["bulk"]?.Value<string>(), id, "bulk"),
                    ParseEnum<ItemRole>(token["role"]?.Value<string>(), id, "role"),
                    token["deployable"]?.Value<bool>() ?? false,
                    heat));
            }

            return definitions;
        }

        /// <summary>Parses and installs the roster into Core's catalog.</summary>
        public static void Apply(string json) => ItemCatalog.ReplaceAll(Parse(json));

        static TEnum ParseEnum<TEnum>(string value, string itemId, string field)
            where TEnum : struct, Enum =>
            ContentParsing.ParseEnum<TEnum>(value, $"item {itemId}", field);
    }
}
