using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RiMCP.Command
{
    // The orders the game keeps on a cell rather than on a thing: a floor to take up, smooth or paint, and rock to
    // mine. Why: docs/DESIGN.md#any-order-of-the-architect-menu
    internal static class CellMarks
    {
        // Takes back what is ordered on the cells themselves, and returns the cells that had something.
        public static List<IntVec3> Cancel(Map map, IEnumerable<IntVec3> cells)
        {
            List<IntVec3> cleared = new List<IntVec3>();
            foreach (IntVec3 cell in cells)
            {
                List<Designation> marks = Cancelable(map, cell, !cell.Fogged(map));
                marks.ForEach(map.designationManager.RemoveDesignation);
                if (marks.Count > 0)
                {
                    cleared.Add(cell);
                }
            }
            return cleared;
        }

        // The rock in an explored cell is a thing, which cancel looks at by itself.
        private static List<Designation> Cancelable(Map map, IntVec3 cell, bool explored)
        {
            return map.designationManager.AllDesignationsAt(cell)
                .Where(mark => mark.def.targetType == TargetType.Cell && mark.def.designateCancelable && !(explored && OnRock(mark.def)))
                .ToList();
        }

        private static bool OnRock(DesignationDef def)
        {
            return def == DesignationDefOf.Mine || def == DesignationDefOf.MineVein || def == DesignationDefOf.SmoothWall;
        }
    }
}
