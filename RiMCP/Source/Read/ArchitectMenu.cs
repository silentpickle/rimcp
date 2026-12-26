using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Bridge;
using Verse;

namespace RiMCP.Read
{
    // The Architect menu: what each of its categories offers to build now, what each costs, and the orders on it.
    internal static class ArchitectMenu
    {
        // Everything a category's page shows, drop-downs opened. What research or the scenario still
        // locks is not on the page.
        public static IEnumerable<BuildableDef> Offered(string category)
        {
            if (Current.Game == null || Find.CurrentMap == null)
            {
                throw new BridgeException(HttpStatus.Conflict, "The Architect menu needs a loaded map.");
            }
            return Shown(Category(category)).OfType<Designator_Build>().Select(designator => designator.PlacingDef).Distinct();
        }

        // What a category's page shows besides things to build: orders, areas, zones and plans.
        public static IEnumerable<Designator> Orders(DesignationCategoryDef category)
        {
            return Shown(category).Where(designator => !(designator is Designator_Place));
        }

        private static IEnumerable<Designator> Shown(DesignationCategoryDef category)
        {
            return category.ResolvedAllowedDesignators.SelectMany(Opened).Where(designator => designator.Visible);
        }

        internal static DesignationCategoryDef Category(string name)
        {
            List<DesignationCategoryDef> categories = DefDatabase<DesignationCategoryDef>.AllDefsListForReading;
            DesignationCategoryDef found = categories.FirstOrDefault(category => Matches(category, name));
            if (found == null)
            {
                throw new BridgeException(HttpStatus.BadRequest, "Unknown architect category '" + name + "'. Choose from " +
                    string.Join(", ", categories.Where(category => category.Visible).Select(category => category.defName).ToArray()) + ".");
            }
            return found;
        }

        private static bool Matches(DesignationCategoryDef category, string name)
        {
            return string.Equals(category.defName, name.Trim(), StringComparison.OrdinalIgnoreCase)
                || string.Equals(category.label, name.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        private static IEnumerable<Designator> Opened(Designator designator)
        {
            Designator_Dropdown dropdown = designator as Designator_Dropdown;
            return dropdown == null ? new[] { designator } : dropdown.Elements.SelectMany(Opened);
        }

        public static Dictionary<string, object> Row(BuildableDef def)
        {
            Dictionary<string, object> row = Needs(def);
            row["defName"] = def.defName;
            row["label"] = ReadUtil.DefLabel(def);
            object[] variants = Command.FaithBuildings.Rows(def);
            if (variants != null)
            {
                row["variants"] = variants;
            }
            return row;
        }

        // Where one def sits in the menu, and what it costs.
        public static Dictionary<string, object> Placement(BuildableDef def)
        {
            Dictionary<string, object> dto = Needs(def);
            dto["architect"] = def.designationCategory.defName;
            return dto;
        }

        // Fixed materials, and how much of a material of choice.
        private static Dictionary<string, object> Needs(BuildableDef def)
        {
            return Dto.Obj(
                Dto.Field("cost", Cost(def.costList)),
                Dto.Field("material", def.MadeFromStuff ? Dto.Obj(
                    Dto.Field("count", def.costStuffCount),
                    Dto.Field("kinds", def.stuffCategories.Select(kind => kind.defName).ToArray())) : null),
                Dto.Field("skill", def.constructionSkillPrerequisite > 0 ? (object)def.constructionSkillPrerequisite : null));
        }

        internal static Dictionary<string, int> Cost(List<ThingDefCountClass> costs)
        {
            return costs == null || costs.Count == 0 ? null : costs.Where(cost => cost.thingDef != null).ToDictionary(cost => cost.thingDef.defName, cost => cost.count);
        }
    }
}
