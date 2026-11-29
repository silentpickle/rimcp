using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

// place_blueprint plan expansion: perimeters, lines, openings, side overrides and automatic
// columns, pinned against golden output so a restructure cannot change what gets placed.
internal static partial class Program
{
    private const string BuildServiceType = "RiMCP.Command.BuildService";
    private const int PinOriginX = 10;
    private const int PinOriginZ = 20;
    private const int SmallRoomWidth = 5;
    private const int SmallRoomHeight = 4;
    private const int TooThin = 2;
    private const int LineLength = 4;
    // Interior 12 on one axis: walls alone hold the roof, so no columns.
    private const int InteriorTwelveSide = 14;
    // Interior 13 on both axes: the first size that gets columns.
    private const int InteriorThirteenSide = 15;
    // Interior 19 needs a third column row; interior 18 still has two.
    private const int InteriorNineteenSide = 21;
    private const int InteriorEighteenSide = 20;
    private const int MaxShapeSide = 60;
    private const int MaxShapeOrigin = 1000;
    private const int FullLines = 4;
    private const int SinglesToLimit = 16;

    private static void RegisterBuildingPlanChecks()
    {
        Test("B0_plan_golden", CheckPlanGolden);
        Test("B0_column_edges", CheckColumnEdges);
        Test("B0_plan_refusals", CheckPlanRefusals);
        Test("B0_expansion_limit", CheckExpansionLimit);
    }

    private static Type PlanType(string nested)
    {
        return mod.GetType(BuildServiceType + "+" + nested, true);
    }

    private static object NewPrivate(Type type)
    {
        return Activator.CreateInstance(type, true);
    }

    private static void SetProps(object target, params object[] pairs)
    {
        for (int i = 0; i < pairs.Length; i += 2)
            target.GetType().GetProperty((string)pairs[i]).SetValue(target, pairs[i + 1], null);
    }

    private static object Entry(string def, int x, int z, params object[] pairs)
    {
        object entry = NewPrivate(PlanType("PlacementBody"));
        SetProps(entry, "Def", def, "X", (int?)x, "Z", (int?)z);
        SetProps(entry, pairs);
        return entry;
    }

    private static Array Openings(params int[] xz)
    {
        Type type = mod.GetType("RiMCP.Command.CellRectBody", true);
        Array openings = Array.CreateInstance(type, xz.Length / 2);
        for (int i = 0; i < openings.Length; i++)
        {
            object opening = NewPrivate(type);
            SetProps(opening, "X", (int?)xz[2 * i], "Z", (int?)xz[(2 * i) + 1]);
            openings.SetValue(opening, i);
        }
        return openings;
    }

    private static Array Sides(params string[] edgeDefStuff)
    {
        Type type = PlanType("SideBody");
        Array sides = Array.CreateInstance(type, edgeDefStuff.Length / 3);
        for (int i = 0; i < sides.Length; i++)
        {
            object side = NewPrivate(type);
            SetProps(side, "Edge", edgeDefStuff[3 * i], "Def", edgeDefStuff[(3 * i) + 1], "Stuff", edgeDefStuff[(3 * i) + 2]);
            sides.SetValue(side, i);
        }
        return sides;
    }

    private static Array Plan(params object[] entries)
    {
        Array plan = Array.CreateInstance(PlanType("PlacementBody"), entries.Length);
        for (int i = 0; i < entries.Length; i++) plan.SetValue(entries[i], i);
        return plan;
    }

    private static object[] Expanded(params object[] entries)
    {
        return ((IEnumerable)Invoke(BuildServiceType, "Expand", Plan(entries))).Cast<object>().ToArray();
    }

    private static string PlacementText(object placement)
    {
        Type type = placement.GetType();
        Func<string, object> prop = name => type.GetProperty(name).GetValue(placement, null);
        return type.GetField("EntryIndex").GetValue(placement) + ":" + prop("Def") + "/" + (prop("Stuff") ?? "-") + "/"
            + (prop("Rotation") ?? "-") + "@" + prop("X") + "," + prop("Z");
    }

    private static string ExpandedText(params object[] entries)
    {
        return string.Join(" ", Expanded(entries).Select(PlacementText).ToArray());
    }

