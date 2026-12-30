using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

// What a storage accepts, and editing it.
internal static partial class Program
{
    private static void RegisterStorageChecks()
    {
        Test("storage accepts lists the top-level categories it takes fully, partly, or not at all", CheckStorageAccepts);
        Test("storage accepts names the building's own refusals and the ranges it takes", CheckStorageLimits);
    }

    private static void RegisterStorageEditChecks()
    {
        Test("storage edits keep special filters and report any change to the accepted items", CheckStorageEdits);
        Test("storage entries change a special filter only when named, and say which still refuse what they allow", CheckSpecialFilterEntries);
    }

    private static void CheckStorageLimits()
    {
        ThingCategoryDef root = Category("RegressionLimitRoot");
        ThingCategoryDef corpses = Category("RegressionCorpses"), rocks = Category("RegressionRocks");
        root.childCategories.AddRange(new[] { corpses, rocks });
        ThingDef corpse = PlainDef("RegressionCorpse"), rock = PlainDef("RegressionRock");
        corpse.thingCategories = new List<ThingCategoryDef> { corpses };
        rock.thingCategories = new List<ThingCategoryDef> { rocks };
        corpses.childThingDefs.Add(corpse);
        rocks.childThingDefs.Add(rock);
        Func<string, ThingCategoryDef, Type, SpecialThingFilterDef> special = (name, parent, worker) =>
        {
            SpecialThingFilterDef def = (SpecialThingFilterDef)FormatterServices.GetUninitializedObject(typeof(SpecialThingFilterDef));
            def.defName = name;
            def.parentCategory = parent;
            def.configurable = true;
            def.workerClass = worker;
            DefDatabase<SpecialThingFilterDef>.Add(def);
            return def;
        };
        // Large corpses are some corpses; every rock is a cracked rock.
        SpecialThingFilterDef large = special("RegressionLargeCorpses", corpses, typeof(RegressionMatchAll));
        SpecialThingFilterDef cracked = special("RegressionCrackedRocks", rocks, typeof(RegressionAlwaysMatches));
        SpecialThingFilterDef unheld = special("RegressionUnheld", Category("RegressionElsewhere"), typeof(RegressionMatchAll));

        // A shelf-like building: it holds both, refuses large corpses and the unheld filter, and
        // only takes Normal quality or better. Its settings allow both but turn cracked rocks off.
        ThingFilter limit = new ThingFilter();
        limit.SetAllow(corpse, true);
        limit.SetAllow(rock, true);
        limit.SetAllow(large, false);
        limit.SetAllow(unheld, false);
        limit.AllowedQualityLevels = new QualityRange(QualityCategory.Normal, QualityCategory.Legendary);
        ThingFilter filter = new ThingFilter();
        filter.SetAllow(corpse, true);
        filter.SetAllow(rock, true);
        filter.SetAllow(cracked, false);
        filter.AllowedHitPointsPercents = new FloatRange(0.5f, 1f);
        filter.AllowedQualityLevels = new QualityRange(QualityCategory.Awful, QualityCategory.Excellent);

        MethodInfo accepts = mod.GetType("RiMCP.Read.StorageSummary", true).GetMethod("Accepts", Static, null, new[] { typeof(ThingFilter), typeof(ThingFilter), typeof(ThingCategoryDef) }, null);
        var dto = (Dictionary<string, object>)accepts.Invoke(null, new object[] { filter, limit, root });
        Check(!dto.ContainsKey("all") && ((string[])dto["some"]).SequenceEqual(new[] { "RegressionCorpses" }) && ((string[])dto["none"]).SequenceEqual(new[] { "RegressionRocks" }),
            "a special filter that is off makes its category partly accepted, or not at all when it refuses every kind in it");
        Check(dto["fixedSpecialFiltersOff"] is string[] fixedOff && fixedOff.SequenceEqual(new[] { "RegressionLargeCorpses" }),
            "the building's refusal must be named, but not one that cannot apply to anything it holds");
        Check(dto["specialFiltersOff"] is string[] ownOff && ownOff.SequenceEqual(new[] { "RegressionCrackedRocks" }), "the storage's own refusal must be named");
        var hitPoints = (Dictionary<string, object>)dto["hitPoints"];
        Check(Convert.ToDouble(hitPoints["min"]) == 0.5 && Convert.ToDouble(hitPoints["max"]) == 1.0, "a narrowed hit point range must be shown");
        var quality = (Dictionary<string, object>)dto["quality"];
        Check((string)quality["min"] == "Normal" && (string)quality["max"] == "Excellent", "quality is where the settings and the building overlap");
    }

