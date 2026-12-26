using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;

// What designate calls the game's orders: which go by a short name, which another tool gives, which it gives itself
// and what those take, and a mod's among them. Every order class in the game is accounted for, so one added by an
// update is noticed.
internal static partial class Program
{
    private const string OrderNamesType = "RiMCP.Command.OrderNames";
    private const string MenuOrderType = "RiMCP.Command.MenuOrder";
    private const string ArchitectOrdersType = "RiMCP.Read.ArchitectOrders";
    private const string OrderPrefix = "Designator_";

    // Things to build, tools inside another tool, and brushes the game hands out only from a selected zone, plan or ship.
    private static readonly string[] NotOnMenu =
    {
        "Build", "Dropdown", "EmptySpace", "Eyedropper", "Install", "MoveGravship", "Replant", "Plan_Copy", "Plan_CopySelection", "Plan_CopySelectionPaste",
        "Plan_Expand", "Plan_Shrink", "ZoneAdd_Fishing_Expand", "ZoneAdd_Growing_Expand", "ZoneAddStockpile_Expand", "ZoneDelete_Shrink"
    };

    private static readonly string[] OfferedNames = { "Strip", "Claim" };

    // The orders the schema names besides the short ones.
    private static readonly string[] DescribedOrders =
    {
        "RemoveFloor", "RemoveFoundation", "SmoothSurface", "PaintFloor", "PaintBuilding", "RemovePaint", "Claim", "Strip", "Open", "Hunt", "Tame", "MineVein", "EjectFuel", "ExtractTree"
    };

    // Every order that goes by its class: the row search_defs gives for it, without its label.
    private const string OwnOrders =
        "Adopt takes=thingIds"
        + " | Claim takes=rects,thingIds"
        + " | DeconstructConduit takes=rects,thingIds reverse=cancel"
        + " | EjectFuel takes=rects,thingIds reverse=cancel"
        + " | ExtractSkull takes=rects,thingIds reverse=cancel"
        + " | ExtractTree takes=rects,thingIds reverse=cancel"
        + " | FillIn takes=rects,thingIds reverse=cancel"
        + " | Hunt takes=rects,thingIds reverse=cancel"
        + " | MineVein takes=rects,thingIds reverse=cancel"
        + " | Open takes=thingIds reverse=cancel"
        + " | PaintBuilding takes=rects,thingIds needs=color reverse=cancel,RemovePaint"
        + " | PaintFloor takes=rects needs=color reverse=cancel,RemoveFloorPaint"
        + " | RemoveFloor takes=rects reverse=cancel,place_floor"
        + " | RemoveFloorPaint takes=rects reverse=cancel,PaintFloor"
        + " | RemoveFoundation takes=rects reverse=cancel,place_floor"
        + " | RemovePaint takes=rects,thingIds reverse=cancel,PaintBuilding,PaintFloor"
        + " | SmoothSurface takes=rects reverse=cancel"
        + " | Strip takes=rects,thingIds reverse=cancel"
        + " | Tame takes=rects,thingIds reverse=cancel";

    private static void RegisterOrderNameChecks()
    {
        Test("AO3_orders_classified", () => WithMarks(CheckOrdersClassified));
        Test("AO4_order_names", CheckOrderNames);
        Test("AO5_other_tools", CheckOtherTools);
        Test("AO6_order_schema", CheckOrderSchema);
        Test("AO7_protected_members", CheckOrderMembers);
        Test("AO8_menu_tools", CheckMenuTools);
        Test("AO9_mod_rows", () => WithMarks(CheckModRows));
        Test("AO10_button_advice", CheckButtonAdvice);
    }

    private static List<Type> OrderClasses()
    {
        Type[] types;
        try { types = typeof(Pawn).Assembly.GetTypes(); }
        catch (ReflectionTypeLoadException e) { types = e.Types; }
        return types.Where(type => type != null && typeof(Designator).IsAssignableFrom(type) && !type.IsAbstract).OrderBy(type => type.Name, StringComparer.Ordinal).ToList();
    }

