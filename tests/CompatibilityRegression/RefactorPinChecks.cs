using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RimWorld.Planet;
using Verse;

// Characterization pins: what the argument readers, the agent log and the roof search give, limits and edges included.
internal static partial class Program
{
    private const string CellService = "RiMCP.Command.CommandCells";
    private const string DraftService = "RiMCP.Command.CaravanDraftService";
    private const string LogService = "RiMCP.Command.AgentLog";
    private const int LongestSide = 60;
    private const int MostDrafted = 100;
    private const int MostTargets = 20;
    private const int SupportReach = 6;
    private const int SupportAside = 3;
    private const int RoofCell = 10;
    private const int OutsideArgument = 3;

    private static void RegisterRefactorPinChecks()
    {
        Test("GP1_rect_cells", CheckRectCells);
        Test("GP2_draft_arguments", CheckDraftArguments);
        Test("GP3_log_targets", CheckLogTargets);
        Test("GP4_support_reach", () => WithOrderGame(CheckSupportReach));
        Test("GP5_entry_places", CheckEntryPlaces);
    }

    private static object RectBodies(string rects)
    {
        object body = VisibleBody("RiMCP.Command.ZoneCommandService+SetZoneBody", "{\"add\":" + rects + "}");
        return body.GetType().GetProperty("Add").GetValue(body);
    }

    private static string RectCells(string rects)
    {
        Map map = Blank<Map>();
        map.info = new MapInfo { Size = new IntVec3(LongestSide + 1, 1, LongestSide + 1) };
        return Outcome(() =>
        {
            object[] args = { rects == null ? null : RectBodies(rects), map, "add", 0 };
            var cells = (List<IntVec3>)mod.GetType(CellService, true).GetMethod("FromRects", Static).Invoke(null, args);
            string listed = cells.Count > MostTargets ? "" : ": " + string.Join(" ", cells.Select(cell => cell.x + "," + cell.z).ToArray());
            return cells.Count + " in, " + args[OutsideArgument] + " out" + listed;
        });
    }

    private static void CheckRectCells()
    {
        const string Full = "{\"x\":0,\"z\":0,\"width\":60,\"height\":60}";
        Check(RectCells(null) == "0 in, 0 out: ", "no rectangles: " + RectCells(null));
        Check(RectCells("[{\"x\":5,\"z\":7}]") == "1 in, 0 out: 5,7", "a side left out is 1");
        Check(RectCells("[{\"x\":0,\"z\":0,\"width\":2,\"height\":2},{\"x\":1,\"z\":0,\"width\":2}]") == "5 in, 0 out: 0,0 0,1 1,0 1,1 2,0", "columns first, each cell once");
        Check(RectCells("[{\"x\":-1,\"z\":60,\"width\":3,\"height\":2}]") == "2 in, 4 out: 0,60 1,60", "cells off the map are counted");
        Check(RectCells("[" + Full + "]") == "3600 in, 0 out", "the most cells one call takes");
        Check(RectCells("[" + Full + ",{\"x\":0,\"z\":0}]") == "refused 400: The rectangles cover more than 3600 cells; split the change into smaller calls.", "one cell more, though it repeats: " + RectCells("[" + Full + ",{\"x\":0,\"z\":0}]"));
        Check(RectCells("[{\"x\":-60,\"z\":0,\"width\":60,\"height\":60},{\"x\":0,\"z\":0}]").StartsWith("refused 400: The rectangles cover", StringComparison.Ordinal), "cells off the map count toward it");
        const string Sides = "refused 400: Field 'add[1]' width and height must be 1 to 60.";
        Check(RectCells("[{\"x\":0,\"z\":0},{\"x\":0,\"z\":0,\"width\":61}]") == Sides, "too wide");
        Check(RectCells("[{\"x\":0,\"z\":0},{\"x\":0,\"z\":0,\"height\":61}]") == Sides, "too high");
        Check(RectCells("[{\"x\":0,\"z\":0},{\"x\":0,\"z\":0,\"width\":0}]") == Sides, "no width");
        Check(RectCells("[{\"x\":0,\"z\":0},{\"x\":0,\"z\":0,\"height\":0}]") == Sides, "no height");
        const string Corner = "refused 400: Field 'add[0]' needs x and z.";
        Check(RectCells("[null]") == Corner && RectCells("[{\"x\":1}]") == Corner && RectCells("[{\"z\":1}]") == Corner, "a rectangle needs its corner");
    }

    private static string DraftOutcome(IEnumerable<string> pawnIds, string supplies)
    {
        string ids = pawnIds == null ? "" : "\"pawnIds\":[" + string.Join(",", pawnIds.Select(id => id == null ? "null" : "\"" + id + "\"").ToArray()) + "]";
        string body = "{" + ids + (supplies == null ? "" : (ids.Length == 0 ? "" : ",") + "\"supplies\":" + supplies) + "}";
        try
        {
            return Outcome(() => Invoke(DraftService, "Prepare", null, VisibleBody(DraftService + "+DraftBody", body)) == null ? "" : "prepared");
        }
        catch (Exception e) when (e is NullReferenceException || e is TypeInitializationException || e is System.Security.SecurityException)
        {
            // Past the arguments, the draft needs the running game.
            return "read";
        }
    }

