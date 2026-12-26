using System.Collections.Generic;
using System.Linq;
using RiMCP.Read;
using Verse;

namespace RiMCP.Command
{
    // Who is cut off from food, a bed or the way out, as last checked with the stored food. Why: docs/DESIGN.md#cut-off
    internal static class AdvanceAccess
    {
        // The danger and its line by the colonist's id. No pawn is kept, so an unloaded game can go.
        private static Dictionary<string, KeyValuePair<DangerLevel, string>> cutOff = new Dictionary<string, KeyValuePair<DangerLevel, string>>();

        public static void Check(IEnumerable<Map> maps)
        {
            Keep(maps.SelectMany(ColonistAccess.Of));
        }

        internal static void Keep(IEnumerable<Access> found)
        {
            cutOff = found.ToDictionary(access => access.Pawn.ThingID, access => new KeyValuePair<DangerLevel, string>(access.Level, access.Summary()));
        }

        public static void AddTo(ColonistState state)
        {
            if (cutOff.TryGetValue(state.Id, out KeyValuePair<DangerLevel, string> found))
            {
                state.CutOff = found.Key;
                state.CutOffDetail = found.Value;
            }
        }
    }
}
