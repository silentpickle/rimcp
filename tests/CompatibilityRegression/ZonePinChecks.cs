using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

// set_zone's request checks and set_storage's entries, pinned before ZoneCommandService.SetZone and ApplyEntry are
// split. Offline, set_zone runs on a game made without its constructor: two maps and three zones, with no designator,
// so every refusal before the first cell is looked at is driven, with what the agent log is told the call is about.
// Changing cells needs the game's designators and is pinned by the zones_pin replay suite.
internal static partial class Program
{
    private const int PinMapId = 7;
    private const int PinOtherMapId = 8;
    private const int PinMapSide = 50;
    private const int PinStockpileNumber = 1;
    private const int PinGrowingNumber = 2;
    private const int PinFishingNumber = 3;
    private const BindingFlags PinFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private sealed class ZoneCase
    {
        public string Body;
        public string Expected;
    }

    private static void RegisterZonePinChecks()
    {
        Test("M2_zone_refusals", () => CheckZoneCases(ZoneRefusalCases()));
        Test("M2_zone_order", () => CheckZoneCases(ZoneOrderCases()));
        Test("M2_zone_receipts", CheckZoneReceipts);
        Test("M2_entry_outcomes", CheckEntryOutcomes);
    }

    private static ZoneCase ZoneCaseOf(string body, string expected)
    {
        return new ZoneCase { Body = body, Expected = expected };
    }

    // One refusal per check, each alone in its request.
    private static IEnumerable<ZoneCase> ZoneRefusalCases()
    {
        yield return ZoneCaseOf("{\"requestId\":\" \"}", "400 Field 'requestId' must be 1 to 100 characters. | about -");
        yield return ZoneCaseOf("{\"mapId\":\"9\"}", "404 No map '9'; the maps are 7, 8. | about -");
        yield return ZoneCaseOf("{\"mapId\":\"8\"}", "409 This command acts on the map shown in game (map 7). Switch to map 8 in game first. | about -");
        yield return ZoneCaseOf("{\"kind\":\"pasture\"}", "400 Field 'kind' must be stockpile, growing or plan. | about -");
        yield return ZoneCaseOf("{\"kind\":\"stockpile\",\"add\":[{\"x\":1}]}", "400 Field 'add[0]' needs x and z. | about -");
        yield return ZoneCaseOf("{\"kind\":\"stockpile\",\"add\":[{\"x\":1,\"z\":1,\"width\":61}]}", "400 Field 'add[0]' width and height must be 1 to 60. | about -");
        yield return ZoneCaseOf("{\"zoneId\":\"zone:7:1\",\"remove\":[null]}", "400 Field 'remove[0]' needs x and z. | about -");
        yield return ZoneCaseOf("{\"zoneId\":\"zone:7:1\",\"delete\":true,\"add\":[{\"x\":1,\"z\":1}]}", "400 Delete cannot be combined with add or remove. | about -");
        yield return ZoneCaseOf("{\"zoneId\":\"zone:7:1\",\"delete\":true,\"remove\":[]}", "400 Delete cannot be combined with add or remove. | about -");
        yield return ZoneCaseOf("{\"zoneId\":\"zone:7:9\",\"delete\":true}", "404 Zone not found. | about -");
        yield return ZoneCaseOf("{\"zoneId\":\"zone:7:3\",\"delete\":true}", "409 Only stockpile and growing zones can be edited. | about -");
        yield return ZoneCaseOf("{\"zoneId\":\"zone:7:1\",\"delete\":true,\"kind\":\"growing\"}", "400 Zone zone:7:1 is a stockpile zone, not growing. | about -");
        yield return ZoneCaseOf("{\"zoneId\":\"zone:7:9\"}", "404 Zone not found. | about -");
        yield return ZoneCaseOf("{\"zoneId\":\"zone:7:3\",\"label\":\"x\"}", "409 Only stockpile and growing zones can be edited. | about -");
        yield return ZoneCaseOf("{\"zoneId\":\"zone:7:2\",\"kind\":\"stockpile\"}", "400 Zone zone:7:2 is a growing zone, not stockpile. | about -");
        yield return ZoneCaseOf("{\"zoneId\":\"zone:7:1\",\"kind\":\" STOCKPILE \",\"label\":\"Pin field\"}", "409 Another zone is already called 'Pin field'. | about Change 'Pin store' @ 10,10 11,10");
        yield return ZoneCaseOf("{\"zoneId\":\"zone:7:2\",\"label\":\" Pin store \",\"add\":[{\"x\":49,\"z\":49,\"width\":3}]}", "409 Another zone is already called 'Pin store'. | about Change 'Pin field' @ 20,20");
        yield return ZoneCaseOf("{\"delete\":true}", "400 Field 'zoneId' is required to delete a zone. | about -");
        yield return ZoneCaseOf("{\"delete\":true,\"zoneId\":\" \",\"kind\":\"growing\",\"add\":[{\"x\":1,\"z\":1}]}", "400 Field 'zoneId' is required to delete a zone. | about -");
        yield return ZoneCaseOf("{\"add\":[{\"x\":1,\"z\":1}]}", "400 To create a zone, give kind (stockpile or growing) and add rectangles; to change one, give zoneId. | about -");
        yield return ZoneCaseOf("{\"kind\":\" \",\"add\":[{\"x\":1,\"z\":1}]}", "400 To create a zone, give kind (stockpile or growing) and add rectangles; to change one, give zoneId. | about -");
        yield return ZoneCaseOf("{\"kind\":\"growing\"}", "400 To create a zone, give kind (stockpile or growing) and add rectangles; to change one, give zoneId. | about -");
        // An empty list is no rectangles, one rectangle is enough: the edge of the add check.
        yield return ZoneCaseOf("{\"kind\":\"growing\",\"add\":[]}", "400 To create a zone, give kind (stockpile or growing) and add rectangles; to change one, give zoneId. | about -");
        yield return ZoneCaseOf("{\"kind\":\"growing\",\"add\":[{\"x\":1,\"z\":1}],\"label\":\"Pin store\"}", "409 Another zone is already called 'Pin store'. | about Create a growing zone @ 1,1");
        yield return ZoneCaseOf("{\"kind\":\"stockpile\",\"add\":[{\"x\":1,\"z\":1}],\"remove\":[]}", "400 A new zone has no cells to remove. | about -");
        // Cells outside the map are counted, not refused, and not among the cells the log names.
        yield return ZoneCaseOf("{\"kind\":\"Stockpile\",\"add\":[{\"x\":48,\"z\":49,\"width\":4}],\"label\":\"  Pin fish \"}", "409 Another zone is already called 'Pin fish'. | about Create a stockpile zone @ 48,49 49,49");
    }

