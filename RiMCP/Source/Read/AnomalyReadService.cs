using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RimWorld;
using RiMCP.Bridge;
using Verse;

namespace RiMCP.Read
{
    // The Anomaly expansion as a player sees it: the monolith's level and what the next one needs, the
    // entity codex, dark research, and on one map what is held, how well, and what can be studied.
    internal static class AnomalyReadService
    {
        private const int PercentDigits = 2;

        public static BridgeResponse GetAnomaly(BridgeRequest request, RouteMatch route)
        {
            ReadContext context = ReadContext.FromMap(request);
            if (!ModsConfig.AnomalyActive)
            {
                throw new BridgeException(HttpStatus.Conflict, "The Anomaly expansion is not active in this game.");
            }
            bool notes = context.Request.Wants("studyNotes");
            List<Building_HoldingPlatform> platforms = context.Map.listerBuildings.AllBuildingsColonistOfClass<Building_HoldingPlatform>().ToList();
            return ReadEnvelope.Ok(context, Dto.Obj(
                Dto.Field("playstyle", Find.Storyteller.difficulty.AnomalyPlaystyleDef.defName),
                Dto.Field("studyEnabled", Find.Anomaly.AnomalyStudyEnabled),
                Dto.Field("monolith", Monolith(Find.Anomaly)),
                Dto.Field("codex", DefDatabase<EntityCategoryDef>.AllDefsListForReading.Select(Codex).ToArray()),
                Dto.Field("research", Find.ResearchManager.CurrentAnomalyKnowledgeProjects.Select(Research).ToArray()),
                Dto.Field("platforms", platforms.Select(platform => Platform(platform, notes)).ToArray()),
                Dto.Field("study", Studiable(context.Map, platforms, notes).ToArray())));
        }

        private static Dictionary<string, object> Monolith(GameComponent_Anomaly anomaly)
        {
            if (!anomaly.MonolithSpawned)
            {
                return null;
            }
            Building_VoidMonolith monolith = anomaly.monolith;
            string reason;
            string shortReason;
            bool canActivate = monolith.CanActivate(out reason, out shortReason);
            Dictionary<string, object> dto = SummaryDto.ThingWithPosition(monolith);
            dto["mapId"] = monolith.Map.uniqueID.ToString(CultureInfo.InvariantCulture);
            dto["level"] = anomaly.Level;
            dto["levelDef"] = anomaly.LevelDef.defName;
            dto["highestLevel"] = anomaly.HighestLevelReached;
            dto["canActivate"] = canActivate;
            dto["cannotActivate"] = string.IsNullOrEmpty(reason) ? null : reason.StripTags();
            dto["activatesItselfInHours"] = monolith.IsAutoActivating ? (object)Hours(monolith.TicksUntilAutoActivate) : null;
            dto["next"] = Next(anomaly.NextLevelDef);
            return dto;
        }

        // What the next level asks for: entities of one kind discovered in the codex.
        private static Dictionary<string, object> Next(MonolithLevelDef next)
        {
            if (next == null)
            {
                return null;
            }
            EntityCategoryDef needed = next.entityCatagoryCompletionRequired;
            return Dto.Obj(
                Dto.Field("level", next.level),
                Dto.Field("levelDef", next.defName),
                Dto.Field("needsDiscovered", needed == null ? null : Dto.Obj(
                    Dto.Field("category", needed.defName),
                    Dto.Field("have", Find.EntityCodex.DiscoveredCount(needed)),
                    Dto.Field("need", next.entityCountCompletionRequired))));
        }

        // Names only what the colony has discovered, as the codex window does.
        private static Dictionary<string, object> Codex(EntityCategoryDef category)
        {
            return Dto.Obj(
                Dto.Field("category", category.defName),
                Dto.Field("total", EntityCodex.EntryCountInCategory(category)),
                Dto.Field("discovered", DefDatabase<EntityCodexEntryDef>.AllDefsListForReading
                    .Where(entry => entry.category == category && Find.EntityCodex.Discovered(entry))
                    .Select(entry => entry.defName)
                    .ToArray()));
        }

