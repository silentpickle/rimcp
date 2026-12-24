using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

// The power check behind designate's cutsPower warning, on small drawn maps of one-cell buildings, rows split by /:
// G generator, B battery, U a user standing on the line, L a lamp wired to the nearest conduit,
// - conduit, . nothing. Every generator makes 1000 W and every user takes 400 W.
internal static partial class Program
{
    private const string PowerGridsType = "RiMCP.Command.PowerGrids";
    private const float DrawnMakes = 1000f;
    private const float DrawnUses = 400f;
    private const int LampReach = 6;
    private const int GridRow = 3;
    private const int LampColumn = 5;

    private static readonly int[] LowerLine = { 4 };
    private static readonly int[] FirstConduit = { 1 };
    private static readonly int[] TwoGridEnds = { 1, 5 };

    private static void RegisterPowerRemovalChecks()
    {
        Test("PW1_line_cut", CheckLineCut);
        Test("PW2_loop_holds", CheckLoopHolds);
        Test("PW3_batteries_only", CheckBatteriesOnly);
        Test("PW4_short_side", CheckShortSide);
        Test("PW5_wire_reach", CheckWireReach);
        Test("PW6_earlier_orders", CheckEarlierOrders);
        Test("PW7_warning_text", CheckPowerReason);
        Test("PW8_game_grid", CheckGameGrid);
        Test("PW9_two_grids", CheckTwoGridsUnsplit);
    }

    // The drawing's buildings in reading order; a lamp starts with no parent, so it finds the nearest conduit.
    private static Array PowerNodes(string[] rows)
    {
        Type type = mod.GetType("RiMCP.Command.PowerNode", true);
        string all = string.Concat(rows);
        int[] cells = Enumerable.Range(0, all.Length).Where(cell => all[cell] != '.').ToArray();
        Array nodes = Array.CreateInstance(type, cells.Length);
        for (int i = 0; i < cells.Length; i++)
        {
            nodes.SetValue(PowerNodeAt(type, all[cells[i]], cells[i]), i);
        }
        return nodes;
    }

    private static object PowerNodeAt(Type type, char symbol, int cell)
    {
        object node = Activator.CreateInstance(type, true);
        Action<string, object> set = (field, value) => type.GetField(field).SetValue(node, value);
        set("Cell", cell);
        set("Cells", new[] { cell });
        set("Transmits", symbol != 'L');
        set("TakesWires", symbol != 'L');
        set("Generator", symbol == 'G');
        set("Battery", symbol == 'B');
        set("Makes", symbol == 'G' ? DrawnMakes : 0f);
        set("Uses", symbol == 'U' || symbol == 'L' ? DrawnUses : 0f);
        return node;
    }

    private static object GridsWithout(string[] rows, Array nodes, IEnumerable<int> gone)
    {
        return Activator.CreateInstance(mod.GetType(PowerGridsType, true), nodes, new HashSet<int>(gone), rows[0].Length, rows.Length * rows[0].Length);
    }

    // "pieces|node:supply,..." once the buildings at these places in reading order are gone.
    private static string PowerAfter(string drawing, int[] earlier, params int[] removed)
    {
        string[] rows = drawing.Split('/');
        Array nodes = PowerNodes(rows);
        var gone = new HashSet<int>(earlier.Concat(removed));
        object before = GridsWithout(rows, nodes, earlier);
        object after = GridsWithout(rows, nodes, gone);
        IEnumerable<string> losses = ((IEnumerable)Invoke(PowerGridsType, "Losses", nodes, gone, before, after)).Cast<object>()
            .Select(loss => loss.GetType().GetProperty("Key").GetValue(loss, null) + ":" + loss.GetType().GetProperty("Value").GetValue(loss, null));
        return Invoke(PowerGridsType, "PiecesLeft", nodes, removed, before, after) + "|" + string.Join(",", losses.ToArray());
    }

