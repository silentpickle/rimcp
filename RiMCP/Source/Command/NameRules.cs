using System.Collections.Generic;
using System.Linq;
using RiMCP.Read;

namespace RiMCP.Command
{
    // One text field of a naming window.
    internal sealed class NameField
    {
        public string Role;
        public string Value;
        public int MaxLength;
        // Shown, but the game won't have it changed.
        public bool Locked;
        public string[] Suggested;

        public object ToDto()
        {
            return Dto.Obj(
                Dto.Field("role", Role),
                Dto.Field("value", Value),
                Dto.Field("maxLength", MaxLength),
                Dto.Field("locked", Locked ? (object)true : null),
                Dto.Field("suggested", Suggested == null || Suggested.Length == 0 ? null : Suggested));
        }
    }

    internal static class NameRules
    {
        // Why these names can't go in the window's fields, or null. The window's own check comes after.
        public static string Refusal(IList<NameField> fields, string[] names)
        {
            if (names == null)
            {
                return null;
            }
            if (names.Length != fields.Count)
            {
                return "Give names with " + fields.Count + " in order: " + string.Join(", ", fields.Select(field => field.Role)) + ". Repeat a value to keep it.";
            }
            return fields.Select((field, index) => FieldRefusal(field, names[index])).FirstOrDefault(refusal => refusal != null);
        }

        // The names an answer would give, or those shown when it gives none.
        public static string[] Chosen(IEnumerable<NameField> fields, string[] names)
        {
            return names == null ? fields.Select(field => field.Value).ToArray() : names.Select(name => name.Trim()).ToArray();
        }

        private static string FieldRefusal(NameField field, string name)
        {
            if (name == null)
            {
                return "The " + field.Role + " name is missing.";
            }
            if (field.Locked && name != field.Value)
            {
                return "The " + field.Role + " name can't be changed here; it stays '" + field.Value + "'.";
            }
            return name.Trim().Length > field.MaxLength ? "The " + field.Role + " name takes at most " + field.MaxLength + " characters." : null;
        }
    }
}
