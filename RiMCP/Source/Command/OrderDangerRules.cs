using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RiMCP.Read;

namespace RiMCP.Command
{
    // What an order's warnings say, from measured distances. OrderDangers does the measuring.
    internal static class OrderDangerRules
    {
        public const int MaxNamed = 3;
        private const int DistanceDecimals = 1;
        private const string InReach = "hostileInReach";
        private const string WakesHostiles = "wakesHostiles";

        // One hostile whose reach the order enters: a turret or a sleeper with a gun, or, with
        // Wakes, one that wakes when someone comes within Reach cells.
        internal sealed class Danger
        {
            public string Id;
            public string Label;
            public float Distance;
            public float Reach;
            public bool Asleep;
            public bool Wakes;
            // What else to know about it, or null.
            public string Note;
            // Within reach where the pawn stops for the order, rather than only on the way there.
            public bool AtEnd;
        }

        // Whether an order enters a hostile's reach, and where. Walking out of reach is no danger, so
        // being in reach on the way counts only when the pawn does not start there.
        public static bool Enters(bool atStart, bool onWay, bool atEnd)
        {
            return atEnd || (onWay && !atStart);
        }

        // One warning for each kind of danger, or null when there is none.
        public static object[] Warnings(IEnumerable<Danger> dangers)
        {
            List<Dictionary<string, object>> warnings = dangers.GroupBy(danger => new { danger.Wakes, danger.AtEnd })
                .OrderByDescending(group => group.Key.AtEnd)
                .Select(group => Warning(group.Key.Wakes, group.Key.AtEnd, group.OrderBy(danger => danger.Distance).ToList()))
                .ToList();
            return warnings.Count == 0 ? null : warnings.ToArray<object>();
        }

        private static Dictionary<string, object> Warning(bool wakes, bool atEnd, List<Danger> dangers)
        {
            List<Danger> named = dangers.Take(MaxNamed).ToList();
            string more = dangers.Count > named.Count ? "; and " + (dangers.Count - named.Count) + " more" : "";
            return Dto.Obj(
                Dto.Field("code", wakes ? WakesHostiles : InReach),
                Dto.Field("text", Opening(wakes, atEnd) + ": " + string.Join("; ", named.Select(Describe).ToArray()) + more + "."),
                Dto.Field("ids", named.Select(danger => danger.Id).ToArray()));
        }

        private static string Opening(bool wakes, bool atEnd)
        {
            string where = atEnd ? "This order stops" : "The way there passes";
            return where + (wakes ? " close enough to wake sleeping hostiles" : " within reach of hostiles");
        }

        private static string Describe(Danger danger)
        {
            string reach = danger.Wakes ? "wakes them within " : (danger.Asleep ? "asleep, " : "") + (danger.Note == null ? "" : danger.Note + ", ") + "range ";
            return danger.Label + " " + Text(danger.Distance) + " cells away (" + reach + Text(danger.Reach) + ")";
        }

        private static string Text(float value)
        {
            return FightPlanRules.Round(value, DistanceDecimals).ToString(CultureInfo.InvariantCulture);
        }
    }
}
