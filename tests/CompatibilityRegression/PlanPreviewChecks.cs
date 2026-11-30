using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

// place_blueprint's preview (BuildingPlan.Preview) on a plan that lies wholly off a small map, so no map grid,
// build tool or research is touched. It pins how the reply is put together: rejections and verdicts, the
// switches for verdicts and effects, cooler warnings and sides, roof coverage, columns and the footprint.
// The branches that need cells on a real map are pinned by the plan_preview replay suite.
internal static partial class Program
{
    private const string PlanTypeName = BuildServiceType + "+BuildingPlan";
    private const int PreviewMapSide = 10;
    // Every anchor lies east of the map, so each placement is outside it.
    private const int OffMapX = 20;
    private const int OffMapZ = 20;
    private const int PreviewRoomWidth = 5;
    // A 5 by 5 room has a 3 by 3 interior: nine cells, one more than the eight examples a reply lists.
    private const int PreviewRoomHeight = 5;
    private const int CoolerOffset = 3;
    private const int BedOffset = 6;
    private const int LampOffset = 8;
    private const float LampWatts = 75f;

    private static void RegisterPlanPreviewChecks()
    {
        Test("M3_outside_golden", CheckPreviewOutsideGolden);
        Test("M3_quiet_golden", CheckPreviewQuietGolden);
    }

    private static Map PreviewMap()
    {
        Map map = (Map)FormatterServices.GetUninitializedObject(typeof(Map));
        map.info = new MapInfo { Size = new IntVec3(PreviewMapSide, 1, PreviewMapSide) };
        map.listerThings = new ListerThings(ListerThingsUse.Global);
        return map;
    }

    private static ThingDef PreviewDef(string name, IntVec2 size)
    {
        ThingDef def = PlainDef(name);
        def.size = size;
        def.comps = new List<CompProperties>();
        return def;
    }

    private static object PreviewBuilding(ThingDef def, ThingDef stuff, Rot4 rotation)
    {
        Type type = mod.GetType("RiMCP.Command.BuildPlacement", true);
        object building = FormatterServices.GetUninitializedObject(type);
        type.GetField("Def").SetValue(building, def);
        type.GetField("Stuff").SetValue(building, stuff);
        type.GetField("Rotation").SetValue(building, rotation);
        return building;
    }

    private static object PreviewOf(bool verdicts, bool effects)
    {
        ThingDef wood = PlainDef("RegressionWoodLog");
        ThingDef wall = PreviewDef("Wall", IntVec2.One);
        wall.building = new BuildingProperties { isWall = true };
        wall.holdsRoof = true;
        wall.passability = Traversability.Impassable;
        ThingDef cooler = PreviewDef("Cooler", IntVec2.One);
        cooler.thingClass = typeof(Building_Cooler);
        ThingDef column = PreviewDef("Column", IntVec2.One);
        column.holdsRoof = true;
        ThingDef bed = PreviewDef("Bed", new IntVec2(1, 2));
        ThingDef lamp = PreviewDef("RegressionLamp", IntVec2.One);
        lamp.comps.Add(PowerProps(typeof(CompPowerTrader), LampWatts, false));

        var buildings = new List<object>
        {
            PreviewBuilding(wall, wood, Rot4.North),
            PreviewBuilding(wall, wood, Rot4.North),
            PreviewBuilding(cooler, null, Rot4.East),
            PreviewBuilding(column, wood, Rot4.North),
            PreviewBuilding(bed, wood, Rot4.South),
            PreviewBuilding(lamp, null, Rot4.North),
        };
        object[] entries =
        {
            Entry("Wall", OffMapX, OffMapZ),
            Entry("Wall", OffMapX + 1, OffMapZ),
            Entry("Cooler", OffMapX + CoolerOffset, OffMapZ + 1),
            Entry("Column", OffMapX + 2, OffMapZ + 2),
            Entry("Bed", OffMapX + BedOffset, OffMapZ + CoolerOffset),
            Entry("RegressionLamp", OffMapX + LampOffset, OffMapZ),
        };
        for (int i = 0; i < entries.Length; i++)
            entries[i].GetType().GetField("EntryIndex").SetValue(entries[i], i);
        Array typedBuildings = Array.CreateInstance(mod.GetType("RiMCP.Command.BuildPlacement", true), buildings.Count);
        for (int i = 0; i < buildings.Count; i++) typedBuildings.SetValue(buildings[i], i);
        Array rooms = Plan(Entry("Wall", OffMapX, OffMapZ, "Shape", "perimeter",
            "Width", (int?)PreviewRoomWidth, "Height", (int?)PreviewRoomHeight));

