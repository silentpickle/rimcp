using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

// Installing and moving buildings, and the settings and orders of the Animals, Prisoner, Slave and caravan tabs:
// the rules that take plain values. Reading them from a pawn or a building can only be checked live.
internal static partial class Program
{
    private const string MoveRulesType = "RiMCP.Command.MoveRules";

    private static void RegisterPlacingChecks()
    {
        Test("PL1_move_refusals", CheckMoveRefusals);
        Test("PL2_move_fields", CheckMoveFields);
        Test("PL3_move_costs", CheckMoveCosts);
        Test("PL4_moved_routes", CheckMovedBuildingOpensItsCells);
    }

    private static string MoveRefusal(bool packed, bool minifiable, bool ours)
    {
        return (string)Invoke(MoveRulesType, "Refusal", "Bed", packed, minifiable, ours);
    }

    private static void CheckMoveRefusals()
    {
        Check(MoveRefusal(true, false, false) == null, "a packed item can be installed whoever made it");
        Check(MoveRefusal(false, true, true) == null, "the colony's own building can move");
        Check(MoveRefusal(false, false, true).Contains("cannot be packed up"), "a wall cannot move, even the colony's");
        Check(MoveRefusal(false, true, false).Contains("does not belong"), "another faction's bed cannot move");
        CheckGolden((string)Invoke(MoveRulesType, "InOwnWay", "Space already occupied.", "Blueprint_Install7", 12, 9),
            "Space already occupied. It is already ordered to 12,9, which may be what is in the way: cancel Blueprint_Install7 with designate first.",
            "an earlier order is named");
    }

    private static void CheckMoveFields()
    {
        Func<string, string, string, string> extra = (def, stuff, shape) => (string)Invoke(MoveRulesType, "ExtraField", def, stuff, shape);
        Check(extra(null, " ", null) == null, "thingId alone is enough");
        Check(extra("Bed", "Steel", "line").Contains("leave out def"), "def comes first");
        Check(extra(null, "Steel", null).Contains("leave out stuff") && extra(null, null, "line").Contains("leave out shape"), "each field is named");
        Func<string, string> repeated = ids => (string)Invoke(MoveRulesType, "Repeated", (object)ids.Split('|').Select(id => id.Length == 0 ? null : id));
        Check(repeated("Bed1|||Bed2") == null, "placements without a thingId repeat nothing");
        Check(repeated("Bed1|Bed2| Bed1") == "Bed1", "the same building twice is caught");
        object twice = Entry(null, 1, 1);
        SetProps(twice, "ThingId", "Bed1");
        object again = Entry(null, 2, 1);
        SetProps(again, "ThingId", "Bed1");
        ExpectCommandError(BadRequest400, () => Invoke(BuildServiceType, "Expand", Plan(twice, again)));
        object shaped = Entry("Bed", 1, 1);
        SetProps(shaped, "ThingId", "Bed1");
        ExpectCommandError(BadRequest400, () => Invoke(BuildServiceType, "Expand", Plan(shaped)));
    }

    // A move costs nothing, and the plan's preview says so without asking the game for its price.
    private static void CheckMoveCosts()
    {
        Type type = mod.GetType("RiMCP.Command.MovePlacement", true);
        object move = FormatterServices.GetUninitializedObject(type);
        Check(((List<ThingDefCountClass>)type.GetMethod("Cost").Invoke(move, null)).Count == 0, "a move needs no material");
        Check(type.GetMethod("Unavailable").Invoke(move, new object[] { null }) == null, "and no research");
    }

    // The cells a moved building leaves are open again, whether it was a door or closed them.
    private static void CheckMovedBuildingOpensItsCells()
    {
        const int Width = 10;
        Map map = PlaceMap();
        Func<ThingDef, bool[]> left = def =>
        {
            var building = (Building)FormatterServices.GetUninitializedObject(typeof(Building));
            building.def = def;
            typeof(Thing).GetField("positionInt", PlaceInstance).SetValue(building, new IntVec3(1, 0, 1));
            typeof(Thing).GetField("rotationInt", PlaceInstance).SetValue(building, Rot4.North);
            var open = new bool[Width * Width];
            Invoke("RiMCP.Command.PlannedRoutes", "OpenLeft", open, map, building);
            return open;
        };
        Check(left(PlaceWallDef()).Count(cell => cell) == 1 && left(PlaceWallDef())[Width + 1], "a machine leaves its cell open");
        Check(!left(PlaceDef("Bed", "bed", typeof(Building))).Any(cell => cell), "a bed closed nothing, so nothing changes");
    }
}
