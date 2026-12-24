using System;
using System.Collections.Generic;
using System.Linq;

namespace RiMCP.Command
{
    // The rules behind a plan's stage list, on plain cell indexes and counts.
    internal static class StageRules
    {
        public const string Walls = "walls";
        public const string Doors = "doors";
        public const string Roof = "roof";
        public const string Floor = "floor";
        public const string Furniture = "furniture";

        // Which stage a building belongs to; anything that neither opens nor holds up the room furnishes it.
        public static string StageOf(bool door, bool holdsUp)
        {
            if (door)
            {
                return Doors;
            }
            return holdsUp ? Walls : Furniture;
        }

        // The parts of a map with no cell on its edge: rooms and closed yards, not the outdoors.
        public static HashSet<int> Enclosed(int[] parts, int width)
        {
            HashSet<int> enclosed = new HashSet<int>(parts);
            enclosed.Remove(MapParts.Closed);
            enclosed.ExceptWith(Enumerable.Range(0, parts.Length).Where(cell => OnEdge(cell, width, parts.Length)).Select(cell => parts[cell]));
            return enclosed;
        }

        private static bool OnEdge(int cell, int width, int count)
        {
            int column = cell % width;
            return column == 0 || column == width - 1 || cell < width || cell >= count - width;
        }

        // The first enclosed part that holds or touches one of these cells, corners included, or MapParts.Closed.
        // A wall between two rooms goes to the first, since it is built once.
        public static int RoomOf(IEnumerable<int> cells, int[] parts, HashSet<int> enclosed, int width)
        {
            return cells.SelectMany(cell => Around(cell, width, parts.Length)).Select(cell => parts[cell])
                .Where(enclosed.Contains).OrderBy(part => part).DefaultIfEmpty(MapParts.Closed).First();
        }

        private static IEnumerable<int> Around(int cell, int width, int count)
        {
            int column = cell % width;
            int first = Math.Max(0, column - 1) - column;
            int last = Math.Min(width - 1, column + 1) - column;
            return new[] { cell - width, cell, cell + width }.Where(middle => middle >= 0 && middle < count)
                .SelectMany(middle => Enumerable.Range(middle + first, last - first + 1));
        }

        // How much of this need the stock left by earlier stages does not cover.
        public static int Shortfall(int left, int need)
        {
            return Math.Max(0, need - Math.Max(0, left));
        }
    }
}
