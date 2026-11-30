using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

// place_blueprint's Place loop: cells off the map, buildings already there, compact replies, rooms, notes and
// cooler warnings, each reply and agent log entry compared in full with today's. The map is a bare 10x10 one with
// no fog and a thing grid, so the branches that need the game's build tool (placing, and the tool's refusals) are
// left to the place_blueprint replay suite.
internal static partial class Program
{
    private const int PlaceMapSide = 10;
    private const int PlaceMapLast = PlaceMapSide - 1;
    private const int PlaceOffMap = -1;
    private const int PlaceMiddle = 3;
    private const int PlaceCoolerX = 25;
    private const int PlaceCoolerZ = 5;
    // Far enough off the map that no cell within roof support reach of the room is on it.
    private const int PlaceRoomOrigin = 100;
    private const int PlaceRoomSide = 5;
    private const int PlaceWallId = 41;
    private const int PlaceSecondWallId = 42;
    private const int PlaceThirdWallId = 43;
    private const int PlaceMaxPlacements = 50;
    private const BindingFlags PlaceInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static void RegisterPlaceOutcomeChecks()
    {
        Test("M8_place_arguments", CheckPlaceArguments);
        Test("M8_outside_rejected", CheckOutsideRejected);
        Test("M8_inside_satisfied", CheckInsideSatisfied);
        Test("M8_compact_rooms", CheckCompactRooms);
    }

    // The refusals PlaceBlueprint gives before it looks at the game, and the placement limit on each side.
    private static void CheckPlaceArguments()
    {
        string fifty = PlaceBody(PlaceMaxPlacements);
        string fiftyOne = PlaceBody(PlaceMaxPlacements + 1);
        string actual = string.Join(" || ", new[]
        {
            PlaceRefusal("{\"placements\":[{\"def\":\"Wall\",\"x\":1,\"z\":1}]}"),
            PlaceRefusal("{\"requestId\":\"m8\"}"),
            PlaceRefusal("{\"requestId\":\"m8\",\"placements\":[]}"),
            PlaceRefusal(fiftyOne),
            PlaceRefusal(fifty),
        });
        const string expected = "CommandException 409 No active map is loaded."
            + " || CommandException 400 Missing required field 'placements'."
            + " || CommandException 400 Missing required field 'placements'."
            + " || CommandException 400 At most 50 placements per call."
            + " || CommandException 409 No active map is loaded.";
        CheckGolden(actual, expected, "place_blueprint's argument refusals");
    }

    private static string PlaceBody(int count)
    {
        string placements = string.Join(",", Enumerable.Range(0, count).Select(i => "{\"def\":\"Wall\",\"x\":" + i + ",\"z\":1}").ToArray());
        return "{\"requestId\":\"m8\",\"placements\":[" + placements + "]}";
    }

    // The status and message PlaceBlueprint refuses this body with.
    private static string PlaceRefusal(string body)
    {
        try
        {
            Invoke("RiMCP.Command.BuildService", "PlaceBlueprint", Request("/v1/blueprints", "POST", body), Route());
            return "accepted";
        }
        catch (Exception e) when (e.GetType().GetField("StatusCode") != null)
        {
            return e.GetType().Name + " " + e.GetType().GetField("StatusCode").GetValue(e) + " " + e.Message;
        }
    }

    // Four cells one step off each edge: each refused as outside the map, and the material note kept.
    private static void CheckOutsideRejected()
    {
        object wall = PlaceBuilding(PlaceWallDef(), Rot4.North, "Wall is not made from a material, so placements[0].stuff 'Steel' was ignored.");
        string actual = PlaceOutcome(PlaceMap(), false, new[] { wall, wall, wall, wall },
            new[] { PlaceEntry("Wall", PlaceOffMap, PlaceMiddle, 0), PlaceEntry("Wall", PlaceMapSide, PlaceMiddle, 0),
                PlaceEntry("Wall", PlaceMiddle, PlaceOffMap, 0), PlaceEntry("Wall", PlaceMiddle, PlaceMapSide, 0) },
            Array.Empty<object>());
        const string expected = "changed=False {\"applied\":0,\"alreadySatisfied\":0,\"rejectedCount\":4,\"results\":["
            + "{\"def\":\"Wall\",\"x\":-1,\"z\":3,\"rotation\":\"north\",\"outcome\":\"rejected\",\"reason\":\"Outside the map.\"},"
            + "{\"def\":\"Wall\",\"x\":10,\"z\":3,\"rotation\":\"north\",\"outcome\":\"rejected\",\"reason\":\"Outside the map.\"},"
            + "{\"def\":\"Wall\",\"x\":3,\"z\":-1,\"rotation\":\"north\",\"outcome\":\"rejected\",\"reason\":\"Outside the map.\"},"
            + "{\"def\":\"Wall\",\"x\":3,\"z\":10,\"rotation\":\"north\",\"outcome\":\"rejected\",\"reason\":\"Outside the map.\"}],"
            + "\"notes\":[\"Wall is not made from a material, so placements[0].stuff \\u0027Steel\\u0027 was ignored.\"]}"
            + " log=place_blueprint|c|refused|Place wall|4 rejected: Outside the map.|decision=False|note=False|attention=False|text=-"
            + "|targets=|done=-|waiting=";
        CheckGolden(actual, expected, "cells off the map");
    }

