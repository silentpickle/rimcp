using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

// set_area's and set_storage's checks, pinned before ZoneCommandService.SetArea and SetStorage are split. Offline,
// each request runs on a fresh game made without its constructor: map 7 (shown) holds the Home area, a build-roof
// area, two allowed areas, a stockpile, a growing zone, a bed and a shelf; map 8 has none of them. Every refusal is
// driven, with what the agent log is told the call is about and what it is told was done: area changes that set no
// cell (cells already as asked, cells outside the map, renames), and storage priority, allow-all, disallow-all and
// entry changes for a stockpile and a shelf. Setting a cell, creating and deleting an area, and storage changes on the
// game's real categories need the game's map systems and are pinned by the areas_storage replay suite.
internal static partial class Program
{
    private const int AreaPinHomeId = 0;
    private const int AreaPinRoofId = 1;
    private const int AreaPinPenId = 4;
    private const int AreaPinYardId = 5;
    private const int AreaPinFirstExtraId = 10;
    // The game allows ten allowed areas; the pin map has two, so eight more fill it and seven leave room for one.
    private const int AreaPinExtraToFill = 8;
    private const int AreaPinExtraToLeaveOne = 7;
    private const int AreaPinBedNumber = 900;
    private const int AreaPinShelfNumber = 901;

    private sealed class AreaCase
    {
        public string Body;
        public string Expected;
        public int ExtraAllowed;
    }

    // The Home area under its own name: the game's label is translated, which needs its language data.
    private sealed class PinHomeArea : Area_Home
    {
        public override string Label => "Pin home";
    }

    // A shelf under its own name: the game's label reads its hit points, which need the stat defs.
    private sealed class PinShelf : Building_Storage
    {
        public override string Label => "Pin shelf";

        public override string LabelNoCount => "Pin shelf";

        public override string LabelShort => "Pin shelf";
    }

    private sealed class PinRoofArea : Area_BuildRoof
    {
        public override string Label => "Pin roof";
    }

    private static void RegisterAreaStoragePinChecks()
    {
        Test("X6_area_refusals", () => CheckAreaCases("SetArea", AreaRefusalCases()));
        Test("X6_area_order", () => CheckAreaCases("SetArea", AreaOrderCases()));
        Test("X6_unpainted_changes", () => CheckAreaCases("SetArea", AreaUnpaintedCases()));
        Test("X6_area_limit", () => CheckAreaCases("SetArea", AreaLimitCases()));
        Test("X6_area_receipts", CheckAreaReceipts);
        Test("X6_storage_refusals", () => CheckAreaCases("SetStorage", StorageRefusalCases()));
        Test("X6_storage_changes", () => CheckAreaCases("SetStorage", StorageChangeCases()));
    }

    private static AreaCase AreaCaseOf(string body, string expected, int extraAllowed = 0)
    {
        return new AreaCase { Body = body, Expected = expected, ExtraAllowed = extraAllowed };
    }

    // One refusal per check, each alone in its request.
    private static IEnumerable<AreaCase> AreaRefusalCases()
    {
        yield return AreaCaseOf("{\"requestId\":\" \"}", "400 Field 'requestId' must be 1 to 100 characters. | about -");
        yield return AreaCaseOf("{\"mapId\":\"9\"}", "404 No map '9'; the maps are 7, 8. | about -");
        // set_area acts on any map, not only the one shown; map 8 has no Home area.
        yield return AreaCaseOf("{\"mapId\":\"8\",\"areaId\":\"home\"}", "404 Area not found. Use home, buildRoof, noRoof, snowClear, pollutionClear or an area id from list_zones. | about -");
        yield return AreaCaseOf("{\"areaId\":\"home\",\"add\":[{\"x\":1}]}", "400 Field 'add[0]' needs x and z. | about -");
        yield return AreaCaseOf("{\"areaId\":\"home\",\"remove\":[null]}", "400 Field 'remove[0]' needs x and z. | about -");
        yield return AreaCaseOf("{\"areaId\":\"area:7:4\",\"delete\":true,\"add\":[]}", "400 Delete cannot be combined with other changes. | about -");
        yield return AreaCaseOf("{\"areaId\":\"area:7:4\",\"delete\":true,\"remove\":[]}", "400 Delete cannot be combined with other changes. | about -");
        yield return AreaCaseOf("{\"areaId\":\"area:7:4\",\"delete\":true,\"label\":\"Pin new\"}", "400 Delete cannot be combined with other changes. | about -");
        // A blank label is no label, so this delete goes ahead and is refused for the area it names.
        yield return AreaCaseOf("{\"areaId\":\" home \",\"delete\":true,\"label\":\" \"}", "409 Only allowed areas can be deleted. | about Delete the Home area @ 5,5 6,5 48,49 49,49");
        yield return AreaCaseOf("{\"areaId\":\"area:7:9\",\"delete\":true}", "404 Area not found. Use home, buildRoof, noRoof, snowClear, pollutionClear or an area id from list_zones. | about -");
        yield return AreaCaseOf("{\"areaId\":\"area:7:1\",\"delete\":true}", "409 Only allowed areas can be deleted. | about Delete 'Pin roof' @ ");
        yield return AreaCaseOf("{\"delete\":true}", "400 Field 'areaId' is required to delete an area or remove cells. | about -");
        yield return AreaCaseOf("{\"areaId\":\" \",\"delete\":true}", "400 Field 'areaId' is required to delete an area or remove cells. | about -");
        yield return AreaCaseOf("{\"remove\":[]}", "400 Field 'areaId' is required to delete an area or remove cells. | about -");
        yield return AreaCaseOf("{\"delete\":false,\"remove\":[{\"x\":1,\"z\":1}]}", "400 Field 'areaId' is required to delete an area or remove cells. | about -");
        yield return AreaCaseOf("{\"areaId\":\"home\",\"label\":\"Base\"}", "409 Only allowed areas can be renamed. | about -");
        yield return AreaCaseOf("{\"areaId\":\"area:7:9\",\"add\":[{\"x\":1,\"z\":1}]}", "404 Area not found. Use home, buildRoof, noRoof, snowClear, pollutionClear or an area id from list_zones. | about -");
        yield return AreaCaseOf("{\"areaId\":\"area:8:4\"}", "404 Area not found. Use home, buildRoof, noRoof, snowClear, pollutionClear or an area id from list_zones. | about -");
        yield return AreaCaseOf("{\"areaId\":\"4\",\"label\":\" Pin yard \"}", "409 Another area is already called 'Pin yard'. | about Change 'Pin pen' @ 12,12");
        yield return AreaCaseOf("{\"areaId\":\"area:7:5\",\"label\":\"Pin roof\"}", "409 Another area is already called 'Pin roof'. | about Change 'Pin yard' @ ");
        yield return AreaCaseOf("{\"label\":\"Pin home\",\"add\":[{\"x\":1,\"z\":1,\"width\":2}]}", "409 Another area is already called 'Pin home'. | about Create an allowed area @ 1,1 2,1");
    }