    // Requests with several faults: which one is refused first.
    private static IEnumerable<ZoneCase> ZoneOrderCases()
    {
        yield return ZoneCaseOf("{\"requestId\":\"\",\"mapId\":\"9\"}", "400 Field 'requestId' must be 1 to 100 characters. | about -");
        yield return ZoneCaseOf("{\"mapId\":\"9\",\"kind\":\"pasture\"}", "404 No map '9'; the maps are 7, 8. | about -");
        yield return ZoneCaseOf("{\"kind\":\"pasture\",\"add\":[{}]}", "400 Field 'kind' must be stockpile, growing or plan. | about -");
        yield return ZoneCaseOf("{\"kind\":\"stockpile\",\"add\":[{}],\"remove\":[{}]}", "400 Field 'add[0]' needs x and z. | about -");
        yield return ZoneCaseOf("{\"zoneId\":\"zone:7:9\",\"delete\":true,\"remove\":[{}]}", "400 Field 'remove[0]' needs x and z. | about -");
        yield return ZoneCaseOf("{\"zoneId\":\"zone:7:9\",\"delete\":true,\"add\":[]}", "400 Delete cannot be combined with add or remove. | about -");
        yield return ZoneCaseOf("{\"zoneId\":\"zone:7:3\",\"kind\":\"growing\"}", "409 Only stockpile and growing zones can be edited. | about -");
        yield return ZoneCaseOf("{\"delete\":true,\"remove\":[]}", "400 Field 'zoneId' is required to delete a zone. | about -");
        yield return ZoneCaseOf("{\"remove\":[]}", "400 To create a zone, give kind (stockpile or growing) and add rectangles; to change one, give zoneId. | about -");
    }

