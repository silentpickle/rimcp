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

        public static float Distance(IntVec3 from, IEnumerable<IntVec3> cells)
        {
            return cells.Min(cell => (cell - from).LengthHorizontal);
        }

        // The colony building closest to the cells and how far it is, or null when the map has none.
        public static NearestBuilding NearestColonyBuilding(Map map, ICollection<IntVec3> cells)
        {
            Building nearest = null;
            float best = float.MaxValue;
            foreach (Building building in map.listerBuildings.allBuildingsColonist)
            {
                float distance = Distance(building.Position, cells);
                if (distance < best)
                {
                    best = distance;
                    nearest = building;
                }
            }
            return nearest == null ? null : new NearestBuilding { Building = nearest, Distance = best };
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