    private static IEnumerable<string> Numbered(int count)
    {
        return Enumerable.Range(1, count).Select(number => "Human" + number);
    }

    private static string SupplyList(int count, string units = "1")
    {
        return "[" + string.Join(",", Numbered(count).Select(id => "{\"id\":\"" + id + "\",\"count\":" + units + "}").ToArray()) + "]";
    }

    private static void CheckDraftArguments()
    {
        const string Pawns = "refused 400: Pass 1 to 100 distinct pawnIds from get_caravan_candidates.";
        Check(DraftOutcome(null, null) == Pawns && DraftOutcome(Numbered(0), null) == Pawns, "someone has to go: " + DraftOutcome(null, null) + "; " + DraftOutcome(Numbered(0), null));
        Check(DraftOutcome(Numbered(MostDrafted + 1), null) == Pawns, "one pawn too many");
        Check(DraftOutcome(Numbered(1).Append(" "), null) == Pawns && DraftOutcome(Numbered(1).Append(null), null) == Pawns, "a blank pawn");
        Check(DraftOutcome(Numbered(1).Concat(Numbered(1)), null) == Pawns, "a pawn named twice");
        Check(DraftOutcome(Numbered(MostDrafted), null) == "read" && DraftOutcome(Numbered(1), null) == "read", "1 to 100 pawns are read");
        const string Supplies = "refused 400: Pass up to 100 distinct supply group ids with nonnegative counts.";
        Check(DraftOutcome(Numbered(1), SupplyList(MostDrafted + 1)) == Supplies, "one supply too many");
        Check(DraftOutcome(Numbered(1), "[null]") == Supplies && DraftOutcome(Numbered(1), "[{\"count\":1}]") == Supplies, "a supply without its id");
        Check(DraftOutcome(Numbered(1), "[{\"id\":\"a\"}]") == Supplies && DraftOutcome(Numbered(1), SupplyList(1, "-1")) == Supplies, "a supply without a count of 0 or more");
        Check(DraftOutcome(Numbered(1), "[{\"id\":\"a\",\"count\":1},{\"id\":\"a\",\"count\":1}]") == Supplies, "a supply named twice");
        Check(DraftOutcome(Numbered(1), SupplyList(MostDrafted)) == "read" && DraftOutcome(Numbered(1), SupplyList(1, "0")) == "read", "up to 100 supplies are read, none of one included");
        Check(DraftOutcome(null, SupplyList(MostDrafted + 1)) == Pawns, "the pawns are looked at first");
    }

    // What the log keeps of what a tool hands it: "thing id@x,z" or "x,z" for each.
    private static string LoggedTargets(params object[] targets)
    {
        var found = (IEnumerable)Invoke(LogService, "Targets", new object[] { targets });
        return string.Join(" ", found.Cast<object>().Select(target =>
            (Field<string>(target, "ThingId") == null ? "" : Field<string>(target, "ThingId") + "@") + Field<int>(target, "X") + "," + Field<int>(target, "Z")).ToArray());
    }

    private static void CheckLogTargets()
    {
        WithSightGame(sight =>
        {
            Game game = sight.Game;
            game.currentMapIndex = 0;
            sight.Deer.Name = new NameSingle("Deer");
            var cell = new IntVec3(2, 0, 3);
            string deer = sight.Deer.ThingID + "@1,1";
            Check(LoggedTargets((object[])null).Length == 0 && LoggedTargets(new object[] { null }).Length == 0, "nothing gives nothing");
            Check(LoggedTargets(sight.Deer) == deer, "a thing: " + LoggedTargets(sight.Deer));
            Check(LoggedTargets(new GlobalTargetInfo(sight.Deer), new GlobalTargetInfo(cell, sight.Map), GlobalTargetInfo.Invalid) == deer + " 2,3", "places on any map: " + LoggedTargets(new GlobalTargetInfo(sight.Deer), new GlobalTargetInfo(cell, sight.Map), GlobalTargetInfo.Invalid));
            Check(LoggedTargets(new LocalTargetInfo(sight.Deer), new LocalTargetInfo(cell), LocalTargetInfo.Invalid) == deer + " 2,3", "places on the map shown");
            Check(LoggedTargets(new LookTargets(new List<GlobalTargetInfo> { new GlobalTargetInfo(cell, sight.Map) })) == "2,3", "what a letter points at");
            Check(LoggedTargets(new object[] { new object[] { sight.Deer, new List<object> { new LocalTargetInfo(cell), null } } }) == deer + " 2,3", "lists inside lists");
            Check(LoggedTargets("a name", LongAgo).Length == 0, "a name or a number is no place");
            object kept = ((IEnumerable)Invoke(LogService, "Targets", new object[] { new object[] { sight.Deer } })).Cast<object>().Single();
            Check(LoggedTargets(kept) == deer, "one the log made is kept as it is");
            string many = LoggedTargets(Enumerable.Repeat((object)new LocalTargetInfo(cell), MostTargets + 1).ToArray());
            Check(many.Split(' ').Length == MostTargets, "no more than 20: " + many);
        });
    }

