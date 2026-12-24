using System;
using Verse;

// What advance_time counts as harm to the colony's own people.
internal static partial class Program
{
    private static void RegisterAdvanceColonistChecks()
    {
        Test("CO1_baby_fits", CheckBabyFits);
    }

    private static void CheckBabyFits()
    {
        Func<MentalStateDef, string> label = def => (string)Invoke("RiMCP.Command.AdvanceRunner", "BreakLabel", def);
        Check(label(new MentalStateDef { defName = "Crying", label = "crying", stopsJobs = false }) == null, "a fit that leaves jobs alone is not a break");
        Check(label(new MentalStateDef { defName = "Berserk", label = "berserk" }) == "Berserk", "any other state is, by its label");
        Check(label(null) == null, "nor is no state at all");
    }
}
