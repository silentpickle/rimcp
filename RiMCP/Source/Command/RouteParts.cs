using System.Collections.Generic;
using System.Linq;

namespace RiMCP.Command
{
    // Which cells a change to the map shuts off, from the parts people can walk around in before and
    // after it.
    internal static class RouteParts
    {
        // For each part before a change, the part after it that keeps the most of its cells.
        public static Dictionary<int, int> Kept(int[] before, int[] after)
        {
            return Enumerable.Range(0, before.Length)
                .Where(cell => before[cell] != MapParts.Closed && after[cell] != MapParts.Closed)
                .GroupBy(cell => before[cell], cell => after[cell])
                .ToDictionary(part => part.Key, part => part.GroupBy(kept => kept).OrderByDescending(kept => kept.Count()).ThenBy(kept => kept.Key).First().Key);
        }

        // The part these cells are shut in by the change, or Closed when one of them still reaches
        // the part that was kept, or none of them is open both before and after.
        public static int ShutIn(IEnumerable<int> cells, int[] before, int[] after, Dictionary<int, int> kept)
        {
            int part = MapParts.Closed;
            foreach (int cell in cells.Where(cell => before[cell] != MapParts.Closed && after[cell] != MapParts.Closed))
            {
                if (after[cell] == kept[before[cell]])
                {
                    return MapParts.Closed;
                }
                part = after[cell];
            }
            return part;
        }

        // Colonists never go through a forbidden door, and only through a hostile one while it stands open.
        public static bool DoorLetsPass(bool forbidden, bool hostile, bool standsOpen)
        {
            return !forbidden && (!hostile || standsOpen);
        }

        // The warning for a part of this many cells, with how many of each kind of thing it holds.
        public static string Reason(int cells, IEnumerable<KeyValuePair<string, int>> held)
        {
            string[] counts = held.Where(kind => kind.Value > 0)
                .Select(kind => kind.Value + " " + kind.Key + (kind.Value == 1 ? "" : "s")).ToArray();
            return "Once this and earlier blueprints are built, nobody can walk between the " + cells + " cells here ("
                + string.Join(", ", counts) + ") and the rest of the map. Leave an opening or plan a door.";
        }
    }
}
