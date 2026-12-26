using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

// How designate gives an order that goes by its class: which cells and things it asks the game's tool about, what
// counts as done before and now, when the tool ends its click, and what the reply says. The tools are the test's own,
// so they count as a mod's; the game's real ones stand in where only their rules are read.
internal static partial class Program
{
    private const string OrderMarksType = "RiMCP.Command.OrderMarks";
    private const string OrderReasonsType = "RiMCP.Command.OrderReasons";
    private const string RefusedByGame = "Not here.";
    private const int OrderRow5 = 5;
    private const int OrderRow6 = 6;
    private const int OrderRow7 = 7;
    private const int FirstOrderThing = 9100;
    private const int CellsListed = 10;
    // How many arguments tell a function's form for a cell, or for a list, from its other one.
    private const int CellArguments = 3;

    private static void RegisterOrderRunChecks()
    {
        Test("AO11_cells_ordered", () => WithMarks(CheckCellsOrdered));
        Test("AO12_click_ended", () => WithMarks(CheckClickEnded));
        Test("AO13_vein_counted", () => WithMarks(CheckVeinCounted));
        Test("AO14_building_once", () => WithMarks(CheckBuildingOnce));
        Test("AO15_together_brush", () => WithMarks(CheckTogetherBrush));
        Test("AO16_refusal_groups", CheckRefusalGroups);
        Test("AO17_order_targets", () => WithMarks(CheckOrderTargets));
        Test("AO18_order_color", CheckOrderColor);
        Test("AO19_mod_switch", () => WithMarks(CheckModSwitch));
    }

    // The order given over the map's south edge, as designate does it, and its reply.
    private static string CellsReply(Map map, object order, int width, Func<IntVec3, bool> unexplored = null)
    {
        Type type = mod.GetType("RiMCP.Command.CellOrderRun", true);
        object run = Activator.CreateInstance(type, order, map, unexplored);
        Array rects = Strip(width);
        object more = GiveOrder(order, () => type.GetMethod("InRects").Invoke(run, new object[] { rects }), () => (bool)type.GetProperty("Unfinished").GetValue(run));
        return ReplyText(type.GetMethod("Reply").Invoke(run, new[] { FormatterServices.GetUninitializedObject(mod.GetType("RiMCP.Command.CommandContext", true)), more }));
    }

    private static object GiveOrder(object order, Action mark, Func<bool> finish)
    {
        try
        {
            return order.GetType().GetMethod("Give").Invoke(order, new object[] { mark, finish });
        }
        catch (TargetInvocationException e) when (e.InnerException != null)
        {
            throw Unwrap(e.InnerException);
        }
    }

    private static string ReplyText(object response)
    {
        var envelope = Envelope(response);
        return "changed=" + envelope["changed"] + " " + Json.Serialize(envelope["data"]);
    }

    private static MarkTool NewMarkTool(Map map, DesignationDef mark)
    {
        MarkTool tool = Bare<MarkTool>();
        tool.defaultLabel = "test order";
        tool.Leaves = mark;
        tool.Mark = cell => MarkCell(map, cell.x, mark);
        tool.Refuses = cell => null;
        tool.Calls = new List<string>();
        return tool;
    }

