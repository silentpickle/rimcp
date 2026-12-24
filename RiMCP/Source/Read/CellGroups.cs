using System;
using System.Collections.Generic;
using System.Linq;
using Verse;

namespace RiMCP.Read
{
    // Scattered cells joined into groups, for a compact read of many things at once: fires into
    // blazes, and a mechanoid cluster into one entry.
    internal static class CellGroups
    {
        // Two cells share a group when a chain of cells joins them, no step longer than reach along x or z.
        public static List<List<IntVec3>> Group(IEnumerable<IntVec3> cells, int reach)
        {
            List<IntVec3> ordered = cells.ToList();
            var left = new HashSet<IntVec3>(ordered);
            var groups = new List<List<IntVec3>>();
            foreach (IntVec3 cell in ordered)
            {
                if (left.Remove(cell))
                {
                    groups.Add(Spread(left, cell, reach));
                }
            }
            return groups;
        }

        private static List<IntVec3> Spread(HashSet<IntVec3> left, IntVec3 start, int reach)
        {
            var group = new List<IntVec3> { start };
            for (int next = 0; next < group.Count; next++)
            {
                group.AddRange(Neighbours(group[next], reach).Where(left.Remove));
            }
            return group;
        }

        private static IEnumerable<IntVec3> Neighbours(IntVec3 cell, int reach)
        {
            for (int x = cell.x - reach; x <= cell.x + reach; x++)
            {
                for (int z = cell.z - reach; z <= cell.z + reach; z++)
                {
                    yield return new IntVec3(x, 0, z);
                }
            }
        }

        public static object Bounds(ICollection<IntVec3> cells)
        {
            return Dto.Obj(
                Dto.Field("minX", cells.Min(cell => cell.x)),
                Dto.Field("minZ", cells.Min(cell => cell.z)),
                Dto.Field("maxX", cells.Max(cell => cell.x)),
                Dto.Field("maxZ", cells.Max(cell => cell.z)));
        }

        // The colony building closest to the cells and how far it is, or null when the map has none.
        public static NearestBuilding NearestColonyBuilding(Map map, ICollection<IntVec3> cells)
        {
            List<Building> buildings = map.listerBuildings.allBuildingsColonist.ToList();
            int nearest = Closest(buildings.Select(building => building.Position), cells, out int squared);
            return nearest < 0 ? null : new NearestBuilding { Building = buildings[nearest], Distance = (float)Math.Sqrt(squared) };
        }

        // The index of the place closest to the cells, or -1, and its distance squared. A place farther
        // from the cells' bounds than the best so far is not measured against each cell.
        internal static int Closest(IEnumerable<IntVec3> places, ICollection<IntVec3> cells, out int best)
        {
            var low = new IntVec3(cells.Min(cell => cell.x), 0, cells.Min(cell => cell.z));
            var high = new IntVec3(cells.Max(cell => cell.x), 0, cells.Max(cell => cell.z));
            int closest = -1;
            int index = -1;
            best = int.MaxValue;
            foreach (IntVec3 place in places)
            {
                index++;
                if (Squared(place, Within(place, low, high)) >= best)
                {
                    continue;
                }
                int squared = cells.Min(cell => Squared(place, cell));
                if (squared < best)
                {
                    best = squared;
                    closest = index;
                }
            }
            return closest;
        }

        private static IntVec3 Within(IntVec3 place, IntVec3 low, IntVec3 high)
        {
            return new IntVec3(Math.Max(low.x, Math.Min(high.x, place.x)), 0, Math.Max(low.z, Math.Min(high.z, place.z)));
        }

        private static int Squared(IntVec3 from, IntVec3 to)
        {
            int x = from.x - to.x;
            int z = from.z - to.z;
            return (x * x) + (z * z);
        }
    }

    internal sealed class NearestBuilding
    {
        public Building Building;
        public float Distance;

        public object ToDto()
        {
            return Dto.Obj(
                Dto.Field("id", ReadUtil.ThingId(Building)),
                Dto.Field("def", Building.def.defName),
                Dto.Field("position", ReadUtil.Cell(Building.Position)),
                Dto.Field("distance", (int)Math.Round(Distance)));
        }
    }
}