        private static Dictionary<string, object> Research(ResearchManager.KnowledgeCategoryProject chosen)
        {
            ResearchProjectDef project = chosen.project;
            return Dto.Obj(
                Dto.Field("category", chosen.category.defName),
                Dto.Field("project", project == null ? null : project.defName),
                Dto.Field("knowledge", project == null ? null : (object)Math.Round(Find.ResearchManager.GetKnowledge(project), 1)),
                Dto.Field("knowledgeCost", project == null ? null : (object)project.knowledgeCost));
        }

        private static Dictionary<string, object> Platform(Building_HoldingPlatform platform, bool notes)
        {
            Dictionary<string, object> dto = SummaryDto.ThingWithPosition(platform);
            CompEntityHolder holder = platform.GetComp<CompEntityHolder>();
            float strength = holder == null ? 0f : holder.ContainmentStrength;
            dto["containmentStrength"] = Math.Round(strength, 1);
            Pawn held = platform.HeldPawn;
            if (held == null)
            {
                return dto;
            }
            float needed = held.GetStatValue(StatDefOf.MinimumContainmentStrength);
            float escape = ContainmentUtility.InitiateEscapeMtbDays(held);
            CompActivity activity = held.GetComp<CompActivity>();
            dto["held"] = SummaryDto.Pawn(held);
            dto["containmentNeeded"] = Math.Round(needed, 1);
            dto["contained"] = Contained(strength, needed);
            dto["escapeEveryDays"] = EscapeDays(escape);
            dto["activity"] = activity == null ? null : (object)Math.Round(activity.ActivityLevel, PercentDigits);
            CompStudiable study = held.GetComp<CompStudiable>();
            dto["study"] = study == null ? null : Study(study, notes);
            CompHoldingPlatformTarget target = held.GetComp<CompHoldingPlatformTarget>();
            dto["containmentMode"] = target?.containmentMode.ToString();
            dto["extractBioferrite"] = target?.extractBioferrite;
            return dto;
        }

        // The game's own test for safe containment.
        internal static bool Contained(float strength, float needed)
        {
            return strength >= needed;
        }

        // The average days between escape attempts, or null for an entity that can't try.
        internal static double? EscapeDays(float meanDays)
        {
            return meanDays <= 0f ? (double?)null : Math.Round(meanDays, 1);
        }

        // What else on the map can be studied, such as the monolith or an obelisk. What a platform
        // holds is in its own row.
        private static IEnumerable<object> Studiable(Map map, IEnumerable<Building_HoldingPlatform> platforms, bool notes)
        {
            return Find.StudyManager.GetStudiableThingsAndPlatforms(map)
                .Except(platforms)
                .Where(thing => thing.Spawned && !thing.Position.Fogged(map))
                .Select(thing => new { thing, study = thing.TryGetComp<CompStudiable>() })
                .Where(found => found.study != null && found.study.StudyUnlocked())
                .OrderBy(found => found.thing.thingIDNumber)
                .Select(found =>
                {
                    Dictionary<string, object> dto = SummaryDto.ThingWithPosition(found.thing);
                    dto["study"] = Study(found.study, notes);
                    return (object)dto;
                });
        }

        private static Dictionary<string, object> Study(CompStudiable study, bool notes)
        {
            string reason;
            bool ever = study.EverStudiable(out reason);
            KnowledgeCategoryDef category = study.KnowledgeCategory;
            return Dto.Obj(
                Dto.Field("on", study.studyEnabled),
                Dto.Field("ready", study.CurrentlyStudiable()),
                Dto.Field("cannot", ever || string.IsNullOrEmpty(reason) ? null : reason.StripTags()),
                Dto.Field("nextInHours", study.TicksTilNextStudy > 0 ? (object)Hours(study.TicksTilNextStudy) : null),
                Dto.Field("knowledgeCategory", category == null ? null : category.defName),
                Dto.Field("knowledgeGained", category == null ? null : (object)Math.Round(study.anomalyKnowledgeGained, 1)),
                Dto.Field("progress", study.Props.Completable ? (object)Math.Round(study.ProgressPercent, PercentDigits) : null),
                Dto.Field("notes", notes && study.StudyUnlocked() ? StudyNotes.Describe(study.parent) : null));
        }

        private static double Hours(int ticks)
        {
            return Math.Round((double)ticks / GenDate.TicksPerHour, 1);
        }
    }
}
