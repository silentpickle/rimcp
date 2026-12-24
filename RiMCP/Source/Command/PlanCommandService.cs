using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Read;
using RiMCP.Util;
using Verse;

namespace RiMCP.Command
{
    // set_zone for planning marks: draws, extends, renames, erases or deletes a plan as the Plan tools
    // do, without touching the player's selection.
    // Why: docs/DESIGN.md#planning-marks
    internal static class PlanCommandService
    {
        private const string NoPlan = "Plan not found.";

        public static bool Handles(ZoneCommandService.SetZoneBody body)
        {
            return PlanMarks.IsId(body.ZoneId) || string.Equals(body.Kind?.Trim(), PlanMarks.Kind, StringComparison.OrdinalIgnoreCase);
        }

        public static BridgeResponse Set(CommandContext context, ZoneCommandService.SetZoneBody body)
        {
            string refusal = Refusal(body);
            if (refusal != null)
            {
                throw new CommandException(HttpStatus.BadRequest, refusal);
            }
            Map map = context.Map;
            string requestId = CommandUtil.ValidateRequestId(body.RequestId);
            if (body.Delete == true)
            {
                return CommandReceipts.Once(context, RequestKey.For("set_zone", requestId, map, "delete", body.ZoneId), () => Delete(map, body.ZoneId));
            }
            PlanEdit edit = new PlanEdit { Map = map, Label = string.IsNullOrWhiteSpace(body.Label) ? null : body.Label.Trim(), Color = ColorNamed(body.Color) };
            edit.Add = CommandCells.FromRects(body.Add, map, "add", out edit.Added.Outside);
            edit.Remove = CommandCells.FromRects(body.Remove, map, "remove", out edit.Removed.Outside);
            if (!string.IsNullOrWhiteSpace(body.ZoneId))
            {
                edit.Plan = Require(map, body.ZoneId);
                AgentLog.About("Change '" + edit.Plan.label + "'", AgentLog.Cells(map, edit.Plan.Cells));
                return CommandReceipts.Once(context, null, () => Apply(edit));
            }
            AgentLog.About("Draw a plan", AgentLog.Cells(map, edit.Add));
            return CommandReceipts.Once(context, RequestKey.For("set_zone", requestId, map, PlanMarks.Kind, body.Label, body.Color, body.Add), () => Apply(edit));
        }

        // Why the fields don't go together, or null.
        internal static string Refusal(ZoneCommandService.SetZoneBody body)
        {
            bool named = !string.IsNullOrWhiteSpace(body.ZoneId);
            if (named && !PlanMarks.IsId(body.ZoneId))
            {
                return "zoneId '" + body.ZoneId + "' is not a plan's id.";
            }
            if (body.Kind != null && !string.Equals(body.Kind.Trim(), PlanMarks.Kind, StringComparison.OrdinalIgnoreCase))
            {
                return body.ZoneId + " is a plan, not a " + body.Kind + " zone.";
            }
            if (body.Delete == true)
            {
                return !named ? "Field 'zoneId' is required to delete a plan." : body.Add != null || body.Remove != null ? "Delete cannot be combined with add or remove." : null;
            }
            if (named)
            {
                return body.Color == null ? null : "A plan keeps its color. Draw a new plan for another color.";
            }
            return body.Add == null || body.Add.Length == 0 || body.Remove != null ? "To draw a plan, give kind plan and add rectangles; to change one, give its zoneId." : null;
        }