    private static void CheckZoneCases(IEnumerable<ZoneCase> cases)
    {
        var wrong = new List<string>();
        WithPinGame(() =>
        {
            foreach (ZoneCase each in cases)
            {
                string actual = RunSetZone(each.Body);
                if (actual != each.Expected)
                {
                    wrong.Add(each.Body + ": expected <" + each.Expected + "> got <" + actual + ">");
                }
            }
        });
        Check(wrong.Count == 0, string.Join("\n  ", wrong.ToArray()));
    }

    // A create and a delete are answered from their receipts when the requestId and their arguments match, refused
    // when only the requestId does, and a change to an existing zone keeps no receipt at all.
    private static void CheckZoneReceipts()
    {
        var wrong = new List<string>();
        WithPinGame(() =>
        {
            Map map = Find.CurrentMap;
            object rects = PinRects("[{\"x\":1,\"z\":2,\"width\":3}]");
            KeepPinReceipt(PinKey("create", map, "growing", "Pin new", rects));
            KeepPinReceipt(PinKey("delete", map, "delete", "zone:7:1"));
            KeepPinReceipt(PinKey("change", map, "anything"));
            var cases = new[]
            {
                ZoneCaseOf("{\"requestId\":\"create\",\"kind\":\"Growing\",\"label\":\"Pin new\",\"add\":[{\"x\":1,\"z\":2,\"width\":3,\"height\":1}]}", "200 changed=False data=\"kept create\" | about Create a growing zone @ 1,2 2,2 3,2"),
                ZoneCaseOf("{\"requestId\":\"create\",\"kind\":\"growing\",\"label\":\"Pin other\",\"add\":[{\"x\":1,\"z\":2,\"width\":3}]}", "409 requestId 'create' was already used for a different set_zone call. | about Create a growing zone @ 1,2 2,2 3,2"),
                ZoneCaseOf("{\"requestId\":\"create\",\"kind\":\"stockpile\",\"label\":\"Pin new\",\"add\":[{\"x\":1,\"z\":2,\"width\":3}]}", "409 requestId 'create' was already used for a different set_zone call. | about Create a stockpile zone @ 1,2 2,2 3,2"),
                // The kind is checked against the zone only when the delete runs, so it is not part of the key.
                ZoneCaseOf("{\"requestId\":\"delete\",\"zoneId\":\"zone:7:1\",\"delete\":true,\"kind\":\"growing\"}", "200 changed=False data=\"kept delete\" | about -"),
                ZoneCaseOf("{\"requestId\":\"delete\",\"zoneId\":\"zone:7:2\",\"delete\":true}", "409 requestId 'delete' was already used for a different set_zone call. | about -"),
                ZoneCaseOf("{\"requestId\":\"change\",\"zoneId\":\"zone:7:1\",\"label\":\"Pin field\"}", "409 Another zone is already called 'Pin field'. | about Change 'Pin store' @ 10,10 11,10"),
            };
            foreach (ZoneCase each in cases)
            {
                string actual = RunSetZone(each.Body);
                if (actual != each.Expected)
                {
                    wrong.Add(each.Body + ": expected <" + each.Expected + "> got <" + actual + ">");
                }
            }
        });
        Check(wrong.Count == 0, string.Join("\n  ", wrong.ToArray()));
    }

    // Runs set_zone with this body inside an agent log call: its reply or refusal, and what the log was told it is about.
    private static string RunSetZone(string body)
    {
        LogCall("Begin", "set_zone", "c");
        string reply = SetZoneReply(body);
        object call = AgentLogType().GetField("call", Static).GetValue(null);
        LogCall("Reset");
        return reply + " | about " + DescribeAbout(call);
    }

    private static string SetZoneReply(string body)
    {
        object response;
        try
        {
            response = Invoke("RiMCP.Command.ZoneCommandService", "SetZone", Request("/v1/zones", "POST", body), Route());
        }
        catch (Exception e) when (e.GetType().GetField("StatusCode") != null)
        {
            return e.GetType().GetField("StatusCode").GetValue(e) + " " + e.Message;
        }
        // The envelope ends with its data; what comes before it (load id, tick) differs between runs.
        string json = (string)response.GetType().GetField("Body").GetValue(response);
        string data = json.Substring(json.IndexOf(DataField, StringComparison.Ordinal) + DataField.Length).TrimEnd('}');
        return response.GetType().GetField("StatusCode").GetValue(response) + " changed=" + response.GetType().GetField("Changed").GetValue(response) + " data=" + data;
    }

