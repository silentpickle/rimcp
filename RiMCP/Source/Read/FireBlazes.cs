using System.Collections.Generic;
using System.Linq;
using Verse;

namespace RiMCP.Read
{
    // Fires burning together, with what is needed to judge and place them.
    // Why: docs/DESIGN.md#blazes
    internal sealed class Blaze
    {
        public List<IntVec3> Cells;
        // Fires in the home area, which colonists put out.
        public int HomeFires;
        // The closest colony building; null when the map has none.
        public NearestBuilding Nearest;

        public object ToDto()
        {
            return Dto.Obj(
                Dto.Field("kind", "blaze"),
                Dto.Field("fires", Cells.Count),
                Dto.Field("homeFires", HomeFires),
                Dto.Field("bounds", CellGroups.Bounds(Cells)),
                Dto.Field("nearestColonyBuilding", Nearest?.ToDto()));
        }
    }

    internal static class FireBlazes
    {
        // Fires with at most one cell between them are one blaze: that is how far its sparks jump.
        public const int JoinDistance = 2;
        private const int MaxShown = 20;

        // The worst blazes first, and one entry for those over the limit.
        public static List<object> Describe(Map map)
        {
            List<Blaze> blazes = WorstFirst(CellGroups.Group(ThreatReadService.Fires(map).Select(fire => fire.Position), JoinDistance)
                .Select(cells => Of(map, cells)));
            List<object> shown = blazes.Take(MaxShown).Select(blaze => blaze.ToDto()).ToList();
            if (blazes.Count > MaxShown)
            {
                shown.Add(Dto.Obj(
                    Dto.Field("kind", "moreBlazes"),
                    Dto.Field("count", blazes.Count - MaxShown),
                    Dto.Field("fires", blazes.Skip(MaxShown).Sum(blaze => blaze.Cells.Count))));
            }
            return shown;
        }

        // Most fires in the home area, then closest to a colony building, then biggest.
        public static List<Blaze> WorstFirst(IEnumerable<Blaze> blazes)
        {
            return blazes.OrderByDescending(blaze => blaze.HomeFires)
                .ThenBy(blaze => blaze.Nearest == null ? float.MaxValue : blaze.Nearest.Distance)
                .ThenByDescending(blaze => blaze.Cells.Count)
                .ToList();
        }

        private static Blaze Of(Map map, List<IntVec3> cells)
        {
            return new Blaze
            {
                Cells = cells,
                HomeFires = ThreatReadService.DangerousFires(cells, cell => ThreatReadService.InHomeArea(map, cell)),
                Nearest = CellGroups.NearestColonyBuilding(map, cells)
            };
        }
    }
}