    private static void CheckCellsOrdered()
    {
        Map map = MarkMap();
        MarkCell(map, 1, DesignationDefOf.RemoveFloor);
        MarkTool tool = NewMarkTool(map, DesignationDefOf.RemoveFloor);
        tool.Refuses = cell => cell.x == PlaceMiddle ? RefusedByGame : cell.x == OrderRow5 ? "" : null;
        tool.WarnsAt = OrderRow6;
        string reply = CellsReply(map, MenuOrder("Test", tool), PlaceMapSide + 1, cell => cell.x == 0);
        CheckGolden(reply, "changed=True {\"kind\":\"Test\",\"label\":\"Test order\",\"applied\":6,\"alreadySatisfied\":1,\"rejectedCount\":3,\"refusals\":["
            + "{\"reason\":\"Unexplored cell.\",\"count\":1,\"cells\":[{\"x\":0,\"z\":0}]},"
            + "{\"reason\":\"Not here.\",\"count\":1,\"cells\":[{\"x\":3,\"z\":0}]},"
            + "{\"reason\":\"The game does not allow this order here, and does not say why.\",\"count\":1,\"cells\":[{\"x\":5,\"z\":0}]}],\"outsideMap\":1}",
            "cells of every outcome");
        CheckGolden(string.Join(" ", tool.Calls.ToArray()), "ask2 mark2 warn2 ask3 ask4 mark4 warn4 ask5 ask6 mark6 warn6 ask7 mark7 ask8 mark8 ask9 mark9 end",
            "the tool is never asked about an unexplored cell or one it has marked, warns once, and ends its click once");
        CheckGolden(CellsReply(map, MenuOrder("Test", tool), 1), "changed=True {\"kind\":\"Test\",\"label\":\"Test order\",\"applied\":1,\"alreadySatisfied\":0,\"rejectedCount\":0}", "a reply without refusals leaves them out");
        CheckGolden(CellsReply(map, MenuOrder("Test", tool), 1), "changed=False {\"kind\":\"Test\",\"label\":\"Test order\",\"applied\":0,\"alreadySatisfied\":1,\"rejectedCount\":0}", "again changes nothing");
    }

    // The game gives most warnings when the click ends well. Ending one that did nothing plays its failure and may
    // show a refusal, so that is never done.
    private static void CheckClickEnded()
    {
        Map map = MarkMap();
        MarkTool refusing = NewMarkTool(map, DesignationDefOf.RemoveFloor);
        refusing.Refuses = cell => RefusedByGame;
        CellsReply(map, MenuOrder("Test", refusing), PlaceMiddle);
        Check(refusing.Calls.All(call => call.StartsWith("ask", StringComparison.Ordinal)), "nothing marked, so no click to end: " + string.Join(" ", refusing.Calls.ToArray()));
        MarkTool failing = NewMarkTool(map, DesignationDefOf.RemoveFloor);
        failing.Mark = cell =>
        {
            if (cell.x == PlaceMiddle)
            {
                throw new InvalidOperationException("the tool failed");
            }
            MarkCell(map, cell.x, DesignationDefOf.RemoveFloor);
        };
        bool failed = false;
        try
        {
            CellsReply(map, MenuOrder("Test", failing), OrderRow5);
        }
        catch (InvalidOperationException)
        {
            failed = true;
        }
        Check(failed && failing.Calls.Last() == "end", "a tool that fails half way still ends its click for what it marked: " + string.Join(" ", failing.Calls.ToArray()));
    }

    // Marking one cell of a vein marks all of it, so the cells after it are found marked by this very call.
    private static void CheckVeinCounted()
    {
        Map map = MarkMap();
        MarkCell(map, 0, DesignationDefOf.MineVein);
        MarkTool vein = NewMarkTool(map, DesignationDefOf.MineVein);
        vein.Mark = cell => Enumerable.Range(cell.x, PlaceMiddle).ToList().ForEach(x => MarkCell(map, x, DesignationDefOf.MineVein));
        string reply = CellsReply(map, MenuOrder("Vein", vein), PlaceMiddle + 1);
        CheckGolden(reply, "changed=True {\"kind\":\"Vein\",\"label\":\"Test order\",\"applied\":3,\"alreadySatisfied\":1,\"rejectedCount\":0}", "the vein's cells count as marked now, the one before as marked already");
        CheckGolden(string.Join(" ", vein.Calls.ToArray()), "ask1 mark1 warn1 end", "and the tool marks it once");
    }

