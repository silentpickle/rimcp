using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;

// Who is cut off from food, a bed or the way out: what stops each, how bad that is, the row and the stop. A small floor
// plan with the game's own regions covers the doors. Which food and beds count and what one person can walk to need a path
// grid, the fog and the game's mod list, so they stay with the live checks in docs/verification.md.
internal static partial class Program
{
    private const string AccessType = "RiMCP.Read.Access";
    private const string WalkerType = "RiMCP.Read.Walker";
    private const int AccessPerson = 501;
    private const int AccessFriend = 502;
    private const int AccessMealId = 88;
    private const int AccessStart = 1000;
    private const int AccessFrame = 1010;
    private const float AccessFood = 0.24f;
    private static readonly char[] RoomBreak = { '|' };
    private static readonly IntVec3 AccessMealCell = new IntVec3(131, 0, 90);

    private static readonly string[] BarrierWords = { "None", "OutsideAllowedArea", "Forbidden", "ForbiddenDoor", "FoodPolicy", "LockedDoor", "Unreachable" };
    // How many of them, after None, an order lifts.
    private const int BarriersByOrder = 4;

    private static void RegisterAccessChecks()
    {
        Test("WO1_open_way", CheckOpenWay);
        Test("WO2_least_change", CheckLeastChange);
        Test("WO3_shut_doors", CheckShutDoors);
        Test("WO4_nothing_exists", CheckNothingExists);
        Test("WO5_lone_colonist", CheckLoneColonist);
        Test("WO6_all_inside", CheckAllInside);
        Test("WO7_hunger_raises", CheckHungerRaises);
        Test("WO8_helped_people", CheckHelpedPeople);
        Test("WO9_row_example", CheckAccessRow);
        Test("WO10_stop_once", CheckAccessStop);
        Test("WO11_stop_listed", CheckAccessStopListed);
        Test("WO12_door_route", CheckDoorRoute);
        Test("WO13_map_edge", CheckEdgeReached);
        Test("WO17_island_edge", CheckIslandEdge);
        Test("WO18_real_food", CheckRealFood);
        Test("WO14_order_marks", CheckOrderMarks);
        Test("WO15_missing_bed", CheckMissingBed);
        Test("WO16_kept_answer", CheckKeptAnswer);
    }

    private static object BarrierOf(string name)
    {
        return Enum.Parse(ReadType("Barrier"), name);
    }

    // The least change over places written as "mark/way", with the place it opens.
    private static string LeastOf(params string[] places)
    {
        MethodInfo least = ReadType("Access").GetMethod("Least", Static).MakeGenericMethod(typeof(string));
        Type asks = typeof(Func<,>).MakeGenericType(typeof(string), ReadType("Barrier"));
        var arguments = new object[]
        {
            places, Typed(asks, place => BarrierOf(((string)place[0]).Split('/')[0])), Typed(asks, place => BarrierOf(((string)place[0]).Split('/')[1])), null
        };
        return least.Invoke(null, arguments) + " " + arguments[arguments.Length - 1];
    }

    private static void CheckOpenWay()
    {
        CheckGolden(LeastOf("Forbidden/None", "None/Unreachable", "None/None", "OutsideAllowedArea/None"), "None None/None", "one open place is enough");
    }

    // A place takes its hardest fault, and the person the easiest place.
    private static void CheckLeastChange()
    {
        CheckGolden(LeastOf("None/Unreachable", "OutsideAllowedArea/None"), "OutsideAllowedArea OutsideAllowedArea/None", "an area is easier than a wall");
        CheckGolden(LeastOf("OutsideAllowedArea/Unreachable", "Forbidden/ForbiddenDoor"), "ForbiddenDoor Forbidden/ForbiddenDoor", "each place counts by its hardest fault");
        CheckGolden(LeastOf("Forbidden/None", "OutsideAllowedArea/Forbidden"), "Forbidden Forbidden/None", "the first of two alike");
        for (int harder = 1; harder < BarrierWords.Length; harder++)
        {
            string easy = "None/" + BarrierWords[harder - 1];
            CheckGolden(LeastOf("None/" + BarrierWords[harder], easy), BarrierWords[harder - 1] + " " + easy, BarrierWords[harder - 1] + " is the smaller change");
        }
        CheckGolden(string.Join(",", Enum.GetNames(ReadType("Barrier"))), string.Join(",", BarrierWords), "the barriers, smallest change first");
    }

    private static string OnTheWay(bool walks, bool throughAnyDoor, bool ifNotForbidden)
    {
        return Invoke(AccessType, "OnTheWay", walks, (Func<bool>)(() => throughAnyDoor), (Func<bool>)(() => ifNotForbidden)).ToString();
    }

