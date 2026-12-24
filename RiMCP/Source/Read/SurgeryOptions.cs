using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RiMCP.Command;
using RiMCP.Util;
using Verse;

namespace RiMCP.Read
{
    // One line of the Health tab's Add bill menu: a recipe on one body part, or on the whole body.
    internal sealed class SurgeryOption
    {
        public RecipeDef Recipe;
        public BodyPartRecord Part;
        public string Label;
        // Why the line can't be added: the game's reason, or that it is booked from the item. Null when it can.
        public string Disabled;
    }

    // The operations the Health tab offers on a pawn now.
    // Why: docs/DESIGN.md#operations
    internal static class SurgeryOptions
    {
        private static readonly MethodInfo TabAllows = typeof(ITab_Pawn_Health).GetMethod("ShouldAllowOperations", BindingFlags.Instance | BindingFlags.NonPublic);

        // Null when the tab shows its Operations list for this pawn; the game gives no reason when it doesn't.
        public static string TabRefusal(Pawn pawn)
        {
            InspectTabBase tab = InspectTabManager.GetSharedInstance(typeof(ITab_Pawn_Health));
            bool allowed = Selection.With(pawn, () => (bool)Reflect.Call(TabAllows, tab));
            return allowed ? null : "The game offers no operations on " + pawn.LabelShortCap
                + " now. It does for colonists, slaves, colony animals and prisoners, for a guest who can't walk, and for a downed animal that isn't hostile.";
        }

        // HealthCardUtility.DrawMedOperationsTab builds the same list, inside its drawing code.
        public static List<SurgeryOption> For(Pawn pawn)
        {
            return pawn.def.AllRecipes.Where(recipe => recipe.AvailableNow).SelectMany(recipe => ForRecipe(pawn, recipe)).ToList();
        }

        private static IEnumerable<SurgeryOption> ForRecipe(Pawn pawn, RecipeDef recipe)
        {
            AcceptanceReport report = recipe.Worker.AvailableReport(pawn);
            if (!report.Accepted && report.Reason.NullOrEmpty())
            {
                return Enumerable.Empty<SurgeryOption>();
            }
            List<ThingDef> missing = Missing(recipe, pawn.MapHeld);
            if (missing.Any(HidesOperation) || (missing.Count > 0 && recipe.dontShowIfAnyIngredientMissing))
            {
                return Enumerable.Empty<SurgeryOption>();
            }
            string disabled = DisabledReason(BookedFromItem(recipe) ?? report.Reason, missing.Select(def => "MissingMedicalBillIngredient".Translate(def.label).ToString()));
            return Parts(pawn, recipe).Select(part => new SurgeryOption
            {
                Recipe = recipe,
                Part = part,
                Label = GameText.Clean(recipe.Worker.GetLabelWhenUsedOn(pawn, part).CapitalizeFirst()),
                Disabled = disabled
            });
        }

        // How to book an operation that set_operation doesn't take; null for any other.
        internal static string BookedFromItem(RecipeDef recipe)
        {
            bool fromItem = recipe.Worker is Recipe_ImplantXenogerm || recipe.Worker is Recipe_ImplantEmbryo;
            return fromItem ? "The game books this from the xenogerm or embryo itself: press its implant button (list_gizmos and use_gizmo with its id), then pick the patient with answer_dialog." : null;
        }

        public static List<ThingDef> Missing(RecipeDef recipe, Map map)
        {
            return recipe.PotentiallyMissingIngredients(null, map).ToList();
        }

        // The tab leaves out an operation whose implant or drug isn't on the map, instead of greying it out.
        private static bool HidesOperation(ThingDef missing)
        {
            return missing.isTechHediff || missing.IsDrug;
        }

        internal static string DisabledReason(string reported, IEnumerable<string> missing)
        {
            if (!string.IsNullOrEmpty(reported))
            {
                return reported;
            }
            string listed = string.Join(", ", missing.ToArray());
            return listed.Length == 0 ? null : listed;
        }

        private static IEnumerable<BodyPartRecord> Parts(Pawn pawn, RecipeDef recipe)
        {
            if (recipe.targetsBodyPart)
            {
                return recipe.Worker.GetPartsToApplyOn(pawn, recipe).Where(part => recipe.AvailableOnNow(pawn, part));
            }
            return pawn.health.hediffSet.HasHediff(recipe.addsHediff) ? Array.Empty<BodyPartRecord>() : new BodyPartRecord[] { null };
        }

        // Why an operation asked for by name isn't in the list.
        public static string WhyNotOffered(Pawn pawn, RecipeDef recipe)
        {
            if (!pawn.def.AllRecipes.Contains(recipe))
            {
                return "it is not an operation for this kind of body";
            }
            if (!recipe.AvailableNow)
            {
                return "the colony can't do it yet, for example because its research isn't finished";
            }
            List<ThingDef> hiding = Missing(recipe, pawn.MapHeld).Where(HidesOperation).ToList();
            return hiding.Count > 0
                ? "there is no " + string.Join(" or ", hiding.Select(def => def.label).ToArray()) + " on the map"
                : "it doesn't fit this patient's body, age or health now";
        }

        public static object PartRow(Pawn pawn, BodyPartRecord part)
        {
            return part == null ? null : Dto.Obj(
                Dto.Field("part", pawn.RaceProps.body.GetIndexOfPart(part)),
                Dto.Field("label", GameText.Clean(part.Label)));
        }
    }
}
