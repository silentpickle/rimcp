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
    }

    private static void CheckDesignateOtherDef()
    {
        ThingDef steel = PlainDef("Steel");
        Func<ThingDef, ThingDef, string> reason = (def, wanted) => (string)Invoke(DesignationService, "OtherDef", def, wanted);
        Check(reason(steel, null) == null, "no defName leaves nothing out");
        Check(reason(steel, steel) == null, "a thing of the def asked for is taken");
        CheckGolden(reason(PlainDef("Silver"), steel), "Left out: defName limits this order to Steel.", "a thing of another def");
    }
}
