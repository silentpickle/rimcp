using System;
using RimWorld;
using Verse;

// Which things a designate order takes: the defName filter, the id list, and each kind's own rule.
internal static partial class Program
{
    private const string DesignationService = "RiMCP.Command.DesignationCommandService";

    private static void RegisterDesignationTargetChecks()
    {
        Test("DQ1_other_def", CheckDesignateOtherDef);
        Test("DQ2_harvest_crops", CheckHarvestCrops);
    }

    private static void CheckDesignateOtherDef()
    {
        ThingDef steel = PlainDef("Steel");
        Func<ThingDef, ThingDef, string> reason = (def, wanted) => (string)Invoke(DesignationService, "OtherDef", def, wanted);
        Check(reason(steel, null) == null, "no defName leaves nothing out");
        Check(reason(steel, steel) == null, "a thing of the def asked for is taken");
        CheckGolden(reason(PlainDef("Silver"), steel), "Left out: defName limits this order to Steel.", "a thing of another def");
    }

    // Harvest takes by what the plant gives, so a fruit tree counts and an oak does not.
    private static void CheckHarvestCrops()
    {
        Func<string, bool> crop = tag => (bool)Invoke(DesignationService, "Crop", new ThingDef { plant = new PlantProperties { harvestTag = tag } });
        Check(crop("Standard"), "a crop or fruit tree is harvested");
        Check(!crop("Wood") && !crop(null), "wood and plants that give nothing are not");
        Check(!(bool)Invoke(DesignationService, "Crop", PlainDef("Steel")), "a thing that is no plant is not");
    }
}