    private static string ShortNameOf(Type order)
    {
        return (string)Invoke(OrderNamesType, "ShortName", order);
    }

    private static object InsteadOf(Type order)
    {
        return Invoke(OrderNamesType, "Instead", order);
    }

    private static object MenuOrder(string name, Designator tool)
    {
        return Activator.CreateInstance(mod.GetType(MenuOrderType, true), name, tool);
    }

    // The row without its label, as "name key=value ...".
    private static string OrderRow(string name, Designator tool)
    {
        tool.defaultLabel = "label";
        var row = (Dictionary<string, object>)Invoke(ArchitectOrdersType, "Row", MenuOrder(name, tool));
        return row["order"] + string.Concat(row.Where(each => each.Key != "order" && each.Key != "label")
            .Select(each => " " + each.Key + "=" + (each.Value is string[] many ? string.Join(",", many) : each.Value)).ToArray());
    }

    private static Designator BareTool(Type type)
    {
        return (Designator)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(type);
    }

    private static void CheckOrdersClassified()
    {
        List<Type> classes = OrderClasses();
        List<Type> own = classes.Where(type => ShortNameOf(type) == null && InsteadOf(type) == null && !NotOnMenu.Contains(type.Name.Substring(OrderPrefix.Length))).ToList();
        string rows = string.Join(" | ", own.Select(type => OrderRow(type.Name.Substring(OrderPrefix.Length), BareTool(type))).ToArray());
        CheckGolden(rows, OwnOrders, "the game's orders that go by their class");
        string gone = NotOnMenu.FirstOrDefault(name => classes.All(type => type.Name != OrderPrefix + name));
        Check(gone == null, "the list of classes left out names one the game lacks: " + gone);
    }

    private static string OrderCalled(string kind)
    {
        return (string)Invoke(OrderNamesType, "Require", kind);
    }

    private static string NameAmong(Type order, params Type[] others)
    {
        return (string)Invoke(OrderNamesType, "Of", order, others.Concat(new[] { order }).ToList());
    }

    private static void CheckOrderNames()
    {
        Check(OrderCalled(" plantsCUT ") == "cut" && OrderCalled("Designator_Uninstall") == "uninstall" && OrderCalled("RimWorld.Designator_Cancel") == "cancel", "the menu's class is another word for the short name");
        Check(OrderCalled("Designator_RemoveFloor") == "RemoveFloor" && OrderCalled("SomeMod.Designator_Dig") == "SomeMod.Designator_Dig", "other names pass on, without the game's prefix");
        Check(NameAmong(typeof(Designator_RemoveFloor)) == "RemoveFloor" && NameAmong(typeof(Designator_PlantsHarvestWood)) == "chopWood", "an order is listed by the name the call takes");
        Check(NameAmong(typeof(Designator_RegressionDig)) == "RegressionDig", "so is a mod's");
        Check(NameAmong(typeof(Designator_RegressionDig), typeof(OtherRegressionMod.Designator_RegressionDig)) == "Designator_RegressionDig", "two mods' of one name go by their full type names");
        Check(NameAmong(Bare<OtherRegressionMod.Designator_RegressionDig>().GetType(), typeof(Designator_RegressionDig)) == "OtherRegressionMod.Designator_RegressionDig", "both of them");
        Check(NameAmong(Bare<OtherRegressionMod.Designator_Claim>().GetType(), typeof(Designator_Claim)) == "OtherRegressionMod.Designator_Claim", "a mod's that shares a name with the game's does too");
        Check(NameAmong(typeof(Designator_Claim), typeof(OtherRegressionMod.Designator_Claim)) == "Claim", "and the game's keeps the plain name");
        Check(NameAmong(typeof(OtherRegressionMod.Designator_Haul)) == "OtherRegressionMod.Designator_Haul", "a short name stays the game's even when the scenario takes its order off the menu");
        CheckGolden((string)Invoke(OrderNamesType, "Unknown", "dig", OfferedNames),
            "The game offers no order 'dig' now. Field 'kind' takes forbid, unforbid, haul, cut, harvest, chopWood, mine, deconstruct, uninstall, cancel, Claim, Strip.", "an unknown order");
        var kinds = ((Array)mod.GetType(DesignationService, true).GetField("Kinds", Static).GetValue(null)).Cast<object>().Select(kind => Field<string>(kind, "Name"));
        var names = ((IDictionary)mod.GetType(OrderNamesType, true).GetField("ShortNames", Static).GetValue(null)).Values.Cast<string>();
        Check(kinds.OrderBy(name => name, StringComparer.Ordinal).SequenceEqual(names.OrderBy(name => name, StringComparer.Ordinal)), "every short name has its own rules in designate, and the other way round");
    }