        private static ColorDef ColorNamed(string name)
        {
            List<ColorDef> colors = Designator_Plan_Add.Colors.ToList();
            ColorDef color = name == null ? colors.FirstOrDefault() : colors.FirstOrDefault(each => string.Equals(each.defName, name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (color == null)
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'color' must be one of " + string.Join(", ", colors.Select(each => each.defName).ToArray()) + ".");
            }
            return color;
        }

        private static Plan Require(Map map, string id)
        {
            Plan plan = PlanMarks.Find(map, id);
            if (plan == null)
            {
                throw new CommandException(HttpStatus.NotFound, NoPlan);
            }
            return plan;
        }

        private static CommandResult Delete(Map map, string id)
        {
            Plan plan = Require(map, id);
            List<AgentTarget> where = AgentLog.Cells(map, plan.Cells);
            object deleted = PlanMarks.Describe(plan);
            string name = plan.label;
            plan.Delete(false);
            AgentLog.Done("Deleted '" + name + "'", where);
            return new CommandResult(true, Dto.Obj(Dto.Field("deleted", true), Dto.Field("zone", deleted)));
        }

        private static CommandResult Apply(PlanEdit edit)
        {
            List<IntVec3> accepted = edit.Add.Where(cell => Accepts(edit, cell)).ToList();
            bool created = edit.Plan == null && accepted.Count > 0;
            if (created)
            {
                edit.Plan = new Plan(edit.Color, edit.Map.planManager);
            }
            accepted.ForEach(cell => edit.Plan.AddCell(cell));
            edit.Added.Applied = accepted.Count;
            bool renamed = edit.Label != null && edit.Plan != null && edit.Plan.label != edit.Label;
            if (renamed)
            {
                edit.Plan.RenamableLabel = edit.Label;
            }
            Erase(edit);
            Split(edit);
            return Report(edit, created, renamed);
        }

        private static bool Accepts(PlanEdit edit, IntVec3 cell)
        {
            Plan marked = edit.Map.planManager.PlanAt(cell);
            if (marked != null && marked == edit.Plan)
            {
                edit.Added.AlreadySatisfied++;
                return false;
            }
            string refusal = marked != null ? "Part of another plan (" + PlanMarks.Id(marked) + ")."
                : cell.InNoBuildEdgeArea(edit.Map) ? GameText.Clean("TooCloseToMapEdge".Translate()) : null;
            if (refusal != null)
            {
                edit.Added.Reject(cell, refusal);
            }
            return refusal == null;
        }

        // The last cell erased takes the plan with it, as in game.
        private static void Erase(PlanEdit edit)
        {
            foreach (IntVec3 cell in edit.Remove)
            {
                if (edit.Plan == null || !edit.Plan.ContainsCell(cell))
                {
                    edit.Removed.AlreadySatisfied++;
                    continue;
                }
                edit.Plan.RemoveCell(cell);
                edit.Removed.Applied++;
            }
        }

        // Marks that don't touch are plans of their own in the game, each with the same name and color.
        private static void Split(PlanEdit edit)
        {
            List<Plan> before = edit.Map.planManager.AllPlans.ToList();
            edit.Plan?.CheckContiguous();
            edit.SplitOff = edit.Map.planManager.AllPlans.Except(before).ToList();
        }

        private static CommandResult Report(PlanEdit edit, bool created, bool renamed)
        {
            Plan plan = edit.Plan;
            ZoneCommandService.ReportCells(plan == null ? null : "'" + plan.label + "'", PlanMarks.Kind, created, edit.Added, edit.Removed, 0, renamed,
                AgentLog.Cells(edit.Map, plan == null ? edit.Add : plan.Cells.Concat(edit.SplitOff.SelectMany(part => part.Cells))));
            return new CommandResult(created || renamed || edit.Added.Applied > 0 || edit.Removed.Applied > 0, Dto.Obj(
                Dto.Field("zone", plan == null || plan.CellCount == 0 ? null : PlanMarks.Describe(plan)),
                Dto.Field("created", created),
                Dto.Field("alsoCreated", edit.SplitOff.Count > 0 ? edit.SplitOff.Select(PlanMarks.Describe).ToArray() : null),
                Dto.Field("added", edit.Add.Count > 0 ? edit.Added.ToDto() : null),
                Dto.Field("removed", edit.Remove.Count > 0 ? edit.Removed.ToDto() : null)));
        }

        private sealed class PlanEdit
        {
            public Map Map;
            public Plan Plan;
            public string Label;
            public ColorDef Color;
            public List<IntVec3> Add;
            public List<IntVec3> Remove;
            // The plans the game made of the marks that don't touch the rest.
            public List<Plan> SplitOff;
            public readonly CellOutcomes Added = new CellOutcomes();
            public readonly CellOutcomes Removed = new CellOutcomes();
        }
    }
}
