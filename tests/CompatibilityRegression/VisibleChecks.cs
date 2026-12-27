using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using RimWorld;
using Verse;
using Verse.AI;

// What a player at the screen can see: the pure parts of the room ratings, cell layers, plans, history graphs,
// royalty and costs, and play_tour's rules. The rest reads a loaded game, so docs/verification.md lists it as live checks.
internal static partial class Program
{
    private const string CellReadoutType = "RiMCP.Read.CellReadout";
    private const string TourRulesType = "RiMCP.Command.TourRules";
    private const string PlanCommandType = "RiMCP.Command.PlanCommandService";
    private const int ImpassableCell = 10000;
    private const int HalfSpeedCost = 13;
    private const int GraphMostPoints = 12;
    private const int LongGraphDays = 100;
    private const float LastTenDays = 90f;
    private const float RoomScore = 54.26f;
    private const double RoomScoreShown = 54.3;
    private const int PermitUsedAt = 1000;
    private const int PermitCooldown = 600;
    private const int PermitHalfway = 1200;
    private const int PermitLeft = 400;
    private const int PermitLongAfter = 9000;
    private const int SteelCost = 75;
    private const int TourMostShots = 20;
    private const float TourHoldsAndPans = 15f;
    private const float TourLastShot = 7f;
    private const int RoughGroundCost = 2;
    private const int NearFireCost = 150;
    private const int PlanRow = 20;

    private static void RegisterVisibleChecks()
    {
        Test("VS1_path_symbols", CheckPathSymbols);
        Test("VS2_beauty_symbols", CheckBeautySymbols);
        Test("VS3_snow_symbols", CheckSnowSymbols);
        Test("VS4_room_rating", CheckRoomRating);
        Test("VS5_graph_points", CheckGraphPoints);
        Test("VS6_permit_cooldown", CheckPermitCooldown);
        Test("VS7_build_cost", CheckBuildCost);
        Test("VS8_plan_fields", CheckPlanFields);
        Test("VS9_unopened_casket", CheckUnopenedCasket);
        Test("VS10_tour_arguments", CheckTourArguments);
        Test("VS11_tour_length", CheckTourLength);
        Test("VS12_fire_cost", CheckFireCost);
        Test("VS13_permit_holder", CheckPermitHolder);
        Test("VS14_tour_map", CheckTourMap);
        Test("VS15_closed_map", CheckClosedMap);
        Test("VS16_packed_art", CheckPackedArt);
        Test("VS17_faction_ties", CheckFactionTies);
        Test("VS18_parted_plan", CheckPartedPlan);
        Test("VS19_hidden_factions", CheckHiddenFactions);
    }

    // list_world names the factions the Factions tab shows and no others.
    private static void CheckHiddenFactions()
    {
        var open = new Faction { def = new FactionDef { hidden = false } };
        var secret = new Faction { def = new FactionDef { hidden = true } };
        var shown = (IEnumerable<Faction>)InvokeOverload("RiMCP.Read.QuestWorldReadService", "Shown", new Type[] { typeof(IEnumerable<Faction>) }, (object)new[] { secret, open });
        Check(shown.SequenceEqual(new[] { open }), "a hidden faction is left out");
    }

    private static void CheckPathSymbols()
    {
        Func<int, char> symbol = cost => (char)InvokeOverload(CellReadoutType, "PathSymbol", new Type[] { typeof(int) }, cost);
        Check(symbol(0) == '-' && symbol(1) == 's', "any cost slows a step");
        Check(symbol(HalfSpeedCost - 1) == 's' && symbol(HalfSpeedCost) == 'v', "a step's own cost again halves the speed");
        Check(symbol(ImpassableCell - 1) == 'v' && symbol(ImpassableCell) == '#', "the game's impassable cost");
    }

    // Ground beside a fire: the game's path search weighs the fire, but a step onto the cell takes no longer.
    private static void CheckFireCost()
    {
        var map = Blank<Map>();
        map.pathing = Blank<Pathing>();
        var normal = Blank<PathingContext>();
        SetSightField(normal, "pathGrid", Blank<NearFireGrid>());
        SetSightField(map.pathing, "normal", normal);
        var types = new Type[] { typeof(IntVec3), typeof(Map) };
        object cost = InvokeOverload(CellReadoutType, "PathCost", types, IntVec3.Zero, map);
        Check(Equals(cost, RoughGroundCost), "the cell adds " + cost);
        object symbol = InvokeOverload(CellReadoutType, "PathSymbol", types, IntVec3.Zero, map);
        Check(Equals(symbol, 's'), "drawn as " + symbol);
    }