    // Every order another tool gives is refused before the targets are looked at, and names a tool there is.
    private static void CheckOtherTools()
    {
        var tools = new HashSet<string>(((IEnumerable)mod.GetType("RiMCP.Shared.ToolManifest", true).GetProperty("McpTools", Static).GetValue(null)).Cast<object>().Select(tool => Field<string>(tool, "Name")));
        var elsewhere = (IDictionary)mod.GetType(OrderNamesType, true).GetField("Elsewhere", Static).GetValue(null);
        foreach (Type order in elsewhere.Keys)
        {
            string tool = Field<string>(elsewhere[order], "Tool");
            Check(tool == null ? order == typeof(Designator_ZoneAdd_Fishing) : tools.Contains(tool), order.Name + " names a tool there is: " + tool);
            string name = order.Name.Substring(OrderPrefix.Length);
            string refusal = CommandRefusal(DesignateConflict, () => OrderCalled(name));
            Check(refusal.StartsWith("designate does not do " + name + ": ", StringComparison.Ordinal) && refusal.EndsWith(".", StringComparison.Ordinal) && (tool == null || refusal.Contains(": use " + tool + " ")), refusal);
        }
        ExpectDesignateRefusal("{\"kind\":\"areanoroof\"}", DesignateConflict, "designate does not do AreaNoRoof: use set_area with areaId noRoof and add.");
        ExpectDesignateRefusal("{\"kind\":\"AreaIgnoreRoof\"}", DesignateConflict, "designate does not do AreaIgnoreRoof: use set_area twice with remove: areaId buildRoof, then noRoof.");
        ExpectDesignateRefusal("{\"kind\":\"ZoneAdd_Fishing\"}", DesignateConflict, "designate does not do ZoneAdd_Fishing: set_zone does not make fishing zones yet.");
        ExpectDesignateRefusal("{\"kind\":\"Slaughter\"}", DesignateConflict, "designate does not do Slaughter: use designate_animal with action slaughter.");
        CheckGolden(OrderRow("AreaNoRoof", Bare<Designator_AreaNoRoof>()), "AreaNoRoof useInstead=set_area with areaId noRoof and add", "the row of an order another tool gives");
        CheckGolden(OrderRow("ZoneAdd_Fishing", Bare<Designator_ZoneAdd_Fishing>()), "ZoneAdd_Fishing unsupported=set_zone does not make fishing zones yet.", "the row of one no tool gives");
    }

    // kind is open, so its description has to name the short names, and color has to reach the bridge.
    private static void CheckOrderSchema()
    {
        object spec = Tool("designate");
        var kind = (Dictionary<string, object>)ToolProperties(spec)["kind"];
        string described = (string)kind["description"];
        var names = ((IDictionary)mod.GetType(OrderNamesType, true).GetField("ShortNames", Static).GetValue(null)).Values.Cast<string>();
        string missing = names.FirstOrDefault(name => !described.Contains(name));
        Check(!kind.ContainsKey("enum") && missing == null, "kind takes any order and its description names every short one: " + missing);
        List<Type> classes = OrderClasses();
        string unknown = DescribedOrders.FirstOrDefault(name => !described.Contains(name) || classes.All(type => type.Name != OrderPrefix + name));
        Check(unknown == null, "the other orders it names are the game's: " + unknown);
        Check(ToolProperties(spec).ContainsKey("color") && Field<string[]>(spec, "BodyKeys").Contains("color"), "color is in the schema and sent in the body");
    }

