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
    /// step 6 refuses incompatible content with a clear error — a roster that
    /// silently loaded four of six items would be worse than one that refused
    /// to load.
    /// </summary>
    public static class EquipmentContent
    {
        /// <summary>Ids cross the wire as FixedString32Bytes; 31 bytes + NUL.</summary>
        const int MaxIdBytes = 31;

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
                string id = token["id"]?.Value<string>()
                    ?? throw new ArgumentException("an item has no id");

                if (!IsKebabCase(id))
                    throw new ArgumentException($"item id '{id}' is not kebab-case");

                if (System.Text.Encoding.UTF8.GetByteCount(id) > MaxIdBytes)
                    throw new ArgumentException(
                        $"item id '{id}' exceeds {MaxIdBytes} bytes and would truncate on the wire");

                if (!seen.Add(id))
                    throw new ArgumentException($"duplicate item id '{id}'");

                string displayName = token["displayName"]?.Value<string>();
                if (string.IsNullOrWhiteSpace(displayName))
                    throw new ArgumentException($"item '{id}' has no displayName");

                definitions.Add(new ItemDefinition(
                    id,
                    displayName,
                    ParseEnum<ItemBulk>(token["bulk"]?.Value<string>(), id, "bulk"),
                    ParseEnum<ItemRole>(token["role"]?.Value<string>(), id, "role"),
                    token["deployable"]?.Value<bool>() ?? false));
            }

            return definitions;
        }

        /// <summary>Parses and installs the roster into Core's catalog.</summary>
        public static void Apply(string json) => ItemCatalog.ReplaceAll(Parse(json));

        static TEnum ParseEnum<TEnum>(string value, string itemId, string field)
            where TEnum : struct, Enum
        {
            // Case-sensitive lowercase on the wire, PascalCase in C#. An exact
            // one-step case-insensitive parse would also accept "COMPACT" and
            // "Compact", quietly blessing three spellings of every value — the
            // schema says lowercase, so only lowercase parses.
            //
            // The digit check and IsDefined both matter: Enum.TryParse happily
            // accepts numeric strings ("2" parses as the third member and "99"
            // as an undefined value), a digit string survives the lowercase
            // check, and JSON numbers stringify into digit strings. Enum member
            // names cannot start with a digit, so rejecting those closes the
            // hole without refusing any legitimate spelling.
            if (value != null && value.Length > 0 && !char.IsDigit(value[0]) &&
                value == value.ToLowerInvariant() &&
                Enum.TryParse(value, ignoreCase: true, out TEnum parsed) &&
                Enum.IsDefined(typeof(TEnum), parsed))
                return parsed;

            throw new ArgumentException(
                $"item '{itemId}' has invalid {field} '{value ?? "(missing)"}'");
        }

        static bool IsKebabCase(string id)
        {
            if (id.Length == 0) return false;
            foreach (char c in id)
                if (!(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')) return false;
            return true;
        }
    }
}
