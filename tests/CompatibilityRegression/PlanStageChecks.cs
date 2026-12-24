using System.Collections.Generic;
using System.Linq;

// The rules behind place_blueprint's stage list: which stage a building is, which parts of a drawn map
// are rooms, which room a building belongs to, and what a stage is short of. '#' is a wall or a door.
internal static partial class Program
{
    private const string StageRulesType = "RiMCP.Command.StageRules";
    private const int StageStock = 50;
    private const int StageNeed = 80;

    // Two rooms sharing a wall in the middle column, with open ground all round.
    private static readonly string[] TwoRooms =
    {
        ".........",
        ".#######.",
        ".#..#..#.",
        ".#..#..#.",
        ".#######.",
        ".........",
    };

    private static void RegisterPlanStageChecks()
    {
        Test("ST1_stage_names", CheckStageNames);
        Test("ST2_room_parts", CheckStageRooms);
        Test("ST3_wall_owner", CheckStageOwner);
        Test("ST4_stage_shortfall", CheckStageShortfall);
    }

    private static void CheckStageNames()
    {
        Check((string)Invoke(StageRulesType, "StageOf", true, true) == "doors", "a door is a door even where it holds the roof");
        Check((string)Invoke(StageRulesType, "StageOf", false, true) == "walls", "what holds the roof is a wall");
        Check((string)Invoke(StageRulesType, "StageOf", false, false) == "furniture", "the rest is furniture");
    }

    private static HashSet<int> StageRooms(string[] rows)
    {
        return (HashSet<int>)Invoke(StageRulesType, "Enclosed", RouteLabels(rows), rows[0].Length);
    }

    private static int StageOwner(string[] rows, int row, int column)
    {
        return (int)Invoke(StageRulesType, "RoomOf", new[] { CellAt(rows, row, column) }, RouteLabels(rows), StageRooms(rows), rows[0].Length);
    }

    private static void CheckStageRooms()
    {
        int[] parts = RouteLabels(TwoRooms);
        var rooms = new[] { parts[CellAt(TwoRooms, 2, 2)], parts[CellAt(TwoRooms, 2, 5)] };
        Check(StageRooms(TwoRooms).SetEquals(rooms), "both rooms count, and the ground outside does not");
        Check(StageRooms(CorridorOpen).Count == 0, "parts that reach the map's edge are outdoors");
    }

    private static void CheckStageOwner()
    {
        int[] parts = RouteLabels(TwoRooms);
        int first = parts[CellAt(TwoRooms, 2, 2)];
        int second = parts[CellAt(TwoRooms, 2, 5)];
        Check(StageOwner(TwoRooms, 2, 3) == first, "furniture belongs to the room it stands in");
        Check(StageOwner(TwoRooms, 1, 1) == first, "a corner post touches its room");
        Check(StageOwner(TwoRooms, 2, 4) == first, "a shared wall goes to the first room");
        Check(StageOwner(TwoRooms, 1, 7) == second, "the far corner goes to the second");
        Check(StageOwner(TwoRooms, 0, 0) == RouteClosed, "open ground is in no room");
    }

    private static void CheckStageShortfall()
    {
        Check((int)Invoke(StageRulesType, "Shortfall", StageStock, StageNeed) == StageNeed - StageStock, "the rest is missing");
        Check((int)Invoke(StageRulesType, "Shortfall", StageNeed, StageNeed) == 0, "exactly enough is enough");
        Check((int)Invoke(StageRulesType, "Shortfall", -StageStock, StageNeed) == StageNeed, "a debt from earlier stages is not counted twice");
    }
}