    private static void CheckGolden(string actual, string expected, string what)
    {
        Check(actual == expected, what + " changed.\nexpected: " + expected + "\nactual:   " + actual);
    }

    private static void CheckPlanGolden()
    {
        string actual = ExpandedText(
            Entry("Bed", PinOriginX, PinOriginZ, "Stuff", "WoodLog", "Rotation", "south"),
            Entry("Wall", PinOriginX, PinOriginZ, "Shape", "perimeter", "Width", (int?)SmallRoomWidth, "Height", (int?)SmallRoomHeight,
                "Stuff", "BlocksGranite", "Rotation", "north", "Openings", Openings(PinOriginX + 2, PinOriginZ),
                "Sides", Sides("north", "Cooler", null, "east", null, "Steel")),
            Entry("Wall", PinOriginX, PinOriginZ + SmallRoomHeight, "Shape", "line", "Width", (int?)LineLength, "Stuff", "WoodLog"),
            Entry("Wall", PinOriginX, PinOriginZ, "Shape", "line", "Height", (int?)LineLength));
        const string expected = "0:Bed/WoodLog/south@10,20"
            + " 1:Wall/BlocksGranite/north@10,20 1:Wall/BlocksGranite/north@11,20 1:Wall/BlocksGranite/north@13,20 1:Wall/Steel/north@14,20"
            + " 1:Wall/BlocksGranite/north@10,21 1:Wall/Steel/north@14,21 1:Wall/BlocksGranite/north@10,22 1:Wall/Steel/north@14,22"
            + " 1:Cooler/-/-@10,23 1:Cooler/-/-@11,23 1:Cooler/-/-@12,23 1:Cooler/-/-@13,23 1:Cooler/-/-@14,23"
            + " 2:Wall/WoodLog/-@10,24 2:Wall/WoodLog/-@11,24 2:Wall/WoodLog/-@12,24 2:Wall/WoodLog/-@13,24"
            + " 3:Wall/-/-@10,20 3:Wall/-/-@10,21 3:Wall/-/-@10,22 3:Wall/-/-@10,23";
        CheckGolden(actual, expected, "the expanded plan");
    }

    private static string ColumnsOf(int width, int height)
    {
        object room = Entry("Wall", PinOriginX, PinOriginZ, "Shape", "perimeter", "Width", (int?)width, "Height", (int?)height,
            "Stuff", "BlocksGranite", "Columns", true);
        return string.Join(" ", Expanded(room).Select(PlacementText).Where(text => text.Contains(":Column/")).ToArray());
    }

    private static void CheckColumnEdges()
    {
        CheckGolden(ColumnsOf(InteriorTwelveSide, InteriorNineteenSide), "", "an interior of 12 on one axis");
        CheckGolden(ColumnsOf(InteriorThirteenSide, InteriorThirteenSide),
            "0:Column/BlocksGranite/-@14,24 0:Column/BlocksGranite/-@14,30 0:Column/BlocksGranite/-@20,24 0:Column/BlocksGranite/-@20,30",
            "the first interior that gets columns");
        CheckGolden(ColumnsOf(InteriorEighteenSide, InteriorNineteenSide),
            "0:Column/BlocksGranite/-@15,24 0:Column/BlocksGranite/-@15,30 0:Column/BlocksGranite/-@15,36"
            + " 0:Column/BlocksGranite/-@24,24 0:Column/BlocksGranite/-@24,30 0:Column/BlocksGranite/-@24,36",
            "two column rows at 18 and three at 19");
    }