    private const string DataField = "\"data\":";

    private static string DescribeAbout(object call)
    {
        string about = call == null ? null : (string)call.GetType().GetField("About").GetValue(call);
        if (about == null)
        {
            return "-";
        }
        var targets = ((IEnumerable)call.GetType().GetField("AboutTargets").GetValue(call)).Cast<object>();
        return about + " @ " + string.Join(" ", targets.Select(target => Field<int>(target, "X") + "," + Field<int>(target, "Z")).ToArray());
    }

    // A game with maps 7 (shown) and 8, without the Game constructor, which boots native systems. Map 7 holds a
    // stockpile, a growing zone, and a fishing zone, which set_zone cannot edit.
    private static void WithPinGame(Action action)
    {
        Game game = (Game)FormatterServices.GetUninitializedObject(typeof(Game));
        var maps = new List<Map>
        {
            PinMap(PinMapId, PinZone<Zone_Stockpile>(PinStockpileNumber, "Pin store", new IntVec3(10, 0, 10), new IntVec3(11, 0, 10)),
                PinZone<Zone_Growing>(PinGrowingNumber, "Pin field", new IntVec3(20, 0, 20)),
                PinZone<Zone_Fishing>(PinFishingNumber, "Pin fish", new IntVec3(30, 0, 30))),
            PinMap(PinOtherMapId),
        };
        typeof(Game).GetField("maps", PinFields).SetValue(game, maps);
        game.currentMapIndex = 0;
        FieldInfo receipts = mod.GetType("RiMCP.Command.CommandReceipts", true).GetField("receipts", Static);
        Current.Game = game;
        try
        {
            action();
        }
        finally
        {
            ((IList)receipts.GetValue(null)).Clear();
            LogCall("Reset");
            Current.Game = null;
        }
    }

    private static Map PinMap(int id, params Zone[] zones)
    {
        Map map = (Map)FormatterServices.GetUninitializedObject(typeof(Map));
        map.uniqueID = id;
        map.info = new MapInfo { Size = new IntVec3(PinMapSide, 1, PinMapSide) };
        map.zoneManager = (ZoneManager)FormatterServices.GetUninitializedObject(typeof(ZoneManager));
        typeof(ZoneManager).GetField("allZones", PinFields).SetValue(map.zoneManager, zones.ToList());
        return map;
    }

    // cellsShuffled is set, so Zone.Cells returns the cells as given.
    private static Zone PinZone<T>(int number, string label, params IntVec3[] cells) where T : Zone
    {
        Zone zone = (Zone)FormatterServices.GetUninitializedObject(typeof(T));
        zone.ID = number;
        zone.label = label;
        zone.cells = cells.ToList();
        typeof(Zone).GetField("cellsShuffled", PinFields).SetValue(zone, true);
        return zone;
    }

