using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

// A bill's state, ingredients, repeat count and settings.
internal static partial class Program
{
    private static void RegisterBillStateChecks()
    {
        Test("bill states follow ShouldDoNow without changing the bill", CheckBillStates);
    }

    private static void RegisterIngredientKindChecks()
    {
        Test("a single-kind ingredient needs one kind with enough, and a mixed one adds kinds up", CheckIngredientKinds);
    }

    private static void RegisterBillRepeatChecks()
    {
        Test("bill repeatCount appears in summary and full detail", CheckBillRepeatCount);
        Test("bill settings reject values the bill dialog cannot produce", CheckBillSettingsValidation);
    }

    private static void CheckBillRepeatCount()
    {
        BillRepeatModeDefOf.RepeatCount = new BillRepeatModeDef { defName = "RepeatCount" };
        var bill = new Bill_Production
        {
            recipe = new RecipeDef { defName = "RegressionRecipe", label = "Regression recipe" },
            repeatMode = BillRepeatModeDefOf.RepeatCount,
            repeatCount = 7,
            targetCount = 99
        };
        Type recordType = mod.GetType("RiMCP.Read.ProductionReadService+BillRecord", true);
        object record = Activator.CreateInstance(recordType, new object[] { null, null, bill });
        foreach (string detail in new[] { "Summary", "Full" })
        {
            var row = (Dictionary<string, object>)Invoke("RiMCP.Read.ProductionReadService", "SerializeBill", record, Detail(detail), null);
            Check(row.ContainsKey("repeatCount") && (int)row["repeatCount"] == 7, "repeatCount missing/incorrect in " + detail);
            Check((int)row["targetCount"] == 99, "repeatCount must not replace targetCount in " + detail);
        }
    }

    private static void CheckBillSettingsValidation()
    {
        const string service = "RiMCP.Command.ProductionCommandService";
        Type bodyType = mod.GetType(service + "+BillSettingsBody", true);
        var bill = new Bill_Production
        {
            recipe = new RecipeDef { defName = "RegressionSettingsRecipe", label = "Regression settings recipe" },
            targetCount = 10,
            unpauseWhenYouHave = 5
        };
        Func<string, object, object> resolve = (property, value) =>
        {
            object body = Activator.CreateInstance(bodyType, true);
            bodyType.GetProperty(property).SetValue(body, value);
            return Invoke(service, "ResolveBillSettings", bill, body, null);
        };

        // NaN passes a plain range check and makes WorkGiver_DoBill find no ingredients.
        foreach (float radius in new[] { float.NaN, float.PositiveInfinity, 0f, 2.5f, 1000f })
            ExpectCommandError(400, () => resolve("IngredientSearchRadius", (float?)radius));
        object unlimited = resolve("IngredientSearchRadius", (float?)150f);
        Check((float)unlimited.GetType().GetField("IngredientSearchRadius").GetValue(unlimited) == Bill.MaxIngredientSearchRadius, "a radius of 100 or more must be stored as unlimited");

        resolve("UnpauseWhenYouHave", (int?)0);
        ExpectCommandError(400, () => resolve("UnpauseWhenYouHave", (int?)10));

        // Like Dialog_BillConfig, changing the target moves the unpause threshold with it.
        Invoke(service, "ApplyBillSettings", bill, resolve("TargetCount", (int?)20));
        Check(bill.targetCount == 20 && bill.unpauseWhenYouHave == 15, "raising the target must keep the unpause gap");
        Invoke(service, "ApplyBillSettings", bill, resolve("TargetCount", (int?)3));
        Check(bill.targetCount == 3 && bill.unpauseWhenYouHave == 0, "lowering the target must keep unpause below it");
    }

    private static void CheckBillStates()
    {
        FieldInfo[] modes = { typeof(BillRepeatModeDefOf).GetField("Forever"), typeof(BillRepeatModeDefOf).GetField("RepeatCount"), typeof(BillRepeatModeDefOf).GetField("TargetCount") };
        object[] saved = modes.Select(mode => mode.GetValue(null)).ToArray();
        try
        {
            foreach (FieldInfo mode in modes) mode.SetValue(null, FormatterServices.GetUninitializedObject(typeof(BillRepeatModeDef)));
            MethodInfo stateOf = mod.GetType("RiMCP.Read.BillStatus", true).GetMethod("StateOf", Static);
            Func<Bill_Production, string> state = bill =>
            {
                object[] args = { bill, null };
                return (string)stateOf.Invoke(null, args);
            };
            Bill_Production production = (Bill_Production)FormatterServices.GetUninitializedObject(typeof(Bill_Production));
            production.repeatMode = BillRepeatModeDefOf.RepeatCount;
            production.repeatCount = 2;
            Check(state(production) == "active", "a bill with repeats left is active");
            production.repeatCount = 0;
            Check(state(production) == "done", "a bill with no repeats left is done, not blocked");
            production.repeatMode = BillRepeatModeDefOf.Forever;
            production.suspended = true;
            Check(state(production) == "suspended", "suspension comes first");
            production.suspended = false;
            Check(state(production) == "active" && !production.paused, "a forever bill is active, and reading it changes nothing");
        }
        finally
        {
            for (int i = 0; i < modes.Length; i++) modes[i].SetValue(null, saved[i]);
        }
    }

    private static void CheckIngredientKinds()
    {
        ThingDef steel = PlainDef("RegressionKindSteel"), wood = PlainDef("RegressionKindWood");
        ThingFilter either = new ThingFilter();
        either.SetAllow(steel, true);
        either.SetAllow(wood, true);
        typeof(ThingFilter).GetField("customSummary", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).SetValue(either, "steel or wood");
        IngredientCount ten = new IngredientCount { filter = either };
        ten.SetBaseCount(10);
        RecipeDef recipe = new RecipeDef { defName = "RegressionKinds", ingredients = new List<IngredientCount> { ten } };
        ThingFilter allowed = new ThingFilter();
        allowed.SetAllow(steel, true);
        allowed.SetAllow(wood, true);
        Bill_Production bill = (Bill_Production)FormatterServices.GetUninitializedObject(typeof(Bill_Production));
        bill.recipe = recipe;
        bill.ingredientFilter = allowed;
        Func<ThingDef, int, Thing> stack = (def, count) =>
        {
            Thing thing = (Thing)FormatterServices.GetUninitializedObject(typeof(Thing));
            thing.def = def;
            thing.stackCount = count;
            return thing;
        };
        List<Thing> usable = new List<Thing> { stack(steel, 6), stack(wood, 6) };
        Type status = mod.GetType("RiMCP.Read.BillStatus", true);
        Func<string, object[], object> need = (method, args) => ((IList)status.GetMethod(method, Static).Invoke(null, args))[0];

        object single = need("SingleKind", new object[] { bill, usable });
        Check(!Field<bool>(single, "Enough") && Field<float>(single, "Available") == 6f, "six of each kind is not ten of one kind");
        object mixed = need("Mixed", new object[] { bill, usable, true });
        Check(Field<bool>(mixed, "Enough") && Field<float>(mixed, "Available") == 12f, "mixing kinds adds them up");
        usable.Add(stack(steel, 5));
        Check(Field<bool>(need("SingleKind", new object[] { bill, usable }), "Enough"), "two stacks of one kind together are enough");
    }
}
