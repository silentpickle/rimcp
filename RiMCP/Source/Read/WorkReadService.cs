using System.Linq;
using RimWorld;
using RiMCP.Bridge;
using Verse;

namespace RiMCP.Read
{
    internal static class WorkReadService
    {
        private const int MaxSuggestions = 100;
        // A suggested entry's priority: high enough to count as covering the work.
        private const int SuggestedPriority = 2;
        private const int LevelDigits = 1;

        public static BridgeResponse ListWork(BridgeRequest request, RouteMatch route)
        {
            ReadContext context = ReadContext.FromMap(request);

            var pawns = PawnReadService.PawnsForFilter(context.Map, "core")
                .OrderBy(role => role.Pawn.LabelShortCap);
            Page<PawnReadService.PawnRole> page = new Page<PawnReadService.PawnRole>(pawns, context.Request);
            if (context.Request.OptionalBool(WorkSweep.Flag) == true)
            {
                return ReadEnvelope.Ok(context, WorkSweep.Describe(context.Map, page.Items, context.Request), page.Truncated,
                    page.NextCursor, "pawns", revisionScope: "work-sweep", rowIds: page.Items.Select(role => ReadUtil.ThingId(role.Pawn)));
            }

            object suggestions = context.Request.Wants("suggestions") ? Suggestions(context.Map) : null;
            return ReadEnvelope.Ok(context, Dto.Obj(
                Dto.Field("manualPriorities", ManualPriorities),
                Dto.Field("suggestedEntries", suggestions),
                Dto.Field("workTypes", DefDatabase<WorkTypeDef>.AllDefsListForReading
                    .OrderBy(def => def.naturalPriority)
                    .Select(def => Dto.Obj(
                        Dto.Field("defName", def.defName),
                        Dto.Field("label", ReadUtil.DefLabel(def)),
                        Dto.Field("naturalPriority", def.naturalPriority)))
                    .ToArray()),
                Dto.Field("pawns", page.Items.Select(role => SerializeWorkPawn(role.Pawn, role.Role, context.Request)).ToArray())),
                page.Truncated,
                page.NextCursor, "pawns", revisionScope: "work", rowIds: page.Items.Select(role => ReadUtil.ThingId(role.Pawn)));
        }

        // For each skilled work type, the best-skilled capable pawn, when nobody covers it or the
        // best is well above everyone who does (WorkSkill.SuggestionReason).
        private static object Suggestions(Map map)
        {
            Pawn[] workers = map.mapPawns.FreeColonistsSpawned.Where(pawn =>
                !pawn.Downed && !pawn.Drafted && !pawn.InMentalState && pawn.skills != null && pawn.workSettings?.EverWork == true).ToArray();
            return DefDatabase<WorkTypeDef>.AllDefsListForReading
                .Where(work => work.relevantSkills.Count > 0)
                .OrderByDescending(work => work.naturalPriority).ThenBy(work => work.defName)
                .Select(work => Suggest(work, workers))
                .Where(entry => entry != null).Take(MaxSuggestions).ToArray();
        }

        private static object Suggest(WorkTypeDef work, Pawn[] workers)
        {
            Pawn best = WorkSkill.BestCapable(workers, work);
            if (best == null)
            {
                return null;
            }
            Pawn[] covering = workers.Where(pawn => !pawn.WorkTypeIsDisabled(work) && WorkSkill.Covers(pawn.workSettings.GetPriority(work), ManualPriorities)).ToArray();
            float coveringLevel = covering.Length == 0 ? 0f : covering.Max(pawn => WorkSkill.Level(pawn, work));
            float bestLevel = WorkSkill.Level(best, work);
            string reason = WorkSkill.SuggestionReason(covering.Contains(best), covering.Length, coveringLevel, bestLevel);
            if (reason == null)
            {
                return null;
            }
            return Dto.Obj(Dto.Field("pawnId", ReadUtil.ThingId(best)),
                Dto.Field("workType", work.defName), Dto.Field("priority", SuggestedPriority),
                Dto.Field("reason", reason),
                Dto.Field("skillLevel", System.Math.Round(bestLevel, LevelDigits)),
                Dto.Field("bestCoveringLevel", covering.Length == 0 ? null : (object)System.Math.Round(coveringLevel, LevelDigits)));
        }

        private static bool ManualPriorities
        {
            get { return Find.PlaySettings != null && Find.PlaySettings.useWorkPriorities; }
        }

        private static object SerializeWorkPawn(Pawn pawn, string role, ReadRequest request)
        {
            return Dto.Obj(
                Dto.Field("id", ReadUtil.ThingId(pawn)),
                Dto.Field("name", ReadUtil.PawnName(pawn)),
                Dto.Field("role", role),
                Dto.Field("drafted", pawn.Drafted),
                Dto.Field("downed", pawn.Downed),
                Dto.Field("currentJob", PawnReadService.SerializeCurrentJob(pawn)),
                Dto.Field("work", request.Detail == ReadDetail.Summary ? CompactWork(pawn) : PawnReadService.SerializePawnWork(pawn)),
                Dto.Field("schedule", request.Detail == ReadDetail.Summary && !request.Wants("schedule") ? null : PawnReadService.SerializeSchedule(pawn)));
        }

        // Every active work type, highest priority first. Leaving any out would hide work a pawn
        // will do, such as the only builder's Construction.
        private static object CompactWork(Pawn pawn)
        {
            // Prisoners are core pawns but usually have no initialized work settings; see SerializePawnWork.
            if (pawn.workSettings == null || !pawn.workSettings.EverWork)
            {
                return new object[0];
            }
            return DefDatabase<WorkTypeDef>.AllDefsListForReading
                .OrderBy(def => pawn.workSettings.GetPriority(def) == 0 ? 99 : pawn.workSettings.GetPriority(def))
                .ThenBy(def => def.naturalPriority)
                .Where(def =>
                {
                    try
                    {
                        return !pawn.WorkTypeIsDisabled(def) && pawn.workSettings.WorkIsActive(def);
                    }
                    catch
                    {
                        return false;
                    }
                })
                .Select(def => Dto.Obj(
                    Dto.Field("defName", def.defName),
                    Dto.Field("priority", pawn.workSettings.GetPriority(def))))
                .ToArray();
        }
    }
}