    private static object PinRects(string json)
    {
        Type rect = mod.GetType("RiMCP.Command.CellRectBody", true);
        var serializer = new System.Runtime.Serialization.Json.DataContractJsonSerializer(rect.MakeArrayType());
        using (var stream = new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)))
        {
            return serializer.ReadObject(stream);
        }
    }

    private static object PinKey(string requestId, Map map, params object[] arguments)
    {
        return Invoke("RiMCP.Command.RequestKey", "For", "set_zone", requestId, map, arguments);
    }

    private static void KeepPinReceipt(object key)
    {
        Type receiptType = mod.GetType("RiMCP.Command.CommandReceipts+Receipt", true);
        object receipt = Activator.CreateInstance(receiptType, true);
        receiptType.GetField("Game").SetValue(receipt, Current.Game);
        receiptType.GetField("Key").SetValue(receipt, key);
        receiptType.GetField("Data").SetValue(receipt, "kept " + Field<string>(key, "RequestId"));
        IList receipts = (IList)mod.GetType("RiMCP.Command.CommandReceipts", true).GetField("receipts", Static).GetValue(null);
        receipts.Add(receipt);
    }

    // Every outcome of a storage entry, each compared in full: names, kinds, outcomes, reasons, and the special
    // filters listed, with and without a building's limit, allowing and disallowing.
    private static void CheckEntryOutcomes()
    {
        object initialized = typeof(ThingCategoryNodeDatabase).GetField("initialized", Static).GetValue(null);
        typeof(ThingCategoryNodeDatabase).GetField("initialized", Static).SetValue(null, true);
        try
        {
            CheckEntryGolden();
        }
        finally
        {
            typeof(ThingCategoryNodeDatabase).GetField("initialized", Static).SetValue(null, initialized);
        }
    }

    private static void CheckEntryGolden()
    {
        // Tools hold an axe and a saw, and a sub-category holds a hammer. The building holds the axe and the
        // hammer, not the saw, and refuses worn tools whatever its settings.
        ThingCategoryDef tools = PinCategory("M2Tools");
        ThingCategoryDef hand = PinCategory("M2HandTools");
        tools.childCategories.Add(hand);
        hand.parent = tools;
        ThingDef axe = PinThing("M2Axe", tools), saw = PinThing("M2Saw", tools), hammer = PinThing("M2Hammer", hand);
        SpecialThingFilterDef worn = PinSpecial("M2Worn", tools, true);
        SpecialThingFilterDef rusty = PinSpecial("M2Rusty", tools, true);
        SpecialThingFilterDef fixedByGame = PinSpecial("M2GameOnly", tools, false);
        // A name used by a category, a special filter and a thing is the category.
        ThingCategoryDef same = PinCategory("M2Same");
        PinSpecial("M2Same", same, true);
        PinThing("M2Same", same);
        ThingFilter limit = new ThingFilter();
        foreach (ThingDef held in new[] { axe, hammer }) limit.SetAllow(held, true);
        limit.SetAllow(worn, false);
        ThingFilter filter = new ThingFilter();
        filter.SetAllow(worn, false);
        filter.SetAllow(rusty, false);

        var steps = new List<string>();
        Func<string, bool, ThingFilter, string> entry = (name, allow, bound) => PinEntry(filter, bound, name, allow);
        steps.Add(entry(null, true, limit));
        steps.Add(entry("  M2Nothing ", false, limit));
        steps.Add(entry("M2GameOnly", false, limit));
        steps.Add(entry("M2Worn", true, limit));
        steps.Add(entry("M2Worn", false, limit));
        steps.Add(entry("M2Worn", true, null));
        steps.Add(entry("M2Worn", true, null));
        steps.Add(entry("M2Worn", false, null));
        steps.Add(entry(" M2Saw ", true, limit));
        steps.Add(entry("M2Axe", true, limit));
        steps.Add(entry("M2Axe", true, limit));
        steps.Add(entry("M2Tools", true, limit));
        steps.Add(entry("M2Tools", false, limit));
        steps.Add(entry("M2Tools", false, limit));
        steps.Add(entry("M2HandTools", true, null));
        steps.Add(entry("M2Rusty", true, null));
        steps.Add(entry("M2Saw", true, null));
        steps.Add(entry("M2Same", false, null));
        steps.Add("final " + string.Join(",", new[] { axe, saw, hammer }.Where(filter.Allows).Select(def => def.defName).ToArray())
            + " specials " + string.Join(",", new[] { worn, rusty, fixedByGame }.Where(filter.Allows).Select(def => def.defName).ToArray()));

        string[] expected =
        {
            "False name= kind=- allow=True outcome=rejected reason=Unknown thing, category, or special filter. Use a ThingDef, ThingCategoryDef, or SpecialThingFilterDef defName from search_defs. own=- fixed=-",
            "False name=M2Nothing kind=- allow=False outcome=rejected reason=Unknown thing, category, or special filter. Use a ThingDef, ThingCategoryDef, or SpecialThingFilterDef defName from search_defs. own=- fixed=-",
            "False name=M2GameOnly kind=specialFilter allow=False outcome=rejected reason=The game sets M2GameOnly itself; it cannot be changed. own=- fixed=-",
            "False name=M2Worn kind=specialFilter allow=True outcome=rejected reason=This storage refuses what M2Worn covers, whatever its settings. own=- fixed=-",
            "False name=M2Worn kind=specialFilter allow=False outcome=alreadySatisfied reason=- own=- fixed=-",
            "True name=M2Worn kind=specialFilter allow=True outcome=applied reason=- own=- fixed=-",
            "False name=M2Worn kind=specialFilter allow=True outcome=alreadySatisfied reason=- own=- fixed=-",
            "True name=M2Worn kind=specialFilter allow=False outcome=applied reason=- own=- fixed=-",
            "False name=M2Saw kind=thing allow=True outcome=rejected reason=This storage cannot hold M2Saw. own=- fixed=-",
            "True name=M2Axe kind=thing allow=True outcome=applied reason=- own=M2Rusty fixed=M2Worn",
            "False name=M2Axe kind=thing allow=True outcome=alreadySatisfied reason=- own=M2Rusty fixed=M2Worn",
            "True name=M2Tools kind=category allow=True outcome=applied reason=- own=M2Rusty fixed=M2Worn",
            "True name=M2Tools kind=category allow=False outcome=applied reason=- own=- fixed=-",
            "False name=M2Tools kind=category allow=False outcome=alreadySatisfied reason=- own=- fixed=-",
            "True name=M2HandTools kind=category allow=True outcome=applied reason=- own=M2Worn,M2Rusty fixed=-",
            "True name=M2Rusty kind=specialFilter allow=True outcome=applied reason=- own=- fixed=-",
            "True name=M2Saw kind=thing allow=True outcome=applied reason=- own=M2Worn fixed=-",
            "False name=M2Same kind=category allow=False outcome=alreadySatisfied reason=- own=- fixed=-",
            "final M2Saw,M2Hammer specials M2Rusty,M2GameOnly",
        };
        var wrong = new List<string>();
        for (int i = 0; i < Math.Max(expected.Length, steps.Count); i++)
        {
            string want = i < expected.Length ? expected[i] : "none";
            string got = i < steps.Count ? steps[i] : "none";
            if (want != got)
            {
                wrong.Add("step " + i + ": expected <" + want + "> got <" + got + ">");
            }
        }
        Check(wrong.Count == 0, string.Join("\n  ", wrong.ToArray()));
    }

    // One entry applied: whether it changed the filter, and the entry it listed, every field.
    private static string PinEntry(ThingFilter filter, ThingFilter limit, string name, bool allow)
    {
        var entries = new List<object>();
        bool changed = (bool)Invoke("RiMCP.Command.ZoneCommandService", "ApplyEntry", filter, limit, name, allow, entries);
        var dto = (Dictionary<string, object>)entries.Single();
        Func<string, string> text = key => dto.TryGetValue(key, out object value) && value != null ? Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) : "-";
        Func<string, string> names = key => dto.TryGetValue(key, out object value) && value != null ? string.Join(",", (string[])value) : "-";
        return changed + " name=" + text("name") + " kind=" + text("kind") + " allow=" + text("allow") + " outcome=" + text("outcome")
            + " reason=" + text("reason") + " own=" + names("specialFiltersOff") + " fixed=" + names("fixedSpecialFiltersOff");
    }

    private static ThingCategoryDef PinCategory(string name)
    {
        ThingCategoryDef category = Category(name);
        category.childSpecialFilters = new List<SpecialThingFilterDef>();
        DefDatabase<ThingCategoryDef>.Add(category);
        return category;
    }

    private static ThingDef PinThing(string name, ThingCategoryDef category)
    {
        ThingDef thing = PlainDef(name);
        thing.thingCategories = new List<ThingCategoryDef> { category };
        category.childThingDefs.Add(thing);
        DefDatabase<ThingDef>.Add(thing);
        return thing;
    }

    private static SpecialThingFilterDef PinSpecial(string name, ThingCategoryDef category, bool configurable)
    {
        SpecialThingFilterDef special = (SpecialThingFilterDef)FormatterServices.GetUninitializedObject(typeof(SpecialThingFilterDef));
        special.defName = name;
        special.parentCategory = category;
        special.configurable = configurable;
        special.workerClass = typeof(RegressionMatchAll);
        category.childSpecialFilters.Add(special);
        DefDatabase<SpecialThingFilterDef>.Add(special);
        return special;
    }
}
