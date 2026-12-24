using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Util;
using Verse;

namespace RiMCP.Command
{
    // Precepts of the colonists' ideoligions that give a bad thought for what an operation does. The game says
    // nothing about them when an operation is booked. Without Ideology, the classic precepts still give theirs.
    internal static class OperationObjections
    {
        public static string[] For(Pawn pawn, RecipeDef recipe, BodyPartRecord part)
        {
            HashSet<HistoryEventDef> events = new HashSet<HistoryEventDef>(Events(pawn, recipe, part).Where(each => each != null));
            if (events.Count == 0)
            {
                return Array.Empty<string>();
            }
            return pawn.MapHeld.mapPawns.FreeColonistsSpawned.Select(colonist => colonist.Ideo).Where(ideo => ideo != null).Distinct()
                .SelectMany(ideo => ideo.PreceptsListForReading.Where(precept => precept.def.comps.Any(comp => Objects(comp, events)))
                    .Select(precept => GameText.Clean(ideo.name + ", " + precept.def.issue.LabelCap + ": " + precept.def.LabelCap)))
                .Distinct().ToArray();
        }

        // The events the game records when the operation is done.
        private static IEnumerable<HistoryEventDef> Events(Pawn pawn, RecipeDef recipe, BodyPartRecord part)
        {
            RecipeWorker worker = recipe.Worker;
            if (worker is Recipe_RemoveBodyPart)
            {
                return part != null && pawn.RaceProps.Humanlike && MedicalRecipesUtility.IsClean(pawn, part) ? Removal(pawn, part) : Enumerable.Empty<HistoryEventDef>();
            }
            if (worker is Recipe_InstallNaturalBodyPart)
            {
                return OnlyWithIdeology(HistoryEventDefOf.InstalledOrgan);
            }
            if (worker is Recipe_InstallArtificialBodyPart || worker is Recipe_ImplantXenogerm)
            {
                IEnumerable<HistoryEventDef> installed = OnlyWithIdeology(HistoryEventDefOf.InstalledProsthetic);
                return ReplacementHarvests(pawn, recipe, part) ? installed.Concat(Harvest(pawn)) : installed;
            }
            if (worker is Recipe_AdministerIngestible)
            {
                return Drug(recipe.ingredients[0].filter.AllowedThingDefs.First());
            }
            return worker is Recipe_ExecuteByCut && pawn.RaceProps.Humanlike ? Execution(pawn) : Enumerable.Empty<HistoryEventDef>();
        }

        // Taking a part the patient can't live without counts as an execution instead of a harvest.
        private static IEnumerable<HistoryEventDef> Removal(Pawn pawn, BodyPartRecord part)
        {
            return OperationWarnings.DiesWithout(pawn, part) ? Execution(pawn) : Harvest(pawn);
        }

        // Recipe_InstallArtificialBodyPart.ApplyOnPawn's test: a clean organ of someone else's person comes out for the prosthetic.
        private static bool ReplacementHarvests(Pawn pawn, RecipeDef recipe, BodyPartRecord part)
        {
            return recipe.Worker is Recipe_InstallArtificialBodyPart && part?.def.spawnThingOnRemoved != null && pawn.RaceProps.Humanlike
                && MedicalRecipesUtility.IsClean(pawn, part) && recipe.Worker.IsViolationOnPawn(pawn, part, Faction.OfPlayer);
        }

        // Events the game leaves out without the expansion.
        private static IEnumerable<HistoryEventDef> OnlyWithIdeology(HistoryEventDef recorded)
        {
            return ModsConfig.IdeologyActive ? new[] { recorded } : Enumerable.Empty<HistoryEventDef>();
        }

        private static IEnumerable<HistoryEventDef> Harvest(Pawn pawn)
        {
            yield return HistoryEventDefOf.HarvestedOrgan;
            yield return pawn.IsColonist ? HistoryEventDefOf.HarvestedOrganFromColonist : HistoryEventDefOf.HarvestedOrganFromGuest;
        }

        private static IEnumerable<HistoryEventDef> Drug(ThingDef drug)
        {
            if (!drug.IsDrug)
            {
                yield break;
            }
            yield return HistoryEventDefOf.AdministeredDrug;
            yield return drug.ingestible.drugCategory == DrugCategory.Hard ? HistoryEventDefOf.AdministeredHardDrug : null;
            yield return drug.IsNonMedicalDrug ? HistoryEventDefOf.AdministeredRecreationalDrug : null;
        }

        private static IEnumerable<HistoryEventDef> Execution(Pawn pawn)
        {
            if (!pawn.IsPrisoner)
            {
                yield return pawn.HostFaction == null ? HistoryEventDefOf.ExecutedColonist : HistoryEventDefOf.ExecutedGuest;
                yield break;
            }
            yield return HistoryEventDefOf.ExecutedPrisoner;
            yield return pawn.guilt.IsGuilty ? HistoryEventDefOf.ExecutedPrisonerGuilty : HistoryEventDefOf.ExecutedPrisonerInnocent;
        }

        private static bool Objects(PreceptComp comp, HashSet<HistoryEventDef> events)
        {
            HistoryEventDef watched = (comp as PreceptComp_KnowsMemoryThought)?.eventDef ?? (comp as PreceptComp_SelfTookMemoryThought)?.eventDef;
            return watched != null && events.Contains(watched)
                && ((PreceptComp_Thought)comp).thought.stages.Any(stage => stage != null && (stage.baseMoodEffect < 0f || stage.baseOpinionOffset < 0f));
        }
    }
}