        Type planType = mod.GetType(PlanTypeName, true);
        const BindingFlags anyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        object plan = Activator.CreateInstance(planType, anyInstance, null, new object[] { typedBuildings, Plan(entries) }, null);
        try
        {
            return planType.GetMethod("Preview").Invoke(plan, new object[] { PreviewMap(), rooms, verdicts, effects });
        }
        catch (TargetInvocationException e)
        {
            throw e.InnerException ?? e;
        }
    }

    private static void CheckPreviewOutsideGolden()
    {
        const string expected = "{\"ready\":0,\"alreadySatisfied\":0,\"rejectedCount\":6"
            + ",\"results\":[{\"entryIndex\":0,\"def\":\"Wall\",\"x\":20,\"z\":20,\"reason\":\"Outside the map.\"},{\"entryIndex\":1,\"def\":\"Wall\",\"x\":21,\"z\":20,\"reason\":\"Outside the map.\"},{\"entryIndex\":2,\"def\":\"Cooler\",\"x\":23,\"z\":21,\"reason\":\"Outside the map.\"},{\"entryIndex\":3,\"def\":\"Column\",\"x\":22,\"z\":22,\"reason\":\"Outside the map.\"},{\"entryIndex\":4,\"def\":\"Bed\",\"x\":26,\"z\":23,\"reason\":\"Outside the map.\"},{\"entryIndex\":5,\"def\":\"RegressionLamp\",\"x\":28,\"z\":20,\"reason\":\"Outside the map.\"}]"
            + ",\"materialEstimate\":{},\"materialBudget\":[]"
            + ",\"verdicts\":[{\"entryIndex\":0,\"cell\":{\"x\":20,\"y\":0,\"z\":20},\"outcome\":\"rejected\",\"reason\":\"Outside the map.\"},{\"entryIndex\":1,\"cell\":{\"x\":21,\"y\":0,\"z\":20},\"outcome\":\"rejected\",\"reason\":\"Outside the map.\"},{\"entryIndex\":2,\"cell\":{\"x\":23,\"y\":0,\"z\":21},\"outcome\":\"rejected\",\"reason\":\"Outside the map.\"},{\"entryIndex\":3,\"cell\":{\"x\":22,\"y\":0,\"z\":22},\"outcome\":\"rejected\",\"reason\":\"Outside the map.\"},{\"entryIndex\":4,\"cell\":{\"x\":26,\"y\":0,\"z\":23},\"outcome\":\"rejected\",\"reason\":\"Outside the map.\"},{\"entryIndex\":5,\"cell\":{\"x\":28,\"y\":0,\"z\":20},\"outcome\":\"rejected\",\"reason\":\"Outside the map.\"}]"
            + ",\"effects\":[]"
            + ",\"warnings\":[{\"entryIndex\":2,\"cell\":{\"x\":23,\"y\":0,\"z\":21},\"outcome\":\"coolerSideBlocked\",\"reason\":\"The cooler\\u0027s cooled side 22,21 is or will be impassable (wall, rock or unexplored), so the cooler will not run until it is clear.\"},{\"entryIndex\":2,\"cell\":{\"x\":23,\"y\":0,\"z\":21},\"outcome\":\"coolerSideBlocked\",\"reason\":\"The cooler\\u0027s exhaust side 24,21 is or will be impassable (wall, rock or unexplored), so the cooler will not run until it is clear.\"}]"
            + ",\"roofSupport\":[{\"x\":21,\"z\":21,\"interiorWidth\":3,\"interiorHeight\":3,\"outsideSupportRadius\":9,\"examples\":[{\"x\":21,\"z\":21},{\"x\":22,\"z\":21},{\"x\":23,\"z\":21},{\"x\":21,\"z\":22},{\"x\":22,\"z\":22},{\"x\":23,\"z\":22},{\"x\":21,\"z\":23},{\"x\":22,\"z\":23}],\"note\":\"Projected after construction. Finish supports before roofing; roof connectivity and build order still matter.\"}]"
            + ",\"columns\":[{\"x\":22,\"z\":22}]"
            + ",\"coolers\":[{\"x\":23,\"z\":21,\"rotation\":\"east\",\"cooledCell\":{\"x\":22,\"z\":21},\"exhaustCell\":{\"x\":24,\"z\":21}}]"
            + ",\"footprint\":{\"minX\":20,\"minZ\":20,\"maxX\":28,\"maxZ\":23}}";
        CheckGolden(Json.Serialize(PreviewOf(true, true)), expected, "the off-map preview with verdicts and effects");
    }