    // The game's own answer for such a cell, by whether it is asked for a path or for a step.
    [SuppressMessage("Performance", "CA1812", Justification = "Made without its constructor, which needs the engine's memory.")]
    private sealed class NearFireGrid : PathGrid
    {
        public NearFireGrid() : base(null, null)
        {
        }

        public override int CalculatedCostAt(IntVec3 c, bool perceivedStatic, IntVec3 prevCell, int? baseCostOverride = null)
        {
            return perceivedStatic ? RoughGroundCost + NearFireCost : RoughGroundCost;
        }
    }

    private static void CheckBeautySymbols()
    {
        Func<float, char> symbol = beauty => (char)InvokeOverload(CellReadoutType, "BeautySymbol", new Type[] { typeof(float) }, beauty);
        Check(symbol(-1f) == 'u' && symbol(0f) == '-' && symbol(1f) == 'b', "below, at and above nothing");
    }

    // Every depth the game names has its own symbol, and each symbol its meaning.
    private static void CheckSnowSymbols()
    {
        var categories = (WeatherBuildupCategory[])Enum.GetValues(typeof(WeatherBuildupCategory));
        char[] symbols = categories.Select(category => (char)InvokeOverload(CellReadoutType, "SnowSymbol", new Type[] { typeof(WeatherBuildupCategory) }, category)).ToArray();
        var meanings = (Dictionary<char, string>)mod.GetType(CellReadoutType, true).GetField("SnowMeanings", Static).GetValue(null);
        Check(symbols.Distinct().Count() == categories.Length, "one symbol each: " + new string(symbols));
        Check(symbols.All(meanings.ContainsKey), "each has a meaning");
    }

    private static object InvokeOverload(string type, string method, Type[] parameters, params object[] args)
    {
        return mod.GetType(type, true).GetMethod(method, Static, null, parameters, null).Invoke(null, args);
    }

    private static void CheckRoomRating()
    {
        var row = (Dictionary<string, object>)Invoke("RiMCP.Read.RoomRatings", "Row", RoomScore, "decent");
        Check(Equals(row["score"], RoomScoreShown) && Equals(row["words"], "decent"), "score rounded, beside the game's words");
        var bare = (Dictionary<string, object>)Invoke("RiMCP.Read.RoomRatings", "Row", RoomScore, null);
        Check(!bare.ContainsKey("words"), "a rating with no words leaves them out");
    }

    private static double[][] GraphPoints(int records, float from)
    {
        List<float> values = Enumerable.Range(0, records).Select(day => (float)day).ToList();
        return (double[][])Invoke("RiMCP.Read.HistoryTab", "Points", values, 1f, from);
    }

    private static void CheckGraphPoints()
    {
        Check(GraphPoints(0, 0f).Length == 0, "nothing recorded");
        Check(GraphPoints(1, 0f).Length == 1 && GraphPoints(GraphMostPoints, 0f).Length == GraphMostPoints, "a short record is whole");
        double[][] thinned = GraphPoints(LongGraphDays, 0f);
        Check(thinned.Length == GraphMostPoints, "a long one is thinned to " + thinned.Length);
        Check(thinned[0][0] == 0 && thinned.Last()[0] == LongGraphDays - 1, "both ends are kept");
        Check(thinned.Zip(thinned.Skip(1), (before, after) => after[0] > before[0]).All(grows => grows), "no day is given twice");
        double[][] window = GraphPoints(LongGraphDays, LastTenDays);
        Check(window[0][0] == LastTenDays && window.Last()[0] == LongGraphDays - 1, "a window starts at its first day");
        Check(GraphPoints(1, LastTenDays).Length == 0, "a window after the last record is empty");
    }

    private static void CheckPermitCooldown()
    {
        Func<int, int> left = now => (int)Invoke("RiMCP.Read.RoyaltyRead", "CooldownLeft", PermitUsedAt, PermitCooldown, now);
        Check(left(PermitHalfway) == PermitLeft, "what is left of it");
        Check(left(PermitUsedAt + PermitCooldown) == 0 && left(PermitLongAfter) == 0, "never below nothing");
    }