    private static void CheckPlanRefusals()
    {
        ExpectCommandError(BadRequest, () => Expanded(Entry("Wall", PinOriginX, PinOriginZ, "Width", (int?)LineLength)));
        ExpectCommandError(BadRequest, () => Expanded(Entry("Wall", PinOriginX, PinOriginZ, "Shape", "perimeter", "Width", (int?)TooThin, "Height", (int?)SmallRoomHeight)));
        ExpectCommandError(BadRequest, () => Expanded(Entry("Wall", PinOriginX, PinOriginZ, "Shape", "line", "Width", (int?)LineLength, "Height", (int?)LineLength)));
        ExpectCommandError(BadRequest, () => Expanded(Entry("Wall", PinOriginX, PinOriginZ, "Shape", "line", "Width", (int?)LineLength, "Columns", true)));
        ExpectCommandError(BadRequest, () => Expanded(Entry("Wall", PinOriginX, PinOriginZ, "Shape", "line", "Width", (int?)LineLength, "Sides", Sides("north", "Door", null))));
        ExpectCommandError(BadRequest, () => Expanded(Entry("Fence", PinOriginX, PinOriginZ, "Shape", "perimeter", "Width", (int?)InteriorThirteenSide, "Height", (int?)InteriorThirteenSide, "Columns", true)));
        ExpectCommandError(BadRequest, () => Expanded(Entry("Wall", PinOriginX, PinOriginZ, "Shape", "perimeter", "Width", (int?)SmallRoomWidth, "Height", (int?)SmallRoomHeight, "Openings", Openings(PinOriginX + 1, PinOriginZ + 1))));
        ExpectCommandError(BadRequest, () => Expanded(Entry("Wall", PinOriginX, PinOriginZ, "Shape", "perimeter", "Width", (int?)SmallRoomWidth, "Height", (int?)SmallRoomHeight, "Openings", Openings(PinOriginX, PinOriginZ, PinOriginX, PinOriginZ))));
        ExpectCommandError(BadRequest, () => Expanded(Entry("Wall", PinOriginX, PinOriginZ, "Shape", "perimeter", "Width", (int?)SmallRoomWidth, "Height", (int?)SmallRoomHeight, "Sides", Sides("up", "Door", null))));
        ExpectCommandError(BadRequest, () => Expanded(Entry("Wall", PinOriginX, PinOriginZ, "Shape", "line", "Width", (int?)(MaxShapeSide + 1))));
        ExpectCommandError(BadRequest, () => Expanded(Entry("Wall", MaxShapeOrigin + 1, PinOriginZ, "Shape", "line", "Width", (int?)LineLength)));
        Check(Expanded(Entry("Wall", MaxShapeOrigin, PinOriginZ, "Shape", "line", "Width", (int?)MaxShapeSide)).Length == MaxShapeSide,
            "the largest origin and side are accepted");
    }

    private static object[] LimitPlan(int singles)
    {
        var entries = new List<object>();
        for (int i = 0; i < FullLines; i++)
            entries.Add(Entry("Wall", PinOriginX, PinOriginZ + i, "Shape", "line", "Width", (int?)MaxShapeSide));
        for (int i = 0; i < singles; i++)
            entries.Add(Entry("Wall", PinOriginX + i, PinOriginZ + FullLines));
        return entries.ToArray();
    }

    private static void CheckExpansionLimit()
    {
        const int limit = (FullLines * MaxShapeSide) + SinglesToLimit;
        Check(Expanded(LimitPlan(SinglesToLimit)).Length == limit, "a plan of exactly 256 placements is accepted");
        ExpectCommandError(BadRequest, () => Expanded(LimitPlan(SinglesToLimit + 1)));
    }
}

// B4: automatic columns skip tiles that partition walls in the same request already hold up.
internal static partial class Program
{
    private const int WideHallWidth = 24;
    private const int PartitionX = 17;
    private const int HallInteriorTop = PinOriginZ + InteriorThirteenSide - 2;
    // The live check's hall: interior 18 by 14, split by one partition into rooms 9 and 8 wide.
    private const int SplitHallWidth = 20;
    private const int SplitHallHeight = 16;
    private const int SplitHallPartitionX = PinOriginX + SplitHallWidth / 2;
    private const int SplitHallDoorZ = PinOriginZ + SplitHallHeight / 2;

    private static void RegisterPartitionColumnChecks()
    {
        Test("B4_partition_columns", CheckPartitionColumns);
        Test("B4_split_hall", CheckSplitHallColumns);
    }

    private static object HallWithColumns(int width)
    {
        return Entry("Wall", PinOriginX, PinOriginZ, "Shape", "perimeter", "Width", (int?)width, "Height", (int?)InteriorThirteenSide,
            "Stuff", "BlocksGranite", "Columns", true);
    }