    // The first and last cells on the map, each holding the wall asked for: already satisfied, nothing placed.
    private static void CheckInsideSatisfied()
    {
        Map map = PlaceMap();
        ThingDef def = PlaceWallDef();
        PlaceThing(map, def, new IntVec3(0, 0, 0), PlaceWallId);
        PlaceThing(map, def, new IntVec3(PlaceMapLast, 0, PlaceMapLast), PlaceSecondWallId);
        object wall = PlaceBuilding(def, Rot4.North, null);
        string actual = PlaceOutcome(map, false, new[] { wall, wall },
            new[] { PlaceEntry("Wall", 0, 0, 0), PlaceEntry("Wall", PlaceMapLast, PlaceMapLast, 0) }, Array.Empty<object>());
        const string expected = "changed=False {\"applied\":0,\"alreadySatisfied\":2,\"rejectedCount\":0,\"results\":["
            + "{\"def\":\"Wall\",\"x\":0,\"z\":0,\"rotation\":\"north\",\"outcome\":\"alreadySatisfied\",\"id\":\"Wall41\",\"state\":\"built\",\"occupies\":{\"x\":0,\"z\":0,\"width\":1,\"height\":1}},"
            + "{\"def\":\"Wall\",\"x\":9,\"z\":9,\"rotation\":\"north\",\"outcome\":\"alreadySatisfied\",\"id\":\"Wall42\",\"state\":\"built\",\"occupies\":{\"x\":9,\"z\":9,\"width\":1,\"height\":1}}]}"
            + " log=place_blueprint|c|noChange|Place wall: already so|-|decision=False|note=False|attention=False|text=-"
            + "|targets=|done=-|waiting=";
        CheckGolden(actual, expected, "walls already there");
    }

    // A compact reply of two kinds with a room: satisfied rows left out, rejected rows kept, the room's roof
    // support, and a warning for a cooler whose sides are both off the map.
    private static void CheckCompactRooms()
    {
        Map map = PlaceMap();
        ThingDef wallDef = PlaceWallDef();
        PlaceThing(map, wallDef, new IntVec3(PlaceMapLast, 0, 0), PlaceThirdWallId);
        object wall = PlaceBuilding(wallDef, Rot4.North, null);
        object cooler = PlaceBuilding(PlaceDef("Cooler", "cooler", typeof(Building_Cooler)), Rot4.East, null);
        object room = PlaceEntry("Wall", PlaceRoomOrigin, PlaceRoomOrigin, 1);
        SetProps(room, "Shape", "perimeter", "Width", (int?)PlaceRoomSide, "Height", (int?)PlaceRoomSide);
        string actual = PlaceOutcome(map, true, new[] { wall, wall, cooler },
            new[] { PlaceEntry("Wall", PlaceMapLast, 0, 0), PlaceEntry("Wall", PlaceMapSide, 0, 1), PlaceEntry("Cooler", PlaceCoolerX, PlaceCoolerZ, 2) },
            new[] { room });
        const string expected = "changed=False {\"applied\":0,\"alreadySatisfied\":1,\"rejectedCount\":2,\"results\":["
            + "{\"def\":\"Wall\",\"x\":10,\"z\":0,\"rotation\":\"north\",\"outcome\":\"rejected\",\"reason\":\"Outside the map.\"},"
            + "{\"def\":\"Cooler\",\"x\":25,\"z\":5,\"rotation\":\"east\",\"outcome\":\"rejected\",\"reason\":\"Outside the map.\"}],"
            + "\"roofSupport\":[{\"x\":101,\"z\":101,\"interiorWidth\":3,\"interiorHeight\":3,\"outsideSupportRadius\":9,\"examples\":[{\"x\":101,\"z\":101},{\"x\":102,\"z\":101},{\"x\":103,\"z\":101},{\"x\":101,\"z\":102},{\"x\":102,\"z\":102},{\"x\":103,\"z\":102},{\"x\":101,\"z\":103},{\"x\":102,\"z\":103}],\"note\":\"Projected after construction. Finish supports before roofing; roof connectivity and build order still matter.\"}],"
            + "\"warnings\":["
            + "{\"entryIndex\":2,\"cell\":{\"x\":25,\"y\":0,\"z\":5},\"outcome\":\"coolerSideBlocked\",\"reason\":\"The cooler\\u0027s cooled side 24,5 is or will be impassable (wall, rock or unexplored), so the cooler will not run until it is clear.\"},"
            + "{\"entryIndex\":2,\"cell\":{\"x\":25,\"y\":0,\"z\":5},\"outcome\":\"coolerSideBlocked\",\"reason\":\"The cooler\\u0027s exhaust side 26,5 is or will be impassable (wall, rock or unexplored), so the cooler will not run until it is clear.\"}]}"
            + " log=place_blueprint|c|refused|Place buildings|2 rejected: Outside the map.|decision=False|note=False|attention=False|text=-"
            + "|targets=|done=-|waiting=";
        CheckGolden(actual, expected, "a compact reply with a room");
    }

