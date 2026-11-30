using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

// ProductionCommandService.ResolveBillSettings, which add_bill_to_workshop and set_bill share: each setting it reads,
// each refusal and the order they come in, and the limits on each side, compared in full with today's. The repeat
// and store modes are defs made here under X5 names, standing in for the game's through BillRepeatModeDefOf and
// BillStoreModeDefOf. A specific stockpile by id needs a map, so the bill_settings replay suite pins that live.
internal static partial class Program
{
    private const string BillService = "RiMCP.Command.ProductionCommandService";
    private const int BillTarget = 10;
    private const int BillUnpause = 5;
    private const int BillSkillTop = 20;
    private const int BillSkillMiddle = 7;
    private const int BillRepeats = 4;
    private const int BillRaisedTarget = 20;
    private const float BillRadiusMin = 3f;
    private const float BillRadiusUnderMin = 2.99f;
    private const float BillRadiusUnderUnlimited = 99.99f;
    private const float BillRadiusUnlimited = 100f;
    private const float BillRadiusMax = 999f;
    private const float BillRadiusOverMax = 999.01f;
    private const float BillRadiusMiddle = 50f;

    private static readonly string[] BillSettingFields =
    {
        "HasSuspended", "Suspended", "HasIngredientSearchRadius", "IngredientSearchRadius", "HasAllowedSkillRange",
        "AllowedSkillMin", "AllowedSkillMax", "StoreMode", "StoreZone", "RepeatMode", "HasRepeatCount", "RepeatCount",
        "HasTargetCount", "TargetCount", "HasPauseWhenSatisfied", "PauseWhenSatisfied", "HasUnpauseWhenYouHave",
        "UnpauseWhenYouHave",
    };

    private static void RegisterBillSettingsChecks()
    {
        Test("X5_common_settings", CheckCommonBillSettings);
        Test("X5_store_settings", CheckStoreBillSettings);
        Test("X5_production_settings", CheckProductionBillSettings);
    }

    // Suspended, the ingredient radius on each side of its limits, and the skill range on each side of its limits.
    private static void CheckCommonBillSettings()
    {
        Bill bill = BillWithProducts(true);
        string actual = string.Join(" || ", new[]
        {
            BillSettings(bill),
            BillSettings(bill, "Suspended", true),
            BillSettings(bill, "Suspended", false),
            BillSettings(bill, "IngredientSearchRadius", float.NaN),
            BillSettings(bill, "IngredientSearchRadius", float.PositiveInfinity),
            BillSettings(bill, "IngredientSearchRadius", float.NegativeInfinity),
            BillSettings(bill, "IngredientSearchRadius", BillRadiusUnderMin),
            BillSettings(bill, "IngredientSearchRadius", BillRadiusMin),
            BillSettings(bill, "IngredientSearchRadius", BillRadiusUnderUnlimited),
            BillSettings(bill, "IngredientSearchRadius", BillRadiusUnlimited),
            BillSettings(bill, "IngredientSearchRadius", BillRadiusMax),
            BillSettings(bill, "IngredientSearchRadius", BillRadiusOverMax),
            BillSettings(bill, "AllowedSkillMin", 0),
            BillSettings(bill, "AllowedSkillMax", BillSkillTop),
            BillSettings(bill, "AllowedSkillMin", 0, "AllowedSkillMax", BillSkillTop),
            BillSettings(bill, "AllowedSkillMin", BillSkillTop, "AllowedSkillMax", BillSkillTop),
            BillSettings(bill, "AllowedSkillMin", BillSkillMiddle, "AllowedSkillMax", BillSkillMiddle),
            BillSettings(bill, "AllowedSkillMin", -1, "AllowedSkillMax", BillSkillMiddle),
            BillSettings(bill, "AllowedSkillMin", 0, "AllowedSkillMax", -1),
            BillSettings(bill, "AllowedSkillMin", 0, "AllowedSkillMax", (BillSkillTop + 1)),
            BillSettings(bill, "AllowedSkillMin", (BillSkillTop + 1), "AllowedSkillMax", (BillSkillTop + 1)),
            BillSettings(bill, "AllowedSkillMin", (BillSkillMiddle + 1), "AllowedSkillMax", BillSkillMiddle),
            // The radius is refused before the skill range, and the skill range before the store fields.
            BillSettings(bill, "IngredientSearchRadius", BillRadiusUnderMin, "AllowedSkillMin", 0),
            BillSettings(bill, "AllowedSkillMin", 0, "StoreZoneId", "zone:0:0"),
        });
        const string expected = "{}"
            + " || {HasSuspended=True,Suspended=True}"
            + " || {HasSuspended=True}"
            + " || CommandException 400 Ingredient search radius must be between 3 and 999; 100 or more means unlimited."
            + " || CommandException 400 Ingredient search radius must be between 3 and 999; 100 or more means unlimited."
            + " || CommandException 400 Ingredient search radius must be between 3 and 999; 100 or more means unlimited."
            + " || CommandException 400 Ingredient search radius must be between 3 and 999; 100 or more means unlimited."
            + " || {HasIngredientSearchRadius=True,IngredientSearchRadius=3}"
            + " || {HasIngredientSearchRadius=True,IngredientSearchRadius=99.99}"
            + " || {HasIngredientSearchRadius=True,IngredientSearchRadius=999}"
            + " || {HasIngredientSearchRadius=True,IngredientSearchRadius=999}"
            + " || CommandException 400 Ingredient search radius must be between 3 and 999; 100 or more means unlimited."
            + " || CommandException 400 Fields 'allowedSkillMin' and 'allowedSkillMax' must be supplied together."
            + " || CommandException 400 Fields 'allowedSkillMin' and 'allowedSkillMax' must be supplied together."
            + " || {HasAllowedSkillRange=True,AllowedSkillMax=20}"
            + " || {HasAllowedSkillRange=True,AllowedSkillMin=20,AllowedSkillMax=20}"
            + " || {HasAllowedSkillRange=True,AllowedSkillMin=7,AllowedSkillMax=7}"
            + " || CommandException 400 Allowed skill range must be within 0..20 and min must be less than or equal to max."
            + " || CommandException 400 Allowed skill range must be within 0..20 and min must be less than or equal to max."
            + " || CommandException 400 Allowed skill range must be within 0..20 and min must be less than or equal to max."
            + " || CommandException 400 Allowed skill range must be within 0..20 and min must be less than or equal to max."
            + " || CommandException 400 Allowed skill range must be within 0..20 and min must be less than or equal to max."
            + " || CommandException 400 Ingredient search radius must be between 3 and 999; 100 or more means unlimited."
            + " || CommandException 400 Fields 'allowedSkillMin' and 'allowedSkillMax' must be supplied together.";
        CheckGolden(actual, expected, "the bill settings every bill has");
    }

