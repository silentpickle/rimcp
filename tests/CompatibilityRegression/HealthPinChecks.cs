using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

// get_pawn's health section (PawnReadService.SerializeHealth) on pawns built in the test, for the cases the replay
// save cannot reach: a hediff that needs tending now, one the Health tab hides, a dead or downed pawn, a dead pawn
// still bleeding, missing trackers, and capacities from the game's cache. All but the hidden one compare the whole
// section with what the code returned when the pin was written.
//
// What stays with the replay suite: the tend and immunity components load textures in their static constructors,
// which needs Unity's native runtime, so a hediff carrying either cannot be built here; a pawn here is never spawned,
// so temperature and bed are not read; and a living pawn's bleed-out estimate reads the game's mod config, which the
// harness never touches.
internal static partial class Program
{
    private const string HealthService = "RiMCP.Read.PawnReadService";
    private const string HealthCapacityName = "RegressionSight";
    private const BindingFlags HealthFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const float HealthPain = 0.3f;
    private const float HealthSummary = 0.8f;
    private const float HealthBleedRate = 0.5f;
    private const float HealthCapacityLevel = 0.75f;
    private const float HealthSeverityHigh = 0.9f;
    private const float HealthSeverityMiddle = 0.5f;
    private const float HealthSeverityLow = 0.2f;

    // Case names are unique across the checks below, which each compare their own cases.
    private static readonly Dictionary<string, string> HealthGolden = new Dictionary<string, string>
    {
        { "bare", "{\"dead\":false,\"downed\":false,\"pain\":0,\"summaryHealthPercent\":0,\"hediffs\":[]}" },
        { "summaryOnly", "{\"dead\":false,\"downed\":false,\"pain\":0,\"summaryHealthPercent\":0.8,\"hediffs\":[]}" },
        { "empty", "{\"dead\":false,\"downed\":false,\"pain\":0.3,\"summaryHealthPercent\":0.8,\"hediffs\":[],\"bleedRatePerDay\":0}" },
        { "tendable", "{\"dead\":false,\"downed\":false,\"pain\":0.3,\"summaryHealthPercent\":0.8,\"hediffs\":[{\"defName\":\"RegressionWound\",\"label\":\"RegressionWound\",\"severity\":0.5,\"needsTend\":true,\"nextTendTicks\":0}],\"bleedRatePerDay\":0}" },
        { "untendable", "{\"dead\":false,\"downed\":false,\"pain\":0.3,\"summaryHealthPercent\":0.8,\"hediffs\":[{\"defName\":\"RegressionWound\",\"label\":\"RegressionWound\",\"severity\":0.5,\"needsTend\":false}],\"bleedRatePerDay\":0}" },
        { "healed", "{\"dead\":false,\"downed\":false,\"pain\":0.3,\"summaryHealthPercent\":0.8,\"hediffs\":[{\"defName\":\"RegressionWound\",\"label\":\"RegressionWound\",\"severity\":0,\"needsTend\":false}],\"bleedRatePerDay\":0}" },
        { "fields", "{\"dead\":false,\"downed\":false,\"pain\":0.3,\"summaryHealthPercent\":0.8,\"hediffs\":[{\"defName\":\"RegressionScar\",\"label\":\"RegressionScar\",\"severity\":0.9,\"part\":\"Left leg\",\"needsTend\":false},{\"defName\":\"RegressionCut\",\"label\":\"RegressionCut\",\"severity\":0.5,\"part\":\"Right pinky\",\"needsTend\":false},{\"defName\":\"RegressionWound\",\"label\":\"RegressionWound (minor)\",\"severity\":0.5,\"needsTend\":false},{\"defName\":\"RegressionBlank\",\"label\":\"\",\"severity\":0.2,\"needsTend\":false}],\"bleedRatePerDay\":0}" },
        { "dead", "{\"dead\":true,\"downed\":false,\"pain\":0.3,\"summaryHealthPercent\":0,\"hediffs\":[{\"defName\":\"RegressionWound\",\"label\":\"RegressionWound\",\"severity\":0.5,\"needsTend\":false}],\"bleedRatePerDay\":0.5,\"capacities\":[{\"defName\":\"RegressionSight\",\"label\":\"Sight\",\"level\":0}]}" },
        { "full", "{\"dead\":false,\"downed\":true,\"pain\":0.3,\"summaryHealthPercent\":0.8,\"hediffs\":[{\"defName\":\"RegressionWound\",\"label\":\"RegressionWound\",\"severity\":0.5,\"needsTend\":true,\"nextTendTicks\":0}],\"bleedRatePerDay\":0,\"capacities\":[{\"defName\":\"RegressionSight\",\"label\":\"Sight\",\"level\":0.75}]}" },
        { "normal", "{\"dead\":false,\"downed\":true,\"pain\":0.3,\"summaryHealthPercent\":0.8,\"hediffs\":[{\"defName\":\"RegressionWound\",\"label\":\"RegressionWound\",\"severity\":0.5,\"needsTend\":true,\"nextTendTicks\":0}],\"bleedRatePerDay\":0}" },
    };

