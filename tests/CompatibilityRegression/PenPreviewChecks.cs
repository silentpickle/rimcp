using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.Serialization;
using Verse;

// A planned pen's preview (PlanEvaluation.PreviewPen) where it can run offline: a marker off the map or on its edge,
// which stops the flood fill before any grid is read. Every other branch walks the map's fence-blocked path grid
// (Unity native memory) and its fertility (ModsConfig), so tests/Replay/suites/pen_preview.json pins those live.
internal static partial class Program
{
    private const int PenMapSide = 10;
    private const int PenMarkerOffMap = -1;
    private const int PenMarkerMiddle = 3;

    private static void RegisterPenPreviewChecks()
    {
        Test("X2_marker_outside", CheckPenMarkerOutside);
        Test("X2_marker_edge", CheckPenMarkerEdge);
    }

    // A marker west of the map: the map edge bounds it at once, so nothing is counted and no forage is given.
    private static void CheckPenMarkerOutside()
    {
        const string expected = "{\"anchor\":{\"x\":-1,\"y\":0,\"z\":3},\"enclosed\":false,\"boundary\":\"map edge\""
            + ",\"cellsVisited\":0,\"farmableCells\":0,\"growingZoneCells\":0}";
        CheckGolden(PenPreviewJson(new IntVec3(PenMarkerOffMap, 0, PenMarkerMiddle)), expected, "a marker off the map");
    }

    // A marker on the map's west edge: inside the map, but an edge cell is never part of a pen.
    private static void CheckPenMarkerEdge()
    {
        const string expected = "{\"anchor\":{\"x\":0,\"y\":0,\"z\":3},\"enclosed\":false,\"boundary\":\"map edge\""
            + ",\"cellsVisited\":0,\"farmableCells\":0,\"growingZoneCells\":0}";
        CheckGolden(PenPreviewJson(new IntVec3(0, 0, PenMarkerMiddle)), expected, "a marker on the map edge");
    }

    // PreviewPen's reply as JSON for a marker on a bare map with nothing planned.
    private static string PenPreviewJson(IntVec3 marker)
    {
        Map map = (Map)FormatterServices.GetUninitializedObject(typeof(Map));
        map.info = new MapInfo { Size = new IntVec3(PenMapSide, 1, PenMapSide) };
        Type placement = mod.GetType("RiMCP.Command.BuildPlacement", true);
        Type plans = typeof(List<>).MakeGenericType(placement);
        var planned = (IDictionary)Activator.CreateInstance(
            typeof(Dictionary<,>).MakeGenericType(typeof(IntVec3), plans));
        return Json.Serialize(Invoke("RiMCP.Command.PlanEvaluation", "PreviewPen", map, marker, planned));
    }
}