    // Requests with several faults: which one is refused first.
    private static IEnumerable<AreaCase> AreaOrderCases()
    {
        yield return AreaCaseOf("{\"requestId\":\"\",\"mapId\":\"9\"}", "400 Field 'requestId' must be 1 to 100 characters. | about -");
        yield return AreaCaseOf("{\"mapId\":\"9\",\"add\":[{}]}", "404 No map '9'; the maps are 7, 8. | about -");
        yield return AreaCaseOf("{\"areaId\":\"area:7:9\",\"add\":[{}],\"remove\":[{}]}", "400 Field 'add[0]' needs x and z. | about -");
        yield return AreaCaseOf("{\"areaId\":\"area:7:9\",\"delete\":true,\"remove\":[{}]}", "400 Field 'remove[0]' needs x and z. | about -");
        yield return AreaCaseOf("{\"areaId\":\"area:7:9\",\"delete\":true,\"add\":[]}", "400 Delete cannot be combined with other changes. | about -");
        yield return AreaCaseOf("{\"areaId\":\"area:7:1\",\"label\":\"Pin new\"}", "409 Only allowed areas can be renamed. | about -");
        yield return AreaCaseOf("{\"delete\":true,\"label\":\"Pin new\"}", "400 Field 'areaId' is required to delete an area or remove cells. | about -");
        // With no room for another allowed area, a create is refused for that before its label is looked at.
        yield return AreaCaseOf("{\"label\":\"Pin home\"}", "409 The map already has the maximum number of allowed areas. | about Create an allowed area @ ", AreaPinExtraToFill);
    }

