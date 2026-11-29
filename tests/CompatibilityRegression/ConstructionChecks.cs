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

    private const float CoolerWatts = 200f;
    private const float GeneratorWatts = -1000f;
    private const int ConduitX = 118;
    private const int ConnectRange = 6;

    private static void RegisterConstructionChecks()
    {
        Test("B1_cooler_sides", CheckCoolerSides);
        Test("H2_power_reach", CheckPowerReach);
        Test("H2_powered_kinds", CheckPoweredKinds);
        Test("C9_blocked_builders", CheckBlockedBuilders);
        Test("B2_open_rooms", CheckOpenRooms);
    }

    private const int OutdoorCells = 5000;
    private const int OutdoorOpenRoof = 4940;
    private const int RoofedBarracksCells = OutdoorCells - OutdoorOpenRoof;
    private const int EnclosedCells = 30;
    private const int TwoBeds = 2;

    private static Dictionary<string, object> Openness(bool open, int cells, int openRoof)
    {
        return (Dictionary<string, object>)Invoke("RiMCP.Read.EnvironmentReadService", "Openness", open, cells, openRoof);
    }

    private static bool ListedWhenOpen(bool doorway, bool fogged, bool edge, int beds)
    {
        return (bool)Invoke("RiMCP.Read.EnvironmentReadService", "ListedWhenOpen", doorway, fogged, edge, beds);
    }

    private static void CheckOpenRooms()
    {
        Check(ListedWhenOpen(false, false, true, TwoBeds), "the outdoors holding colony beds is listed, as a room opened to it");
        Check(!ListedWhenOpen(false, false, true, 0), "the outdoors with no colony beds stays out");
        Check(!ListedWhenOpen(false, true, true, TwoBeds) && !ListedWhenOpen(true, false, true, TwoBeds), "fogged rooms and doorways stay out");
        Check(!ListedWhenOpen(false, false, false, TwoBeds), "an enclosed room is listed by the enclosed list, not again");
        Dictionary<string, object> open = Openness(true, OutdoorCells, OutdoorOpenRoof);
        Check((bool)open["openToOutdoors"] && !(bool)open["roofed"] && (int)open["roofedCells"] == RoofedBarracksCells,
            "an open room says it is open and how many of its cells are roofed");
        Dictionary<string, object> closed = Openness(false, EnclosedCells, 0);
        Check(!(bool)closed["openToOutdoors"] && (bool)closed["roofed"] && !closed.ContainsKey("roofedCells"),
            "an enclosed, fully roofed room says so");
        Check(!(bool)Openness(false, EnclosedCells, 1)["roofed"], "one open roof cell means not roofed");
    }

    private const int AbleBuilders = 2;
    private const int Constructors = 3;

    private static Dictionary<string, object> BuilderCounts(int able, int constructors, bool blocked)
    {
        return (Dictionary<string, object>)Invoke("RiMCP.Read.ConstructionReadService", "BuilderCounts", able, constructors, blocked);
    }

    private static void CheckBlockedBuilders()
    {
        Dictionary<string, object> open = BuilderCounts(AbleBuilders, Constructors, false);
        Check(open.Count == 1 && (int)open["builders"] == AbleBuilders, "an unblocked site counts the builders able to start now");
        Dictionary<string, object> none = BuilderCounts(0, Constructors, false);
        Check((int)none["builders"] == 0, "an unblocked site with nobody able still says 0");
        Dictionary<string, object> blocked = BuilderCounts(0, Constructors, true);
        Check(!blocked.ContainsKey("builders"), "a blocked site omits builders, which the blocker forces to 0");
        Check((int)blocked["constructors"] == Constructors && ((string)blocked["buildersNote"]).Contains("blockedBy"),
            "a blocked site counts colonists with Construction on and says why none can start");
    }

    private static string PowerWarning(bool found, bool hasSource, bool planned)
    {
        return (string)Invoke(BuildServiceType, "PowerReachWarning", found, new IntVec3(ConduitX, 0, CoolerZ), hasSource, planned);
    }

    private static void CheckPowerReach()
    {
        Check(PowerWarning(false, false, false).Contains("No conduit or powered building within 6 cells"), "no conduit in reach is warned");
        Check(PowerWarning(true, false, false).Contains("nearest conduit, at 118,138, is on a grid with no generator or battery"),
            "a conduit on a dead grid is named");
        Check(PowerWarning(true, true, false) == null, "a conduit on a powered grid is fine");
        Check(PowerWarning(false, false, true) == null, "a conduit planned in the same request is left to decide the connection");
        var cooler = new IntVec3(CoolerX, 0, CoolerZ);
        Check((bool)Invoke(BuildServiceType, "WithinPowerReach", cooler, new IntVec3(CoolerX + ConnectRange, 0, CoolerZ - ConnectRange)),
            "a conduit six cells away on both axes is in reach");
        Check(!(bool)Invoke(BuildServiceType, "WithinPowerReach", cooler, new IntVec3(CoolerX + ConnectRange + 1, 0, CoolerZ)),
            "a conduit seven cells away is out of reach");
    }

    private static RimWorld.CompProperties_Power PowerProps(Type compClass, float watts, bool transmits)
    {
        var props = new RimWorld.CompProperties_Power { compClass = compClass, transmitsPower = transmits };
        typeof(RimWorld.CompProperties_Power).GetField("basePowerConsumption", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .SetValue(props, watts);
        return props;
    }

    private static bool NeedsPower(RimWorld.CompProperties_Power props)
    {
        ThingDef def = PlainDef("RegressionPowered");
        def.comps = new List<CompProperties> { props };
        return (bool)Invoke(BuildServiceType, "NeedsPower", def);
    }

    private static ThingDef UnpoweredDef()
    {
        ThingDef def = PlainDef("RegressionUnpowered");
        def.comps = new List<CompProperties>();
        return def;
    }

    private static void CheckPoweredKinds()
    {
        Check(NeedsPower(PowerProps(typeof(RimWorld.CompPowerTrader), CoolerWatts, false)), "a consumer needs power");
        Check(!NeedsPower(PowerProps(typeof(RimWorld.CompPowerPlant), GeneratorWatts, true)), "a generator does not");
        Check(!NeedsPower(PowerProps(typeof(RimWorld.CompPowerTransmitter), 0f, true)), "a conduit does not");
        Check(!(bool)Invoke(BuildServiceType, "NeedsPower", UnpoweredDef()), "a wall does not");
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
