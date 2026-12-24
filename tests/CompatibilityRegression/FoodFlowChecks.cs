using System;
using System.Collections;
using System.Collections.Generic;
using RimWorld;

// What pawns ate, cooked and harvested per day, from running totals, and the days a crop needs. The totals themselves
// and the crops on a map need a loaded colony, so docs/verification.md lists them as live checks.
internal static partial class Program
{
    private const string FoodFlowRead = "RiMCP.Read.FoodFlow";
    private const int CookId = 1;
    private const int GuestId = 2;
    private const float GuestPast = 500f;
    private const float RiceDays = 3f;
    private const float RiceDaysNeeded = 5.4545f;
    private const float RichSoil = 1.4f;
    private const float DaysTolerance = 0.001f;

    private static void RegisterFoodFlowChecks()
    {
        Test("FF1_daily_flow", CheckFoodFlow);
        Test("FF2_joining_pawn", CheckFoodFlowJoiner);
        Test("FF3_growing_days", CheckDaysToGrow);
    }

    private static object NewFoodFlow() => Activator.CreateInstance(mod.GetType(FoodFlowRead, true), true);

    // Each entry: pawn, then nutrition eaten, meals cooked and plants harvested in all.
    private static void AddFoodFlow(object flow, int tick, params (int Pawn, float Eaten, float Cooked, float Harvested)[] pawns)
    {
        Type totals = mod.GetType(FoodFlowRead + "+Totals", true);
        var read = (IDictionary)Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(typeof(int), totals));
        foreach ((int pawn, float eaten, float cooked, float harvested) in pawns)
        {
            read[pawn] = Activator.CreateInstance(totals, eaten, cooked, harvested);
        }
        flow.GetType().GetMethod("Add").Invoke(flow, new object[] { tick, read });
    }

    private static string FoodFlowPerDay(object flow)
    {
        var perDay = (Dictionary<string, object>)flow.GetType().GetMethod("PerDay").Invoke(flow, null);
        return perDay == null ? "none" : string.Join("/", perDay["overHours"], perDay["nutritionEatenPerDay"], perDay["mealsCookedPerDay"], perDay["plantsHarvestedPerDay"]);
    }

    private static void CheckFoodFlow()
    {
        object flow = NewFoodFlow();
        Check(FoodFlowPerDay(flow) == "none", "nothing sampled yet");
        AddFoodFlow(flow, 0, (CookId, 100f, 10f, 50f));
        AddFoodFlow(flow, GenDate.TicksPerDay / 5, (CookId, 101f, 12f, 60f));
        Check(FoodFlowPerDay(flow) == "none", "under six hours is too little");
        AddFoodFlow(flow, GenDate.TicksPerDay / 2, (CookId, 101f, 15f, 70f));
        CheckGolden(FoodFlowPerDay(flow), "12/2/10/40", "half a day's flow, per day");
    }

    // A guest's past, and what they did while away, never count.
    private static void CheckFoodFlowJoiner()
    {
        object flow = NewFoodFlow();
        AddFoodFlow(flow, 0, (CookId, 0f, 0f, 0f));
        AddFoodFlow(flow, GenDate.TicksPerDay / 2, (CookId, 1f, 0f, 0f), (GuestId, GuestPast, GuestPast, GuestPast));
        AddFoodFlow(flow, GenDate.TicksPerDay, (CookId, 2f, 0f, 0f), (GuestId, GuestPast + 1f, GuestPast, GuestPast));
        CheckGolden(FoodFlowPerDay(flow), "24/3/0/0", "a guest counts from the first sample they are in");
    }

    private static void CheckDaysToGrow()
    {
        float Days(float growth, float fertility) => (float)Invoke("RiMCP.Read.StandingCrops", "DaysToGrow", growth, RiceDays, fertility);
        Check(Math.Abs(Days(0f, 1f) - RiceDaysNeeded) < DaysTolerance, "a new plant on normal soil");
        Check(Math.Abs(Days(0f, RichSoil) - RiceDaysNeeded / RichSoil) < DaysTolerance, "rich soil is faster");
        Check(Days(1f, 1f) == 0f && Days(1f, 0f) == 0f, "a grown plant needs no time");
        Check(float.IsInfinity(Days(0f, 0f)), "barren soil never gets there");
    }
}