    // Reached by name, so a rename in the game would only show when an order is given.
    private static void CheckOrderMembers()
    {
        Type order = mod.GetType(MenuOrderType, true);
        Check(mod.GetType("RiMCP.Command.OrderMarks", true).GetField("OwnMark", Static).GetValue(null) != null, "the mark a tool leaves can be read");
        Check(order.GetField("PaintColor", Static).GetValue(null) != null && order.GetField("PaintColors", Static).GetValue(null) != null, "a paint tool's color can be read and set");
    }

    private static void CheckMenuTools()
    {
        var shown = Bare<Designator_RegressionDig>();
        shown.isOrder = true;
        var fresh = (Designator)Invoke(ArchitectOrdersType, "Fresh", shown);
        Check(fresh != shown && fresh.GetType() == shown.GetType() && fresh.isOrder, "the menu's own tool is left alone, and a new one like it is used");
        var fixedTool = new FixedTool("rock");
        Check(Invoke(ArchitectOrdersType, "Fresh", fixedTool) == fixedTool, "one that cannot be made anew is used itself");
        var again = Bare<Designator_RegressionDig>();
        var once = (List<Designator>)Invoke(ArchitectOrdersType, "OnePerClass", new List<Designator> { shown, fixedTool, again });
        Check(once.Count == 2 && once[0] == shown && once[1] == fixedTool, "an order on several pages is one order, taken from the first");
    }

    private static void CheckModRows()
    {
        CheckGolden(OrderRow("RegressionDig", Bare<Designator_RegressionDig>()), "RegressionDig takes=rects", "a mod's cell order");
        CheckGolden(OrderRow("Haul", Bare<OtherRegressionMod.Designator_Haul>()), "Haul takes=rects,thingIds reverse=cancel", "a mod's thing order, whose mark goes by its name");
        CheckGolden(OrderRow("Fixed", new FixedTool("rock")), "Fixed unsupported=Fixed is a button and marks no cells or things, so designate cannot give it.", "a mod's button");
    }

    private static void CheckButtonAdvice()
    {
        Func<Type, string> advice = type => (string)Invoke(OrderNamesType, "ButtonRefusal", type);
        Check(advice(typeof(Designator_Cancel)) == "An order of the Architect menu: use designate.", "an order designate gives");
        Check(advice(typeof(Designator_ZoneDelete_Shrink)).Contains("use set_zone") && advice(typeof(Designator_ZoneAdd_Growing_Expand)).Contains("use set_zone"), "a zone's own brushes are set_zone's");
        Check(advice(typeof(Designator_Plan_CopySelection)).Contains("use set_zone") && advice(typeof(Designator_AreaNoRoof)).Contains("use set_area"), "a plan's and an area's");
        Check(advice(typeof(Designator_ZoneAdd_Fishing_Expand)) == "An order of the Architect menu: set_zone does not make fishing zones yet.", "no tool is named where there is none");
    }
}

// A mod's order for cells.
internal class Designator_RegressionDig : Designator
{
    public override AcceptanceReport CanDesignateCell(IntVec3 loc)
    {
        return true;
    }

    public override void DesignateSingleCell(IntVec3 c)
    {
    }
}

// A mod's tool that only works as the menu made it, and marks nothing.
internal sealed class FixedTool : Designator
{
    public FixedTool(string what)
    {
        defaultLabel = what;
    }

    public override AcceptanceReport CanDesignateCell(IntVec3 loc)
    {
        return false;
    }
}

// Another mod, with classes named like the first one's and the game's.
namespace OtherRegressionMod
{
    internal sealed class Designator_RegressionDig : global::Designator_RegressionDig
    {
    }

    internal sealed class Designator_Claim : global::Designator_RegressionDig
    {
    }

    internal sealed class Designator_Haul : global::Designator_RegressionDig
    {
        public override AcceptanceReport CanDesignateThing(Thing t)
        {
            return true;
        }

        public override void DesignateThing(Thing t)
        {
        }
    }
}