    private static void RegisterHealthPinChecks()
    {
        Test("M5_health_trackers", CheckHealthTrackers);
        Test("M5_tend_needed", CheckHealthTendNeeded);
        Test("M5_hediff_fields", CheckHealthHediffFields);
        Test("M5_dead_pawn", CheckHealthDeadPawn);
        Test("M5_downed_capacities", CheckHealthDownedCapacities);
        Test("M5_hidden_hediff", CheckHealthHiddenHediff);
    }

    // Without a health tracker the section cannot be read at all; without a hediff set or summary it reads as empty,
    // and a full read without capacities leaves them out.
    private static void CheckHealthTrackers()
    {
        Pawn noHealth = HealthPawn();
        noHealth.health = null;
        string thrown = "none";
        try
        {
            SerializeHealth(noHealth, "Normal");
        }
        catch (NullReferenceException)
        {
            thrown = "NullReferenceException";
        }
        Check(thrown == "NullReferenceException", "a pawn without health should throw, as today, but threw " + thrown);

        var actual = new Dictionary<string, string>();
        Pawn bare = HealthPawn();
        bare.health.hediffSet = null;
        bare.health.summaryHealth = null;
        actual["bare"] = HealthJson(bare, "Full");
        Pawn summaryOnly = HealthPawn();
        summaryOnly.health.hediffSet = null;
        actual["summaryOnly"] = HealthJson(summaryOnly, "Normal");
        Pawn empty = HealthPawn();
        actual["empty"] = HealthJson(empty, "Summary");
        CompareGolden("health trackers", Subset(actual), actual);
    }

    // A tendable hediff with no tend timer needs tending now, with its next tend due at once; one the game will not
    // tend (not tendable, or healed to zero severity) needs none and has no timer.
    private static void CheckHealthTendNeeded()
    {
        var actual = new Dictionary<string, string>();
        actual["tendable"] = OneHediff(Wound(true, HealthSeverityMiddle));
        actual["untendable"] = OneHediff(Wound(false, HealthSeverityMiddle));
        actual["healed"] = OneHediff(Wound(true, 0f));
        CompareGolden("tend needed", Subset(actual), actual);
    }

    // A part with and without a custom label, a stage label in brackets, a def without a label, a plain hediff without
    // comps, and severity order with a tie kept in the order the pawn holds them.
    private static void CheckHealthHediffFields()
    {
        Pawn pawn = HealthPawn();
        Hediff scar = Plain("RegressionScar", HealthSeverityHigh, Part("left leg", null));
        Hediff cut = Plain("RegressionCut", HealthSeverityMiddle, Part("finger", "right pinky"));
        Hediff blank = Plain("RegressionBlank", HealthSeverityLow, null);
        blank.def.label = null;
        Hediff staged = Wound(false, HealthSeverityMiddle);
        staged.def.stages = new List<HediffStage> { new HediffStage { label = "minor" } };
        AddHediffs(pawn, blank, cut, scar, staged);
        var actual = new Dictionary<string, string> { { "fields", HealthJson(pawn, "Normal") } };
        CompareGolden("hediff fields", Subset(actual), actual);
    }

