using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Verse;

internal static partial class Program
{
    private const int TestTileScale = 2;
    private const int TestGridWidth = 5;
    private const int TestGridHeight = 3;
    private const int RockCells = 2;
    private const int GroundCells = 3;
    private const int FogCells = 2;

    private static readonly string[] TestMap = { "RR...", "Ab--?", "bA--?" };

    private static void RegisterMapProjectionChecks()
    {
        Test("map layers leave out their rows when they mark nothing", CheckMapLayers);
        Test("W1C_scaled_tiles", CheckScaledMapTiles);
        Test("W1C_exact_counts", CheckMapSymbolCounts);
    }

    private static object SampleMap(bool countsOnly)
    {
        Func<IntVec3, char> sample = cell => TestMap[TestGridHeight - 1 - cell.z][cell.x];
        return Invoke("RiMCP.Read.MapLayerProjection", "Read", new CellRect(0, 0, TestGridWidth, TestGridHeight),
            TestTileScale, countsOnly, sample);
    }

    private static void CheckScaledMapTiles()
    {
        object grid = SampleMap(false);
        string[] rows = (string[])grid.GetType().GetProperty("Rows").GetValue(grid);
        Check(rows.SequenceEqual(new[] { "R..", "A-?" }), "partial edges, north-first rows, and ties must be stable");
    }

    private static void CheckMapSymbolCounts()
    {
        object grid = SampleMap(true);
        Check(grid.GetType().GetProperty("Rows").GetValue(grid) == null, "counts must omit grid rows");
        var counts = (Dictionary<char, int>)grid.GetType().GetField("Counts").GetValue(grid);
        Check(counts.Values.Sum() == TestGridWidth * TestGridHeight, "each cell must count once");
        Check(counts['R'] == RockCells && counts['.'] == GroundCells && counts['?'] == FogCells,
            "counts must preserve the original symbols including fog, rather than count scaled tiles");
    }

    private static void CheckMapLayers()
    {
        object roof = ((IEnumerable)Invoke("RiMCP.Read.MapLayerRegistry", "Select", (object)new[] { "roof" })).Cast<object>().Single();
        Func<Func<IntVec3, char>, Dictionary<string, object>> layer = symbol =>
        {
            object grid = Invoke("RiMCP.Read.MapLayerProjection", "Read", new CellRect(10, 20, 4, 3), 1, false, symbol);
            return (Dictionary<string, object>)grid.GetType().GetMethod("DescribeLayer").Invoke(grid, new[] { roof, (object)false });
        };

        Dictionary<string, object> open = layer(cell => cell.x == 10 ? '?' : '-');
        Check(open.Count == 1 && (int)open["markedCells"] == 0, "a layer that marks nothing must leave out its rows and legend");

        Dictionary<string, object> roofed = layer(cell => cell.x == 10 ? 'R' : cell.z == 22 ? '?' : '-');
        string[] rows = (string[])roofed["rows"];
        Check((int)roofed["markedCells"] == 3 && rows.Length == 3 && rows[0] == "R???" && rows[2] == "R---", "rows run north to south: " + string.Join("|", rows));
        string[] symbols = ((Dictionary<string, object>)roofed["legend"]).Keys.OrderBy(key => key, StringComparer.Ordinal).ToArray();
        Check(symbols.SequenceEqual(new[] { "-", "?", "R" }), "the legend lists only the symbols shown: " + string.Join(",", symbols));
    }
}