    // Changes that set no cell: cells already as asked, cells outside the map, and renames.
    private static IEnumerable<AreaCase> AreaUnpaintedCases()
    {
        yield return AreaCaseOf("{\"areaId\":\" HOME \"}", "200 changed=False data={\"area\":{\"id\":\"home\",\"label\":\"Pin home\",\"cellCount\":4},\"created\":false | about Change the Home area @ 5,5 6,5 48,49 49,49 | log noChange: Change the Home area: nothing to do []");
        yield return AreaCaseOf("{\"areaId\":\"home\",\"add\":[{\"x\":5,\"z\":5,\"width\":2},{\"x\":48,\"z\":49,\"width\":4}],\"remove\":[{\"x\":1,\"z\":1}]}", "200 changed=False data={\"area\":{\"id\":\"home\",\"label\":\"Pin home\",\"cellCount\":4},\"created\":false,\"added\":{\"applied\":0,\"alreadySatisfied\":4,\"rejectedCount\":0,\"rejected\":[],\"outsideMap\":2},\"removed\":{\"applied\":0,\"alreadySatisfied\":1,\"rejectedCount\":0,\"rejected\":[] | about Change the Home area @ 5,5 6,5 48,49 49,49 | log noChange: Change the Home area: already so []");
        yield return AreaCaseOf("{\"areaId\":\"area:7:4\",\"add\":[{\"x\":12,\"z\":12}],\"remove\":[{\"x\":1,\"z\":1,\"width\":2}]}", "200 changed=False data={\"area\":{\"id\":\"area:7:4\",\"label\":\"Pin pen\",\"cellCount\":1},\"created\":false,\"added\":{\"applied\":0,\"alreadySatisfied\":1,\"rejectedCount\":0,\"rejected\":[]},\"removed\":{\"applied\":0,\"alreadySatisfied\":2,\"rejectedCount\":0,\"rejected\":[] | about Change 'Pin pen' @ 12,12 | log noChange: Change 'Pin pen': already so []");
        yield return AreaCaseOf("{\"areaId\":\"area:7:1\"}", "200 changed=False data={\"area\":{\"id\":\"buildRoof\",\"label\":\"Pin roof\",\"cellCount\":0},\"created\":false | about Change 'Pin roof' @  | log noChange: Change 'Pin roof': nothing to do []");
        yield return AreaCaseOf("{\"areaId\":\"area:7:4\",\"add\":[]}", "200 changed=False data={\"area\":{\"id\":\"area:7:4\",\"label\":\"Pin pen\",\"cellCount\":1},\"created\":false,\"added\":{\"applied\":0,\"alreadySatisfied\":0,\"rejectedCount\":0,\"rejected\":[] | about Change 'Pin pen' @ 12,12 | log noChange: Change 'Pin pen': nothing to do []");
        yield return AreaCaseOf("{\"areaId\":\"area:7:4\",\"label\":\" Pin pen \"}", "200 changed=False data={\"area\":{\"id\":\"area:7:4\",\"label\":\"Pin pen\",\"cellCount\":1},\"created\":false | about Change 'Pin pen' @ 12,12 | log noChange: Change 'Pin pen': nothing to do []");
        yield return AreaCaseOf("{\"areaId\":\"area:7:5\",\"label\":\"Pin field\"}", "200 changed=True data={\"area\":{\"id\":\"area:7:5\",\"label\":\"Pin field\",\"cellCount\":0},\"created\":false | about Change 'Pin yard' @  | log done: Changed 'Pin field': renamed it []");
    }

    // The game's limit of ten allowed areas: one short of it, a create goes on to its next check.
    private static IEnumerable<AreaCase> AreaLimitCases()
    {
        yield return AreaCaseOf("{\"label\":\"Pin pen\"}", "409 Another area is already called 'Pin pen'. | about Create an allowed area @ ", AreaPinExtraToLeaveOne);
        yield return AreaCaseOf("{\"label\":\"Pin pen\"}", "409 The map already has the maximum number of allowed areas. | about Create an allowed area @ ", AreaPinExtraToFill);
    }

    // A create and a delete are answered from their receipts when the requestId and their arguments match, refused
    // when only the requestId does; a change to an existing area keeps no receipt at all.
    private static void CheckAreaReceipts()
    {
        var cases = new[]
        {
            AreaCaseOf("{\"requestId\":\"create\",\"label\":\" Pin new \",\"add\":[{\"x\":1,\"z\":2,\"width\":3,\"height\":1}]}", "200 changed=False data=\"kept create\" | about Create an allowed area @ 1,2 2,2 3,2", AreaPinExtraToFill),
            AreaCaseOf("{\"requestId\":\"create\",\"label\":\"Pin other\",\"add\":[{\"x\":1,\"z\":2,\"width\":3}]}", "409 requestId 'create' was already used for a different set_area call. | about Create an allowed area @ 1,2 2,2 3,2"),
            AreaCaseOf("{\"requestId\":\"create\",\"label\":\"Pin new\"}", "409 requestId 'create' was already used for a different set_area call. | about Create an allowed area @ "),
            AreaCaseOf("{\"requestId\":\"delete\",\"areaId\":\" area:7:4 \",\"delete\":true}", "200 changed=False data=\"kept delete\" | about -"),
            AreaCaseOf("{\"requestId\":\"delete\",\"areaId\":\"area:7:5\",\"delete\":true}", "409 requestId 'delete' was already used for a different set_area call. | about -"),
            AreaCaseOf("{\"requestId\":\"change\",\"areaId\":\"home\"}", "200 changed=False data={\"area\":{\"id\":\"home\",\"label\":\"Pin home\",\"cellCount\":4},\"created\":false | about Change the Home area @ 5,5 6,5 48,49 49,49 | log noChange: Change the Home area: nothing to do []"),
        };
        var wrong = new List<string>();
        foreach (AreaCase each in cases)
        {
            string actual = null;
            WithAreaPinGame(each.ExtraAllowed, () =>
            {
                Map map = Find.CurrentMap;
                object rects = PinRects("[{\"x\":1,\"z\":2,\"width\":3}]");
                KeepPinReceipt(AreaPinKey("create", map, "Pin new", rects));
                KeepPinReceipt(AreaPinKey("delete", map, "delete", "area:7:4"));
                KeepPinReceipt(AreaPinKey("change", map, "anything"));
                actual = RunAreaCommand("SetArea", each.Body);
            });
            if (actual != each.Expected)
            {
                wrong.Add(each.Body + ": expected <" + each.Expected + "> got <" + actual + ">");
            }
        }
        Check(wrong.Count == 0, string.Join("\n  ", wrong.ToArray()));
    }