    // The store mode and stockpile fields, short of a stockpile looked up on a map.
    private static void CheckStoreBillSettings()
    {
        Bill bill = BillWithProducts(true);
        BillModeDefs(() =>
        {
            string actual = string.Join(" || ", new[]
            {
                BillSettings(bill, "StoreZoneId", "zone:0:0"),
                BillSettings(bill, "StoreZoneId", " "),
                BillSettings(bill, "StoreModeDefName", " ", "StoreZoneId", "zone:0:0"),
                BillSettings(bill, "StoreModeDefName", "X5MissingStore"),
                BillSettings(bill, "StoreModeDefName", "X5BestStockpile"),
                BillSettings(bill, "StoreModeDefName", "X5BestStockpile", "StoreZoneId", "zone:0:0"),
                BillSettings(bill, "StoreModeDefName", "X5SpecificStockpile"),
                BillSettings(bill, "StoreModeDefName", "X5SpecificStockpile", "StoreZoneId", " "),
                BillSettings(MedicalBill(), "StoreModeDefName", "X5BestStockpile", "Suspended", true),
            });
            const string expected = "CommandException 400 Field 'storeZoneId' requires storeModeDefName SpecificStockpile."
                + " || {}"
                + " || CommandException 400 Field 'storeZoneId' requires storeModeDefName SpecificStockpile."
                + " || CommandException 404 Bill store mode not found."
                + " || {StoreMode=X5BestStockpile}"
                + " || CommandException 400 Field 'storeZoneId' can only be used with storeModeDefName SpecificStockpile."
                + " || CommandException 400 Field 'storeZoneId' is required when storeModeDefName is SpecificStockpile."
                + " || CommandException 400 Field 'storeZoneId' is required when storeModeDefName is SpecificStockpile."
                + " || {HasSuspended=True,Suspended=True,StoreMode=X5BestStockpile}";
            CheckGolden(actual, expected, "the bill store settings");
        });
    }