    private static void CheckShutDoors()
    {
        Check(OnTheWay(true, false, false) == "None", "a way they can walk is open whatever else");
        Check(OnTheWay(false, true, true) == "ForbiddenDoor", "a door that only its mark keeps shut");
        Check(OnTheWay(false, true, false) == "LockedDoor", "a door that no order opens");
        Check(OnTheWay(false, false, true) == "Unreachable", "no way even through doors");
    }

    private static void CheckNothingExists()
    {
        CheckGolden(LeastOf(), "None ", "no place at all is no barrier");
        object none = Ask(Blanked(WalkerType), "To", Activator.CreateInstance(typeof(List<>).MakeGenericType(ReadType("Place"))));
        Check(Field<object>(none, "Why").ToString() == "None", "no food on the map is for lowFood to tell");
    }

    private static object Blanked(string type)
    {
        return System.Runtime.Serialization.FormatterServices.GetUninitializedObject(mod.GetType(type, true));
    }

    // Calls the instance method that takes arguments of these types.
    private static object Ask(object target, string method, params object[] arguments)
    {
        MethodInfo found = target.GetType().GetMethods(Members).Single(each => each.Name == method && each.GetParameters().Length == arguments.Length
            && each.GetParameters().Zip(arguments, (parameter, argument) => parameter.ParameterType.IsInstanceOfType(argument)).All(fits => fits));
        return found.Invoke(target, arguments);
    }

    private static object BlockedBy(string why, Thing thing = null)
    {
        object blocked = Activator.CreateInstance(ReadType("Blocked"));
        SetFields(blocked, "Why", BarrierOf(why), "Thing", thing);
        return blocked;
    }

    private static object AccessOf(string name, int number, params object[] fields)
    {
        object access = NewRead("Access", "Pawn", PinPawn(name, number), "Fed", true);
        SetFields(access, fields);
        return access;
    }