    // A painted building three cells wide with paint to come off, by the game's rule for its remove-paint tool.
    private static void CheckBuildingOnce()
    {
        WithOrderGame((sight, map) =>
        {
            Building table = OrderBuilding(sight, map, 0, PlaceMiddle);
            table.def.building.paintable = true;
            SetHidden(table, typeof(Building), "paintColorDef", new ColorDef { defName = "Structure_Red" });
            Designator_RemovePaint tool = Bare<Designator_RemovePaint>();
            tool.defaultLabel = "remove paint";
            object order = MenuOrder("RemovePaint", tool);
            Func<int, bool> holds = x => HoldsAt(order, map, x);
            Check(!holds(0) && !holds(1), "paint still on it");
            MarkCell(map, 1, DesignationDefOf.RemovePaintFloor);
            Check(!holds(1), "a mark on the floor under it does not take the building's paint off");
            MarkThing(map, table, DesignationDefOf.RemovePaintBuilding);
            Check(holds(0) && holds(1), "one mark holds for all its cells");
            string reply = CellsReply(map, order, PlaceMiddle);
            CheckGolden(reply, "changed=False {\"kind\":\"RemovePaint\",\"label\":\"Remove paint\",\"applied\":0,\"alreadySatisfied\":1,\"rejectedCount\":0}", "a building three cells wide counts once");
        });
    }

    private static bool HoldsAt(object order, Map map, int x)
    {
        MethodInfo holds = mod.GetType(OrderMarksType, true).GetMethods(Static).Single(method => method.Name == "Holds" && method.GetParameters().Length == CellArguments);
        return (bool)holds.Invoke(null, new object[] { order, map, new IntVec3(x, 0, 0) });
    }

    // A tool that does its cells in one call, as zone tools do, gets those the game takes, and ends the click itself.
    private static void CheckTogetherBrush()
    {
        Map map = MarkMap();
        TogetherTool tool = Bare<TogetherTool>();
        tool.defaultLabel = "test order";
        tool.Calls = new List<string>();
        tool.Refuses = cell => cell.x == 1 ? RefusedByGame : null;
        string reply = CellsReply(map, MenuOrder("Together", tool), PlaceMiddle, cell => cell.x == PlaceMapLast);
        CheckGolden(reply, "changed=True {\"kind\":\"Together\",\"label\":\"Test order\",\"applied\":2,\"alreadySatisfied\":0,\"rejectedCount\":1,\"refusals\":[{\"reason\":\"Not here.\",\"count\":1,\"cells\":[{\"x\":1,\"z\":0}]}]}", "the cells it took");
        CheckGolden(string.Join(" ", tool.Calls.ToArray()), "ask0 ask1 ask2 all:0,2", "one call, and no second end of the click");
        tool.Calls.Clear();
        tool.Refuses = cell => RefusedByGame;
        CellsReply(map, MenuOrder("Together", tool), 1);
        CheckGolden(string.Join(" ", tool.Calls.ToArray()), "ask0", "no call for no cells");
    }

    private static string GroupedRefusals(params int[] counts)
    {
        object outcomes = Activator.CreateInstance(mod.GetType("RiMCP.Command.CellOutcomes", true), true);
        MethodInfo reject = outcomes.GetType().GetMethod("Reject");
        for (int reason = 0; reason < counts.Length; reason++)
        {
            for (int x = 0; x < counts[reason]; x++)
            {
                reject.Invoke(outcomes, new object[] { new IntVec3(x, 0, reason), "reason " + reason });
            }
        }
        var rows = (object[])outcomes.GetType().GetMethod("Refusals").Invoke(outcomes, null);
        return rows == null ? "none" : string.Join(" ", rows.Cast<Dictionary<string, object>>().Select(row => row["reason"] + ":" + row["count"] + "/" + ((object[])row["cells"]).Length).ToArray());
    }

    private static void CheckRefusalGroups()
    {
        CheckGolden(GroupedRefusals(), "none", "no refusals");
        CheckGolden(GroupedRefusals(1, CellsListed, CellsListed + 1), "reason 2:11/10 reason 1:10/10 reason 0:1/1", "the commonest first, every cell counted and ten listed");
        CheckGolden(GroupedRefusals(1, 1), "reason 0:1/1 reason 1:1/1", "equal ones as they came");
    }

    private static string TargetRefusal(int status, object order, bool byIds, string defName)
    {
        return CommandRefusal(status, () => order.GetType().GetMethod("RequireTargets").Invoke(order, new object[] { byIds, defName }));
    }