    // Repeat mode, counts, pausing and the unpause threshold on a production bill, and the refusal on another bill.
    private static void CheckProductionBillSettings()
    {
        Bill countable = BillWithProducts(true);
        Bill uncountable = BillWithProducts(false);
        Bill medical = MedicalBill();
        BillModeDefs(() =>
        {
            string actual = string.Join(" || ", new[]
            {
                BillSettings(medical, "RepeatModeDefName", "X5RepeatCount"),
                BillSettings(medical, "RepeatCount", 1),
                BillSettings(medical, "TargetCount", 1),
                BillSettings(medical, "PauseWhenSatisfied", false),
                BillSettings(medical, "UnpauseWhenYouHave", 0),
                BillSettings(medical, "RepeatModeDefName", " ", "Suspended", true),
                BillSettings(medical, "AllowedSkillMin", 0, "AllowedSkillMax", 1, "RepeatCount", 1),
                BillSettings(countable, "RepeatModeDefName", "X5MissingRepeat"),
                BillSettings(countable, "RepeatModeDefName", "X5RepeatCount"),
                BillSettings(countable, "RepeatModeDefName", "X5TargetCount"),
                BillSettings(uncountable, "RepeatModeDefName", "X5TargetCount"),
                BillSettings(uncountable, "RepeatModeDefName", "X5RepeatCount", "RepeatCount", BillRepeats),
                BillSettings(countable, "RepeatModeDefName", "X5MissingRepeat", "RepeatCount", 0),
                BillSettings(countable, "RepeatCount", 0),
                BillSettings(countable, "RepeatCount", 1),
                BillSettings(countable, "TargetCount", 0),
                BillSettings(countable, "TargetCount", 1),
                BillSettings(countable, "RepeatCount", 0, "TargetCount", 0),
                BillSettings(countable, "PauseWhenSatisfied", true),
                BillSettings(countable, "PauseWhenSatisfied", false),
                BillSettings(countable, "UnpauseWhenYouHave", -1),
                BillSettings(countable, "UnpauseWhenYouHave", 0),
                BillSettings(countable, "UnpauseWhenYouHave", (BillTarget - 1)),
                BillSettings(countable, "UnpauseWhenYouHave", BillTarget),
                BillSettings(countable, "TargetCount", BillRaisedTarget, "UnpauseWhenYouHave", (BillRaisedTarget - 1)),
                BillSettings(countable, "TargetCount", BillRaisedTarget, "UnpauseWhenYouHave", BillRaisedTarget),
                BillSettings(countable, "TargetCount", 0, "UnpauseWhenYouHave", BillTarget),
                BillSettings(countable, "Suspended", true, "IngredientSearchRadius", BillRadiusMiddle,
                    "AllowedSkillMin", BillSkillMiddle, "AllowedSkillMax", BillSkillTop, "StoreModeDefName", "X5BestStockpile",
                    "RepeatModeDefName", "X5TargetCount", "RepeatCount", BillRepeats, "TargetCount", BillRaisedTarget,
                    "PauseWhenSatisfied", true, "UnpauseWhenYouHave", BillTarget),
            });
            const string expected = "CommandException 409 Production-only fields require a production bill."
                + " || CommandException 409 Production-only fields require a production bill."
                + " || CommandException 409 Production-only fields require a production bill."
                + " || CommandException 409 Production-only fields require a production bill."
                + " || CommandException 409 Production-only fields require a production bill."
                + " || {HasSuspended=True,Suspended=True}"
                + " || CommandException 409 Production-only fields require a production bill."
                + " || CommandException 404 Bill repeat mode not found."
                + " || {RepeatMode=X5RepeatCount}"
                + " || {RepeatMode=X5TargetCount}"
                + " || CommandException 409 Recipe does not support target-count bills."
                + " || {RepeatMode=X5RepeatCount,HasRepeatCount=True,RepeatCount=4}"
                + " || CommandException 404 Bill repeat mode not found."
                + " || CommandException 400 Field 'repeatCount' must be positive."
                + " || {HasRepeatCount=True,RepeatCount=1}"
                + " || CommandException 400 Field 'targetCount' must be positive."
                + " || {HasTargetCount=True,TargetCount=1}"
                + " || CommandException 400 Field 'repeatCount' must be positive."
                + " || {HasPauseWhenSatisfied=True,PauseWhenSatisfied=True}"
                + " || {HasPauseWhenSatisfied=True}"
                + " || CommandException 400 Field 'unpauseWhenYouHave' must be from 0 to targetCount - 1 (9)."
                + " || {HasUnpauseWhenYouHave=True}"
                + " || {HasUnpauseWhenYouHave=True,UnpauseWhenYouHave=9}"
                + " || CommandException 400 Field 'unpauseWhenYouHave' must be from 0 to targetCount - 1 (9)."
                + " || {HasTargetCount=True,TargetCount=20,HasUnpauseWhenYouHave=True,UnpauseWhenYouHave=19}"
                + " || CommandException 400 Field 'unpauseWhenYouHave' must be from 0 to targetCount - 1 (19)."
                + " || CommandException 400 Field 'targetCount' must be positive."
                + " || {HasSuspended=True,Suspended=True,HasIngredientSearchRadius=True,IngredientSearchRadius=50,HasAllowedSkillRange=True,AllowedSkillMin=7,AllowedSkillMax=20,StoreMode=X5BestStockpile,RepeatMode=X5TargetCount,HasRepeatCount=True,RepeatCount=4,HasTargetCount=True,TargetCount=20,HasPauseWhenSatisfied=True,PauseWhenSatisfied=True,HasUnpauseWhenYouHave=True,UnpauseWhenYouHave=10}";
            CheckGolden(actual, expected, "the production bill settings");
        });
    }