    private static void CheckStorageAccepts()
    {
        Func<string, ThingDef> def = name =>
        {
            ThingDef thing = (ThingDef)FormatterServices.GetUninitializedObject(typeof(ThingDef));
            thing.defName = name;
            thing.virtualDefs = new List<ThingDef>();
            return thing;
        };
        ThingDef a1 = def("RegressionA1"), a2 = def("RegressionA2"), b1 = def("RegressionB1"), b2 = def("RegressionB2"), c1 = def("RegressionC1"), d1 = def("RegressionD1");
        ThingCategoryDef a = Category("RegressionA", a1);
        // A subcategory counts toward its top-level category, and a def listed twice counts once.
        a.childCategories.Add(Category("RegressionASub", a2, a1));
        ThingCategoryDef root = Category("RegressionRoot");
        root.childCategories.AddRange(new[] { a, Category("RegressionB", b1, b2), Category("RegressionC", c1), Category("RegressionD", d1) });
        // The storage can hold everything but C; it allows all of A, half of B, none of D.
        ThingFilter limit = new ThingFilter();
        foreach (ThingDef holdable in new[] { a1, a2, b1, b2, d1 }) limit.SetAllow(holdable, true);
        ThingFilter filter = new ThingFilter();
        foreach (ThingDef allowed in new[] { a1, a2, b1, c1 }) filter.SetAllow(allowed, true);

        MethodInfo accepts = mod.GetType("RiMCP.Read.StorageSummary", true).GetMethod("Accepts", Static, null, new[] { typeof(ThingFilter), typeof(ThingFilter), typeof(ThingCategoryDef) }, null);
        Func<ThingFilter, string> summary = bound =>
        {
            var dto = (Dictionary<string, object>)accepts.Invoke(null, new object[] { filter, bound, root });
            return string.Join(" ", new[] { "all", "some", "none" }.Where(dto.ContainsKey).Select(key => key + "=" + string.Join(",", (string[])dto[key])).ToArray());
        };
        string limited = summary(limit);
        Check(limited == "all=RegressionA some=RegressionB none=RegressionD", "categories the storage cannot hold must be left out: " + limited);
        string unlimited = summary(null);
        Check(unlimited == "all=RegressionA,RegressionC some=RegressionB none=RegressionD", "without a limit every category counts: " + unlimited);
    }

    private static void CheckStorageEdits()
    {
        SpecialThingFilterDef rotten = (SpecialThingFilterDef)FormatterServices.GetUninitializedObject(typeof(SpecialThingFilterDef));
        rotten.defName = "RegressionAllowRotten";
        rotten.configurable = true;
        DefDatabase<SpecialThingFilterDef>.Add(rotten);
        ThingDef steel = PlainDef("RegressionSteel"), wood = PlainDef("RegressionWood");
        ThingFilter filter = new ThingFilter();
        filter.SetAllow(steel, true);
        filter.SetAllow(rotten, false);
        MethodInfo change = mod.GetType("RiMCP.Command.ZoneCommandService", true).GetMethod("ChangeItemsOnly", Static);
        Func<Action<ThingFilter>, bool> edit = action => (bool)change.Invoke(null, new object[] { filter, action });

        Check(edit(f => f.SetDisallowAll()) && !filter.Allows(steel), "disallowing everything changes the accepted items");
        Check(!filter.Allows(rotten), "the player's special filter must survive disallowAll, which the game's setter resets");
        Check(!edit(f => f.SetDisallowAll()), "nothing changed must report nothing changed");
        filter.SetAllow(steel, true);
        Check(edit(f => { f.SetAllow(steel, false); f.SetAllow(wood, true); }), "a different set of items with the same count is a change");
        Check(!filter.Allows(rotten), "special filters stay as they were after any edit");
    }

