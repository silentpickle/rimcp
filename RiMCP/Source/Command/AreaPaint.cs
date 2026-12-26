using System;
using System.Collections.Generic;
using RiMCP.Read;
using Verse;

namespace RiMCP.Command
{
    // Cells painted into or out of one area by the rules of its kind, and what became of each.
    // Why: docs/DESIGN.md#painted-areas
    internal sealed class AreaPaint
    {
        private const string Unexplored = "Unexplored cell.";

        public readonly CellOutcomes Outcomes;
        private readonly Map map;
        private readonly Area area;
        private readonly AreaKind kind;
        // The area a cell leaves when it is added to this one, or null.
        private readonly Area other;
        private readonly Func<IntVec3, bool> fogged;
        private int taken;

        public AreaPaint(Map map, Area area, int outside) : this(map, area, outside, cell => cell.Fogged(map))
        {
        }

        // Tests give the fog: the game's own needs its native memory.
        internal AreaPaint(Map map, Area area, int outside, Func<IntVec3, bool> fogged)
        {
            Outcomes = new CellOutcomes { Outside = outside };
            this.map = map;
            this.area = area;
            this.fogged = fogged;
            kind = AreaKinds.Of(area);
            other = kind.TakesFrom == null ? null : AreaKinds.ByName(map, kind.TakesFrom);
        }

        // A cell that leaves the no-roof area can carry the roof on to the next one, so while any did, the cells
        // refused are tried again. The order of the cells then makes no difference.
        public void Add(List<IntVec3> cells)
        {
            List<IntVec3> refused = cells;
            int before;
            do
            {
                before = taken;
                refused = AddAccepted(refused);
            }
            while (taken > before && refused.Count > 0);
            foreach (IntVec3 cell in refused)
            {
                Outcomes.Reject(cell, Refusal(cell));
            }
        }

        public void Remove(List<IntVec3> cells)
        {
            foreach (IntVec3 cell in cells)
            {
                if (Hidden(cell))
                {
                    Outcomes.Reject(cell, Unexplored);
                    continue;
                }
                if (!area[cell])
                {
                    Outcomes.AlreadySatisfied++;
                    continue;
                }
                area[cell] = false;
                Outcomes.Applied++;
            }
        }

        // The cells' outcomes, with how many came out of the other area when any did.
        public object ToDto()
        {
            Dictionary<string, object> dto = (Dictionary<string, object>)Outcomes.ToDto();
            if (taken > 0)
            {
                dto["takenFrom"] = Dto.Obj(Dto.Field(kind.TakesFrom, taken));
            }
            return dto;
        }

        // Returns the cells refused.
        private List<IntVec3> AddAccepted(List<IntVec3> cells)
        {
            List<IntVec3> refused = new List<IntVec3>();
            foreach (IntVec3 cell in cells)
            {
                if (!Hidden(cell) && area[cell] && !InOther(cell))
                {
                    Outcomes.AlreadySatisfied++;
                    continue;
                }
                if (Refusal(cell) != null)
                {
                    refused.Add(cell);
                    continue;
                }
                Put(cell);
            }
            return refused;
        }

        private void Put(IntVec3 cell)
        {
            area[cell] = true;
            Outcomes.Applied++;
            if (InOther(cell))
            {
                other[cell] = false;
                taken++;
            }
        }

        private bool Hidden(IntVec3 cell)
        {
            return kind.ExploredOnly && fogged(cell);
        }

        private bool InOther(IntVec3 cell)
        {
            return other != null && other[cell];
        }

        private string Refusal(IntVec3 cell)
        {
            return Hidden(cell) ? Unexplored : kind.Refusal(cell, map);
        }
    }
}