    private static void CheckOrderTargets()
    {
        object floor = MenuOrder("RemoveFloor", Bare<Designator_RemoveFloor>());
        CheckGolden(TargetRefusal(DesignateBadRequest, floor, true, null), "RemoveFloor marks cells: give rects.", "ids for an order on cells");
        CheckGolden(TargetRefusal(DesignateBadRequest, floor, false, "Steel"), "RemoveFloor marks the cells of rects, whatever is on them: leave out defName.", "a def for one");
        object paint = MenuOrder("RemovePaint", Bare<Designator_RemovePaint>());
        CheckGolden(TargetRefusal(DesignateBadRequest, paint, false, "Wall"), "RemovePaint marks the cells of rects, whatever is on them: leave out defName.", "a def for rectangles of an order on both");
        CheckGolden(TargetRefusal(DesignateBadRequest, MenuOrder("Open", Bare<Designator_Open>()), false, null), "Open takes thingIds only: a rectangle could open every ancient casket in it.", "a rectangle to open");
        CheckGolden(TargetRefusal(DesignateBadRequest, MenuOrder("Adopt", Bare<Designator_Adopt>()), false, null), "Adopt takes thingIds only: it takes effect at once and cannot be taken back.", "a rectangle to adopt");
        CheckGolden(TargetRefusal(DesignateConflict, MenuOrder("Fixed", new FixedTool("rock")), false, null), "Fixed is a button and marks no cells or things, so designate cannot give it.", "a mod's button");
        var fits = new[]
        {
            new object[] { floor, false, null }, new object[] { paint, true, "Wall" }, new object[] { paint, false, null },
            new object[] { MenuOrder("Strip", Bare<Designator_Strip>()), false, "Corpse_Human" }, new object[] { MenuOrder("Open", Bare<Designator_Open>()), true, null }
        };
        foreach (object[] fit in fits)
        {
            fit[0].GetType().GetMethod("RequireTargets").Invoke(fit[0], new[] { fit[1], fit[2] });
        }
        Func<Designator, bool> takesDown = tool => (bool)mod.GetType(MenuOrderType, true).GetProperty("TakesDown").GetValue(MenuOrder("x", tool));
        Check(takesDown(Bare<Designator_DeconstructConduit>()) && !takesDown(Bare<Designator_Claim>()), "taking up conduits is checked for the power it cuts");
    }

    private static void CheckOrderColor()
    {
        ColorDef red = new ColorDef { defName = "Structure_RegressionRed", colorType = ColorType.Structure, displayOrder = 1 };
        ColorDef blue = new ColorDef { defName = "Structure_RegressionBlue", colorType = ColorType.Structure, displayOrder = 2 };
        ColorDef hair = new ColorDef { defName = "RegressionHair", colorType = ColorType.Hair };
        foreach (ColorDef color in new[] { red, blue, hair }.Where(color => DefDatabase<ColorDef>.GetNamedSilentFail(color.defName) == null))
        {
            DefDatabase<ColorDef>.Add(color);
        }
        Designator_PaintFloor tool = Bare<Designator_PaintFloor>();
        object order = MenuOrder("PaintFloor", tool);
        Action<object, string> set = (to, name) => to.GetType().GetMethod("SetColor").Invoke(to, new object[] { name });
        foreach (string wrong in new[] { null, " ", "RegressionHair", "red" })
        {
            CheckGolden(CommandRefusal(DesignateBadRequest, () => set(order, wrong)), "Field 'color' must be one of Structure_RegressionRed, Structure_RegressionBlue.", "paint of color " + wrong);
        }
        set(order, " structure_regressionBLUE ");
        Check(order.GetType().GetProperty("Color").GetValue(order) == blue && ((FieldInfo)mod.GetType(MenuOrderType, true).GetField("PaintColor", Static).GetValue(null)).GetValue(tool) == blue, "the tool paints in the color asked for");
        object floor = MenuOrder("RemoveFloor", Bare<Designator_RemoveFloor>());
        CheckGolden(CommandRefusal(DesignateBadRequest, () => set(floor, "Structure_RegressionRed")), "Only the paint orders, PaintFloor and PaintBuilding, take a color.", "a color for another order");
        set(floor, null);
    }