    private static IEnumerable<AreaCase> StorageRefusalCases()
    {
        const string either = "400 Give either zoneId (a stockpile) or buildingId (a storage building such as a shelf). | about -";
        yield return AreaCaseOf("{}", either);
        yield return AreaCaseOf("{\"zoneId\":\" \",\"buildingId\":\"\"}", either);
        yield return AreaCaseOf("{\"zoneId\":\"zone:7:1\",\"buildingId\":\"Shelf901\"}", either);
        yield return AreaCaseOf("{\"mapId\":\"9\",\"zoneId\":\"zone:7:1\"}", "404 No map '9'; the maps are 7, 8. | about -");
        yield return AreaCaseOf("{\"mapId\":\"9\"}", "404 No map '9'; the maps are 7, 8. | about -");
        yield return AreaCaseOf("{\"zoneId\":\"zone:7:9\"}", "404 Stockpile not found. | about -");
        yield return AreaCaseOf("{\"zoneId\":\"zone:7:2\"}", "404 Stockpile not found. | about -");
        // set_storage acts on any map, not only the one shown; map 8 has no stockpile.
        yield return AreaCaseOf("{\"mapId\":\"8\",\"zoneId\":\"zone:8:1\"}", "404 Stockpile not found. | about -");
        yield return AreaCaseOf("{\"buildingId\":\"Bed900\"}", "404 Storage building not found. | about -");
        yield return AreaCaseOf("{\"buildingId\":\"Shelf902\"}", "404 Storage building not found. | about -");
        yield return AreaCaseOf("{\"zoneId\":\"zone:7:9\",\"allowAll\":true,\"disallowAll\":true}", "404 Stockpile not found. | about -");
        yield return AreaCaseOf("{\"zoneId\":\"zone:7:1\",\"allowAll\":true,\"disallowAll\":true,\"priority\":\"Urgent\"}", "400 allowAll and disallowAll cannot both be set. | about Change the storage of 'Pin store' @ 10,10 11,10");
        yield return AreaCaseOf("{\"buildingId\":\"Shelf901\",\"allowAll\":true,\"disallowAll\":true}", "400 allowAll and disallowAll cannot both be set. | about Change the storage of Pin shelf @ 15,15");
        yield return AreaCaseOf("{\"buildingId\":\"Thing_Shelf901\",\"allowAll\":true,\"disallowAll\":true}", "400 allowAll and disallowAll cannot both be set. | about Change the storage of Pin shelf @ 15,15");
        yield return AreaCaseOf("{\"zoneId\":\"zone:7:1\",\"priority\":\"Urgent\",\"allow\":[\"Pin\"]}", "400 Field 'priority' must be Low, Normal, Preferred, Important, or Critical. | about Change the storage of 'Pin store' @ 10,10 11,10");
    }

