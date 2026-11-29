using System;
using System.Collections.Generic;
using System.Linq;
using Verse;

// Construction preview warnings and reads: blocked cooler sides, power reach, stalled-site
// builders and rooms open to the outdoors. Each tests the pure decision the game-side code uses.
internal static partial class Program
{
    private const int CoolerX = 112;
    private const int CoolerZ = 138;
    private const int BothSides = 2;

    private static void RegisterConstructionChecks()
    {
        Test("B1_cooler_sides", CheckCoolerSides);
    }

    private static List<string> BlockedSides(IntVec3 cooled, IntVec3 exhaust, params IntVec3[] walls)
    {
        Func<IntVec3, bool> blocked = cell => walls.Contains(cell);
        return (List<string>)Invoke(BuildServiceType, "BlockedCoolerSides", cooled, exhaust, blocked);
    }

    private static void CheckCoolerSides()
    {
        var anchor = new IntVec3(CoolerX, 0, CoolerZ);
        var cooled = (IntVec3)Invoke("RiMCP.Read.TemperatureControlRead", "CooledCell", anchor, Rot4.East);
        var exhaust = (IntVec3)Invoke("RiMCP.Read.TemperatureControlRead", "ExhaustCell", anchor, Rot4.East);
        Check(cooled == new IntVec3(CoolerX - 1, 0, CoolerZ) && exhaust == new IntVec3(CoolerX + 1, 0, CoolerZ),
            "an east-facing cooler cools west and exhausts east, as Building_Cooler does");
        Check(BlockedSides(cooled, exhaust).Count == 0, "clear sides give no warning");
        List<string> hot = BlockedSides(cooled, exhaust, exhaust);
        Check(hot.Count == 1 && hot[0].Contains("exhaust side 113,138"), "a wall on the exhaust names that side and cell: " + string.Join(" | ", hot.ToArray()));
        List<string> cold = BlockedSides(cooled, exhaust, cooled);
        Check(cold.Count == 1 && cold[0].Contains("cooled side 111,138"), "a wall on the cooled side names that side and cell");
        Check(BlockedSides(cooled, exhaust, cooled, exhaust).Count == BothSides, "both sides blocked give two warnings");
    }
}