    private static void CheckSpecialFilterEntries()
    {
        ThingCategoryDef weapons = Category("RegressionEntryWeapons");
        DefDatabase<ThingCategoryDef>.Add(weapons);
        ThingDef knife = PlainDef("RegressionEntryKnife");
        knife.thingCategories = new List<ThingCategoryDef> { weapons };
        weapons.childThingDefs.Add(knife);
        DefDatabase<ThingDef>.Add(knife);
        Func<string, bool, SpecialThingFilterDef> special = (name, configurable) =>
        {
            SpecialThingFilterDef def = (SpecialThingFilterDef)FormatterServices.GetUninitializedObject(typeof(SpecialThingFilterDef));
            def.defName = name;
            def.parentCategory = weapons;
            def.configurable = configurable;
            def.workerClass = typeof(RegressionMatchAll);
            DefDatabase<SpecialThingFilterDef>.Add(def);
            return def;
        };
        SpecialThingFilterDef smeltable = special("RegressionEntrySmeltable", true);
        SpecialThingFilterDef biocoded = special("RegressionEntryBiocoded", true);
        SpecialThingFilterDef fixedByGame = special("RegressionEntryGameOnly", false);
        // The player unticked the category, which also turned its special filters off; the
        // building refuses biocoded weapons whatever its settings.
        ThingFilter filter = new ThingFilter();
        filter.SetAllow(smeltable, false);
        filter.SetAllow(biocoded, false);
        ThingFilter limit = new ThingFilter();
        limit.SetAllow(knife, true);
        limit.SetAllow(biocoded, false);

        MethodInfo apply = mod.GetType("RiMCP.Command.ZoneCommandService", true).GetMethod("ApplyEntry", Static);
        List<object> entries = new List<object>();
        Func<string, bool, Dictionary<string, object>> entry = (name, allow) =>
        {
            apply.Invoke(null, new object[] { filter, limit, name, allow, entries });
            return (Dictionary<string, object>)entries.Last();
        };
        Func<Dictionary<string, object>, string, string> names = (dto, key) => dto.ContainsKey(key) ? string.Join(",", (string[])dto[key]) : "";

        Dictionary<string, object> knifeEntry = entry("RegressionEntryKnife", true);
        Check((string)knifeEntry["outcome"] == "applied" && filter.Allows(knife), "allowing a thing applies");
        Check(!filter.Allows(smeltable) && names(knifeEntry, "specialFiltersOff") == "RegressionEntrySmeltable"
            && names(knifeEntry, "fixedSpecialFiltersOff") == "RegressionEntryBiocoded",
            "special filters stay off, and the entry says which still refuse it: those it can allow by name, and the building's");
        Dictionary<string, object> smeltableEntry = entry("RegressionEntrySmeltable", true);
        Check((string)smeltableEntry["kind"] == "specialFilter" && (string)smeltableEntry["outcome"] == "applied" && filter.Allows(smeltable), "a named special filter changes");
        Check((string)entry("RegressionEntryBiocoded", true)["outcome"] == "rejected" && !filter.Allows(biocoded), "a special filter the building refuses cannot be allowed");
        Check((string)entry("RegressionEntryGameOnly", false)["outcome"] == "rejected" && filter.Allows(fixedByGame), "a special filter the game sets cannot be changed");
        Dictionary<string, object> again = entry("RegressionEntryKnife", true);
        Check((string)again["outcome"] == "alreadySatisfied" && names(again, "specialFiltersOff") == "" && names(again, "fixedSpecialFiltersOff") == "RegressionEntryBiocoded",
            "only what still refuses it is listed");
        Check((string)entry("RegressionEntrySmeltable", true)["outcome"] == "alreadySatisfied", "an allowed special filter is already satisfied");
    }
}

// A special filter that matches every thing, for storage tests.
public sealed class RegressionMatchAll : SpecialThingFilterWorker
{
    public override bool Matches(Thing t)
    {
        return true;
    }
}

// A special filter that refuses every thing of every kind it covers.
public sealed class RegressionAlwaysMatches : SpecialThingFilterWorker
{
    public override bool Matches(Thing t)
    {
        return true;
    }

    public override bool AlwaysMatches(ThingDef def)
    {
        return true;
    }
}