    // Changes a storage accepts or its priority, with what the agent log is told was done. What it accepts is listed
    // from the pin's empty root category, so it is always empty here.
    private static IEnumerable<AreaCase> StorageChangeCases()
    {
        yield return AreaCaseOf("{\"zoneId\":\"zone:7:1\",\"priority\":\" \",\"allowAll\":false,\"disallowAll\":true,\"allow\":[]}", "200 changed=True data={\"storage\":{\"id\":\"zone:7:1\",\"kind\":\"stockpile\",\"label\":\"Pin store\",\"cellCount\":2},\"previousPriority\":\"Normal\",\"priority\":\"Normal\",\"entries\":[],\"accepts\":{ | about Change the storage of 'Pin store' @ 10,10 11,10 | log done: Changed the storage: disallowed everything []");
        yield return AreaCaseOf("{\"zoneId\":\"zone:7:1\",\"priority\":\" low \"}", "200 changed=True data={\"storage\":{\"id\":\"zone:7:1\",\"kind\":\"stockpile\",\"label\":\"Pin store\",\"cellCount\":2},\"previousPriority\":\"Normal\",\"priority\":\"Low\",\"entries\":[],\"accepts\":{ | about Change the storage of 'Pin store' @ 10,10 11,10 | log done: Changed the storage: priority Low []");
        yield return AreaCaseOf("{\"zoneId\":\"zone:7:1\",\"priority\":\"Normal\",\"allowAll\":true,\"disallowAll\":false}", "200 changed=True data={\"storage\":{\"id\":\"zone:7:1\",\"kind\":\"stockpile\",\"label\":\"Pin store\",\"cellCount\":2},\"previousPriority\":\"Normal\",\"priority\":\"Normal\",\"entries\":[],\"accepts\":{ | about Change the storage of 'Pin store' @ 10,10 11,10 | log done: Changed the storage: allowed everything []");
        yield return AreaCaseOf("{\"zoneId\":\"zone:7:1\",\"priority\":\"CRITICAL\",\"allow\":[\"X6Nothing\"],\"disallow\":[\"X6Nothing\"]}", "200 changed=True data={\"storage\":{\"id\":\"zone:7:1\",\"kind\":\"stockpile\",\"label\":\"Pin store\",\"cellCount\":2},\"previousPriority\":\"Normal\",\"priority\":\"Critical\",\"entries\":[{\"name\":\"X6Nothing\",\"allow\":true,\"outcome\":\"rejected\",\"reason\":\"Unknown thing, category, or special filter. Use a ThingDef, ThingCategoryDef, or SpecialThingFilterDef defName from search_defs.\"},{\"name\":\"X6Nothing\",\"allow\":false,\"outcome\":\"rejected\",\"reason\":\"Unknown thing, category, or special filter. Use a ThingDef, ThingCategoryDef, or SpecialThingFilterDef defName from search_defs.\"}],\"accepts\":{ | about Change the storage of 'Pin store' @ 10,10 11,10 | log partlyDone: Changed the storage: priority Critical; 2 rejected [2 rejected: X6Nothing: Unknown thing, category, or special filter. Use a ThingDef, ThingCategoryDef, or SpecialThingFilterDef defName from search_defs.; X6Nothing: Unknown thing, category, or special filter. Use a ThingDef, ThingCategoryDef, or SpecialThingFilterDef defName from search_defs.]");
        yield return AreaCaseOf("{\"buildingId\":\"Shelf901\",\"priority\":\"Preferred\"}", "200 changed=True data={\"storage\":{\"ids\":{\"id\":\"Shelf901\",\"loadId\":\"Thing_Shelf901\"},\"def\":{\"defName\":\"Shelf\",\"label\":\"Shelf\"},\"label\":\"Pin shelf\",\"position\":{\"x\":15,\"y\":0,\"z\":15}},\"previousPriority\":\"Important\",\"priority\":\"Preferred\",\"entries\":[],\"accepts\":{ | about Change the storage of Pin shelf @ 15,15 | log done: Changed the storage: priority Preferred []");
        yield return AreaCaseOf("{\"buildingId\":\"Thing_Shelf901\",\"priority\":\"Important\",\"disallowAll\":true}", "200 changed=False data={\"storage\":{\"ids\":{\"id\":\"Shelf901\",\"loadId\":\"Thing_Shelf901\"},\"def\":{\"defName\":\"Shelf\",\"label\":\"Shelf\"},\"label\":\"Pin shelf\",\"position\":{\"x\":15,\"y\":0,\"z\":15}},\"previousPriority\":\"Important\",\"priority\":\"Important\",\"entries\":[],\"accepts\":{ | about Change the storage of Pin shelf @ 15,15 | log noChange: Change the storage: nothing to do []");
        yield return AreaCaseOf("{\"zoneId\":\"zone:7:1\",\"disallowAll\":true}", "200 changed=True data={\"storage\":{\"id\":\"zone:7:1\",\"kind\":\"stockpile\",\"label\":\"Pin store\",\"cellCount\":2},\"previousPriority\":\"Normal\",\"priority\":\"Normal\",\"entries\":[],\"accepts\":{ | about Change the storage of 'Pin store' @ 10,10 11,10 | log done: Changed the storage: disallowed everything []");
        yield return AreaCaseOf("{\"zoneId\":\"zone:7:1\",\"allowAll\":true}", "200 changed=True data={\"storage\":{\"id\":\"zone:7:1\",\"kind\":\"stockpile\",\"label\":\"Pin store\",\"cellCount\":2},\"previousPriority\":\"Normal\",\"priority\":\"Normal\",\"entries\":[],\"accepts\":{ | about Change the storage of 'Pin store' @ 10,10 11,10 | log done: Changed the storage: allowed everything []");
        // Entries of each outcome, applied in order: allow before disallow.
        yield return AreaCaseOf("{\"zoneId\":\"zone:7:1\",\"allow\":[\"X6Stone\",\"X6Stone\",\"X6Nothing\"],\"disallow\":[\"X6Stone\"]}", "200 changed=True data={\"storage\":{\"id\":\"zone:7:1\",\"kind\":\"stockpile\",\"label\":\"Pin store\",\"cellCount\":2},\"previousPriority\":\"Normal\",\"priority\":\"Normal\",\"entries\":[{\"name\":\"X6Stone\",\"kind\":\"thing\",\"allow\":true,\"outcome\":\"applied\"},{\"name\":\"X6Stone\",\"kind\":\"thing\",\"allow\":true,\"outcome\":\"alreadySatisfied\"},{\"name\":\"X6Nothing\",\"allow\":true,\"outcome\":\"rejected\",\"reason\":\"Unknown thing, category, or special filter. Use a ThingDef, ThingCategoryDef, or SpecialThingFilterDef defName from search_defs.\"},{\"name\":\"X6Stone\",\"kind\":\"thing\",\"allow\":false,\"outcome\":\"applied\"}],\"accepts\":{ | about Change the storage of 'Pin store' @ 10,10 11,10 | log partlyDone: Changed the storage: allowed X6Stone, disallowed X6Stone; 1 rejected [1 rejected: X6Nothing: Unknown thing, category, or special filter. Use a ThingDef, ThingCategoryDef, or SpecialThingFilterDef defName from search_defs.]");
        yield return AreaCaseOf("{\"zoneId\":\"zone:7:1\",\"allow\":[\"X6Nothing\",\"X6Stone\"]}", "200 changed=True data={\"storage\":{\"id\":\"zone:7:1\",\"kind\":\"stockpile\",\"label\":\"Pin store\",\"cellCount\":2},\"previousPriority\":\"Normal\",\"priority\":\"Normal\",\"entries\":[{\"name\":\"X6Nothing\",\"allow\":true,\"outcome\":\"rejected\",\"reason\":\"Unknown thing, category, or special filter. Use a ThingDef, ThingCategoryDef, or SpecialThingFilterDef defName from search_defs.\"},{\"name\":\"X6Stone\",\"kind\":\"thing\",\"allow\":true,\"outcome\":\"applied\"}],\"accepts\":{ | about Change the storage of 'Pin store' @ 10,10 11,10 | log partlyDone: Changed the storage: allowed X6Stone; 1 rejected [1 rejected: X6Nothing: Unknown thing, category, or special filter. Use a ThingDef, ThingCategoryDef, or SpecialThingFilterDef defName from search_defs.]");
        yield return AreaCaseOf("{\"zoneId\":\"zone:7:1\",\"disallow\":[\"X6Stone\",\"X6Nothing\"]}", "200 changed=False data={\"storage\":{\"id\":\"zone:7:1\",\"kind\":\"stockpile\",\"label\":\"Pin store\",\"cellCount\":2},\"previousPriority\":\"Normal\",\"priority\":\"Normal\",\"entries\":[{\"name\":\"X6Stone\",\"kind\":\"thing\",\"allow\":false,\"outcome\":\"alreadySatisfied\"},{\"name\":\"X6Nothing\",\"allow\":false,\"outcome\":\"rejected\",\"reason\":\"Unknown thing, category, or special filter. Use a ThingDef, ThingCategoryDef, or SpecialThingFilterDef defName from search_defs.\"}],\"accepts\":{ | about Change the storage of 'Pin store' @ 10,10 11,10 | log refused: Change the storage [1 rejected: X6Nothing: Unknown thing, category, or special filter. Use a ThingDef, ThingCategoryDef, or SpecialThingFilterDef defName from search_defs.]");
        // The log names at most three rejected entries.
        yield return AreaCaseOf("{\"zoneId\":\"zone:7:1\",\"allow\":[\"X6One\",\"X6Two\",\"X6Three\"]}", "200 changed=False data={\"storage\":{\"id\":\"zone:7:1\",\"kind\":\"stockpile\",\"label\":\"Pin store\",\"cellCount\":2},\"previousPriority\":\"Normal\",\"priority\":\"Normal\",\"entries\":[{\"name\":\"X6One\",\"allow\":true,\"outcome\":\"rejected\",\"reason\":\"Unknown thing, category, or special filter. Use a ThingDef, ThingCategoryDef, or SpecialThingFilterDef defName from search_defs.\"},{\"name\":\"X6Two\",\"allow\":true,\"outcome\":\"rejected\",\"reason\":\"Unknown thing, category, or special filter. Use a ThingDef, ThingCategoryDef, or SpecialThingFilterDef defName from search_defs.\"},{\"name\":\"X6Three\",\"allow\":true,\"outcome\":\"rejected\",\"reason\":\"Unknown thing, category, or special filter. Use a ThingDef, ThingCategoryDef, or SpecialThingFilterDef defName from search_defs.\"}],\"accepts\":{ | about Change the storage of 'Pin store' @ 10,10 11,10 | log refused: Change the storage [3 rejected: X6One: Unknown thing, category, or special filter. Use a ThingDef, ThingCategoryDef, or SpecialThingFilterDef defName from search_defs.; X6Two: Unknown thing, category, or special filter. Use a ThingDef, ThingCategoryDef, or SpecialThingFilterDef defName from search_defs.; X6Three: Unknown thing, category, or special filter. Use a ThingDef, ThingCategoryDef, or SpecialThingFilterDef defName from search_defs.]");
        yield return AreaCaseOf("{\"zoneId\":\"zone:7:1\",\"allow\":[\"X6One\",\"X6Two\",\"X6Three\",\"X6Four\"]}", "200 changed=False data={\"storage\":{\"id\":\"zone:7:1\",\"kind\":\"stockpile\",\"label\":\"Pin store\",\"cellCount\":2},\"previousPriority\":\"Normal\",\"priority\":\"Normal\",\"entries\":[{\"name\":\"X6One\",\"allow\":true,\"outcome\":\"rejected\",\"reason\":\"Unknown thing, category, or special filter. Use a ThingDef, ThingCategoryDef, or SpecialThingFilterDef defName from search_defs.\"},{\"name\":\"X6Two\",\"allow\":true,\"outcome\":\"rejected\",\"reason\":\"Unknown thing, category, or special filter. Use a ThingDef, ThingCategoryDef, or SpecialThingFilterDef defName from search_defs.\"},{\"name\":\"X6Three\",\"allow\":true,\"outcome\":\"rejected\",\"reason\":\"Unknown thing, category, or special filter. Use a ThingDef, ThingCategoryDef, or SpecialThingFilterDef defName from search_defs.\"},{\"name\":\"X6Four\",\"allow\":true,\"outcome\":\"rejected\",\"reason\":\"Unknown thing, category, or special filter. Use a ThingDef, ThingCategoryDef, or SpecialThingFilterDef defName from search_defs.\"}],\"accepts\":{ | about Change the storage of 'Pin store' @ 10,10 11,10 | log refused: Change the storage [4 rejected: X6One: Unknown thing, category, or special filter. Use a ThingDef, ThingCategoryDef, or SpecialThingFilterDef defName from search_defs.; X6Two: Unknown thing, category, or special filter. Use a ThingDef, ThingCategoryDef, or SpecialThingFilterDef defName from search_defs.; X6Three: Unknown thing, category, or special filter. Use a ThingDef, ThingCategoryDef, or SpecialThingFilterDef defName from search_defs.]");
    }

