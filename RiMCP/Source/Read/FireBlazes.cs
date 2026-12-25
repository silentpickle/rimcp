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
        // Where its worst fire burns.
        public FireStage Stage;
        // Cells from its closest fire to a colony building.
        public int Distance;

        public object ToDto(Map map)
        {
            return Dto.Obj(
                Dto.Field("kind", "blaze"),
                Dto.Field("stage", FireStages.Name(Stage)),
                Dto.Field("fires", Cells.Count),
                Dto.Field("homeFires", HomeFires),
                Dto.Field("bounds", CellGroups.Bounds(Cells)),
                Dto.Field("nearestColonyBuilding", CellGroups.NearestColonyBuilding(map, Cells)?.ToDto()));
        }

        public object Brief()
        {
            return Dto.Obj(
                Dto.Field("stage", FireStages.Name(Stage)),
                Dto.Field("fires", Cells.Count),
                Dto.Field("homeFires", HomeFires),
                Dto.Field("cellsFromBase", Distance),
                Dto.Field("bounds", CellGroups.Bounds(Cells)));
        }
    }

    internal static class FireBlazes
    {
        // Fires with at most one cell between them are one blaze: that is how far its sparks jump.
        public const int JoinDistance = 2;
        // Few enough that a wildfire's list fits a default reply beside the rooms.
        private const int MaxShown = 8;

        // The worst blazes first, and one entry for those over the limit.
        public static List<object> Describe(Map map)
        {
            List<Blaze> blazes = Of(map);
            List<object> shown = blazes.Take(MaxShown).Select(blaze => blaze.ToDto(map)).ToList();
            if (blazes.Count > MaxShown)
            {
                shown.Add(Dto.Obj(
                    Dto.Field("kind", "moreBlazes"),
                    Dto.Field("count", blazes.Count - MaxShown),
                    Dto.Field("fires", blazes.Skip(MaxShown).Sum(blaze => blaze.Cells.Count))));
            }
            return shown;
        }

        public static List<Blaze> Of(Map map)
        {
            return WorstFirst(CellGroups.Group(ThreatReadService.Fires(map).Select(fire => fire.Position), JoinDistance)
                .Select(cells => Of(map, cells)));
        }

        // Worst stage, then most fires in the home area, then closest to a colony building, then biggest.
        public static List<Blaze> WorstFirst(IEnumerable<Blaze> blazes)
        {
            return blazes.OrderByDescending(blaze => blaze.Stage)
                .ThenByDescending(blaze => blaze.HomeFires)
                .ThenBy(blaze => blaze.Distance)
                .ThenByDescending(blaze => blaze.Cells.Count)
                .ToList();
        }

        private static Blaze Of(Map map, List<IntVec3> cells)
        {
            return new Blaze
            {
                Cells = cells,
                HomeFires = ThreatReadService.DangerousFires(cells, cell => ThreatReadService.InHomeArea(map, cell)),
                Stage = cells.Max(cell => FireStages.Of(map, cell)),
                Distance = cells.Min(cell => BaseDistance.At(map, cell))
            };
        }
    }
}
