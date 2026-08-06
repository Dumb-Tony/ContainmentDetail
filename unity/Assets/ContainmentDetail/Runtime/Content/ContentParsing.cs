using System;

namespace ContainmentDetail.Runtime.Content
{
    /// <summary>
    /// Guards shared by every content parser. One copy on purpose: the enum
    /// refusal below closes a subtle hole, and two hand-maintained copies of a
    /// subtle guard is how one of them quietly loses it.
    /// </summary>
    static class ContentParsing
    {
        /// <summary>Ids cross the wire as FixedString32Bytes; 31 bytes + NUL.</summary>
        public const int MaxIdBytes = 31;

        public static TEnum ParseEnum<TEnum>(string value, string ownerId, string field)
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
                $"'{ownerId}' has invalid {field} '{value ?? "(missing)"}'");
        }

        public static bool IsKebabCase(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            foreach (char c in id)
                if (!(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')) return false;
            return true;
        }

        /// <summary>Kebab-case and short enough for the wire, or a thrown refusal.</summary>
        public static string RequireId(string id, string context)
        {
            if (!IsKebabCase(id))
                throw new ArgumentException($"{context} id '{id ?? "(missing)"}' is not kebab-case");

            if (System.Text.Encoding.UTF8.GetByteCount(id) > MaxIdBytes)
                throw new ArgumentException(
                    $"{context} id '{id}' exceeds {MaxIdBytes} bytes and would truncate on the wire");

            return id;
        }
    }
}