    // Where a message about an entry points: a thing where it stands now, else the cell it was in, five places at most.
    private static void CheckEntryPlaces()
    {
        WithSightGame(sight =>
        {
            Type targetType = mod.GetType("RiMCP.Command.AgentTarget", true);
            var elsewhere = Blank<Map>();
            elsewhere.uniqueID = 1;
            Func<string, int, Map, object> target = (id, x, map) => Activator.CreateInstance(targetType, id, null, new IntVec3(x, 0, 2), map);
            Func<object[], string> places = targets =>
            {
                object entry = Blank(mod.GetType("RiMCP.Command.AgentEntry", true));
                var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(targetType));
                foreach (object each in targets)
                {
                    list.Add(each);
                }
                SetSightField(entry, "Targets", list);
                var look = (LookTargets)Invoke("RiMCP.UI.AgentActivity", "Look", entry);
                return look == null ? "none" : string.Join(" ", look.targets.Select(place => place.HasThing ? place.Thing.ThingID : place.Cell.x + "," + place.Cell.z).ToArray());
            };
            object deer = target(sight.Deer.ThingID, 7, sight.Map);
            Check(places(new[] { deer }) == sight.Deer.ThingID, "a thing on the map is found where it stands");
            Check(places(new[] { target("Gone1", 7, sight.Map), target(null, 5, sight.Map) }) == "7,2 5,2", "one that is gone gives the cell it was in");
            Check(places(new[] { target(sight.Deer.ThingID, 7, elsewhere) }) == "none" && places(Array.Empty<object>()) == "none", "a map that is gone gives nothing");
            Check(places(new[] { target(null, 1, elsewhere), deer }) == sight.Deer.ThingID, "and is passed over");
            Check(places(Enumerable.Range(0, MostTargets).Select(x => target(null, x, sight.Map)).ToArray()) == "0,2 1,2 2,2 3,2 4,2", "the first five");
        });
    }

    private static object Blank(Type type)
    {
        return System.Runtime.Serialization.FormatterServices.GetUninitializedObject(type);
    }

    // A roof holds up to 6 cells straight out from what carries it, and no further.
    private static void CheckSupportReach(SightGame sight, Map map)
    {
        Type plan = mod.GetTypes().Single(type => type.GetMethod("RoofCoverage", Static) != null);
        object room = VisibleBody("RiMCP.Command.BuildService+PlacementBody", "{\"x\":0,\"z\":0,\"width\":14,\"height\":3}");
        Func<IntVec3, string> missing = support => Json.Serialize(plan.GetMethod("RoofCoverage", Static).Invoke(null, new object[] { room, new HashSet<IntVec3> { support }, map }));
        // The room's inside is x 1 to 12, so a wall at x 0 leaves out x 7 to 12.
        Check(missing(new IntVec3(0, 0, 1)).Contains("\"outsideSupportRadius\":6,\"examples\":[{\"x\":7,"), "from the wall: " + missing(new IntVec3(0, 0, 1)));

        // One cell of roof, held from each of the eight farthest cells there are, 6 one way and 3 the other.
        object cell = VisibleBody("RiMCP.Command.BuildService+PlacementBody", "{\"x\":9,\"z\":9,\"width\":3,\"height\":3}");
        Func<int, int, bool> held = (x, z) => Json.Serialize(plan.GetMethod("RoofCoverage", Static).Invoke(null, new object[] { cell, new HashSet<IntVec3> { new IntVec3(RoofCell + x, 0, RoofCell + z) }, map })).Contains("\"outsideSupportRadius\":0");
        int[] signs = { -1, 1 };
        Check(signs.All(x => signs.All(z => held(x * SupportReach, z * SupportAside) && held(x * SupportAside, z * SupportReach))), "the farthest cells hold it");
        Check(!held(SupportReach, SupportAside + 1) && !held(SupportAside + 1, SupportReach), "one farther does not");

        var frame = Blank<Building>();
        frame.def = new ThingDef { defName = "RegressionWallBlueprint", entityDefToBuild = new ThingDef { defName = "RegressionWall", holdsRoof = true } };
        SetSightField(frame, "factionInt", sight.Player);
        map.thingGrid.ThingsListAtFast(new IntVec3(1, 0, 1)).Add(frame);
        Func<int, bool> queued = distance => (bool)Invoke("RiMCP.Command.PlanEvaluation", "HasQueuedRoofSupport", map, new IntVec3(1 + distance, 0, 1));
        Check(queued(0) && queued(SupportReach) && !queued(SupportReach + 1), "a wall still to be built counts to 6 cells");
        frame.def.entityDefToBuild = new ThingDef { defName = "RegressionTable" };
        Check(!queued(0), "what holds no roof does not count");
    }
}