    // Place's reply as JSON, then the agent log entry the call leaves, as AgentLogEndChecks writes entries.
    private static string PlaceOutcome(Map map, bool compact, object[] buildings, object[] entries, object[] rooms)
    {
        Type placementType = mod.GetType("RiMCP.Command.BuildPlacement", true);
        Array typedBuildings = Array.CreateInstance(placementType, buildings.Length);
        for (int i = 0; i < buildings.Length; i++) typedBuildings.SetValue(buildings[i], i);
        Array typedEntries = Plan(entries);
        Array typedRooms = Plan(rooms);
        object plan = Activator.CreateInstance(PlanType("BuildingPlan"), PlaceInstance, null, new object[] { typedBuildings, typedEntries }, null);
        FieldInfo warned = AgentLogType().GetField("warned", BindingFlags.Static | BindingFlags.NonPublic);
        LogCall("Reset");
        warned.SetValue(null, false);
        try
        {
            LogCall("Begin", "place_blueprint", "c");
            object result = Invoke(BuildServiceType, "Place", typedBuildings, typedEntries, map, plan, compact, typedRooms);
            bool changed = Field<bool>(result, "Changed");
            EndCall(Ok, null, changed);
            string log = string.Join(" || ", LogEntries().Select(FullEntry).ToArray());
            Check(!(bool)warned.GetValue(null), "the agent log failed inside and skipped its work");
            return "changed=" + changed + " " + Json.Serialize(Field<object>(result, "Data")) + " log=" + log;
        }
        finally
        {
            LogCall("Reset");
            warned.SetValue(null, false);
        }
    }

    // A bare map: its size, cell indices, a fog grid with nothing fogged, and an empty thing grid.
    private static Map PlaceMap()
    {
        Map map = (Map)FormatterServices.GetUninitializedObject(typeof(Map));
        map.info = new MapInfo { Size = new IntVec3(PlaceMapSide, 1, PlaceMapSide) };
        map.cellIndices = new CellIndices(map);
        FogGrid fog = (FogGrid)FormatterServices.GetUninitializedObject(typeof(FogGrid));
        typeof(FogGrid).GetField("map", PlaceInstance).SetValue(fog, map);
        map.fogGrid = fog;
        ThingGrid things = (ThingGrid)FormatterServices.GetUninitializedObject(typeof(ThingGrid));
        typeof(ThingGrid).GetField("map", PlaceInstance).SetValue(things, map);
        typeof(ThingGrid).GetField("thingGrid", PlaceInstance).SetValue(things,
            Enumerable.Range(0, PlaceMapSide * PlaceMapSide).Select(i => new List<Thing>()).ToArray());
        map.thingGrid = things;
        return map;
    }

    private static ThingDef PlaceWallDef()
    {
        ThingDef def = PlaceDef("Wall", "wall", typeof(Building));
        def.passability = Traversability.Impassable;
        def.holdsRoof = true;
        return def;
    }

    private static ThingDef PlaceDef(string defName, string label, Type thingClass)
    {
        ThingDef def = (ThingDef)FormatterServices.GetUninitializedObject(typeof(ThingDef));
        def.defName = defName;
        def.label = label;
        def.thingClass = thingClass;
        def.size = IntVec2.One;
        def.comps = new List<CompProperties>();
        return def;
    }

    // A finished building of this def at the cell, facing north, made of nothing.
    private static void PlaceThing(Map map, ThingDef def, IntVec3 cell, int id)
    {
        Building thing = (Building)FormatterServices.GetUninitializedObject(typeof(Building));
        thing.def = def;
        thing.thingIDNumber = id;
        typeof(Thing).GetField("positionInt", PlaceInstance).SetValue(thing, cell);
        typeof(Thing).GetField("rotationInt", PlaceInstance).SetValue(thing, Rot4.North);
        map.thingGrid.ThingsListAt(cell).Add(thing);
    }

    // A BuildPlacement without its build tool, which the branches pinned here never reach.
    private static object PlaceBuilding(ThingDef def, Rot4 rotation, string note)
    {
        Type type = mod.GetType("RiMCP.Command.BuildPlacement", true);
        object building = FormatterServices.GetUninitializedObject(type);
        type.GetField("Def").SetValue(building, def);
        type.GetField("Rotation").SetValue(building, rotation);
        type.GetField("Note").SetValue(building, note);
        return building;
    }

    private static object PlaceEntry(string def, int x, int z, int entryIndex)
    {
        object entry = Entry(def, x, z);
        entry.GetType().GetField("EntryIndex").SetValue(entry, entryIndex);
        return entry;
    }
}
