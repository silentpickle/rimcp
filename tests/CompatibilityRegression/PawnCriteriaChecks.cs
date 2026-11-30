using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

// set_starting_pawns' reroll criteria (PawnCriteria.Unmet) on pawns built in the test: every criterion met, unmet,
// and on each edge of its limit, with trackers missing. Each case compares the whole list of unmet criteria, joined
// with " | ", with what the code returned when the pin was written. Unmet is only reached in new-game setup, which the
// replay save cannot be in, so these checks are its only pin.
//
// Not reachable here: a pawn that has a wanted or excluded trait. TraitSet.HasTrait asks the matching trait whether
// it is suppressed, which reads ModsConfig, and that fails under Mono for the rest of the run. Only traits the pawn
// lacks (and a pawn without a story) are pinned.
internal static partial class Program
{
    private const string CriteriaType = "RiMCP.Command.PawnCriteria";
    private const BindingFlags CriteriaFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const long CriteriaTicksPerYear = 3600000L;
    private const int CriteriaMinSkill = 5;
    private const int CriteriaAge = 30;

    private static readonly Dictionary<string, string> CriteriaGolden = new Dictionary<string, string>
    {
        { "skills", "RegressionSkillBelowMin 5+ (has 4) | RegressionSkillPassionBelow 5+ with a major passion (has 5, minor) | RegressionSkillBothShort 5+ with a minor passion (has 4) | RegressionSkillDisabled 0+ (has none)" },
        { "skillsNoTracker", "RegressionSkillZero 0+ (has none) | RegressionSkillPassion 0+ with a minor passion (has none)" },
        { "nothingAsked", "" },
        { "traitsLacked", "trait RegressionWanted | trait RegressionAlsoWanted" },
        { "traitsNoStory", "trait RegressionWanted | trait RegressionAlsoWanted" },
        { "work", "can do RegressionMining" },
        { "xenoNoGenes", "xenotype RegressionWantedXeno (is none)" },
        { "xenoCustom", "xenotype RegressionWantedXeno or RegressionAlsoXeno (is Regression custom)" },
        { "xenoWanted", "" },
        { "xenoOther", "xenotype RegressionWantedXeno or RegressionAlsoXeno (is RegressionOtherXeno)" },
        { "xenoEmptyName", "" },
        { "ageAtMin", "" },
        { "ageBelowMin", "age 30+ (is 29)" },
        { "ageAtMax", "" },
        { "ageAboveMax", "age up to 30 (is 31)" },
        { "ageBothLimits", "age 31+ (is 30) | age up to 29 (is 30)" },
        { "ageNoTracker", "age 1+ (is 0)" },
    };

    private static void RegisterPawnCriteriaChecks()
    {
        Test("X9_criteria_skills", CheckCriteriaSkills);
        Test("X9_criteria_traits", CheckCriteriaTraits);
        Test("X9_criteria_work", CheckCriteriaWork);
        Test("X9_criteria_xenotypes", CheckCriteriaXenotypes);
        Test("X9_criteria_ages", CheckCriteriaAges);
    }

    // Levels on and either side of the minimum, passions below, at and above the one asked for, a skill the pawn can
    // never learn, and a pawn without a skill tracker.
    private static void CheckCriteriaSkills()
    {
        Pawn pawn = CriteriaPawn();
        object criteria = NewCriteria();
        var records = new List<SkillRecord>();
        AddSkillCase(criteria, records, "AtMin", CriteriaMinSkill, CriteriaMinSkill, Passion.None, Passion.None, false);
        AddSkillCase(criteria, records, "BelowMin", CriteriaMinSkill - 1, CriteriaMinSkill, Passion.None, Passion.None, false);
        AddSkillCase(criteria, records, "AboveMin", CriteriaMinSkill + 1, CriteriaMinSkill, Passion.Minor, Passion.None, false);
        AddSkillCase(criteria, records, "PassionBelow", CriteriaMinSkill, CriteriaMinSkill, Passion.Minor, Passion.Major, false);
        AddSkillCase(criteria, records, "PassionAt", CriteriaMinSkill, CriteriaMinSkill, Passion.Minor, Passion.Minor, false);
        AddSkillCase(criteria, records, "PassionAbove", CriteriaMinSkill, CriteriaMinSkill, Passion.Major, Passion.Minor, false);
        AddSkillCase(criteria, records, "BothShort", CriteriaMinSkill - 1, CriteriaMinSkill, Passion.None, Passion.Minor, false);
        AddSkillCase(criteria, records, "Disabled", CriteriaMinSkill, 0, Passion.Major, Passion.None, true);
        var tracker = (Pawn_SkillTracker)FormatterServices.GetUninitializedObject(typeof(Pawn_SkillTracker));
        tracker.skills = records;
        pawn.skills = tracker;

        object noTracker = NewCriteria();
        AddSkillNeed(noTracker, CriteriaDef<SkillDef>("RegressionSkillZero"), 0, Passion.None);
        AddSkillNeed(noTracker, CriteriaDef<SkillDef>("RegressionSkillPassion"), 0, Passion.Minor);

        var actual = new Dictionary<string, string>
        {
            { "skills", Unmet(criteria, pawn) },
            { "skillsNoTracker", Unmet(noTracker, CriteriaPawn()) },
            { "nothingAsked", Unmet(NewCriteria(), CriteriaPawn()) },
        };
        CompareGolden("criteria skills", CriteriaSubset(actual), actual);
    }

