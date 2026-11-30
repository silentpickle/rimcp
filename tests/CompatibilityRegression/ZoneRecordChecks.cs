using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

// list_zones' representative cell and full cell list for a zone, whose cells RimWorld shuffles once per load.
internal static partial class Program
{
    private const int ZoneMapId = 7;
    private const int ZoneNumber = 3;

    private static void RegisterZoneRecordChecks()
    {
        Test("Z2_representative_cell", CheckRepresentativeCell);
        Test("Z2_cell_order", CheckZoneCellOrder);
    }

    // A zone's representative cell is its southernmost, then westernmost, cell, as an area's first active cell is,
    // whatever order the game left its cells in.
    private static void CheckRepresentativeCell()
    {
        object record = ZoneRecordFor(new IntVec3(5, 0, 5), new IntVec3(4, 0, 1), new IntVec3(1, 0, 1), new IntVec3(2, 0, 3));
        var cell = (IntVec3?)record.GetType().GetField("RepresentativeCell").GetValue(record);
        Check(cell == new IntVec3(1, 0, 1), "expected the southwest-most cell 1,1 but got " + cell);
    }

    // The cells a full read lists come south to north, then west to east, so the same zone reads the same after a load.
    private static void CheckZoneCellOrder()
    {
        object record = ZoneRecordFor(new IntVec3(5, 0, 5), new IntVec3(4, 0, 1), new IntVec3(1, 0, 1), new IntVec3(2, 0, 3));
        var cells = ((IEnumerable<IntVec3>)record.GetType().GetField("Cells").GetValue(record)).ToList();
        var expected = new List<IntVec3> { new IntVec3(1, 0, 1), new IntVec3(4, 0, 1), new IntVec3(2, 0, 3), new IntVec3(5, 0, 5) };
        Check(cells.SequenceEqual(expected), "expected cells in map order but got " + string.Join(" ", cells.Select(c => c.x + "," + c.z).ToArray()));
    }

    // A stockpile with these cells in this order, as the game holds them after shuffling (cellsShuffled is set,
    // so Zone.Cells returns them as given), recorded by ZoneReadService.
    private static object ZoneRecordFor(params IntVec3[] cells)
    {
        var map = (Map)FormatterServices.GetUninitializedObject(typeof(Map));
        map.uniqueID = ZoneMapId;
        var zone = (Zone_Stockpile)FormatterServices.GetUninitializedObject(typeof(Zone_Stockpile));
        zone.cells = new List<IntVec3>(cells);
        zone.ID = ZoneNumber;
        typeof(Zone).GetField("cellsShuffled", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(zone, true);
        Type recordType = mod.GetType("RiMCP.Read.ZoneReadService+ZoneRecord", true);
        return recordType.GetMethod("ForZone", BindingFlags.Static | BindingFlags.Public).Invoke(null, new object[] { map, zone });
    }
}