    private static void CheckAreaCases(string method, IEnumerable<AreaCase> cases)
    {
        var wrong = new List<string>();
        foreach (AreaCase each in cases)
        {
            string actual = null;
            WithAreaPinGame(each.ExtraAllowed, () => actual = RunAreaCommand(method, each.Body));
            if (actual != each.Expected)
            {
                wrong.Add(each.Body + ": expected <" + each.Expected + "> got <" + actual + ">");
            }
        }
        Check(wrong.Count == 0, string.Join("\n  ", wrong.ToArray()));
    }

    // Runs set_area or set_storage with this body inside an agent log call: its reply or refusal, and what the log
    // was told it is about.
    private static string RunAreaCommand(string method, string body)
    {
        LogCall("Begin", method == "SetArea" ? "set_area" : "set_storage", "c");
        string reply = AreaCommandReply(method, body);
        object call = AgentLogType().GetField("call", Static).GetValue(null);
        LogCall("Reset");
        return reply + " | about " + DescribeAbout(call) + DescribeReport(call);
    }

    // What the command reported to the agent log, when it reported anything: its outcome, line, and detail.
    private static string DescribeReport(object call)
    {
        string outcome = call == null ? null : Field<string>(call, "Outcome");
        if (outcome == null)
        {
            return "";
        }
        return " | log " + outcome + ": " + Field<string>(call, "Line") + " [" + Field<string>(call, "Detail") + "]";
    }