    // The info card has a Permits tab for the colony's own people, not for a visiting noble or a quest's lodger.
    private static void CheckPermitHolder()
    {
        WithSightGame(sight =>
        {
            Func<Pawn, bool> shows = pawn => (bool)Invoke("RiMCP.Read.RoyaltyRead", "ShowsPermits", pawn);
            SetSightField(sight.Deer, "factionInt", Blank<Faction>());
            Check(!shows(sight.Deer), "someone of another faction");
            SetSightField(sight.Deer, "factionInt", sight.Player);
            Check(shows(sight.Deer), "one of the colony's own");
            sight.Lodge(sight.Deer);
            Check(!shows(sight.Deer), "a lodger who counts as the colony's while the quest lasts");
        });
    }

    private static void CheckBuildCost()
    {
        var steel = new ThingDef { defName = "Steel" };
        var cost = (Dictionary<string, int>)Invoke("RiMCP.Read.ArchitectMenu", "Cost", new List<ThingDefCountClass> { new ThingDefCountClass(steel, SteelCost) });
        Check(cost.Count == 1 && cost["Steel"] == SteelCost, "each material with its count");
        Check(Invoke("RiMCP.Read.ArchitectMenu", "Cost", new List<ThingDefCountClass>()) == null, "nothing fixed is left out");
    }

    private static object VisibleBody(string type, string json)
    {
        using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
        {
            return new DataContractJsonSerializer(mod.GetType(type, true)).ReadObject(stream);
        }
    }

    private static void CheckPlanFields()
    {
        Func<string, object> body = json => VisibleBody("RiMCP.Command.ZoneCommandService+SetZoneBody", json);
        Func<string, bool> handles = json => (bool)Invoke(PlanCommandType, "Handles", body(json));
        Func<string, string> refusal = json => (string)Invoke(PlanCommandType, "Refusal", body(json));
        Check(handles("{\"kind\":\"Plan\"}") && handles("{\"zoneId\":\"Plan_3\"}"), "a plan by kind or by id");
        Check(!handles("{\"kind\":\"growing\"}") && !handles("{\"zoneId\":\"zone:0:3\"}"), "zones go on as before");
        Check(refusal("{\"kind\":\"plan\",\"add\":[{\"x\":1,\"z\":1}]}") == null, "drawing one");
        Check(refusal("{\"zoneId\":\"Plan_3\",\"remove\":[{\"x\":1,\"z\":1}],\"label\":\"Hall\"}") == null, "changing one");
        Check(refusal("{\"zoneId\":\"Plan_3\",\"delete\":true}") == null, "deleting one");
        string[] refused =
        {
            "{\"kind\":\"plan\"}", "{\"kind\":\"plan\",\"add\":[]}", "{\"kind\":\"plan\",\"add\":[{}],\"remove\":[{}]}", "{\"kind\":\"plan\",\"delete\":true}",
            "{\"kind\":\"plan\",\"zoneId\":\"zone:0:3\"}", "{\"kind\":\"growing\",\"zoneId\":\"Plan_3\"}",
            "{\"zoneId\":\"Plan_3\",\"delete\":true,\"add\":[{}]}", "{\"zoneId\":\"Plan_3\",\"color\":\"PlanRed\"}"
        };
        Check(refused.All(json => refusal(json) != null), "passes: " + refused.FirstOrDefault(json => refusal(json) == null));
    }