    // A production bill at target 10 and unpause 5, whose recipe makes one product (so it can count its products) or none.
    private static Bill_Production BillWithProducts(bool countable)
    {
        List<ThingDefCountClass> products = new List<ThingDefCountClass>();
        if (countable)
        {
            products.Add((ThingDefCountClass)FormatterServices.GetUninitializedObject(typeof(ThingDefCountClass)));
        }
        return new Bill_Production
        {
            recipe = new RecipeDef { defName = countable ? "X5Countable" : "X5Uncountable", label = "X5 recipe", products = products },
            targetCount = BillTarget,
            unpauseWhenYouHave = BillUnpause,
        };
    }

    private static Bill_Medical MedicalBill() => (Bill_Medical)FormatterServices.GetUninitializedObject(typeof(Bill_Medical));

    // Runs the check with X5 repeat and store modes in the def databases and standing in for the game's own.
    private static void BillModeDefs(Action check)
    {
        BillModeDef<BillStoreModeDef>("X5BestStockpile");
        BillStoreModeDef specific = BillModeDef<BillStoreModeDef>("X5SpecificStockpile");
        BillModeDef<BillRepeatModeDef>("X5RepeatCount");
        BillRepeatModeDef target = BillModeDef<BillRepeatModeDef>("X5TargetCount");
        FieldInfo[] fields = { typeof(BillStoreModeDefOf).GetField("SpecificStockpile"), typeof(BillRepeatModeDefOf).GetField("TargetCount") };
        object[] saved = fields.Select(field => field.GetValue(null)).ToArray();
        try
        {
            fields[0].SetValue(null, specific);
            fields[1].SetValue(null, target);
            check();
        }
        finally
        {
            for (int i = 0; i < fields.Length; i++) fields[i].SetValue(null, saved[i]);
        }
    }

    private static T BillModeDef<T>(string defName) where T : Def, new()
    {
        T def = DefDatabase<T>.GetNamedSilentFail(defName);
        if (def != null) return def;
        def = new T { defName = defName };
        DefDatabase<T>.Add(def);
        return def;
    }

    // What ResolveBillSettings makes of a body with these properties set: every resolved field, or its refusal.
    // Values come as plain ints, bools and floats: reflection sets them on the body's nullable properties.
    private static string BillSettings(Bill bill, params object[] properties)
    {
        Type bodyType = mod.GetType(BillService + "+BillSettingsBody", true);
        object body = Activator.CreateInstance(bodyType, true);
        for (int i = 0; i + 1 < properties.Length; i += 2) bodyType.GetProperty((string)properties[i]).SetValue(body, properties[i + 1]);
        object settings;
        try
        {
            settings = Invoke(BillService, "ResolveBillSettings", bill, body, null);
        }
        catch (Exception e) when (e.GetType().GetField("StatusCode") != null)
        {
            return e.GetType().Name + " " + e.GetType().GetField("StatusCode").GetValue(e) + " " + e.Message;
        }
        // Every field, written only when it is not its default (false, 0 or none), so the goldens stay readable.
        string[] set = BillSettingFields
            .Select(name => new { name, text = BillSettingText(settings.GetType().GetField(name).GetValue(settings)) })
            .Where(field => field.text != null)
            .Select(field => field.name + "=" + field.text)
            .ToArray();
        return "{" + string.Join(",", set) + "}";
    }

    // The field's value as text, or null when it is the default.
    private static string BillSettingText(object value)
    {
        if (value == null || Equals(value, false) || Equals(value, 0) || Equals(value, 0f)) return null;
        if (value is Def def) return def.defName;
        if (value is float number) return number.ToString("R", CultureInfo.InvariantCulture);
        return Convert.ToString(value, CultureInfo.InvariantCulture);
    }
}
