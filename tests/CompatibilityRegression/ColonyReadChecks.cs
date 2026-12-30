using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

// Reads of a colony's plants, food, pawns, conditions and research.
internal static partial class Program
{
    private static void RegisterGrowingReadChecks()
    {
        Test("growing zones read the game's own growth, rest, and light for each plant", CheckGrowingZonesReadTheGameS);
    }

    private static void RegisterFoodTrendChecks()
    {
        Test("food trends need six hours of samples and use the last three days", CheckFoodTrend);
    }

    private static void RegisterColonyReadChecks(ResearchProjectDef alpha)
    {
        Test("pawn work reads leave uninitialized work settings untouched", CheckPawnWorkReadsLeaveUninitializedWork);
        Test("permanent game conditions report no duration", CheckPermanentGameConditionsReportNoDuration);
        Test("medical care parsing accepts enum names only", CheckMedicalCareParsingAcceptsEnumNames);
        Test("colony research still reports real finished and progress values", () => CheckColonyResearchStillReportsRealFinished(alpha));
    }

    private static void CheckGrowingZonesReadTheGameS()
    {
        Type growing = mod.GetType("RiMCP.Read.GrowingSummary", true);
        foreach (string name in new[] { "Resting", "HasEnoughLight", "GrowthPerTick" })
        {
            Delegate getter = (Delegate)growing.GetField(name, Static).GetValue(null);
            Check(getter.Method.DeclaringType == typeof(Plant), name + " must read the game's Plant member, not the fallback");
        }
    }

    private static void CheckPawnWorkReadsLeaveUninitializedWork()
    {
        // Visitors and raiders have a tracker without priorities. Reading priorities
        // from it logs an error and initializes it, mutating the save.
        var pawn = new Pawn();
        pawn.workSettings = new Pawn_WorkSettings(pawn);
        Check(Invoke("RiMCP.Read.PawnReadService", "SerializePawnWork", pawn) == null, "get_pawn must omit work for pawns that never work");
        Check(((object[])Invoke("RiMCP.Read.WorkReadService", "CompactWork", pawn)).Length == 0, "list_work must omit work for pawns that never work");
        Check(!pawn.workSettings.EverWork, "reads must not initialize work settings");
    }

    private static void CheckPermanentGameConditionsReportNoDuration()
    {
        // GameCondition.Duration and TicksLeft log an error for permanent conditions.
        var condition = new GameCondition { def = new GameConditionDef { defName = "RegressionPermanent", label = "regression permanent" }, Permanent = true };
        var row = (Dictionary<string, object>)Invoke("RiMCP.Read.EnvironmentReadService", "SerializeGameCondition", condition, "world");
        Check((bool)row["permanent"] && (string)row["scope"] == "world", "permanent world condition must be labelled");
        Check(!row.ContainsKey("durationTicks") && !row.ContainsKey("ticksLeft"), "permanent conditions have no duration");
    }

    private static void CheckMedicalCareParsingAcceptsEnumNames()
    {
        MethodInfo parse = mod.GetType("RiMCP.Command.PawnAssignmentCommandService", true).GetMethod("ParseEnum", Static).MakeGenericMethod(typeof(MedicalCareCategory));
        Func<string, object> call = value => parse.Invoke(null, new object[] { value, "care", "Medical care" });
        Check((MedicalCareCategory)call("best") == MedicalCareCategory.Best, "names must parse case-insensitively");
        // Enum.TryParse would turn these into other, valid categories.
        foreach (string value in new[] { "3", "NoMeds,HerbalOrWorse" })
            ExpectCommandError(400, () => call(value));
    }

    private static void CheckColonyResearchStillReportsRealFinished(ResearchProjectDef alpha)
    {
        // Bypass the Game constructor, which boots native engine systems;
        // use the real manager and its actual progress dictionary.
        Game game = (Game)FormatterServices.GetUninitializedObject(typeof(Game));
        game.researchManager = new ResearchManager();
        var progress = (Dictionary<ResearchProjectDef, float>)typeof(ResearchManager)
            .GetField("progress", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(game.researchManager);
        progress[alpha] = 40f;
        Current.Game = game;
        try
        {
            var row = (Dictionary<string, object>)Invoke("RiMCP.Read.ResearchReadService", "SerializeProject", alpha, Detail("Summary"));
            Check((float)row["progress"] == 40f && !(bool)row["finished"], "partial progress must remain available");
            progress[alpha] = 100f;
            row = (Dictionary<string, object>)Invoke("RiMCP.Read.ResearchReadService", "SerializeProject", alpha, Detail("Full"));
            Check((float)row["progress"] == 100f && (bool)row["finished"], "completed research must remain finished");
        }
        finally { Current.Game = null; }
    }

    private static void CheckFoodTrend()
    {
        Type sampleType = mod.GetType("RiMCP.Read.FoodSample", true);
        Func<int, float, float, object> sample = (tick, meals, raw) =>
        {
            object made = Activator.CreateInstance(sampleType, true);
            sampleType.GetField("Tick").SetValue(made, tick);
            sampleType.GetField("Meals").SetValue(made, meals);
            sampleType.GetField("Raw").SetValue(made, raw);
            return made;
        };
        MethodInfo trend = mod.GetType("RiMCP.Read.FoodHistory", true).GetMethods(Static).Single(method => method.Name == "Trend" && method.GetParameters()[0].ParameterType != typeof(Map));
        Func<object[], object, Dictionary<string, object>> run = (history, now) =>
        {
            IList list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(sampleType));
            foreach (object item in history) list.Add(item);
            return (Dictionary<string, object>)trend.Invoke(null, new[] { list, now });
        };
        int hour = GenDate.TicksPerHour, day = GenDate.TicksPerDay;

        Check(run(new[] { sample(0, 10, 10) }, sample(5 * hour, 9, 10)) == null, "five hours of history is too little for a trend");
        // Samples older than three days are ignored: the trend runs from day 1 to day 4.
        var lastThreeDays = run(new[] { sample(0, 100, 100), sample(day, 30, 60), sample(2 * day, 25, 50) }, sample(4 * day, 15, 30));
        Check(Convert.ToInt32(lastThreeDays["overHours"]) == 72, "the trend must start at the oldest sample within three days");
        Check(Convert.ToDouble(lastThreeDays["mealsPerDay"]) == -5.0 && Convert.ToDouble(lastThreeDays["rawPerDay"]) == -10.0 && Convert.ToDouble(lastThreeDays["totalPerDay"]) == -15.0,
            "per-day change: meals " + lastThreeDays["mealsPerDay"] + ", raw " + lastThreeDays["rawPerDay"]);
    }
}
