using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

// A growing zone's summary (GrowingSummary.Of) where it can be built offline: a zone with no cells and sowing off.
// Cells need the map's thing, terrain and fertility grids, and sowing on asks for a grower through Faction.OfPlayer
// and ModsConfig, which need a loaded game and Unity's native runtime; tests/Replay/suites/growing_summary.json pins
// those live. Night-time notGrowing reasons are not pinned: the game refuses time control right after a load.
internal static partial class Program
{
    private const int GrowingMapId = 4;
    private const int GrowingZoneNumber = 9;
    private const int CropSowSkill = 3;

    private static void RegisterGrowingSummaryChecks()
    {
        Test("M7_empty_unsown", CheckEmptyZoneSummary);
        Test("M7_cutting_off", CheckEmptyZoneCuttingOff);
        Test("M7_game_getters", CheckGrowingGetters);
    }

    // No cell, so nothing is sown or sowable and no average is given; the cell-based blockers are not raised for a
    // zone without cells, and with sowing off no grower is asked for, so there are no blockers at all.
    private static void CheckEmptyZoneSummary()
    {
        string summary = GrowingSummaryJson(allowSow: false, allowCut: true);
        const string expected = "{\"plant\":{\"defName\":\"RegressionCrop\",\"label\":\"Regression crop\"},\"allowSow\":false,"
            + "\"allowCut\":true,\"sowableCells\":0,\"sown\":0,\"harvestable\":0}";
        Check(summary == expected, "expected " + expected + " but got " + summary);
    }

    // allowCut is the zone's own setting, reported as it is.
    private static void CheckEmptyZoneCuttingOff()
    {
        string summary = GrowingSummaryJson(allowSow: false, allowCut: false);
        const string expected = "{\"plant\":{\"defName\":\"RegressionCrop\",\"label\":\"Regression crop\"},\"allowSow\":false,"
            + "\"allowCut\":false,\"sowableCells\":0,\"sown\":0,\"harvestable\":0}";
        Check(summary == expected, "expected " + expected + " but got " + summary);
    }

    // The summary asks the game's own protected answers on Plant; a fallback would only be used if one were renamed.
    private static void CheckGrowingGetters()
    {
        Type summary = mod.GetType("RiMCP.Read.GrowingSummary", true);
        foreach (string name in new[] { "Resting", "HasEnoughLight", "GrowthPerTick" })
        {
            var getter = (Delegate)summary.GetField(name, Static).GetValue(null);
            Check(getter.Method.DeclaringType == typeof(Plant), name + " must be the game's own getter, not the fallback: " + getter.Method);
        }
    }

    private static string GrowingSummaryJson(bool allowSow, bool allowCut)
    {
        var map = (Map)FormatterServices.GetUninitializedObject(typeof(Map));
        map.uniqueID = GrowingMapId;
        var manager = (ZoneManager)FormatterServices.GetUninitializedObject(typeof(ZoneManager));
        typeof(ZoneManager).GetField("map", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).SetValue(manager, map);
        var zone = (Zone_Growing)FormatterServices.GetUninitializedObject(typeof(Zone_Growing));
        zone.cells = new List<IntVec3>();
        zone.ID = GrowingZoneNumber;
        zone.zoneManager = manager;
        zone.allowSow = allowSow;
        zone.allowCut = allowCut;
        typeof(Zone).GetField("cellsShuffled", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(zone, true);
        // Without the constructor, which loads Unity content.
        var crop = (ThingDef)FormatterServices.GetUninitializedObject(typeof(ThingDef));
        crop.defName = "RegressionCrop";
        crop.label = "regression crop";
        crop.category = ThingCategory.Plant;
        crop.virtualDefs = new List<ThingDef>();
        crop.plant = new PlantProperties { sowMinSkill = CropSowSkill };
        zone.SetPlantDefToGrow(crop);
        object summary = Invoke("RiMCP.Read.GrowingSummary", "Of", zone);
        return (string)Invoke("RiMCP.Util.Json", "Serialize", summary);
    }
}
