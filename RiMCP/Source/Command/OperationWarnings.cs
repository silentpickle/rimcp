using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RiMCP.Read;
using RiMCP.Util;
using Verse;

namespace RiMCP.Command
{
    internal sealed class OperationWarning
    {
        public readonly string Kind;
        public readonly string Text;
        // It hurts relations or can't be undone, so booking it takes accept: true.
        public readonly bool NeedsAccept;

        public OperationWarning(string kind, string text, bool needsAccept = false)
        {
            Kind = kind;
            Text = GameText.Clean(text);
            NeedsAccept = needsAccept;
        }

        public object Row()
        {
            return Dto.Obj(
                Dto.Field("kind", Kind),
                Dto.Field("text", Text),
                Dto.Field("needsAccept", NeedsAccept ? (object)true : null));
        }
    }

    // What the game asks or warns about when an operation is booked, plus what it leaves unsaid and can't be undone.
    // Why: docs/DESIGN.md#operations
    internal static class OperationWarnings
    {
        public const string NoSkill = "noSkilledDoctor";

        private const float MissingPartSeverity = 1f;

        private static readonly MethodInfo CareAllowsRecipe = typeof(HealthCardUtility).GetMethod("CanDoRecipeWithMedicineRestriction", BindingFlags.Static | BindingFlags.NonPublic);

        private static readonly Func<Pawn, RecipeDef, BodyPartRecord, OperationWarning>[] Checks =
        {
            GameAsks, AngersFaction, Kills, LosesPart, LastingChange, IdeologyObjects, NoSkilledDoctor, NoBed, CareBarsMedicine, CannotComplete
        };

        public static List<OperationWarning> For(Pawn pawn, RecipeDef recipe, BodyPartRecord part)
        {
            return Checks.Select(check => check(pawn, recipe, part)).Where(warning => warning != null).ToList();
        }

        // Null when the booking may go ahead.
        internal static string AcceptRefusal(IEnumerable<OperationWarning> warnings, bool accepted)
        {
            string[] serious = warnings.Where(warning => warning.NeedsAccept).Select(warning => warning.Text).ToArray();
            return accepted || serious.Length == 0 ? null : "Nothing was booked. Pass accept: true to go ahead: " + string.Join(" ", serious);
        }

        // The Yes/No question the tab asks before it books, in the tab's order.
        private static OperationWarning GameAsks(Pawn pawn, RecipeDef recipe, BodyPartRecord part)
        {
            HediffDef hediff = recipe.addsHediff ?? recipe.changesHediffLevel;
            string question = hediff == null ? null : CompRoyalImplant.CheckForViolations(pawn, hediff, recipe.hediffLevelOffset).ToString();
            if (question.NullOrEmpty())
            {
                question = recipe.Worker.GetConfirmation(pawn).ToString();
            }
            return question.NullOrEmpty() ? null : new OperationWarning("gameAsks", question, true);
        }

        private static OperationWarning AngersFaction(Pawn pawn, RecipeDef recipe, BodyPartRecord part)
        {
            Faction faction = pawn.Faction;
            if (faction == null || faction.Hidden || faction.HostileTo(Faction.OfPlayer) || !recipe.Worker.IsViolationOnPawn(pawn, part, Faction.OfPlayer))
            {
                return null;
            }
            return new OperationWarning("angersFaction", "MessageMedicalOperationWillAngerFaction".Translate(pawn.HomeFaction), true);
        }

        private static OperationWarning Kills(Pawn pawn, RecipeDef recipe, BodyPartRecord part)
        {
            bool kills = recipe.Worker is Recipe_ExecuteByCut
                || (recipe.Worker is Recipe_RemoveBodyPart && part != null && DiesWithout(pawn, part));
            return kills ? new OperationWarning("kills", "This operation kills " + pawn.LabelShortCap + ".", true) : null;
        }

        internal static bool DiesWithout(Pawn pawn, BodyPartRecord part)
        {
            return pawn.health.WouldDieAfterAddingHediff(HediffDefOf.MissingBodyPart, part, MissingPartSeverity);
        }

