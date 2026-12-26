using System;
using System.Collections.Generic;
using System.Linq;
using RiMCP.Bridge;
using RiMCP.Read;
using RiMCP.Util;
using Verse;

namespace RiMCP.Command
{
    // One designate call that marks cells: which already had the order, which got it now, and why the rest did not.
    // Why: docs/DESIGN.md#any-order-of-the-architect-menu
    internal sealed class CellOrderRun
    {
        private readonly MenuOrder order;
        private readonly Map map;
        private readonly Func<IntVec3, bool> unexplored;
        private readonly CellOutcomes outcomes = new CellOutcomes();
        // A building's mark is met in each of its cells, and counts once.
        private readonly HashSet<Designation> counted = new HashSet<Designation>();
        private readonly List<IntVec3> marked = new List<IntVec3>();

        // Tests say what is unexplored: the game keeps its fog in the engine's memory.
        public CellOrderRun(MenuOrder order, Map map, Func<IntVec3, bool> unexplored = null)
        {
            this.order = order;
            this.map = map;
            this.unexplored = unexplored ?? (cell => cell.Fogged(map));
        }

        // Whether the tool still has to end the click. One that does its cells together has ended it itself.
        public bool Unfinished
        {
            get { return outcomes.Applied > 0 && !order.TakesCellsTogether; }
        }

        public void InRects(CellRectBody[] rects)
        {
            // What held before is told apart first, so what this call marks beyond a cell's own, such as the rest of
            // a vein, counts as applied when its turn comes.
            List<IntVec3> open = CommandCells.FromRects(rects, map, "rects", out outcomes.Outside).Where(IsOpen).ToList();
            if (order.TakesCellsTogether)
            {
                Together(open);
            }
            else
            {
                OneByOne(open);
            }
        }

        private bool IsOpen(IntVec3 cell)
        {
            if (unexplored(cell))
            {
                outcomes.Reject(cell, OrderReasons.Unexplored);
                return false;
            }
            if (!OrderMarks.Holds(order, map, cell))
            {
                return true;
            }
            outcomes.AlreadySatisfied += IsNew(cell) ? 1 : 0;
            return false;
        }

        private void OneByOne(List<IntVec3> cells)
        {
            bool warned = false;
            foreach (IntVec3 cell in cells)
            {
                bool done = OrderMarks.Holds(order, map, cell);
                if (!done && !Allowed(cell))
                {
                    continue;
                }
                if (!done)
                {
                    order.Tool.DesignateSingleCell(cell);
                    warned = warned || order.Tool.ShowWarningForCell(cell);
                }
                Applied(cell);
            }
        }

        private void Together(List<IntVec3> cells)
        {
            List<IntVec3> allowed = cells.Where(Allowed).ToList();
            if (allowed.Count == 0)
            {
                return;
            }
            order.Tool.DesignateMultiCell(allowed);
            allowed.ForEach(Applied);
        }

        private void Applied(IntVec3 cell)
        {
            if (IsNew(cell))
            {
                outcomes.Applied++;
                marked.Add(cell);
            }
        }

        // False when the mark here was already counted in another cell.
        private bool IsNew(IntVec3 cell)
        {
            Designation mark = OrderMarks.At(order, map, cell);
            return mark == null || counted.Add(mark);
        }

        private bool Allowed(IntVec3 cell)
        {
            string refusal = Refusal(cell);
            if (refusal != null)
            {
                outcomes.Reject(cell, refusal);
            }
            return refusal == null;
        }

        private string Refusal(IntVec3 cell)
        {
            string conflict = OrderReasons.Conflict(order, map, cell);
            if (conflict != null)
            {
                return conflict;
            }
            AcceptanceReport allowed = order.Tool.CanDesignateCell(cell);
            if (allowed.Accepted)
            {
                return null;
            }
            string said = GameText.Clean(allowed.Reason);
            return OrderReasons.Of(order, map, cell) ?? (string.IsNullOrEmpty(said) ? OrderReasons.Unsaid : said);
        }

        public void Log()
        {
            AgentLog.Counted(order.Label + ": " + AgentLog.Count(outcomes.Applied, "cell"), order.Label, outcomes.Applied, outcomes.AlreadySatisfied, outcomes.RejectedCount, outcomes.Reasons,
                AgentLog.Cells(map, marked));
        }

        public BridgeResponse Reply(CommandContext context, Dictionary<string, object> more)
        {
            Dictionary<string, object> data = Dto.Obj(
                Dto.Field("kind", order.Name),
                Dto.Field("label", order.Label),
                Dto.Field("applied", outcomes.Applied),
                Dto.Field("alreadySatisfied", outcomes.AlreadySatisfied),
                Dto.Field("rejectedCount", outcomes.RejectedCount),
                Dto.Field("refusals", outcomes.Refusals()),
                Dto.Field("outsideMap", outcomes.Outside > 0 ? (object)outcomes.Outside : null));
            more.ToList().ForEach(each => data[each.Key] = each.Value);
            return CommandEnvelope.Ok(context, outcomes.Applied > 0, data);
        }
    }
}