    // The test's tool is a mod's, so it obeys the player's switch for mods and waits while the player picks a target.
    // The game's own tools touch neither the selection nor the targeting, so they go ahead.
    private static void CheckModSwitch()
    {
        Map map = MarkMap();
        MarkTool tool = NewMarkTool(map, DesignationDefOf.RemoveFloor);
        object order = MenuOrder("Test", tool);
        FieldInfo settingsField = mod.GetType("RiMCP.Bridge.BridgeRuntime", true).GetField("settings", Static);
        FieldInfo targeting = mod.GetType("RiMCP.Command.Targets", true).GetField("Active", Static);
        object saved = settingsField.GetValue(null), savedTargeting = targeting.GetValue(null);
        object settings = Activator.CreateInstance(mod.GetType("RiMCP.Settings.RiMCPSettings", true));
        settings.GetType().GetField("AllowModActions").SetValue(settings, false);
        bool gave = false;
        try
        {
            settingsField.SetValue(null, settings);
            Check(CommandRefusal(Forbidden, () => CellsReply(map, order, 1)).Contains("off in RimMCP settings") && tool.Calls.Count == 0, "a mod's order is refused while mods' buttons are off, and its tool is not used");
            GiveOrder(MenuOrder("RemoveFloor", Bare<Designator_RemoveFloor>()), () => gave = true, () => false);
            Check(gave, "the game's own order does not go by that switch");
            settingsField.SetValue(null, saved);
            targeting.SetValue(null, (Func<bool>)(() => true));
            Check(CommandRefusal(DesignateConflict, () => CellsReply(map, order, 1)).Contains("choosing a target") && tool.Calls.Count == 0, "a mod's order waits for the player's targeting");
            gave = false;
            GiveOrder(MenuOrder("RemoveFloor", Bare<Designator_RemoveFloor>()), () => gave = true, () => false);
            Check(gave, "the game's own does not");
        }
        finally
        {
            settingsField.SetValue(null, saved);
            targeting.SetValue(null, savedTargeting);
        }
    }
}

// A cell tool that writes down what is asked of it, and marks as told.
internal sealed class MarkTool : Designator
{
    private const int Never = -1;

    internal List<string> Calls { get; set; }
    internal DesignationDef Leaves { get; set; }
    internal Action<IntVec3> Mark { get; set; }
    // Null for a cell it takes, empty for one it refuses without a reason.
    internal Func<IntVec3, string> Refuses { get; set; }
    internal int WarnsAt { get; set; } = Never;
    // What ending a click that marked something brings.
    internal Action Ends { get; set; }

    protected override DesignationDef Designation
    {
        get { return Leaves; }
    }

    public override AcceptanceReport CanDesignateCell(IntVec3 loc)
    {
        Calls.Add("ask" + loc.x);
        string refusal = Refuses(loc);
        return refusal == null ? AcceptanceReport.WasAccepted : new AcceptanceReport(refusal);
    }

    public override void DesignateSingleCell(IntVec3 c)
    {
        Calls.Add("mark" + c.x);
        Mark(c);
    }

    public override bool ShowWarningForCell(IntVec3 c)
    {
        Calls.Add("warn" + c.x);
        return c.x == WarnsAt;
    }

    protected override void FinalizeDesignationSucceeded()
    {
        Calls.Add("end");
        Ends?.Invoke();
    }

    protected override void FinalizeDesignationFailed()
    {
        Calls.Add("fail");
    }
}

// A tool that does all its cells in one call, as the game's zone tools do.
internal sealed class TogetherTool : Designator
{
    internal List<string> Calls { get; set; }
    internal Func<IntVec3, string> Refuses { get; set; }

    public override AcceptanceReport CanDesignateCell(IntVec3 loc)
    {
        Calls.Add("ask" + loc.x);
        string refusal = Refuses(loc);
        return refusal == null ? AcceptanceReport.WasAccepted : new AcceptanceReport(refusal);
    }

    public override void DesignateMultiCell(IEnumerable<IntVec3> cells)
    {
        Calls.Add("all:" + string.Join(",", cells.Select(cell => cell.x)));
    }

    protected override void FinalizeDesignationSucceeded()
    {
        Calls.Add("end");
    }
}