    // Wanted traits the pawn lacks, excluded traits it lacks too, with and without a story.
    private static void CheckCriteriaTraits()
    {
        object criteria = NewCriteria();
        CriteriaList(criteria, "Traits").Add(CriteriaDef<TraitDef>("RegressionWanted"));
        CriteriaList(criteria, "Traits").Add(CriteriaDef<TraitDef>("RegressionAlsoWanted"));
        CriteriaList(criteria, "ExcludeTraits").Add(CriteriaDef<TraitDef>("RegressionExcluded"));
        Pawn withStory = CriteriaPawn();
        var traits = (TraitSet)FormatterServices.GetUninitializedObject(typeof(TraitSet));
        traits.allTraits = new List<Trait> { new Trait(CriteriaDef<TraitDef>("RegressionOther")) };
        var story = (Pawn_StoryTracker)FormatterServices.GetUninitializedObject(typeof(Pawn_StoryTracker));
        story.traits = traits;
        withStory.story = story;
        var actual = new Dictionary<string, string>
        {
            { "traitsLacked", Unmet(criteria, withStory) },
            { "traitsNoStory", Unmet(criteria, CriteriaPawn()) },
        };
        CompareGolden("criteria traits", CriteriaSubset(actual), actual);
    }

    // A work type the pawn can never do, and one it can.
    private static void CheckCriteriaWork()
    {
        WorkTypeDef mining = CriteriaDef<WorkTypeDef>("RegressionMining");
        WorkTypeDef cooking = CriteriaDef<WorkTypeDef>("RegressionCooking");
        object criteria = NewCriteria();
        CriteriaList(criteria, "CanDo").Add(cooking);
        CriteriaList(criteria, "CanDo").Add(mining);
        Pawn pawn = CriteriaPawn();
        typeof(Pawn).GetField("cachedDisabledWorkTypes", CriteriaFields).SetValue(pawn, new List<WorkTypeDef> { mining });
        var actual = new Dictionary<string, string> { { "work", Unmet(criteria, pawn) } };
        CompareGolden("criteria work", CriteriaSubset(actual), actual);
    }

    // A pawn without genes, a custom xenotype based on a wanted one, a wanted xenotype, another one, and no xenotype
    // asked for on a pawn without genes.
    private static void CheckCriteriaXenotypes()
    {
        XenotypeDef wanted = CriteriaDef<XenotypeDef>("RegressionWantedXeno");
        XenotypeDef alsoWanted = CriteriaDef<XenotypeDef>("RegressionAlsoXeno");
        XenotypeDef other = CriteriaDef<XenotypeDef>("RegressionOtherXeno");
        object criteria = NewCriteria();
        CriteriaList(criteria, "Xenotypes").Add(wanted);
        CriteriaList(criteria, "Xenotypes").Add(alsoWanted);
        object single = NewCriteria();
        CriteriaList(single, "Xenotypes").Add(wanted);
        var actual = new Dictionary<string, string>
        {
            { "xenoNoGenes", Unmet(single, CriteriaPawn()) },
            { "xenoCustom", Unmet(criteria, XenoPawn(wanted, "Regression custom")) },
            { "xenoWanted", Unmet(criteria, XenoPawn(alsoWanted, null)) },
            { "xenoOther", Unmet(criteria, XenoPawn(other, null)) },
            { "xenoEmptyName", Unmet(single, XenoPawn(wanted, "")) },
        };
        CompareGolden("criteria xenotypes", CriteriaSubset(actual), actual);
    }

    // Ages on and either side of each limit, both limits at once, and a pawn without an age tracker (age 0).
    private static void CheckCriteriaAges()
    {
        var actual = new Dictionary<string, string>
        {
            { "ageAtMin", Unmet(AgeCriteria(CriteriaAge, null), AgedPawn(CriteriaAge)) },
            { "ageBelowMin", Unmet(AgeCriteria(CriteriaAge, null), AgedPawn(CriteriaAge - 1)) },
            { "ageAtMax", Unmet(AgeCriteria(null, CriteriaAge), AgedPawn(CriteriaAge)) },
            { "ageAboveMax", Unmet(AgeCriteria(null, CriteriaAge), AgedPawn(CriteriaAge + 1)) },
            { "ageBothLimits", Unmet(AgeCriteria(CriteriaAge + 1, CriteriaAge - 1), AgedPawn(CriteriaAge)) },
            { "ageNoTracker", Unmet(AgeCriteria(1, CriteriaAge), CriteriaPawn()) },
        };
        CompareGolden("criteria ages", CriteriaSubset(actual), actual);
    }