    private static IList AccessList(params object[] people)
    {
        var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(ReadType("Access")));
        foreach (object person in people)
        {
            list.Add(person);
        }
        return list;
    }

    // The row for these people on one map, or nothing.
    private static string CutOffRow(params object[] people)
    {
        List<Dictionary<string, object>> rows = ProbeRows("CutOffProbe", "Found", Invoke("RiMCP.Read.ColonistAccess", "CutOff", AccessList(people)));
        return rows.Count == 0 ? "" : RowSummary(rows.Single()) + "|" + string.Join(",", ((object[])rows[0]["examples"]).Select(example => ((Dictionary<string, object>)example)["name"]).ToArray());
    }

    // One person was never cut off from anybody, so the old rule said nothing.
    private static void CheckLoneColonist()
    {
        CheckGolden(CutOffRow(AccessOf("Shun", AccessPerson, "Food", BlockedBy("Unreachable"), "Fed", false)), "cutOff|major|1|Shun", "alone with no way to food");
        CheckGolden(CutOffRow(AccessOf("Shun", AccessPerson)), "", "alone with nothing in the way");
    }

    private static void CheckAllInside()
    {
        Func<string, int, bool, string, object> person = (name, number, fed, way) => AccessOf(name, number, "WayOut", BlockedBy(way), "Fed", fed);
        CheckGolden(CutOffRow(person("Shun", AccessPerson, true, "Unreachable"), person("Val", AccessFriend, true, "Unreachable")), "cutOff|minor|2|Shun,Val", "all in together with food");
        CheckGolden(CutOffRow(person("Shun", AccessPerson, false, "Unreachable"), person("Val", AccessFriend, true, "Unreachable")), "cutOff|major|2|Shun,Val", "all in together, and one has no food");
        CheckGolden(CutOffRow(person("Shun", AccessPerson, true, "Unreachable"), person("Val", AccessFriend, true, "None")), "cutOff|major|1|Shun", "one in and one out names the one inside");
        CheckGolden(CutOffRow(person("Shun", AccessPerson, true, "LockedDoor"), person("Val", AccessFriend, true, "None")), "cutOff|major|1|Shun", "a locked door shuts in as a wall does");
        CheckGolden(CutOffRow(person("Shun", AccessPerson, false, "ForbiddenDoor"), person("Val", AccessFriend, true, "None")), "cutOff|minor|1|Shun", "a forbidden door is one order away");
        CheckGolden(CutOffRow(person("Shun", AccessPerson, true, "Unreachable"), person("Val", AccessFriend, true, "ForbiddenDoor")), "cutOff|major|2|Shun,Val", "someone behind a forbidden door isn't shut in with them");
    }

    private static string FoodLevelOf(string why, bool hungry)
    {
        return Invoke(AccessType, "FoodDanger", BlockedBy(why), hungry).ToString();
    }

    private static void CheckHungerRaises()
    {
        foreach (string order in BarrierWords.Skip(1).Take(BarriersByOrder))
        {
            Check(FoodLevelOf(order, false) == "Minor" && FoodLevelOf(order, true) == "Major", order + " waits for hunger");
        }
        foreach (string shut in BarrierWords.Skip(1 + BarriersByOrder))
        {
            Check(FoodLevelOf(shut, false) == "Major" && FoodLevelOf(shut, true) == "Major", shut + " is major at once");
        }
        Check(FoodLevelOf("None", true) == "None", "hungry with food at hand is no barrier");
    }

    // Food that this pawn's policy bars, for the walker's own test.
    private static string OrderFor(bool helped)
    {
        object walker = Blanked(WalkerType);
        SetFields(walker, "Helped", helped);
        object barred = NewRead("Place", "Accepted", (Func<Pawn, bool>)(pawn => false));
        return Ask(walker, "ByOrder", barred).ToString();
    }

    private static void CheckHelpedPeople()
    {
        Check(OrderFor(false) == "FoodPolicy", "someone who feeds themselves keeps to their policy");
        Check(OrderFor(true) == "None", "someone others feed isn't kept from food by an order");
        WithFloorPlan(HousePlan, plan => CheckGolden(WayOutWhenCarried(plan), "None", "a door between them and the outdoors"));
        WithFloorPlan(HousePlan.Select(row => row.Replace('D', '#')).ToArray(), plan => CheckGolden(WayOutWhenCarried(plan), "Unreachable", "a wall in place of it"));
    }

    // What keeps someone others must carry from the way out of room a.
    private static string WayOutWhenCarried(FloorPlan plan)
    {
        Pawn patient = PinPawn("Shun", AccessPerson);
        SetSightField(patient, "positionInt", plan.CellOf('a'));
        object walker = Blanked(WalkerType);
        SetFields(walker, "Helped", true, "pawn", patient);
        return Field<object>(Ask(walker, "To", Activator.CreateInstance(ReadType("Exit"), plan.Map)), "Why").ToString();
    }

    private static Thing AccessMeal()
    {
        var meal = new Thing { def = PlainDef("MealSimple"), thingIDNumber = AccessMealId };
        SetSightField(meal, "positionInt", AccessMealCell);
        return meal;
    }

    private static void CheckAccessRow()
    {
        object walled = AccessOf("Shun", AccessPerson, "Food", BlockedBy("Unreachable"), "WayOut", BlockedBy("Unreachable"), "Fed", false, "FoodLevel", Half, "OthersOut", true);
        object bound = AccessOf("Val", AccessFriend, "Food", BlockedBy("OutsideAllowedArea", AccessMeal()), "Bed", BlockedBy("Forbidden"), "FoodLevel", AccessFood);
        Dictionary<string, object> row = ProbeRows("CutOffProbe", "Found", AccessList(bound, walled))[0];
        Check(RowSummary(row) == "cutOff|major|2" && (string)row["category"] == "access", "the row: " + RowSummary(row));
        const string expected = "[{\"id\":\"PinHuman501\",\"name\":\"Shun\",\"cannotReach\":{\"food\":\"unreachable\",\"wayOut\":\"unreachable\"},\"foodPercent\":50},"
            + "{\"id\":\"PinHuman502\",\"name\":\"Val\",\"cannotReach\":{\"food\":\"outsideAllowedArea\",\"bed\":\"forbidden\"},\"foodPercent\":24,"
            + "\"thing\":{\"id\":\"MealSimple88\",\"position\":{\"x\":131,\"y\":0,\"z\":90}}}]";
        CheckGolden(JsonOf(row["examples"]), expected, "the worst first, with what an order would open");
    }

    private static object CutOffState(string id, string level)
    {
        return New("ColonistState", "Id", id, "Name", id, "CutOff", Level(level), "CutOffDetail", "can't reach food");
    }

    private static void CheckAccessStop()
    {
        object game = new object();
        Func<int, string, string, string, object> frame = (tick, rising, already, easing) => Observation(game, tick, TimeSpeed.Superfast,
            colonists: new[] { CutOffState("rising", rising), CutOffState("already", already), CutOffState("below", easing) });
        object run = AdvanceRun(game, frame(AccessStart, "Minor", "Major", "None"));
        Step(run, frame(AccessFrame, "Major", "Major", "Minor"));
        CheckGolden(string.Join(",", Field<IEnumerable>(run, "Events").Cast<object>().Select(WatchEvent).ToArray()), "cutOff|rising|rising|can't reach food", "only who becomes major");
        Check(Field<string>(run, "Status") == "stopped" && Field<string>(run, "EndReason") == "cutOff", "and that ends a default run");
        object quiet = AdvanceRun(game, frame(AccessStart, "None", "Major", "Minor"));
        Step(quiet, frame(AccessFrame, "Minor", "Major", "None"));
        Check(Field<string>(quiet, "Status") == "running", "a minor one, one that was there already and one that passed stop nothing");
    }

    private static void CheckAccessStopListed()
    {
        Type run = mod.GetType("RiMCP.Command.AdvanceRun", true);
        string[] conditions = (string[])run.GetField("Conditions").GetValue(null);
        Check(((string[])run.GetField("DefaultStopOn").GetValue(null)).Contains("cutOff"), "a default stop");
        var stopOn = (Dictionary<string, object>)ToolProperties(Tool("advance_time"))["stopOn"];
        string[] offered = ((IEnumerable)((Dictionary<string, object>)stopOn["items"])["enum"]).Cast<string>().ToArray();
        CheckGolden(string.Join(",", offered.OrderBy(name => name, StringComparer.Ordinal).ToArray()), string.Join(",", conditions.OrderBy(name => name, StringComparer.Ordinal).ToArray()), "the stops advance_time offers");
    }

    // Shut in behind the forbidden door D, with the outdoors beyond it and the locked door L beyond that.
    private static void CheckDoorRoute()
    {
        WithFloorPlan(HousePlan, plan =>
        {
            Building_Door forbidden = plan.Region('D').door;
            Building_Door locked = plan.Region('L').door;
            Func<char, Func<Building_Door, bool>, object> from = (start, opens) => Activator.CreateInstance(ReadType("DoorRoute"), plan.Region(start), opens);
            Func<object, char, Region> nearest = (route, name) => (Region)Ask(route, "Nearest", (Func<Region, bool>)(region => region == plan.Region(name)));
            Func<object, char, Func<Building_Door, bool>, object> firstShut = (route, name, shut) => Ask(route, "FirstShut", plan.Region(name), shut);
            object unlocked = from('a', door => door != locked);
            Check(nearest(unlocked, '.') == plan.Region('.'), "the outdoors lies behind a forbidden door only");
            Check(nearest(unlocked, 'b') == null && nearest(unlocked, 'L') == null, "a locked door is not passed");
            Check(ReferenceEquals(firstShut(unlocked, '.', door => door == forbidden), forbidden), "the door to open is named");
            Check(firstShut(unlocked, '.', door => false) == null, "no door on the way is shut");
            object everywhere = from('a', door => true);
            Check(ReferenceEquals(firstShut(everywhere, 'b', door => true), forbidden), "of two shut doors the first on the way");
            Check(ReferenceEquals(firstShut(everywhere, 'b', door => door == locked), locked), "or the second when only that is shut");
            Check(firstShut(from('D', door => true), '.', door => true) == null, "a door they stand in is behind them");
            Check((Region)Ask(everywhere, "Nearest", (Func<Region, bool>)(region => region.door != null)) == plan.Region('D'), "the nearest of several");
        });
    }

    private static bool ReachesOut(FloorPlan plan, char from)
    {
        object exit = Activator.CreateInstance(ReadType("Exit"), plan.Map);
        return (bool)Ask(exit, "Reached", plan.CellOf(from), TraverseParms.For(TraverseMode.PassDoors));
    }

    private static void CheckEdgeReached()
    {
        MethodInfo generic = ReadType("Exit").GetMethod("InPlaceOfEdge", Static).MakeGenericMethod(typeof(string));
        Func<string, object> instead = rooms => generic.Invoke(null, new object[] { rooms.Split(RoomBreak, StringSplitOptions.RemoveEmptyEntries).ToList(), (Func<string, bool>)(room => room.EndsWith("edge", StringComparison.Ordinal)), (Func<string, int>)(room => room.Length) });
        Check(instead("a large room|edge") == null, "a map with an edge to reach needs nothing instead");
        Check((string)instead("small|the biggest|medium") == "the biggest", "the biggest room stands in for the edge");
        Check(instead("") == null, "a map with no rooms");
        WithFloorPlan(HousePlan, plan => Check(ReachesOut(plan, 'a') && ReachesOut(plan, 'b') && ReachesOut(plan, '.'), "every room has a door"));
        WithFloorPlan(HousePlan.Select(row => row.Replace('D', '#')).ToArray(), plan => Check(!ReachesOut(plan, 'a') && ReachesOut(plan, 'b'), "a wall in place of the door"));
    }

    // Water nobody can cross lies at the edge, in the same room as the shore, so the shore is what they must reach.
    private static void CheckIslandEdge()
    {
        string[] island = HousePlan.Select((row, index) => index == HousePlan.Length - 1 ? row.Replace('.', '~') : row).ToArray();
        WithFloorPlan(island, plan => Check(plan.Region('.').Room == plan.Region('~').Room && plan.Region('.').Room.TouchesMapEdge && !plan.Region('.').District.TouchesMapEdge, "the outdoors touches the edge by its water alone"));
        WithFloorPlan(island, plan =>
        {
            object exit = Activator.CreateInstance(ReadType("Exit"), plan.Map);
            Func<char, bool> wayOut = name => (bool)Ask(exit, "Includes", plan.Region(name));
            Check(wayOut('.'), "the shore is the way out");
            Check(!wayOut('~') && !wayOut('a') && !wayOut('b'), "neither the water nor a room is");
        });
        WithFloorPlan(HousePlan, plan => Check((bool)Ask(Activator.CreateInstance(ReadType("Exit"), plan.Map), "Includes", plan.Region('.')), "with land at the edge, that is"));
    }

    private static bool Feeds(FoodPreferability preferability)
    {
        var def = new ThingDef { defName = "Pin", resourceReadoutPriority = ResourceCountPriority.Middle, ingestible = new IngestibleProperties { foodType = FoodTypeFlags.Meal | FoodTypeFlags.Liquor, preferability = preferability } };
        def.ingestible.parent = def;
        SetSightField(def.ingestible, "cachedNutrition", AccessFood);
        return (bool)Invoke("RiMCP.Read.ColonistAccess", "Edible", new Thing { def = def });
    }

    // Beer has nutrition and the policy allows it, and still nobody makes a meal of it.
    private static void CheckRealFood()
    {
        Check(!Feeds(FoodPreferability.NeverForNutrition) && !Feeds(FoodPreferability.DesperateOnly), "beer, and what only the starving eat");
        Check(Feeds(FoodPreferability.RawBad) && Feeds(FoodPreferability.MealSimple), "raw food and meals");
    }

    private static string MarkOf(bool accepted, bool forbidden, bool inArea)
    {
        return Invoke(AccessType, "ByOrder", accepted, forbidden, inArea).ToString();
    }

    private static void CheckOrderMarks()
    {
        Check(MarkOf(true, false, true) == "None", "allowed, unmarked and in the area");
        Check(MarkOf(true, false, false) == "OutsideAllowedArea", "outside the area");
        Check(MarkOf(true, true, false) == "Forbidden", "forbidden, which counts more than the area");
        Check(MarkOf(false, true, false) == "FoodPolicy", "barred by the policy, which counts most");
    }

    // Without a bed people sleep on the ground, so no bed never stops a run.
    private static void CheckMissingBed()
    {
        foreach (string why in BarrierWords.Skip(1))
        {
            Check(Invoke(AccessType, "BedDanger", BlockedBy(why)).ToString() == "Minor", "a bed behind " + why);
        }
        Check(Invoke(AccessType, "BedDanger", BlockedBy("None")).ToString() == "None", "a bed at hand");
    }

    // What the check every 250 ticks found is what each frame's state says, until the next check.
    private static void CheckKeptAnswer()
    {
        const string Kept = "RiMCP.Command.AdvanceAccess";
        Func<int, string> state = number =>
        {
            object colonist = New("ColonistState", "Id", "PinHuman" + number);
            Invoke(Kept, "AddTo", colonist);
            return Field<object>(colonist, "CutOff") + "|" + Field<string>(colonist, "CutOffDetail");
        };
        object shutIn = AccessOf("Shun", AccessPerson, "Food", BlockedBy("Unreachable"), "WayOut", BlockedBy("Unreachable"));
        SetSightField(Field<Pawn>(shutIn, "Pawn"), "positionInt", AccessMealCell);
        Invoke(Kept, "Keep", AccessList(shutIn));
        CheckGolden(state(AccessPerson), "Major|can't reach food (unreachable) or the way out (unreachable), at 131,90", "someone cut off");
        CheckGolden(state(AccessFriend), "None|", "someone who isn't");
        Invoke(Kept, "Keep", AccessList());
        CheckGolden(state(AccessPerson), "None|", "the same one after a check that found nobody");
    }
}
