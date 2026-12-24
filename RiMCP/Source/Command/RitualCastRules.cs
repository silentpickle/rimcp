using System;
using System.Collections.Generic;
using System.Linq;

namespace RiMCP.Command
{
    // One place to fill in a ritual's cast. The game groups roles that share a heading, so this is a
    // group of them.
    internal sealed class RitualSlot
    {
        public string Id;
        public string Label;
        public int Required;
        // Null when any number may take the role.
        public int? Max;
    }

    // What can be said about a requested cast from the request alone, before the game is asked.
    internal static class RitualCastRules
    {
        private const int PairParts = 2;

        public static KeyValuePair<string, string> Pair(string entry)
        {
            string[] pair = entry?.Split('=');
            if (pair == null || pair.Length != PairParts || pair.Any(string.IsNullOrWhiteSpace))
            {
                throw new CommandException(HttpStatus.BadRequest, "Each rolePawns entry must be a roleId=pawnId pair.");
            }
            return new KeyValuePair<string, string>(pair[0].Trim(), pair[1].Trim());
        }

        public static List<KeyValuePair<string, string>> Pairs(string[] entries)
        {
            return (entries ?? Array.Empty<string>()).Select(Pair).ToList();
        }

        public static RitualSlot Slot(IEnumerable<RitualSlot> slots, string id)
        {
            return slots.FirstOrDefault(slot => string.Equals(slot.Id, id, StringComparison.OrdinalIgnoreCase));
        }

        // Why this cast can't be asked for, or null.
        public static string Refusal(List<RitualSlot> slots, List<KeyValuePair<string, string>> pairs, string[] spectators, bool takesSpectators)
        {
            return UnknownRole(slots, pairs) ?? RepeatedPawn(pairs, spectators) ?? TooMany(slots, pairs) ??
                (spectators != null && !takesSpectators ? "This ritual has no spectators; everyone who joins takes a role." : null);
        }

        // What the begin option is called: who does what, so a changed cast is a new page.
        public static string BeginText(string button, IEnumerable<KeyValuePair<string, string[]>> roles, string[] spectators)
        {
            List<string> parts = roles.Where(role => role.Value.Length > 0)
                .Select(role => role.Key + ": " + string.Join(", ", role.Value)).ToList();
            if (spectators.Length > 0)
            {
                parts.Add("spectators: " + string.Join(", ", spectators));
            }
            return button + " (" + (parts.Count == 0 ? "nobody takes part yet" : string.Join("; ", parts)) + ")";
        }

        private static string UnknownRole(List<RitualSlot> slots, List<KeyValuePair<string, string>> pairs)
        {
            foreach (KeyValuePair<string, string> pair in pairs)
            {
                if (Slot(slots, pair.Key) == null)
                {
                    return "No role '" + pair.Key + "'; its roles are " + (slots.Count == 0 ? "none" : string.Join(", ", slots.Select(each => each.Id))) + ".";
                }
            }
            return null;
        }

        private static string RepeatedPawn(List<KeyValuePair<string, string>> pairs, string[] spectators)
        {
            string repeated = pairs.Select(pair => pair.Value).Concat(spectators ?? Array.Empty<string>())
                .GroupBy(id => id).Where(group => group.Count() > 1).Select(group => group.Key).FirstOrDefault();
            return repeated == null ? null : "'" + repeated + "' is given more than once; a pawn takes one role or watches.";
        }

        private static string TooMany(List<RitualSlot> slots, List<KeyValuePair<string, string>> pairs)
        {
            foreach (IGrouping<RitualSlot, KeyValuePair<string, string>> group in pairs.GroupBy(pair => Slot(slots, pair.Key)))
            {
                if (group.Key.Max.HasValue && group.Count() > group.Key.Max.Value)
                {
                    return "At most " + group.Key.Max.Value + " can be " + group.Key.Label + ".";
                }
            }
            return null;
        }
    }
}