    // A generator, two conduits and two users in a line: the middle carries the power.
    private static void CheckLineCut()
    {
        const string line = "G-U-U";
        CheckGolden(PowerAfter(line, Array.Empty<int>(), 1), "2|2:None,4:None", "cutting next to the generator");
        CheckGolden(PowerAfter(line, Array.Empty<int>(), 3), "2|4:None", "cutting before the last user");
        CheckGolden(PowerAfter(line, Array.Empty<int>(), 0), "1|2:None,4:None", "removing the only generator");
        CheckGolden(PowerAfter(line, Array.Empty<int>(), 4), "1|", "removing the last user");
    }

    private static void CheckLoopHolds()
    {
        const string loop = "G-U/---";
        CheckGolden(PowerAfter(loop, Array.Empty<int>(), 1), "1|", "a loop still feeds the user");
        const string corner = "G-./..U";
        CheckGolden(PowerAfter(corner, Array.Empty<int>(), 1), "1|", "a user touching only at a corner had no power to lose");
    }

    private static void CheckBatteriesOnly()
    {
        CheckGolden(PowerAfter("G-BU", Array.Empty<int>(), 1), "2|3:BatteriesOnly", "a battery is left on the user's side");
    }

    // 2 generators feed 3 users; the cut leaves 2 generators' worth split 1 to 3.
    private static void CheckShortSide()
    {
        CheckGolden(PowerAfter("G-GUUU", Array.Empty<int>(), 1), "2|3:Short,4:Short,5:Short", "one generator is too little for three users");
        CheckGolden(PowerAfter("G-GUU", Array.Empty<int>(), 1), "2|", "one generator is enough for two users");
    }

    // A lamp that lost its conduit takes the nearest one left within the game's 6 cells, and none beyond.
    private static void CheckWireReach()
    {
        string near = "G--" + new string('.', LampReach - 1) + "L";
        CheckGolden(PowerAfter(near, Array.Empty<int>(), 1), "2|3:None", "the lamp's own line is cut from the generator");
        string far = "G-" + new string('.', LampReach - 1) + "L";
        CheckGolden(PowerAfter(far, Array.Empty<int>(), 1), "1|2:None", "the generator is one cell too far");
        string within = "G-" + new string('.', LampReach - 2) + "L";
        CheckGolden(PowerAfter(within, Array.Empty<int>(), 1), "1|", "the generator itself is in reach");
    }

    // What an earlier order already cuts is not blamed on this one.
    private static void CheckEarlierOrders()
    {
        const string twoWays = "G-U/---";
        CheckGolden(PowerAfter(twoWays, LowerLine, 1), "2|2:None", "the second way goes with this order");
        CheckGolden(PowerAfter("G-U-U", FirstConduit, 3), "0|", "the last user had no power left to lose");
    }

    // One order takes the only conduit in a lamp's reach and the spare end of another grid.
    private static void CheckTwoGridsUnsplit()
    {
        const string Drawing = "G-.....L/......../......../......../......../......../......../G--.....";
        CheckGolden(PowerAfter(Drawing, Array.Empty<int>(), TwoGridEnds), "2|2:None", "the lamp goes dark and both grids stay whole");
        string[] rows = Drawing.Split('/');
        Array nodes = PowerNodes(rows);
        object before = GridsWithout(rows, nodes, Array.Empty<int>());
        Check(Invoke(PowerGridsType, "SplitInto", nodes, TwoGridEnds, before, GridsWithout(rows, nodes, TwoGridEnds)) == null, "two whole grids are not a split");
        CheckGolden((string)Invoke(PowerGridsType, "Reason", null, Array.CreateInstance(mod.GetType("RiMCP.Command.PowerSupply", true), 1)),
            "Taking this down leaves 1 building with no power. Lay a conduit around it first, or cancel the order.", "the warning without a split");
    }

    private static void CheckPowerReason()
    {
        Type supply = mod.GetType("RiMCP.Command.PowerSupply", true);
        Array losses = Array.CreateInstance(supply, 3);
        losses.SetValue(Enum.Parse(supply, "Short"), 0);
        CheckGolden((string)Invoke(PowerGridsType, "Reason", 2, losses),
            "Taking this down splits the power grid into 2, leaves 2 buildings with no power, leaves 1 building with too little power. Lay a conduit around it first, or cancel the order.",
            "the power warning");
    }

