using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

// Orders kept on cells, such as a floor to take up: which of them designate cancel takes back, and how its reply and
// the agent log count them. The map is a bare one whose marks are put straight into the game's own lists, since adding
// one throws dust that needs the engine. Unexplored cells are told apart by argument: see PlayerSightChecks.
internal static partial class Program
{
    private const string CellMarksType = "RiMCP.Command.CellMarks";

    // The game's marks this file and OrderRunChecks use, by name, and whether each goes on a thing.
    private static readonly Dictionary<string, TargetType> MarkKinds = new Dictionary<string, TargetType>
    {
        { "Mine", TargetType.Cell }, { "MineVein", TargetType.Cell }, { "SmoothWall", TargetType.Cell }, { "SmoothFloor", TargetType.Cell },
        { "RemoveFloor", TargetType.Cell }, { "RemoveFoundation", TargetType.Cell }, { "PaintFloor", TargetType.Cell }, { "RemovePaintFloor", TargetType.Cell },
        { "PaintBuilding", TargetType.Thing }, { "RemovePaintBuilding", TargetType.Thing }, { "Strip", TargetType.Thing }, { "Uninstall", TargetType.Thing },
        { "Deconstruct", TargetType.Thing }, { "Haul", TargetType.Thing }, { "Hunt", TargetType.Thing }, { "Tame", TargetType.Thing }, { "Slaughter", TargetType.Thing }, { "ReleaseAnimalToWild", TargetType.Thing }, { "Open", TargetType.Thing },
        { "EjectFuel", TargetType.Thing }, { "ExtractTree", TargetType.Thing }, { "ExtractSkull", TargetType.Thing }, { "FillIn", TargetType.Thing }
    };

    private static void RegisterCellMarkChecks()
    {
        Test("AO1_cell_marks", () => WithMarks(CheckCellMarks));
        Test("AO2_cancel_reply", () => WithMarks(CheckCancelReply));
    }

    // Runs with the game's mark defs in place, known to its def list as well as by name, and puts back what was there.
    private static void WithMarks(Action action)
    {
        Dictionary<FieldInfo, object> before = MarkKinds.Keys.ToDictionary(name => typeof(DesignationDefOf).GetField(name), name => typeof(DesignationDefOf).GetField(name).GetValue(null));
        foreach (KeyValuePair<string, TargetType> kind in MarkKinds)
        {
            typeof(DesignationDefOf).GetField(kind.Key).SetValue(null, MarkDef(kind.Key, kind.Value));
        }
        try
        {
            action();
        }
        finally
        {
            foreach (KeyValuePair<FieldInfo, object> each in before)
            {
                each.Key.SetValue(null, each.Value);
            }
            LogCall("Reset");
        }
    }

    private static DesignationDef MarkDef(string name, TargetType target)
    {
        DesignationDef known = DefDatabase<DesignationDef>.GetNamedSilentFail(name);
        if (known != null)
        {
            return known;
        }
        DesignationDef def = new DesignationDef { defName = name, targetType = target, designateCancelable = true };
        DefDatabase<DesignationDef>.Add(def);
        return def;
    }

    // PlaceMap with room for marks, on its cells and on its things.
    private static Map MarkMap()
    {
        return AddMarks(PlaceMap());
    }

    private static Map AddMarks(Map map)
    {
        DesignationManager marks = (DesignationManager)FormatterServices.GetUninitializedObject(typeof(DesignationManager));
        SetHidden(marks, typeof(DesignationManager), "map", map);
        SetHidden(marks, typeof(DesignationManager), "designationsAtCell", new List<Designation>[PlaceMapSide * PlaceMapSide]);
        SetHidden(marks, typeof(DesignationManager), "thingDesignations", new Dictionary<Thing, List<Designation>>());
        SetHidden(marks, typeof(DesignationManager), "designationsByDef", new DefMap<DesignationDef, List<Designation>>());
        SetHidden(marks, typeof(DesignationManager), "designationMatriciesDirty", new DefMap<DesignationDef, bool>());
        map.designationManager = marks;
        return map;
    }

    private static Designation MarkCell(Map map, int x, DesignationDef def, ColorDef color = null)
    {
        var cell = new IntVec3(x, 0, 0);
        var mark = new Designation(cell, def, color) { designationManager = map.designationManager };
        var cells = (List<Designation>[])Hidden(map.designationManager, "designationsAtCell");
        int index = map.cellIndices.CellToIndex(cell);
        (cells[index] = cells[index] ?? new List<Designation>()).Add(mark);
        map.designationManager.designationsByDef[def].Add(mark);
        return mark;
    }

    private static Designation MarkThing(Map map, Thing thing, DesignationDef def, ColorDef color = null)
    {
        var mark = new Designation(thing, def, color) { designationManager = map.designationManager };
        var things = (Dictionary<Thing, List<Designation>>)Hidden(map.designationManager, "thingDesignations");
        if (!things.TryGetValue(thing, out List<Designation> marks))
        {
            things[thing] = marks = new List<Designation>();
        }
        marks.Add(mark);
        map.designationManager.designationsByDef[def].Add(mark);
        return mark;
    }