    // A dead pawn needs no tends, reports its bleed rate without an estimate, reads its summary health as zero, and
    // reads every capacity as zero.
    private static void CheckHealthDeadPawn()
    {
        Pawn pawn = HealthPawn();
        SetHealthState(pawn, PawnHealthState.Dead);
        SetCached(pawn.health.hediffSet, "cachedBleedRate", HealthBleedRate);
        AddHediffs(pawn, Wound(true, HealthSeverityMiddle));
        EnsureCapacityDef();
        pawn.health.capacities = new PawnCapacitiesHandler(pawn);
        var actual = new Dictionary<string, string> { { "dead", HealthJson(pawn, "Full") } };
        CompareGolden("dead pawn", Subset(actual), actual);
    }

    // A downed pawn still needs tends, reads its capacities from the game's cache on a full read, and a normal read
    // leaves them out.
    private static void CheckHealthDownedCapacities()
    {
        Pawn pawn = HealthPawn();
        SetHealthState(pawn, PawnHealthState.Down);
        AddHediffs(pawn, Wound(true, HealthSeverityMiddle));
        EnsureCapacityDef();
        pawn.health.capacities = new PawnCapacitiesHandler(pawn);
        pawn.health.capacities.Notify_CapacityLevelsDirty();
        CacheCapacity(pawn.health.capacities, HealthCapacityLevel);
        var actual = new Dictionary<string, string>
        {
            { "full", HealthJson(pawn, "Full") },
            { "normal", HealthJson(pawn, "Normal") },
        };
        CompareGolden("downed capacities", Subset(actual), actual);
    }

    // The Health tab leaves out a hediff whose stage is not visible yet, on the living and the dead; one the pawn also
    // has in a visible stage stays.
    private static void CheckHealthHiddenHediff()
    {
        Pawn pawn = HealthPawn();
        Hediff hidden = Plain("RegressionInfection", HealthSeverityHigh, null);
        hidden.def.stages = new List<HediffStage> { new HediffStage { becomeVisible = false } };
        Hediff shown = Plain("RegressionPregnancy", HealthSeverityLow, null);
        shown.def.stages = new List<HediffStage> { new HediffStage() };
        AddHediffs(pawn, hidden, shown);
        CheckOnlyShownHediff(pawn, "a living pawn");
        SetHealthState(pawn, PawnHealthState.Dead);
        CheckOnlyShownHediff(pawn, "a dead pawn");
    }

    private static void CheckOnlyShownHediff(Pawn pawn, string whose)
    {
        string json = HealthJson(pawn, "Normal");
        Check(json.Contains("RegressionPregnancy"), whose + " keeps a hediff the tab lists: " + json);
        Check(!json.Contains("RegressionInfection"), whose + " gives away a hidden hediff: " + json);
    }

    // Helpers ---------------------------------------------------------------------------------------------------------

    private static Dictionary<string, string> Subset(Dictionary<string, string> actual)
    {
        var golden = new Dictionary<string, string>();
        foreach (string key in actual.Keys)
        {
            if (HealthGolden.TryGetValue(key, out string expected))
            {
                golden[key] = expected;
            }
        }
        return golden;
    }

    private static object SerializeHealth(Pawn pawn, string detail)
    {
        object level = Enum.Parse(mod.GetType("RiMCP.Read.ReadDetail", true), detail);
        return Invoke(HealthService, "SerializeHealth", pawn, level);
    }

    private static string HealthJson(Pawn pawn, string detail)
    {
        return Json.Serialize(SerializeHealth(pawn, detail));
    }

    // The section for a fresh living pawn holding this one hediff.
    private static string OneHediff(Hediff hediff)
    {
        Pawn pawn = HealthPawn();
        AddHediffs(pawn, hediff);
        return HealthJson(pawn, "Normal");
    }

    private static void AddHediffs(Pawn pawn, params Hediff[] hediffs)
    {
        foreach (Hediff hediff in hediffs)
        {
            hediff.pawn = pawn;
            pawn.health.hediffSet.hediffs.Add(hediff);
        }
    }