        private static OperationWarning LosesPart(Pawn pawn, RecipeDef recipe, BodyPartRecord part)
        {
            if (part == null || pawn.health.hediffSet.HasDirectlyAddedPartFor(part) || pawn.health.hediffSet.PartIsMissing(part))
            {
                return null;
            }
            bool replacesHealthy = recipe.Worker is Recipe_InstallArtificialBodyPart && !pawn.health.hediffSet.hediffs.Any(hediff => hediff.Part == part && IsLastingHarm(hediff));
            return replacesHealthy || recipe.Worker is Recipe_RemoveBodyPart
                ? new OperationWarning("losesPart", pawn.LabelShortCap + " loses the natural " + part.Label + " for good.", true)
                : null;
        }

        // Recipe_RemoveBodyPart.GetPartsToApplyOn's test for a part worth taking off: a wound that heals is no reason to replace it.
        private static bool IsLastingHarm(Hediff hediff)
        {
            return hediff.Visible && hediff.def.isBad && (!(hediff is Hediff_Injury) || hediff.IsPermanent());
        }

        // A change of the whole body that no operation takes back and that doesn't pass.
        private static OperationWarning LastingChange(Pawn pawn, RecipeDef recipe, BodyPartRecord part)
        {
            bool lasting = recipe.Worker is Recipe_TerminatePregnancy || recipe.Worker is Recipe_GhoulInfusion || AddsLastingHediff(recipe);
            return lasting ? new OperationWarning("cannotBeUndone", recipe.LabelCap + " can't be undone.", true) : null;
        }

        private static bool AddsLastingHediff(RecipeDef recipe)
        {
            HediffDef added = recipe.Worker is Recipe_AddHediff ? recipe.addsHediff : null;
            return added != null && !added.HasComp(typeof(HediffComp_Disappears))
                && !DefDatabase<RecipeDef>.AllDefsListForReading.Any(other => other.removesHediff == added);
        }

        private static OperationWarning IdeologyObjects(Pawn pawn, RecipeDef recipe, BodyPartRecord part)
        {
            string[] objections = OperationObjections.For(pawn, recipe, part);
            return objections.Length == 0 ? null : new OperationWarning("ideologyObjects", "Colonists' beliefs object: " + string.Join("; ", objections) + ".");
        }

        // The game opens a window with this text, which would stop the clock.
        private static OperationWarning NoSkilledDoctor(Pawn pawn, RecipeDef recipe, BodyPartRecord part)
        {
            bool anyone = pawn.MapHeld.mapPawns.PawnsInFaction(Faction.OfPlayer)
                .Any(each => (each.IsFreeColonist || each.IsColonyMechPlayerControlled) && recipe.PawnSatisfiesSkillRequirements(each));
            return anyone ? null : new OperationWarning(NoSkill, "RecipeRequiresSkills".Translate(recipe.LabelCap) + " " + recipe.MinSkillString.Trim());
        }

        private static OperationWarning NoBed(Pawn pawn, RecipeDef recipe, BodyPartRecord part)
        {
            return BedProblem(pawn);
        }

        // Null when the patient is in a bed, or has one to go to.
        public static OperationWarning BedProblem(Pawn pawn)
        {
            if (pawn.InBed() || !pawn.RaceProps.IsFlesh)
            {
                return null;
            }
            bool person = pawn.RaceProps.Humanlike;
            bool any = pawn.MapHeld.listerBuildings.allBuildingsColonist.OfType<Building_Bed>()
                .Any(bed => RestUtility.CanUseBedEver(pawn, bed.def) && (bed.Medical || !person));
            return any ? null : new OperationWarning(person ? "noMedicalBed" : "noAnimalBed", (person ? "MessageNoMedicalBeds" : "MessageNoAnimalBeds").Translate());
        }

        private static OperationWarning CareBarsMedicine(Pawn pawn, RecipeDef recipe, BodyPartRecord part)
        {
            if ((bool)Reflect.Call(CareAllowsRecipe, null, pawn, recipe))
            {
                return null;
            }
            return new OperationWarning("medicineBarred", "MessageWarningNoMedicineForRestriction".Translate(pawn.Named("PAWN"), pawn.playerSettings.medCare.GetLabel().Named("RESTRICTIONLABEL")));
        }

        // The game drops such an operation the next time a doctor looks for work.
        private static OperationWarning CannotComplete(Pawn pawn, RecipeDef recipe, BodyPartRecord part)
        {
            Recipe_Surgery surgery = recipe.Worker as Recipe_Surgery;
            return surgery == null || surgery.CompletableEver(pawn) ? null
                : new OperationWarning("cannotComplete", "The patient's health doesn't allow this now, so the game will drop it from the list.");
        }
    }
}