    // Helpers ---------------------------------------------------------------------------------------------------------

    private static Dictionary<string, string> CriteriaSubset(Dictionary<string, string> actual)
    {
        var golden = new Dictionary<string, string>();
        foreach (string key in actual.Keys)
        {
            if (CriteriaGolden.TryGetValue(key, out string expected))
            {
                golden[key] = expected;
            }
        }
        return golden;
    }

    private static string Unmet(object criteria, Pawn pawn)
    {
        var unmet = (List<string>)criteria.GetType().GetMethod("Unmet").Invoke(criteria, new object[] { pawn });
        return string.Join(" | ", unmet.ToArray());
    }

    private static object NewCriteria()
    {
        return Activator.CreateInstance(mod.GetType(CriteriaType, true), true);
    }

    private static IList CriteriaList(object criteria, string field)
    {
        return (IList)criteria.GetType().GetField(field).GetValue(criteria);
    }

    private static void AddSkillNeed(object criteria, SkillDef skill, int min, Passion passion)
    {
        object need = Activator.CreateInstance(mod.GetType(CriteriaType + "+SkillNeed", true), true);
        Type type = need.GetType();
        type.GetField("Skill").SetValue(need, skill);
        type.GetField("Min").SetValue(need, min);
        type.GetField("Passion").SetValue(need, passion);
        CriteriaList(criteria, "Skills").Add(need);
    }

    // One skill the criteria ask for at min with a passion, and the pawn's record of it.
    private static void AddSkillCase(object criteria, List<SkillRecord> records, string name, int level, int min, Passion has, Passion wants, bool disabled)
    {
        SkillDef def = CriteriaDef<SkillDef>("RegressionSkill" + name);
        AddSkillNeed(criteria, def, min, wants);
        var record = (SkillRecord)FormatterServices.GetUninitializedObject(typeof(SkillRecord));
        record.def = def;
        record.levelInt = level;
        record.passion = has;
        FieldInfo cached = typeof(SkillRecord).GetField("cachedTotallyDisabled", CriteriaFields);
        cached.SetValue(record, Enum.Parse(cached.FieldType, disabled ? "True" : "False"));
        FieldInfo permanent = typeof(SkillRecord).GetField("cachedPermanentlyDisabled", CriteriaFields);
        permanent.SetValue(record, Enum.Parse(permanent.FieldType, "False"));
        typeof(SkillRecord).GetField("aptitudeCached", CriteriaFields).SetValue(record, (int?)0);
        records.Add(record);
    }

    private static T CriteriaDef<T>(string name) where T : Def
    {
        var def = (T)FormatterServices.GetUninitializedObject(typeof(T));
        def.defName = name;
        return def;
    }

    // An unspawned pawn with no trackers and nothing disabled, so each check reads only what its case sets.
    private static Pawn CriteriaPawn()
    {
        var pawn = (Pawn)FormatterServices.GetUninitializedObject(typeof(Pawn));
        typeof(Pawn).GetField("cachedDisabledWorkTypes", CriteriaFields).SetValue(pawn, new List<WorkTypeDef>());
        return pawn;
    }

    private static Pawn XenoPawn(XenotypeDef xenotype, string customName)
    {
        Pawn pawn = CriteriaPawn();
        var genes = (Pawn_GeneTracker)FormatterServices.GetUninitializedObject(typeof(Pawn_GeneTracker));
        typeof(Pawn_GeneTracker).GetField("xenotype", CriteriaFields).SetValue(genes, xenotype);
        genes.xenotypeName = customName;
        pawn.genes = genes;
        return pawn;
    }

    private static Pawn AgedPawn(int years)
    {
        Pawn pawn = CriteriaPawn();
        var age = (Pawn_AgeTracker)FormatterServices.GetUninitializedObject(typeof(Pawn_AgeTracker));
        typeof(Pawn_AgeTracker).GetField("ageBiologicalTicksInt", CriteriaFields).SetValue(age, years * CriteriaTicksPerYear);
        pawn.ageTracker = age;
        return pawn;
    }

    private static object AgeCriteria(int? min, int? max)
    {
        object criteria = NewCriteria();
        criteria.GetType().GetField("MinAge").SetValue(criteria, min);
        criteria.GetType().GetField("MaxAge").SetValue(criteria, max);
        return criteria;
    }
}