    private static void CheckPreviewQuietGolden()
    {
        const string expected = "{\"ready\":0,\"alreadySatisfied\":0,\"rejectedCount\":6"
            + ",\"results\":[{\"entryIndex\":0,\"def\":\"Wall\",\"x\":20,\"z\":20,\"reason\":\"Outside the map.\"},{\"entryIndex\":1,\"def\":\"Wall\",\"x\":21,\"z\":20,\"reason\":\"Outside the map.\"},{\"entryIndex\":2,\"def\":\"Cooler\",\"x\":23,\"z\":21,\"reason\":\"Outside the map.\"},{\"entryIndex\":3,\"def\":\"Column\",\"x\":22,\"z\":22,\"reason\":\"Outside the map.\"},{\"entryIndex\":4,\"def\":\"Bed\",\"x\":26,\"z\":23,\"reason\":\"Outside the map.\"},{\"entryIndex\":5,\"def\":\"RegressionLamp\",\"x\":28,\"z\":20,\"reason\":\"Outside the map.\"}]"
            + ",\"materialEstimate\":{},\"materialBudget\":[]"
            + ",\"warnings\":[{\"entryIndex\":2,\"cell\":{\"x\":23,\"y\":0,\"z\":21},\"outcome\":\"coolerSideBlocked\",\"reason\":\"The cooler\\u0027s cooled side 22,21 is or will be impassable (wall, rock or unexplored), so the cooler will not run until it is clear.\"},{\"entryIndex\":2,\"cell\":{\"x\":23,\"y\":0,\"z\":21},\"outcome\":\"coolerSideBlocked\",\"reason\":\"The cooler\\u0027s exhaust side 24,21 is or will be impassable (wall, rock or unexplored), so the cooler will not run until it is clear.\"}]"
            + ",\"roofSupport\":[{\"x\":21,\"z\":21,\"interiorWidth\":3,\"interiorHeight\":3,\"outsideSupportRadius\":9,\"examples\":[{\"x\":21,\"z\":21},{\"x\":22,\"z\":21},{\"x\":23,\"z\":21},{\"x\":21,\"z\":22},{\"x\":22,\"z\":22},{\"x\":23,\"z\":22},{\"x\":21,\"z\":23},{\"x\":22,\"z\":23}],\"note\":\"Projected after construction. Finish supports before roofing; roof connectivity and build order still matter.\"}]"
            + ",\"columns\":[{\"x\":22,\"z\":22}]"
            + ",\"coolers\":[{\"x\":23,\"z\":21,\"rotation\":\"east\",\"cooledCell\":{\"x\":22,\"z\":21},\"exhaustCell\":{\"x\":24,\"z\":21}}]"
            + ",\"footprint\":{\"minX\":20,\"minZ\":20,\"maxX\":28,\"maxZ\":23}}";
        CheckGolden(Json.Serialize(PreviewOf(false, false)), expected, "the off-map preview without verdicts or effects");
    }
}