    private static string AreaCommandReply(string method, string body)
    {
        object response;
        try
        {
            response = Invoke("RiMCP.Command.ZoneCommandService", method, Request("/v1/areas", "POST", body), Route());
        }
        catch (Exception e) when (e.GetType().GetField("StatusCode") != null)
        {
            return e.GetType().GetField("StatusCode").GetValue(e) + " " + e.Message;
        }
        string json = (string)response.GetType().GetField("Body").GetValue(response);
        string data = json.Substring(json.IndexOf(DataField, StringComparison.Ordinal) + DataField.Length).TrimEnd('}');
        return response.GetType().GetField("StatusCode").GetValue(response) + " changed=" + response.GetType().GetField("Changed").GetValue(response) + " data=" + data;
    }

    // The zone pin's game, with areas, a stockpile with storage settings, and two colony buildings: a bed and a shelf.
    // extraAllowed more allowed areas, numbered from 10, bring the map nearer the game's limit.
    private static void WithAreaPinGame(int extraAllowed, Action action)
    {
        Game game = (Game)FormatterServices.GetUninitializedObject(typeof(Game));
        Zone_Stockpile stockpile = (Zone_Stockpile)PinZone<Zone_Stockpile>(PinStockpileNumber, "Pin store", new IntVec3(10, 0, 10), new IntVec3(11, 0, 10));
        stockpile.settings = PinStorageSettings(StoragePriority.Normal);
        // One thing allowed, so allowing or disallowing everything changes what the stockpile accepts.
        stockpile.settings.filter.SetAllow(PlainDef("X6Wood"), true);
        PinShelf shelf = (PinShelf)PinBuilding(new PinShelf(), "Shelf", AreaPinShelfNumber);
        shelf.settings = PinStorageSettings(StoragePriority.Important);
        // Standing on the shown map (index 0) at 15,15, as if spawned there.
        typeof(Thing).GetField("mapIndexOrState", PinFields).SetValue(shelf, (sbyte)0);
        typeof(Thing).GetField("positionInt", PinFields).SetValue(shelf, new IntVec3(15, 0, 15));
        shelf.def.building = new BuildingProperties { fixedStorageSettings = PinStorageSettings(StoragePriority.Normal) };
        Map shown = PinMap(PinMapId, stockpile, PinZone<Zone_Growing>(PinGrowingNumber, "Pin field", new IntVec3(20, 0, 20)));
        Map other = PinMap(PinOtherMapId);
        var areas = new List<Area>
        {
            PinArea(new PinHomeArea(), shown, AreaPinHomeId, new IntVec3(5, 0, 5), new IntVec3(6, 0, 5), new IntVec3(48, 0, 49), new IntVec3(49, 0, 49)),
            PinArea(new PinRoofArea(), shown, AreaPinRoofId),
            PinAllowed(shown, AreaPinPenId, "Pin pen", new IntVec3(12, 0, 12)),
            PinAllowed(shown, AreaPinYardId, "Pin yard"),
        };
        for (int i = 0; i < extraAllowed; i++)
        {
            areas.Add(PinAllowed(shown, AreaPinFirstExtraId + i, "Pin extra " + i));
        }
        PinAreaManager(shown, areas);
        PinAreaManager(other, new List<Area>());
        PinBuildings(shown, PinBuilding((Building)FormatterServices.GetUninitializedObject(typeof(Building_Bed)), "Bed", AreaPinBedNumber), shelf);
        PinBuildings(other);
        typeof(Game).GetField("maps", PinFields).SetValue(game, new List<Map> { shown, other });
        game.currentMapIndex = 0;
        FieldInfo receipts = mod.GetType("RiMCP.Command.CommandReceipts", true).GetField("receipts", Static);
        // A stockpile's limit is every thing the game can store, worked out once from every def; the pin's own defs
        // are not complete enough for that, so the limit here holds only the pin's stone.
        FieldInfo everStorable = typeof(StorageSettings).GetField("cachedEverStorableFixedSettings", Static);
        object kept = everStorable.GetValue(null);
        StorageSettings fixedSettings = (StorageSettings)FormatterServices.GetUninitializedObject(typeof(StorageSettings));
        fixedSettings.filter = new ThingFilter();
        fixedSettings.filter.SetAllow(AreaPinStone(), true);
        everStorable.SetValue(null, fixedSettings);
        // What a storage accepts is listed by the categories under the game's root, which the pin has none of.
        ThingCategoryDef root = ThingCategoryDefOf.Root;
        ThingCategoryDefOf.Root = Category("X6Root");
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
            everStorable.SetValue(null, kept);
            ThingCategoryDefOf.Root = root;
        }
    }

    // Kept in a class of its own: a game type in a field of Program itself would load before the game's assemblies.
    private static class AreaPinDefs
    {
        public static ThingDef Stone;
    }

    // A thing every storage here can hold, named in storage entries; made once, as the def database keeps it.
    private static ThingDef AreaPinStone()
    {
        if (AreaPinDefs.Stone == null)
        {
            AreaPinDefs.Stone = PinThing("X6Stone", PinCategory("X6Stones"));
        }
        return AreaPinDefs.Stone;
    }

    private static StorageSettings PinStorageSettings(StoragePriority priority)
    {
        StorageSettings settings = (StorageSettings)FormatterServices.GetUninitializedObject(typeof(StorageSettings));
        settings.filter = new ThingFilter();
        typeof(StorageSettings).GetField("priorityInt", PinFields).SetValue(settings, priority);
        return settings;
    }

    private static void PinAreaManager(Map map, List<Area> areas)
    {
        map.cellIndices = new CellIndices(map);
        map.areaManager = (AreaManager)FormatterServices.GetUninitializedObject(typeof(AreaManager));
        map.areaManager.map = map;
        typeof(AreaManager).GetField("areas", PinFields).SetValue(map.areaManager, areas);
        foreach (Area area in areas)
        {
            area.areaManager = map.areaManager;
        }
    }

    private static Area PinArea(Area area, Map map, int id, params IntVec3[] cells)
    {
        area.ID = id;
        BoolGrid grid = new BoolGrid(PinMapSide, PinMapSide);
        foreach (IntVec3 cell in cells)
        {
            grid[cell] = true;
        }
        typeof(Area).GetField("innerGrid", PinFields).SetValue(area, grid);
        return area;
    }

    private static Area PinAllowed(Map map, int id, string label, params IntVec3[] cells)
    {
        Area_Allowed allowed = (Area_Allowed)FormatterServices.GetUninitializedObject(typeof(Area_Allowed));
        allowed.RenamableLabel = label;
        return PinArea(allowed, map, id, cells);
    }

    private static void PinBuildings(Map map, params Building[] buildings)
    {
        map.listerBuildings = (ListerBuildings)FormatterServices.GetUninitializedObject(typeof(ListerBuildings));
        typeof(ListerBuildings).GetField("allBuildingsColonist", PinFields).SetValue(map.listerBuildings, buildings.ToList());
    }

    private static Building PinBuilding(Building building, string defName, int number)
    {
        building.def = PlainDef(defName);
        building.thingIDNumber = number;
        return building;
    }

    private static object AreaPinKey(string requestId, Map map, params object[] arguments)
    {
        return Invoke("RiMCP.Command.RequestKey", "For", "set_area", requestId, map, arguments);
    }
}