    private static object Partition(string def)
    {
        return Entry(def, PartitionX, PinOriginZ + 1, "Shape", "line", "Height", (int?)(InteriorThirteenSide - 2), "Stuff", "BlocksGranite",
            "Openings", Openings(PartitionX, HallInteriorTop));
    }

    private static string ColumnText(params object[] entries)
    {
        return string.Join(" ", Expanded(entries).Select(PlacementText).Where(text => text.Contains(":Column/")).ToArray());
    }

    // Each room a partition closes off is held by the partition and the hall's own walls together,
    // so neither room needs a column even though the partition alone reaches neither outer wall.
    private static void CheckSplitHallColumns()
    {
        object hall = Entry("Wall", PinOriginX, PinOriginZ, "Shape", "perimeter", "Width", (int?)SplitHallWidth, "Height", (int?)SplitHallHeight,
            "Stuff", "WoodLog", "Columns", true);
        object partition = Entry("Wall", SplitHallPartitionX, PinOriginZ + 1, "Shape", "line", "Height", (int?)(SplitHallHeight - 2), "Stuff", "WoodLog",
            "Openings", Openings(SplitHallPartitionX, SplitHallDoorZ));
        CheckGolden(ColumnText(hall, partition), "", "a partition splitting the hall into two narrow rooms");
        CheckGolden(ColumnText(hall), "0:Column/WoodLog/-@15,24 0:Column/WoodLog/-@15,31 0:Column/WoodLog/-@24,24 0:Column/WoodLog/-@24,31",
            "the same hall without the partition");
    }

    private static void CheckPartitionColumns()
    {
        CheckGolden(ColumnText(HallWithColumns(InteriorThirteenSide), Partition("Wall")), "",
            "a partition through the middle holds the whole roof");
        CheckGolden(ColumnText(HallWithColumns(WideHallWidth), Partition("Wall")),
            "0:Column/BlocksGranite/-@22,30 0:Column/BlocksGranite/-@29,30",
            "only tiles beyond the reach of the partition and the hall's walls keep columns");
        CheckGolden(ColumnText(Partition("Wall"), HallWithColumns(WideHallWidth)),
            "1:Column/BlocksGranite/-@22,30 1:Column/BlocksGranite/-@29,30",
            "a partition given before the perimeter counts too");
        CheckGolden(ColumnText(HallWithColumns(InteriorThirteenSide), Partition("Fence")),
            "0:Column/BlocksGranite/-@14,24 0:Column/BlocksGranite/-@14,30 0:Column/BlocksGranite/-@20,24 0:Column/BlocksGranite/-@20,30",
            "a line that holds no roof leaves the columns");
    }
}

// B3: a partition line takes door openings like a perimeter.
internal static partial class Program
{
    private const int PartitionLength = 6;

    private static void RegisterLineOpeningChecks()
    {
        Test("B3_line_openings", CheckLineOpenings);
    }

    private static void CheckLineOpenings()
    {
        object line = Entry("Wall", PinOriginX, PinOriginZ, "Shape", "line", "Width", (int?)PartitionLength, "Stuff", "WoodLog",
            "Openings", Openings(PinOriginX + 2, PinOriginZ, PinOriginX + PartitionLength - 1, PinOriginZ));
        CheckGolden(ExpandedText(line),
            "0:Wall/WoodLog/-@10,20 0:Wall/WoodLog/-@11,20 0:Wall/WoodLog/-@13,20 0:Wall/WoodLog/-@14,20",
            "a line with two openings");
        ExpectCommandError(BadRequest, () => Expanded(Entry("Wall", PinOriginX, PinOriginZ, "Shape", "line", "Width", (int?)PartitionLength,
            "Openings", Openings(PinOriginX + 2, PinOriginZ + 1))));
        ExpectCommandError(BadRequest, () => Expanded(Entry("Wall", PinOriginX, PinOriginZ, "Shape", "line", "Width", (int?)PartitionLength,
            "Openings", Openings(PinOriginX + PartitionLength, PinOriginZ))));
    }
}
