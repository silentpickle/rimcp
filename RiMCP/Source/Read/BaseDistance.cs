using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Bridge;
using Verse;

namespace RiMCP.Read
{
    // How many cells each cell of a map is from the nearest colony building, diagonal steps counting
    // as one. Kept for an in-game hour, so a watcher can ask about every fire on every frame.
    // Why: docs/DESIGN.md#fire-stages
    internal static class BaseDistance
    {
        private const int RefreshTicks = GenDate.TicksPerHour;

        private sealed class Grid
        {
            public int[] Cells;
            public int Tick;
        }

        private static readonly Dictionary<int, Grid> grids = new Dictionary<int, Grid>();
        private static string loadId;

        public static int At(Map map, IntVec3 cell)
        {
            return cell.InBounds(map) ? Cells(map)[map.cellIndices.CellToIndex(cell)] : int.MaxValue;
        }

        private static int[] Cells(Map map)
        {
            if (GameContext.LoadId != loadId)
            {
                loadId = GameContext.LoadId;
                grids.Clear();
            }
            int tick = Find.TickManager.TicksGame;
            if (!grids.TryGetValue(map.uniqueID, out Grid grid) || tick - grid.Tick >= RefreshTicks)
            {
                IEnumerable<int> built = map.listerBuildings.allBuildingsColonist
                    .SelectMany(building => building.OccupiedRect().Cells)
                    .Where(cell => cell.InBounds(map))
                    .Select(cell => map.cellIndices.CellToIndex(cell));
                grids[map.uniqueID] = grid = new Grid { Cells = Spread(map.Size.x, map.Size.z, built), Tick = tick };
            }
            return grid.Cells;
        }

        // Two sweeps, each taking the smallest of the neighbours already done plus one, give every cell
        // its distance to the nearest source. With no source, every cell is farther than the map is wide.
        internal static int[] Spread(int width, int height, IEnumerable<int> sources)
        {
            int[] cells = Enumerable.Repeat(width + height, width * height).ToArray();
            foreach (int source in sources)
            {
                cells[source] = 0;
            }
            for (int index = 0; index < cells.Length; index++)
            {
                Lower(cells, width, index, -1);
            }
            for (int index = cells.Length - 1; index >= 0; index--)
            {
                Lower(cells, width, index, 1);
            }
            return cells;
        }

        // side is -1 for the neighbours before this cell, and 1 for those after it.
        private static void Lower(int[] cells, int width, int index, int side)
        {
            int x = index % width;
            Step(cells, index, x + side >= 0 && x + side < width, index + side);
            int row = index + (side * width);
            for (int across = -1; across <= 1; across++)
            {
                Step(cells, index, x + across >= 0 && x + across < width, row + across);
            }
        }

        private static void Step(int[] cells, int index, bool inRow, int neighbour)
        {
            if (inRow && neighbour >= 0 && neighbour < cells.Length)
            {
                cells[index] = Math.Min(cells[index], cells[neighbour] + 1);
            }
        }
    }
}