    // A living, unspawned, fleshy pawn with empty trackers and cached pain, bleed rate and summary health, so the game
    // computes none of them from hediffs the test made.
    private static Pawn HealthPawn()
    {
        var pawn = (Pawn)FormatterServices.GetUninitializedObject(typeof(Pawn));
        typeof(Thing).GetField("mapIndexOrState", HealthFields).SetValue(pawn, (sbyte)-1);
        var flesh = (FleshTypeDef)FormatterServices.GetUninitializedObject(typeof(FleshTypeDef));
        flesh.isOrganic = true;
        var race = (RaceProperties)FormatterServices.GetUninitializedObject(typeof(RaceProperties));
        typeof(RaceProperties).GetField("fleshType", HealthFields).SetValue(race, flesh);
        var def = (ThingDef)FormatterServices.GetUninitializedObject(typeof(ThingDef));
        def.race = race;
        pawn.def = def;
        var health = (Pawn_HealthTracker)FormatterServices.GetUninitializedObject(typeof(Pawn_HealthTracker));
        typeof(Pawn_HealthTracker).GetField("pawn", HealthFields).SetValue(health, pawn);
        pawn.health = health;
        SetHealthState(pawn, PawnHealthState.Mobile);
        health.hediffSet = new HediffSet(pawn);
        SetCached(health.hediffSet, "cachedPain", HealthPain);
        SetCached(health.hediffSet, "cachedBleedRate", 0f);
        health.summaryHealth = new SummaryHealthHandler(pawn);
        SetCached(health.summaryHealth, "cachedSummaryHealthPercent", HealthSummary);
        typeof(SummaryHealthHandler).GetField("dirty", HealthFields).SetValue(health.summaryHealth, false);
        return pawn;
    }

    private static void SetHealthState(Pawn pawn, PawnHealthState state)
    {
        typeof(Pawn_HealthTracker).GetField("healthState", HealthFields).SetValue(pawn.health, state);
    }

    private static void SetCached(object target, string field, float value)
    {
        target.GetType().GetField(field, HealthFields).SetValue(target, value);
    }

    private static HediffDef HealthDef(string name, bool tendable)
    {
        return new HediffDef { defName = name, label = name, tendable = tendable };
    }

    private static Hediff Plain(string name, float severity, BodyPartRecord part)
    {
        var hediff = (Hediff)FormatterServices.GetUninitializedObject(typeof(Hediff));
        hediff.def = HealthDef(name, false);
        SetCached(hediff, "severityInt", severity);
        typeof(Hediff).GetField("part", HealthFields).SetValue(hediff, part);
        return hediff;
    }

    // A hediff with an empty comp list, which the game treats as having no tend timer and no immunity.
    private static HediffWithComps Wound(bool tendable, float severity)
    {
        var hediff = (HediffWithComps)FormatterServices.GetUninitializedObject(typeof(HediffWithComps));
        hediff.def = HealthDef("RegressionWound", tendable);
        hediff.comps = new List<HediffComp>();
        SetCached(hediff, "severityInt", severity);
        return hediff;
    }

    private static BodyPartRecord Part(string label, string customLabel)
    {
        var def = (BodyPartDef)FormatterServices.GetUninitializedObject(typeof(BodyPartDef));
        def.label = label;
        var part = (BodyPartRecord)FormatterServices.GetUninitializedObject(typeof(BodyPartRecord));
        part.def = def;
        part.customLabel = customLabel;
        return part;
    }

    private static void EnsureCapacityDef()
    {
        if (DefDatabase<PawnCapacityDef>.GetNamedSilentFail(HealthCapacityName) != null)
        {
            return;
        }
        var def = (PawnCapacityDef)FormatterServices.GetUninitializedObject(typeof(PawnCapacityDef));
        def.defName = HealthCapacityName;
        def.label = "sight";
        DefDatabase<PawnCapacityDef>.Add(def);
    }

    // Marks the test capacity as already computed at this level, as the game leaves it after a first read.
    private static void CacheCapacity(PawnCapacitiesHandler capacities, float level)
    {
        object map = typeof(PawnCapacitiesHandler).GetField("cachedCapacityLevels", HealthFields).GetValue(capacities);
        PawnCapacityDef def = DefDatabase<PawnCapacityDef>.GetNamed(HealthCapacityName);
        object element = map.GetType().GetProperty("Item", new[] { typeof(PawnCapacityDef) }).GetValue(map, new object[] { def });
        Type elementType = element.GetType();
        elementType.GetField("value").SetValue(element, level);
        FieldInfo status = elementType.GetField("status");
        status.SetValue(element, Enum.Parse(status.FieldType, "Cached"));
    }
}