    // A building with one power comp, off the thing grid, since the check reads only the power nets.
    private static CompPower GridBuilding(Type comp, float watts, bool transmits, int column)
    {
        ThingDef def = PlaceDef("Grid" + column, "grid building " + column, typeof(Building));
        def.building = new BuildingProperties();
        def.comps = new List<CompProperties> { PowerProps(comp, watts, transmits) };
        Building building = (Building)FormatterServices.GetUninitializedObject(typeof(Building));
        building.def = def;
        building.thingIDNumber = column;
        typeof(Thing).GetField("positionInt", PlaceInstance).SetValue(building, new IntVec3(column, 0, GridRow));
        typeof(Thing).GetField("rotationInt", PlaceInstance).SetValue(building, Rot4.North);
        building.InitializeComps();
        CompPower power = building.GetComp<CompPower>();
        if (power is CompPowerTrader trader)
        {
            trader.PowerOutput = -watts;
        }
        return power;
    }

    // The game's own net: a generator, a second generator in the line, a conduit, and a lamp wired to the conduit.
    private static void CheckGameGrid()
    {
        Map map = PlaceMap();
        CompPower source = GridBuilding(typeof(CompPowerPlant), -DrawnMakes, true, 1);
        CompPower middle = GridBuilding(typeof(CompPowerPlant), -DrawnMakes, true, 2);
        CompPower conduit = GridBuilding(typeof(CompPowerTransmitter), 0f, true, GridRow);
        CompPower lamp = GridBuilding(typeof(CompPowerTrader), DrawnUses, false, LampColumn);
        lamp.connectParent = conduit;
        conduit.connectChildren = new List<CompPower> { lamp };
        // Built bare: the constructor needs every def loaded.
        map.designationManager = (DesignationManager)FormatterServices.GetUninitializedObject(typeof(DesignationManager));
        typeof(DesignationManager).GetField("thingDesignations", PlaceInstance).SetValue(map.designationManager, new Dictionary<Thing, List<Designation>>());
        map.powerNetManager = new PowerNetManager(map);
        map.powerNetManager.AllNetsListForReading.Add(new PowerNet(new[] { source, middle, conduit }));
        CheckGolden(GridWarning(map, middle),
            "{\"outcome\":\"cutsPower\",\"reason\":\"Taking this down splits the power grid into 2, leaves 1 building with no power. Lay a conduit around it first, or cancel the order.\","
            + "\"removing\":[\"Grid22\"],\"grids\":2,\"losesPower\":[{\"id\":\"Grid55\",\"label\":\"grid building 5\",\"position\":{\"x\":5,\"y\":0,\"z\":3},\"supply\":\"none\"}]}",
            "removing the generator in the line");
        CheckGolden(GridWarning(map, lamp), "none", "removing the lamp");
    }

    // The warning for taking this building down as JSON, or "none".
    private static string GridWarning(Map map, CompPower removed)
    {
        DesignationDef deconstruct = DesignationDefOf.Deconstruct;
        DesignationDef uninstall = DesignationDefOf.Uninstall;
        DesignationDefOf.Deconstruct = new DesignationDef { defName = "Deconstruct", targetType = TargetType.Thing };
        DesignationDefOf.Uninstall = new DesignationDef { defName = "Uninstall", targetType = TargetType.Thing };
        try
        {
            object removal = Activator.CreateInstance(mod.GetType("RiMCP.Command.PowerRemoval", true), map);
            object row = removal.GetType().GetMethod("Warning").Invoke(removal, new object[] { new List<Thing> { removed.parent } });
            return row == null ? "none" : Json.Serialize(row);
        }
        finally
        {
            DesignationDefOf.Deconstruct = deconstruct;
            DesignationDefOf.Uninstall = uninstall;
        }
    }
}
