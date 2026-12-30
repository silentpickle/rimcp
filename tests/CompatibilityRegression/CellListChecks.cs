using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Verse;

// Cell rectangles, and the list of rejected cells.
internal static partial class Program
{
    private static void RegisterCellListChecks()
    {
        Test("cell rectangles are bounded, clipped to the map, and de-duplicated", CheckCellRects);
        Test("rejected cells are all counted but listed only up to a cap", CheckRejectedCellsAreAllCountedBut);
    }

    private static void CheckRejectedCellsAreAllCountedBut()
    {
        object outcomes = Activator.CreateInstance(mod.GetType("RiMCP.Command.CellOutcomes", true), true);
        MethodInfo reject = outcomes.GetType().GetMethod("Reject");
        for (int i = 0; i < 250; i++) reject.Invoke(outcomes, new object[] { new IntVec3(i, 0, 0), "blocked" });
        var dto = (Dictionary<string, object>)outcomes.GetType().GetMethod("ToDto").Invoke(outcomes, null);
        Check((int)dto["rejectedCount"] == 250 && ((object[])dto["rejected"]).Length == 200 && (bool)dto["rejectedListTruncated"], "every rejection must be counted and the list capped");
    }

    private static void CheckCellRects()
    {
        // A 10x10 map is enough for bounds checks; nothing else on the map is touched.
        Map map = (Map)FormatterServices.GetUninitializedObject(typeof(Map));
        map.info = new MapInfo { Size = new IntVec3(10, 1, 10) };
        Type rectType = mod.GetType("RiMCP.Command.CellRectBody", true);
        Func<int, int, int, int, object> rect = (x, z, width, height) =>
        {
            object body = Activator.CreateInstance(rectType, true);
            rectType.GetProperty("X").SetValue(body, (int?)x);
            rectType.GetProperty("Z").SetValue(body, (int?)z);
            rectType.GetProperty("Width").SetValue(body, (int?)width);
            rectType.GetProperty("Height").SetValue(body, (int?)height);
            return body;
        };
        MethodInfo fromRects = mod.GetType("RiMCP.Command.CommandCells", true).GetMethod("FromRects", Static);
        Func<object[], object[]> cells = rects =>
        {
            Array typed = Array.CreateInstance(rectType, rects.Length);
            for (int i = 0; i < rects.Length; i++) typed.SetValue(rects[i], i);
            object[] args = { typed, map, "add", 0 };
            IList result = (IList)fromRects.Invoke(null, args);
            return new object[] { result.Count, (int)args[3] };
        };

        object[] clipped = cells(new[] { rect(8, 8, 4, 4) });
        Check((int)clipped[0] == 4 && (int)clipped[1] == 12, "cells off the map must be counted, not returned: " + clipped[0] + " in, " + clipped[1] + " out");
        object[] overlapping = cells(new[] { rect(0, 0, 3, 3), rect(1, 1, 3, 3) });
        Check((int)overlapping[0] == 14, "overlapping rectangles must not repeat cells");
        ExpectCommandError(400, () => cells(new[] { rect(0, 0, 61, 1) }));
        ExpectCommandError(400, () => cells(Enumerable.Range(0, 2).Select(i => rect(0, 0, 60, 31)).ToArray()));
    }
}
