using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

// Bills whose workbench does the work itself: when one keeps the workbench from the others, the time a cycle has
// left, and what a building holds. A gestator with a mech in it needs Biotech and a map, so
// docs/verification.md lists it as a live check.
internal static partial class Program
{
    private const string AutonomousBillRead = "RiMCP.Read.AutonomousBills";
    private const float CycleTicks = 1000f;
    private const float DoubleSpeed = 2f;
    private const int DoubleSpeedTicks = 500;
    private const float ThirdSpeed = 3f;
    private const int ThirdSpeedTicks = 334;

    private static void RegisterAutonomousBillChecks()
    {
        Test("AB1_table_kept", CheckTableKept);
        Test("AB2_cycle_time", CheckCycleTime);
        Test("AB3_casket_contents", CheckCasketContents);
    }

    private static void CheckTableKept()
    {
        string waits = (string)Invoke(AutonomousBillRead, "WaitsFor", true);
        Check(waits.Contains("destroys the mech") && !((string)Invoke(AutonomousBillRead, "WaitsFor", false)).Contains("destroys"), "a holder with a mech inside warns against deleting it");
        bool Kept(bool suspended, FormingState stage, int held) => (bool)Invoke(AutonomousBillRead, "KeepsTable", suspended, stage, held);
        Check(Kept(false, FormingState.Gathering, 0), "a bill being loaded keeps the workbench");
        Check(!Kept(true, FormingState.Gathering, 0), "a suspended bill that loaded nothing gives it up");
        Check(Kept(true, FormingState.Gathering, 1), "a suspended bill that loaded something keeps it");
        foreach (FormingState stage in new[] { FormingState.Preparing, FormingState.Forming, FormingState.Formed })
        {
            Check(Kept(true, stage, 0) && Kept(false, stage, 0), "a bill at stage " + stage + " keeps it");
        }
    }

    private static void CheckCycleTime()
    {
        int Left(float ticks, float speed) => (int)Invoke(AutonomousBillRead, "TicksLeft", ticks, speed);
        Check(Left(CycleTicks, 1f) == (int)CycleTicks, "normal speed");
        Check(Left(CycleTicks, DoubleSpeed) == DoubleSpeedTicks, "twice the speed halves it");
        Check(Left(CycleTicks, ThirdSpeed) == ThirdSpeedTicks, "part of a tick counts as one");
        Check(Left(CycleTicks, 0f) == (int)CycleTicks, "no speed does not divide by zero");
        Check(Left(0f, 1f) == 0, "nothing left");
    }

    private static void CheckCasketContents()
    {
        var casket = new Building_Casket { def = new ThingDef { defName = "RegressionCasket" } };
        var owners = (List<ThingOwner>)Invoke("RiMCP.Read.HeldContents", "Owners", casket);
        Check(owners.Count == 1 && owners[0] == casket.GetDirectlyHeldThings(), "a casket is one holder");
        var plain = new Building { def = new ThingDef { defName = "RegressionWall" } };
        Check(!((List<ThingOwner>)Invoke("RiMCP.Read.HeldContents", "Owners", plain)).Any(), "a wall holds nothing");
    }
}