    private static object Hidden(object owner, string field)
    {
        return owner.GetType().GetField(field, PlaceInstance).GetValue(owner);
    }

    private static string MarksTaken(Map map, int x, bool explored)
    {
        var marks = (IEnumerable<Designation>)Invoke(CellMarksType, "Cancelable", map, new IntVec3(x, 0, 0), explored);
        return string.Join(",", marks.Select(mark => mark.def.defName).ToArray());
    }

    private static void CheckCellMarks()
    {
        Map map = MarkMap();
        MarkCell(map, 0, DesignationDefOf.RemoveFloor);
        MarkCell(map, 0, DesignationDefOf.PaintFloor);
        Building wall = Bare<Building>();
        wall.def = PlaceWallDef();
        map.thingGrid.ThingsListAt(IntVec3.Zero).Add(wall);
        MarkThing(map, wall, DesignationDefOf.Deconstruct);
        CheckGolden(MarksTaken(map, 0, true), "RemoveFloor,PaintFloor", "the cell's own orders, not those on the thing in it");
        MarkCell(map, 1, DesignationDefOf.Mine);
        MarkCell(map, 1, DesignationDefOf.MineVein);
        MarkCell(map, 1, DesignationDefOf.SmoothWall);
        CheckGolden(MarksTaken(map, 1, true), "", "explored rock is a thing, which cancel takes by itself");
        CheckGolden(MarksTaken(map, 1, false), "Mine,MineVein,SmoothWall", "unexplored rock can only be reached by its cell");
        DesignationDefOf.SmoothFloor.designateCancelable = false;
        MarkCell(map, 2, DesignationDefOf.SmoothFloor);
        CheckGolden(MarksTaken(map, 2, true), "", "a mark the game does not let anyone cancel stays");
        DesignationDefOf.SmoothFloor.designateCancelable = true;
        CheckGolden(MarksTaken(map, 2, true), "SmoothFloor", "one it does goes");
    }

    // cancel over a strip of the map's south edge, through the same run as the tool, with its reply and log line.
    private static string CancelStrip(Map map, int width, ThingDef only)
    {
        Type service = mod.GetType(DesignationService, true);
        object kind = ((Array)service.GetField("Kinds", Static).GetValue(null)).Cast<object>().Single(each => Field<string>(each, "Name") == "cancel");
        Designator nothing = Bare<NothingTool>();
        object run = Activator.CreateInstance(service.GetNestedType("DesignationRun", BindingFlags.NonPublic), kind, nothing, map, only);
        LogCall("Reset");
        LogCall("Begin", "designate", "c");
        run.GetType().GetMethod("InRects").Invoke(run, new object[] { Strip(width) });
        run.GetType().GetMethod("Log").Invoke(run, null);
        object context = FormatterServices.GetUninitializedObject(mod.GetType("RiMCP.Command.CommandContext", true));
        object response = run.GetType().GetMethod("Reply").Invoke(run, new object[] { context, new Dictionary<string, object>() });
        EndCall(Ok, null, Field<bool>(response, "Changed"));
        var envelope = Envelope(response);
        object entry = LogEntries().Single();
        return "changed=" + envelope["changed"] + " " + Json.Serialize(envelope["data"]) + " log=" + Field<string>(entry, "Outcome") + "|" + Field<string>(entry, "Line");
    }

    private static Array Strip(int width)
    {
        Type rect = mod.GetType("RiMCP.Command.CellRectBody", true);
        object strip = Activator.CreateInstance(rect, true);
        SetProps(strip, "X", (int?)0, "Z", (int?)0, "Width", (int?)width, "Height", (int?)1);
        Array rects = Array.CreateInstance(rect, 1);
        rects.SetValue(strip, 0);
        return rects;
    }

    private static void CheckCancelReply()
    {
        Map map = MarkMap();
        MarkCell(map, 0, DesignationDefOf.RemoveFloor);
        MarkCell(map, 0, DesignationDefOf.PaintFloor);
        MarkCell(map, 1, DesignationDefOf.SmoothFloor);
        CheckGolden(CancelStrip(map, PlaceMiddle, PlaceWallDef()),
            "changed=False {\"kind\":\"cancel\",\"applied\":0,\"alreadySatisfied\":0,\"rejectedCount\":0,\"results\":[]} log=noChange|Cancel orders: nothing to do",
            "with a defName only things of that def are looked at");
        CheckGolden(CancelStrip(map, PlaceMiddle, null),
            "changed=True {\"kind\":\"cancel\",\"applied\":0,\"alreadySatisfied\":0,\"rejectedCount\":0,\"results\":[],\"cells\":{\"applied\":2}} log=done|Cancelled the orders on 2 cells",
            "two cells had orders of their own, one of them two");
        CheckGolden(CancelStrip(map, PlaceMiddle, null),
            "changed=False {\"kind\":\"cancel\",\"applied\":0,\"alreadySatisfied\":0,\"rejectedCount\":0,\"results\":[]} log=noChange|Cancel orders: nothing to do",
            "nothing is left the second time");
    }
}

// A tool that takes no thing, for a map without any.
internal sealed class NothingTool : Designator
{
    public override AcceptanceReport CanDesignateCell(IntVec3 loc)
    {
        return false;
    }
}
