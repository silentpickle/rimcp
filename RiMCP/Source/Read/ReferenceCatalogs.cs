using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RiMCP.Read
{
    // The people side of the reference export: trait degrees, work types and xenotypes as loaded, mods
    // included.
    internal static class ReferenceCatalogs
    {
        public static object[] Traits()
        {
            return Sorted<TraitDef>().Select(Trait).ToArray();
        }

        public static object[] WorkTypes()
        {
            return Sorted<WorkTypeDef>().OrderByDescending(work => work.naturalPriority).Select(WorkType).ToArray();
        }

        // None without Biotech, as the game has no xenotypes then.
        public static object[] Xenotypes()
        {
            return ModsConfig.BiotechActive ? Sorted<XenotypeDef>().Select(Xenotype).ToArray() : Array.Empty<object>();
        }

        private static IEnumerable<T> Sorted<T>() where T : Def
        {
            return DefDatabase<T>.AllDefs.OrderBy(def => def.defName, StringComparer.Ordinal);
        }

        internal static object Trait(TraitDef trait)
        {
            return Dto.Obj(
                Dto.Field("defName", trait.defName),
                Dto.Field("packageId", trait.modContentPack?.PackageId),
                Dto.Field("degrees", trait.degreeDatas.OrderBy(degree => degree.degree).Select(Degree).ToArray()),
                Dto.Field("conflicts", Names(trait.conflictingTraits)),
                Dto.Field("exclusionTags", trait.exclusionTags),
                Dto.Field("disabledWorkTags", trait.disabledWorkTags.ToString()),
                Dto.Field("disabledWorkTypes", Names(trait.disabledWorkTypes)),
                Dto.Field("requiredWorkTags", trait.requiredWorkTags.ToString()),
                Dto.Field("forcedPassions", Names(trait.forcedPassions)),
                Dto.Field("conflictingPassions", Names(trait.conflictingPassions)));
        }

        private static object Degree(TraitDegreeData degree)
        {
            return Dto.Obj(
                Dto.Field("degree", degree.degree),
                Dto.Field("label", degree.label),
                Dto.Field("description", degree.description),
                Dto.Field("commonality", degree.commonality),
                Dto.Field("statOffsets", Stats(degree.statOffsets)),
                Dto.Field("statFactors", Stats(degree.statFactors)),
                Dto.Field("skillGains", degree.skillGains?.Select(gain => Dto.Obj(
                    Dto.Field("skill", gain.skill.defName),
                    Dto.Field("amount", gain.amount))).ToArray()));
        }

        private static object WorkType(WorkTypeDef work)
        {
            return Dto.Obj(
                Dto.Field("defName", work.defName),
                Dto.Field("label", work.labelShort),
                Dto.Field("naturalPriority", work.naturalPriority),
                Dto.Field("skills", Names(work.relevantSkills)),
                Dto.Field("workTags", work.workTags.ToString()),
                Dto.Field("jobs", Names(work.workGiversByPriority)));
        }

        private static object Xenotype(XenotypeDef xenotype)
        {
            return Dto.Obj(
                Dto.Field("defName", xenotype.defName),
                Dto.Field("label", ReadUtil.DefLabel(xenotype)),
                Dto.Field("description", xenotype.descriptionShort ?? xenotype.description),
                Dto.Field("inheritable", xenotype.inheritable),
                Dto.Field("archite", xenotype.Archite),
                Dto.Field("genes", Names(xenotype.AllGenes)));
        }

        private static Dictionary<string, object>[] Stats(List<StatModifier> modifiers)
        {
            return modifiers?.Select(modifier => Dto.Obj(
                Dto.Field("stat", modifier.stat.defName),
                Dto.Field("value", modifier.value))).ToArray();
        }

        private static string[] Names<T>(List<T> defs) where T : Def
        {
            return defs == null ? Array.Empty<string>() : defs.Select(def => def.defName).ToArray();
        }
    }
}
