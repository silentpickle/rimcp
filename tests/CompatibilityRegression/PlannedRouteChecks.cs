using System;
using System.Collections.Generic;
using System.Linq;

// The route check behind place_blueprint's closesOnlyWayOut warning, on small drawn maps: which part
// of a map a plan shuts off, and which cells still have a way out. '#' is blocked, '.' is open.
internal static partial class Program
{
    private const string MapPartsType = "RiMCP.Command.MapParts";
    private const string RoutePartsType = "RiMCP.Command.RouteParts";
    private const int RouteClosed = -1;
    private const int ShutCellCount = 24;

    // A bedroom at the top left, its corridor, and the open map below.
    private static readonly string[] CorridorOpen =
    {
        "..#.....",
        "........",
        "###.####",
        "........",
        "........",
    };

    // The same map with a porch wall across the corridor's only gap.
    private static readonly string[] CorridorShut =
    {
        "..#.....",
        "........",
        "########",
        "........",
        "........",
    };

    // The porch with a second way out at the right-hand end.
    private static readonly string[] CorridorDoor =
    {
        "..#.....",
        "........",
        "#######.",
        "........",
        "........",
    };

    private static readonly string[] CornerRows = { "#.", ".#", ".." };
    private static readonly string[] RowEndRows = { "##.", ".##" };

    private static void RegisterPlannedRouteChecks()
    {
        Test("CR1_part_labels", CheckRoutePartLabels);
        Test("CR2_corridor_shut", CheckCorridorShut);
        Test("CR3_other_exit", CheckOtherExit);
        Test("CR4_already_closed", CheckAlreadyClosed);
        Test("CR5_part_reach", CheckPartlyReached);
        Test("CR6_door_passage", CheckRouteDoors);
        Test("CR7_warning_text", CheckRouteReason);
    }

    private static bool[] OpenCells(string[] rows)
    {
        return string.Concat(rows).Select(symbol => symbol == '.').ToArray();
    }

    private static int[] RouteLabels(string[] rows)
    {
        return (int[])Invoke(MapPartsType, "Label", OpenCells(rows), rows[0].Length);
    }

    private static int ShutPartOf(string[] before, string[] after, params int[] cells)
    {
        int[] was = RouteLabels(before);
        int[] will = RouteLabels(after);
        return (int)Invoke(RoutePartsType, "ShutIn", cells, was, will, Invoke(RoutePartsType, "Kept", was, will));
    }

    private static int CellAt(string[] rows, int row, int column)
    {
        return (row * rows[0].Length) + column;
    }

    // Cells join across edges only: not across a corner, nor from the end of one row to the start of the next.
    private static void CheckRoutePartLabels()
    {
        int[] labels = RouteLabels(CornerRows);
        CheckGolden(string.Join(",", labels), "-1,0,1,-1,1,1", "the parts of a small map");
        int[] wrapped = RouteLabels(RowEndRows);
        Check(wrapped[2] != wrapped[3], "a row's end does not touch the next row's start");
    }

    // The bedroom side is the smaller part, so it is the one reported; the open map is not.
    private static void CheckCorridorShut()
    {
        Check(ShutPartOf(CorridorOpen, CorridorShut, CellAt(CorridorOpen, 0, 0)) != RouteClosed, "the bed behind the porch is shut in");
        Check(ShutPartOf(CorridorOpen, CorridorShut, CellAt(CorridorOpen, 4, 0)) == RouteClosed, "the open map keeps its way");
        Check(ShutPartOf(CorridorOpen, CorridorOpen, CellAt(CorridorOpen, 0, 0)) == RouteClosed, "no change shuts nothing");
    }

    private static void CheckOtherExit()
    {
        Check(ShutPartOf(CorridorOpen, CorridorDoor, CellAt(CorridorOpen, 0, 0)) == RouteClosed, "another way out is enough");
    }

    // A place with no way out before the plan is not the plan's doing.
    private static void CheckAlreadyClosed()
    {
        Check(ShutPartOf(CorridorShut, CorridorShut, CellAt(CorridorShut, 0, 0)) == RouteClosed, "a part closed before stays unreported");
        Check(ShutPartOf(CorridorOpen, CorridorShut, CellAt(CorridorOpen, 2, 3)) == RouteClosed, "a cell under the new wall is in no part");
        Check(ShutPartOf(CorridorOpen, CorridorShut) == RouteClosed, "no cells, no part");
    }

    // A stockpile on both sides is still reached; one wholly inside is not.
    private static void CheckPartlyReached()
    {
        int inside = CellAt(CorridorOpen, 1, 0);
        int outside = CellAt(CorridorOpen, 3, 0);
        Check(ShutPartOf(CorridorOpen, CorridorShut, inside, outside) == RouteClosed, "one reachable cell is enough");
        Check(ShutPartOf(CorridorOpen, CorridorShut, inside, inside + 1) != RouteClosed, "all cells inside are shut in");
    }

    private static void CheckRouteDoors()
    {
        Func<bool, bool, bool, bool> passes = (forbidden, hostile, standsOpen) => (bool)Invoke(RoutePartsType, "DoorLetsPass", forbidden, hostile, standsOpen);
        Check(passes(false, false, false), "a colony door lets people through");
        Check(!passes(true, false, true), "a forbidden door does not, even open");
        Check(!passes(false, true, false) && passes(false, true, true), "a hostile door only while it stands open");
    }

    private static void CheckRouteReason()
    {
        var held = new[]
        {
            new KeyValuePair<string, int>("room", 2),
            new KeyValuePair<string, int>("bed", 0),
            new KeyValuePair<string, int>("colonist", 1)
        };
        CheckGolden((string)Invoke(RoutePartsType, "Reason", ShutCellCount, held),
            "Once this and earlier blueprints are built, nobody can walk between the 24 cells here (2 rooms, 1 colonist) and the rest of the map. Leave an opening or plan a door.",
            "the route warning");
    }
}