    // The field the game keeps it in is private, so this fails if a game update moves it.
    private static void CheckUnopenedCasket()
    {
        var casket = (Building_CryptosleepCasket)FormatterServices.GetUninitializedObject(typeof(Building_CryptosleepCasket));
        var inside = new ThingOwner<Thing>(casket, false);
        typeof(Building_Casket).GetField("innerContainer", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(casket, inside);
        Func<bool> unknown = () => (bool)Invoke("RiMCP.Read.HeldContents", "Unknown", casket);
        Check(!unknown(), "an empty one hides nothing");
        ((List<Thing>)typeof(ThingOwner<Thing>).GetField("innerList", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(inside)).Add(new Thing());
        Check(unknown(), "one nobody has opened");
        typeof(Building_Casket).GetField("contentsKnown", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(casket, true);
        Check(!unknown(), "one that has been looked into");
        Check(!(bool)Invoke("RiMCP.Read.HeldContents", "Unknown", new object[] { null }), "anything else");
    }

    private static string TourRefusal(string json)
    {
        try
        {
            Invoke(TourRulesType, "Validate", VisibleBody("RiMCP.Command.TourBody", json));
            return null;
        }
        catch (Exception refusal) when (refusal.GetType().Name == "CommandException")
        {
            return refusal.Message;
        }
    }

    private static string TourOf(int shots)
    {
        return "{\"shots\":[" + string.Join(",", Enumerable.Repeat("{\"x\":1,\"z\":1}", shots)) + "]}";
    }

    private static void CheckTourArguments()
    {
        string[] fine =
        {
            "{}", "{\"stop\":true}", TourOf(1), TourOf(TourMostShots), "{\"shots\":[{\"targetId\":\"Human12\",\"inspect\":\"health\",\"hold\":60,\"caption\":\"Ana\"}]}",
            "{\"shots\":[{\"worldObjectId\":4,\"hold\":1}]}"
        };
        Check(fine.All(json => TourRefusal(json) == null), "refused: " + fine.FirstOrDefault(json => TourRefusal(json) != null));
        string[] wrong =
        {
            TourOf(0), TourOf(TourMostShots + 1), "{\"stop\":true,\"shots\":[{\"x\":1,\"z\":1}]}", "{\"shots\":[null]}", "{\"shots\":[{\"inspect\":\"none\"}]}",
            "{\"shots\":[{\"x\":1}]}", "{\"shots\":[{\"x\":1,\"z\":1,\"hold\":0.5}]}", "{\"shots\":[{\"x\":1,\"z\":1,\"hold\":61}]}", "{\"shots\":[{\"x\":1,\"z\":1,\"caption\":\" \"}]}"
        };
        Check(wrong.All(json => TourRefusal(json) != null), "passes: " + wrong.FirstOrDefault(json => TourRefusal(json) == null));
        Check(TourRefusal("{\"shots\":[{\"x\":1,\"z\":1},{\"x\":1}]}").StartsWith("shots[1]: ", StringComparison.Ordinal), "a refusal says which shot");
    }

    // A strip whose middle is erased: the game makes a second plan of the far end, and the reply names it.
    private static void CheckPartedPlan()
    {
        WithSightGame(sight =>
        {
            sight.Sketch();
            var strip = new Plan(null, sight.Map.planManager);
            Marks(20, 21, 22, 23).ForEach(strip.AddCell);
            Dictionary<string, object> shorter = ErasePlan(sight, strip, Marks(20));
            Check(Parts(shorter).Length == 0 && PlanCells(shorter) == "3", "one patch is one plan: " + Json.Serialize(shorter));
            Dictionary<string, object> cut = ErasePlan(sight, strip, Marks(22));
            Check(PlanCells(cut) == "1, 1", "a strip cut in two: " + Json.Serialize(cut));
            string id = (string)Parts(cut)[0]["id"];
            Check(id != strip.GetUniqueLoadID() && Invoke("RiMCP.Read.PlanMarks", "Find", sight.Map, id) != null, "the second goes by its own id, not " + id);
        });
    }

    // Cells of one row, by their x.
    private static List<IntVec3> Marks(params int[] columns)
    {
        return columns.Select(x => new IntVec3(x, 0, PlanRow)).ToList();
    }

    private static Dictionary<string, object> ErasePlan(SightGame sight, Plan plan, List<IntVec3> cells)
    {
        Type type = mod.GetType(PlanCommandType + "+PlanEdit", true);
        object edit = Activator.CreateInstance(type, true);
        type.GetField("Map").SetValue(edit, sight.Map);
        type.GetField("Plan").SetValue(edit, plan);
        type.GetField("Add").SetValue(edit, new List<IntVec3>());
        type.GetField("Remove").SetValue(edit, cells);
        object result = Invoke(PlanCommandType, "Apply", edit);
        return (Dictionary<string, object>)result.GetType().GetField("Data").GetValue(result);
    }

    private static Dictionary<string, object>[] Parts(Dictionary<string, object> reply)
    {
        return reply.TryGetValue("alsoCreated", out object parts) ? (Dictionary<string, object>[])parts : Array.Empty<Dictionary<string, object>>();
    }

    // How many cells each plan of the reply has, fewest first.
    private static string PlanCells(Dictionary<string, object> reply)
    {
        return string.Join(", ", Parts(reply).Append((Dictionary<string, object>)reply["zone"]).Select(plan => (int)plan["cellCount"]).OrderBy(count => count));
    }

    // The Art tab of a packed sculpture is that of the sculpture inside.
    private static void CheckPackedArt()
    {
        var art = Blank<CompArt>();
        var sculpture = Blank<ThingWithComps>();
        SetSightField(sculpture, "comps", new List<ThingComp> { art });
        var packed = Blank<MinifiedThing>();
        var inside = new ThingOwner<Thing>(packed, true);
        SetSightField(packed, "innerContainer", inside);
        Func<Thing, object> found = thing => Invoke("RiMCP.Read.ArtRead", "ArtOf", thing);
        Check(found(packed) == null, "a crate with nothing in it");
        ((List<Thing>)typeof(ThingOwner<Thing>).GetField("innerList", SightFields).GetValue(inside)).Add(sculpture);
        Check(ReferenceEquals(found(sculpture), art), "a standing sculpture");
        Check(ReferenceEquals(found(packed), art), "a packed one");
    }

    // The row of each faction in the Factions tab: a relation for all of them, and the goodwill it drifts to only
    // where goodwill can move.
    private static void CheckFactionTies()
    {
        WithSightGame(sight =>
        {
            Func<bool, bool, Dictionary<string, object>> ties = (permanentEnemy, temporary) =>
            {
                var row = new Dictionary<string, object>();
                Invoke("RiMCP.Read.FactionTies", "AddTo", row, sight.Meet(new FactionDef { permanentEnemy = permanentEnemy }, temporary));
                return row;
            };
            Dictionary<string, object> neighbors = ties(false, false);
            Check(Equals(neighbors["relation"], "Hostile") && neighbors.ContainsKey("naturalGoodwill"), "an ordinary faction: " + Json.Serialize(neighbors));
            Dictionary<string, object> pirates = ties(true, false);
            Check(Equals(pirates["relation"], "Hostile") && !pirates.ContainsKey("naturalGoodwill"), "a permanent enemy: " + Json.Serialize(pirates));
            Dictionary<string, object> guests = ties(false, true);
            Check(guests.ContainsKey("relation") && !guests.ContainsKey("naturalGoodwill"), "a quest's faction: " + Json.Serialize(guests));
        });
    }

    private static string[] ShotMaps(string shots)
    {
        object body = VisibleBody("RiMCP.Command.TourBody", shots);
        var made = (Array)body.GetType().GetProperty("Shots").GetValue(body);
        Invoke(TourRulesType, "PlaceCells", made, "0");
        return made.Cast<object>().Select(shot => (string)shot.GetType().GetProperty("MapId").GetValue(shot)).ToArray();
    }

    // The first shot may open another map; the cell after it still means the map shown at the start.
    private static void CheckTourMap()
    {
        string[] maps = ShotMaps("{\"shots\":[{\"targetId\":\"Human12\"},{\"x\":120,\"z\":80},{\"x\":1,\"z\":1,\"mapId\":\"3\"},{\"worldObjectId\":4}]}");
        Check(maps.SequenceEqual(new[] { null, "0", "3", null }), "the shots are on " + Json.Serialize(maps));
    }

    // A map can close between two shots, as a caravan's camp does. The tour goes on without that shot.
    private static void CheckClosedMap()
    {
        WithSightGame(sight =>
        {
            object body = VisibleBody("RiMCP.Command.TourBody", "{\"shots\":[{\"x\":1,\"z\":1,\"mapId\":\"3\"}]}");
            object shots = body.GetType().GetProperty("Shots").GetValue(body);
            Type type = mod.GetType("RiMCP.Command.Tour", true);
            object tour = Activator.CreateInstance(type, shots, "Ana");
            bool shown = (bool)type.GetMethod("Shown", SightFields).Invoke(tour, new[] { ((Array)shots).GetValue(0) });
            var skipped = (List<object>)type.GetField("skipped", SightFields).GetValue(tour);
            Check(!shown && skipped.Count == 1, "the shot is passed over: " + Json.Serialize(skipped));
        });
    }

    // A default shot is a one-second pan and a five-second hold; a cut has no pan.
    private static void CheckTourLength()
    {
        object body = VisibleBody("RiMCP.Command.TourBody",
            "{\"shots\":[{\"x\":1,\"z\":1},{\"x\":1,\"z\":1,\"motion\":\"cut\",\"hold\":2},{\"x\":1,\"z\":1,\"seconds\":3,\"hold\":4}]}");
        object shots = body.GetType().GetProperty("Shots").GetValue(body);
        Func<int, float> longest = from => (float)Invoke(TourRulesType, "Longest", shots, from);
        Check(longest(0) == TourHoldsAndPans, "all three take " + longest(0));
        Check(longest(2) == TourLastShot, "the last takes " + longest(2));
        Check(longest(TourMostShots) == 0f, "none are left after the end");
    }
}
