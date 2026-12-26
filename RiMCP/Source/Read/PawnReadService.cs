using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Command;
using RiMCP.Shared;
using Verse;
using RiMCP.Util;

namespace RiMCP.Read
{
    internal static class PawnReadService
    {
        // A need below this level is one the pawn is looking to satisfy.
        private const float SeekingLevel = 0.35f;

        public static BridgeResponse ListPawns(BridgeRequest request, RouteMatch route)
        {
            ReadContext context = ReadContext.FromMap(request);

            string filter = context.Request.Get("filter");
            if (string.IsNullOrWhiteSpace(filter))
            {
                filter = "core";
            }
            if (!ReadShape.PawnFilters.Contains(filter, StringComparer.OrdinalIgnoreCase))
            {
                return BridgeResponse.Error(HttpStatus.BadRequest, "Unknown pawn filter '" + filter + "'. Supported filters: " + string.Join(", ", ReadShape.PawnFilters) + ".");
            }

            IEnumerable<PawnRole> source = EveryoneIn(context.Map, filter);
            ReadProjection fields = ReadProjection.Parse(context.Request, ReadShape.PawnFields);
            Page<PawnRole> page = new Page<PawnRole>(source, context.Request);
            object[] pawns = page.Items
                .Select(role => context.Request.IdsOnly ? ReadUtil.ThingId(role.Pawn) : ReadProjection.Serialize(fields, role.Pawn, () => SerializePawn(role.Pawn, role.Role, context.Request.Detail, context.Request, fields)))
                .ToArray();

            Dictionary<string, object> data = Dto.Obj(
                Dto.Field("filter", filter),
                Dto.Field("pawns", pawns));
            if (context.Request.Wants("assignmentOptions"))
            {
                data["assignmentOptions"] = SerializeAssignmentOptions(context.Map);
            }

            return ReadEnvelope.Ok(context, data, page.Truncated, page.NextCursor, "pawns",
                revisionScope: "pawns", rowIds: page.Items.Select(role => ReadUtil.ThingId(role.Pawn)));
        }

        public static BridgeResponse GetPawn(BridgeRequest request, RouteMatch route)
        {
            ReadContext context = ReadContext.FromMap(request);
            string id = route["id"];

            ReadProjection fields = ReadProjection.Parse(context.Request, ReadShape.PawnFields);
            if (ReadBatch.IsBatch(context.Request, id))
            {
                return ReadBatch.Reply(context, "pawns", requested => DescribeId(context, requested, fields));
            }
            object data = DescribeId(context, id, fields);
            return data == null ? BridgeResponse.Error(HttpStatus.NotFound, "Pawn not found.") : ReadEnvelope.Ok(context, data);
        }

        // On the map or held by something on it, away with a caravan or on loan, or dead: in that order.
        private static object DescribeId(ReadContext context, string id, ReadProjection fields)
        {
            // One pawn defaults to normal detail. An explicit projection can skip that work.
            ReadDetail detail = context.Request.Get("detail") == null ? ReadDetail.Normal : context.Request.Detail;
            Pawn pawn = FindPawnOrHeld(context.Map, id);
            if (pawn != null)
            {
                return ReadProjection.Serialize(fields, pawn, () => SerializePawn(pawn, PawnGroups.RoleOf(pawn), detail, context.Request, fields));
            }
            Pawn away = AwayPawns.Find(context.Map, id, context.Request.Quests);
            return away == null ? DeadPawnRead.Describe(id, context.Request)
                : ReadProjection.Serialize(fields, away, () => SerializeAway(away, detail, context.Request, fields));
        }

        private static Dictionary<string, object> SerializeAway(Pawn pawn, ReadDetail detail, ReadRequest request, ReadProjection fields)
        {
            QuestPart_LendColonistsToFaction loan = request.Quests.LoanOf(pawn);
            if (loan != null)
            {
                return SerializeLent(pawn, loan);
            }
            Dictionary<string, object> dto = (Dictionary<string, object>)SerializePawn(pawn, AwayPawns.Role(pawn), detail, request, fields);
            // It stands nowhere, so its last cell would mislead.
            dto["position"] = null;
            dto["away"] = AwayPawns.Where(pawn);
            return dto;
        }

        // The game says who has them and when they come back, and opens no card of theirs until then.
        private static Dictionary<string, object> SerializeLent(Pawn pawn, QuestPart_LendColonistsToFaction loan)
        {
            Dictionary<string, object> dto = SummaryDto.Pawn(pawn);
            AddIdentity(dto, pawn, AwayPawns.Role(pawn));
            dto["away"] = AwayPawns.OnLoan(loan);
            return dto;
        }

        // Pawns under fog, such as insects or sleeping mechanoids in an unopened ancient shrine, are
        // hidden from the player, so every pawn read, and anything said about a pawn, leaves them out.
        // So is a creature that has made itself invisible.
        public static bool Visible(Map map, Pawn pawn)
        {
            return PlayerSight.Sees(map, pawn);
        }

        public static Pawn FindPawn(Map map, string id)
        {
            if (map == null || string.IsNullOrWhiteSpace(id))
            {
                return null;
            }
            return map.mapPawns.AllPawnsSpawned.FirstOrDefault(p => p.HasId(id) && Visible(map, p));
        }

        // The filter's pawns that stand on the map: the ones that can act and be acted on.
        public static IEnumerable<PawnRole> PawnsForFilter(Map map, string filter)
        {
            return map == null ? Enumerable.Empty<PawnRole>() : Matching(map.mapPawns.AllPawnsSpawned.Where(pawn => Visible(map, pawn)), filter);
        }

        // The filter's pawns, with those inside something, as list_pawns gives them.
        public static IEnumerable<PawnRole> EveryoneIn(Map map, string filter)
        {
            IEnumerable<Pawn> held = map == null ? Enumerable.Empty<Pawn>() : PawnGroups.Held(map);
            return PawnsForFilter(map, filter).Concat(Matching(held, filter))
                .OrderBy(row => row.Role).ThenBy(row => row.Pawn.LabelShortCap);
        }

        private static IEnumerable<PawnRole> Matching(IEnumerable<Pawn> pawns, string filter)
        {
            Func<string, Pawn, bool> fits = PawnGroups.Test(filter);
            return pawns.Select(pawn => new PawnRole(pawn, PawnGroups.RoleOf(pawn))).Where(row => fits(row.Role, row.Pawn));
        }

        public static bool IsCoreRole(string role)
        {
            return PawnGroups.IsCore(role);
        }

        // As FindPawn, and also a pawn inside something, such as a casket or a holding platform.
        public static Pawn FindPawnOrHeld(Map map, string id)
        {
            return FindPawn(map, id) ?? (map == null || string.IsNullOrWhiteSpace(id) ? null : PawnGroups.Held(map).FirstOrDefault(pawn => pawn.HasId(id)));
        }

        // Fields asked for by name that no detail level puts at the top of the row: the work a
        // pawn can never do at any detail, and its mood thoughts, worst first.
        private static void AddProjectedFields(Dictionary<string, object> dto, Pawn pawn, ReadProjection fields)
        {
            if (fields == null)
            {
                return;
            }
            if (fields.Includes("incapable") || fields.Includes("incapableTags"))
            {
                dto["incapable"] = PawnDetails.Incapable(pawn);
                dto["incapableTags"] = PawnDetails.IncapableTags(pawn);
            }
            if (fields.Includes("thoughts"))
            {
                dto["thoughts"] = PawnDetails.SerializeMoodThoughts(pawn);
            }
            if (fields.Includes("bio"))
            {
                dto["bio"] = PawnBio.Describe(pawn);
            }
            if (fields.Includes("log"))
            {
                dto["log"] = ColonyLogReadService.ForPawn(pawn);
            }
            if (fields.Includes("animal"))
            {
                dto["animal"] = AnimalTab.Describe(pawn);
            }
        }

        public static object SerializePawn(Pawn pawn, string role, ReadDetail detail, ReadRequest request, ReadProjection fields = null)
        {
            Dictionary<string, object> dto = SummaryDto.Pawn(pawn);
            if (request.Wants("inspectText"))
            {
                dto["inspectText"] = ReadProjection.InspectText(pawn);
            }
            AddIdentity(dto, pawn, role);
            AddState(dto, pawn);
            AddJobs(dto, pawn);
            dto["ideoligion"] = IdeoligionReadService.SerializePawnIdeoligionSummary(pawn);
            dto["prisoner"] = PawnDetails.Prisoner(pawn);
            dto["slave"] = PawnDetails.Slave(pawn);
            object stay = PawnStay.Describe(pawn, request.Quests);
            dto["stay"] = stay;
            dto["joins"] = PawnJoining.Describe(pawn, stay != null && request.Quests.UnderWay(pawn));

            AddCondition(dto, pawn, detail, request);
            AddCharacter(dto, pawn, detail, request);
            if (detail != ReadDetail.Summary || (fields != null && fields.Includes("owns")))
            {
                dto["owns"] = OwnerRead.Owned(pawn);
            }
            AddProjectedFields(dto, pawn, fields);
            AddWork(dto, pawn, detail, request);
            AddBelongings(dto, pawn, detail, request);
            AddStory(dto, pawn, request);
            return dto;
        }

        // Only by name: full detail is read for a pawn's state, and these can double its size.
        private static void AddStory(Dictionary<string, object> dto, Pawn pawn, ReadRequest request)
        {
            if (request.Include.Contains("bio"))
            {
                dto["bio"] = PawnBio.Describe(pawn);
            }
            if (request.Include.Contains("log"))
            {
                dto["log"] = ColonyLogReadService.ForPawn(pawn);
            }
        }

        // A section above summary detail, or asked for by name.
        private static bool Shown(ReadDetail detail, ReadRequest request, string include)
        {
            return detail != ReadDetail.Summary || request.Wants(include);
        }

        // A section only full detail sends, unless asked for by name.
        private static bool FullOrAsked(ReadDetail detail, ReadRequest request, string include)
        {
            return detail == ReadDetail.Full || request.Wants(include);
        }

        private static void AddIdentity(Dictionary<string, object> dto, Pawn pawn, string role)
        {
            dto["role"] = role;
            dto["def"] = ReadUtil.Def(pawn.def);
            dto["kindDef"] = pawn.kindDef == null ? null : ReadUtil.Def(pawn.kindDef);
            dto["faction"] = SummaryDto.FactionIdentity(pawn.Faction);
            dto["gender"] = pawn.gender.ToString();
            dto["ageBiologicalYears"] = pawn.ageTracker == null ? 0 : pawn.ageTracker.AgeBiologicalYears;
        }

        private static void AddState(Dictionary<string, object> dto, Pawn pawn)
        {
            dto["downed"] = pawn.Downed;
            dto["dead"] = pawn.Dead;
            dto["drafted"] = pawn.Drafted;
            dto["position"] = ReadUtil.Cell(pawn.PositionHeld);
            Thing holder = PawnGroups.Holder(pawn);
            if (holder != null)
            {
                dto["heldBy"] = SummaryDto.Thing(holder);
            }
            dto["mentalState"] = pawn.MentalStateDef == null ? null : pawn.MentalStateDef.defName;
        }

        private static void AddJobs(Dictionary<string, object> dto, Pawn pawn)
        {
            dto["currentJob"] = SerializeCurrentJob(pawn);
            object[] queuedJobs = SerializeQueuedJobs(pawn);
            if (queuedJobs != null)
            {
                dto["queuedJobs"] = queuedJobs;
            }
        }

        // Needs, mood and health. Asking for thoughts brings the needs and the full mood with them.
        private static void AddCondition(Dictionary<string, object> dto, Pawn pawn, ReadDetail detail, ReadRequest request)
        {
            if (Shown(detail, request, "needs") || request.Wants("thoughts"))
            {
                dto["needs"] = SerializeNeeds(pawn, detail);
                dto["mood"] = SerializeMood(pawn, request.Wants("thoughts") ? ReadDetail.Full : detail);
            }
            if (Shown(detail, request, "health"))
            {
                dto["health"] = SerializeHealth(pawn, detail);
            }
        }

        private static void AddCharacter(Dictionary<string, object> dto, Pawn pawn, ReadDetail detail, ReadRequest request)
        {
            if (!Shown(detail, request, "skills"))
            {
                return;
            }
            dto["skills"] = SerializeSkills(pawn);
            dto["traits"] = SerializeTraits(pawn);
            dto["backstory"] = PawnDetails.Backstory(pawn);
            dto["incapable"] = PawnDetails.Incapable(pawn);
            dto["incapableTags"] = PawnDetails.IncapableTags(pawn);
        }

        private static void AddWork(Dictionary<string, object> dto, Pawn pawn, ReadDetail detail, ReadRequest request)
        {
            // The assignments carry the schedule too, so it is sent once.
            bool assignments = FullOrAsked(detail, request, "assignments");
            if (FullOrAsked(detail, request, "work"))
            {
                dto["work"] = SerializePawnWork(pawn);
                if (!assignments)
                {
                    dto["schedule"] = SerializeSchedule(pawn);
                }
            }
            if (assignments)
            {
                dto["assignments"] = SerializeAssignments(pawn);
            }
        }

        // Training, gear and inventory, and relations with opinions.
        private static void AddBelongings(Dictionary<string, object> dto, Pawn pawn, ReadDetail detail, ReadRequest request)
        {
            if (FullOrAsked(detail, request, "training"))
            {
                dto["training"] = SerializeTraining(pawn);
            }
            if (pawn.IsAnimal && FullOrAsked(detail, request, "animal"))
            {
                dto["animal"] = AnimalTab.Describe(pawn);
            }
            if (FullOrAsked(detail, request, "gear"))
            {
                dto["gear"] = SerializeGear(pawn);
                dto["inventory"] = SerializeInventory(pawn);
            }
            if (FullOrAsked(detail, request, "relations"))
            {
                dto["relations"] = PawnRelations.Serialize(pawn);
                dto["opinions"] = PawnDetails.Opinions(pawn);
            }
        }

        public static object SerializeCurrentJob(Pawn pawn)
        {
            JobDef jobDef = pawn.CurJobDef;
            if (jobDef == null)
            {
                return null;
            }
            string report = null;
            try
            {
                report = pawn.CurJob == null ? null : pawn.CurJob.GetReport(pawn);
            }
            catch
            {
            }
            return Dto.Obj(
                Dto.Field("defName", jobDef.defName),
                Dto.Field("label", ReadUtil.DefLabel(jobDef)),
                Dto.Field("report", report));
        }

        // Orders waiting behind the current job, such as shift-click orders, in the order they run.
        public static object[] SerializeQueuedJobs(Pawn pawn)
        {
            if (pawn.jobs == null || pawn.jobs.jobQueue == null || pawn.jobs.jobQueue.Count == 0)
            {
                return null;
            }
            return pawn.jobs.jobQueue
                .Select(queued => (object)Dto.Obj(
                    Dto.Field("defName", queued.job.def.defName),
                    Dto.Field("label", ReadUtil.DefLabel(queued.job.def)),
                    Dto.Field("target", queued.job.targetA.Thing == null ? null : Dto.Obj(
                        Dto.Field("id", ReadUtil.ThingId(queued.job.targetA.Thing)),
                        Dto.Field("label", queued.job.targetA.Thing.LabelShortCap)))))
                .ToArray();
        }

        public static object SerializeNeeds(Pawn pawn, ReadDetail detail)
        {
            if (pawn.needs == null)
            {
                return null;
            }
            List<object> needs = new List<object>();
            foreach (Need need in pawn.needs.AllNeeds.OrderBy(n => n.def.defName))
            {
                needs.Add(Dto.Obj(
                    Dto.Field("defName", need.def.defName),
                    Dto.Field("label", need.LabelCap),
                    Dto.Field("level", need.CurLevelPercentage),
                    Dto.Field("seeking", need.CurLevelPercentage < SeekingLevel)));
            }
            return needs;
        }

        public static object SerializeMood(Pawn pawn, ReadDetail detail)
        {
            if (pawn.needs == null || pawn.needs.mood == null)
            {
                return null;
            }

            Dictionary<string, object> mood = Dto.Obj(
                Dto.Field("level", pawn.needs.mood.CurLevelPercentage),
                Dto.Field("instantLevel", pawn.needs.mood.CurInstantLevelPercentage));

            if (detail == ReadDetail.Full)
            {
                mood["thoughts"] = PawnDetails.SerializeMoodThoughts(pawn);
            }
            return mood;
        }

        // The game's estimate of ticks until the pawn dies of blood loss, or null when it is not
        // bleeding, already dead, or cannot die of it (Deathless).
        public static int? TicksToBleedOut(Pawn pawn)
        {
            if (pawn.Dead || pawn.health?.hediffSet == null || pawn.health.hediffSet.BleedRateTotal <= 0f)
            {
                return null;
            }
            if (IsDeathless(pawn))
            {
                return null;
            }
            int ticks = HealthUtility.TicksUntilDeathDueToBloodLoss(pawn);
            return ticks < int.MaxValue ? ticks : (int?)null;
        }

        public static bool IsDeathless(Pawn pawn)
        {
            return pawn.genes != null && ModsConfig.BiotechActive && pawn.genes.HasActiveGene(GeneDefOf.Deathless);
        }

        public static object SerializeHealth(Pawn pawn, ReadDetail detail)
        {
            // The hediffs are read first, before the totals, as they always have been.
            List<object> hediffs = SerializeHediffs(pawn);
            Dictionary<string, object> health = Dto.Obj(
                Dto.Field("dead", pawn.Dead),
                Dto.Field("downed", pawn.Downed),
                Dto.Field("pain", pawn.health?.hediffSet?.PainTotal ?? 0f),
                Dto.Field("summaryHealthPercent", pawn.health?.summaryHealth?.SummaryHealthPercent ?? 0f),
                Dto.Field("hediffs", hediffs));
            AddBleeding(health, pawn);
            AddSurroundings(health, pawn);
            if (detail == ReadDetail.Full)
            {
                AddCapacities(health, pawn);
            }
            return health;
        }

        // Worst first, and only what the Health tab lists: not an undetected pregnancy, a disease still
        // incubating or a hidden infection. Why: docs/DESIGN.md#what-the-screen-shows
        private static List<object> SerializeHediffs(Pawn pawn)
        {
            List<object> hediffs = new List<object>();
            if (pawn.health?.hediffSet == null)
            {
                return hediffs;
            }
            foreach (Hediff hediff in pawn.health.hediffSet.hediffs.Where(h => h.Visible).OrderByDescending(h => h.Severity))
            {
                hediffs.Add(SerializeHediff(pawn, hediff));
            }
            return hediffs;
        }

        private static Dictionary<string, object> SerializeHediff(Pawn pawn, Hediff hediff)
        {
            HediffComp_Immunizable immunity = hediff.TryGetComp<HediffComp_Immunizable>();
            HediffComp_TendDuration tend = hediff.TryGetComp<HediffComp_TendDuration>();
            bool canTend = !pawn.Dead && hediff.TendableNow();
            int? nextTendTicks = NextTendTicks(pawn, hediff, tend, canTend);
            return Dto.Obj(
                Dto.Field("defName", hediff.def == null ? null : hediff.def.defName),
                Dto.Field("label", hediff.LabelCap),
                Dto.Field("severity", hediff.Severity),
                Dto.Field("part", hediff.Part == null ? null : hediff.Part.LabelCap),
                Dto.Field("immunity", immunity?.Immunity),
                // Chronic conditions such as asthma reuse the immunity component with no gain,
                // so a raw 0 there is not an infection losing a race.
                Dto.Field("immunityRises", immunity == null ? (bool?)null : immunity.Props.immunityPerDaySick > 0f),
                Dto.Field("needsTend", canTend),
                Dto.Field("tended", tend?.IsTended),
                Dto.Field("tendQuality", tend != null && tend.IsTended ? tend.tendQuality : (float?)null),
                Dto.Field("nextTendTicks", nextTendTicks));
        }

        // Ticks until the hediff can be tended again: now if it can be, later if a timed tend is still running,
        // and none for a dead pawn, a permanent tend, or a hediff the game will not tend at all.
        private static int? NextTendTicks(Pawn pawn, Hediff hediff, HediffComp_TendDuration tend, bool canTend)
        {
            if (canTend)
            {
                return 0;
            }
            if (pawn.Dead || tend == null || !tend.IsTended || tend.TProps.TendIsPermanent
                || !hediff.TendableNow(ignoreTimer: true))
            {
                return null;
            }
            return Math.Max(1, tend.tendTicksLeft - tend.TProps.TendTicksOverlap + 1);
        }

        private static void AddBleeding(Dictionary<string, object> health, Pawn pawn)
        {
            if (pawn.health?.hediffSet == null)
            {
                return;
            }
            health["bleedRatePerDay"] = pawn.health.hediffSet.BleedRateTotal;
            int? ticks = TicksToBleedOut(pawn);
            if (ticks.HasValue)
            {
                health["estimatedTicksToBleedOut"] = ticks.Value;
            }
        }

        // Temperature and bed exist only for a pawn on a map.
        private static void AddSurroundings(Dictionary<string, object> health, Pawn pawn)
        {
            if (!pawn.Spawned)
            {
                return;
            }
            health["ambientTemperatureC"] = pawn.AmbientTemperature;
            Building_Bed bed = pawn.CurrentBed();
            if (bed != null)
            {
                health["currentBed"] = Dto.Obj(
                    Dto.Field("id", ReadUtil.ThingId(bed)),
                    Dto.Field("medical", bed.Medical));
            }
        }

        private static void AddCapacities(Dictionary<string, object> health, Pawn pawn)
        {
            PawnCapacitiesHandler capacities = pawn.health?.capacities;
            if (capacities == null)
            {
                return;
            }
            health["capacities"] = DefDatabase<PawnCapacityDef>.AllDefsListForReading
                .OrderBy(def => def.defName)
                .Select(def => Dto.Obj(
                    Dto.Field("defName", def.defName),
                    Dto.Field("label", ReadUtil.DefLabel(def)),
                    Dto.Field("level", capacities.GetLevel(def))))
                .ToArray();
        }

        public static object SerializeSkills(Pawn pawn)
        {
            if (pawn.skills == null)
            {
                return new object[0];
            }
            return pawn.skills.skills
                .OrderBy(skill => skill.def.defName)
                .Select(skill => Dto.Obj(
                    Dto.Field("defName", skill.def.defName),
                    Dto.Field("label", ReadUtil.DefLabel(skill.def)),
                    Dto.Field("level", skill.Level),
                    Dto.Field("passion", skill.passion.ToString())))
                .ToArray();
        }

        public static object SerializeTraits(Pawn pawn)
        {
            if (pawn.story == null || pawn.story.traits == null)
            {
                return new object[0];
            }
            return pawn.story.traits.allTraits
                .Select(trait => Dto.Obj(
                    Dto.Field("defName", trait.def == null ? null : trait.def.defName),
                    Dto.Field("label", trait.LabelCap)))
                .ToArray();
        }

        public static object SerializePawnWork(Pawn pawn)
        {
            // Visitors, raiders, and wild people have an uninitialized tracker. Reading
            // priorities from it logs an error and initializes it, which mutates the save.
            if (pawn.workSettings == null || !pawn.workSettings.EverWork)
            {
                return null;
            }

            List<object> work = new List<object>();
            foreach (WorkTypeDef workType in DefDatabase<WorkTypeDef>.AllDefsListForReading.OrderBy(def => def.naturalPriority))
            {
                bool disabled = false;
                bool active = false;
                int priority = 0;
                try
                {
                    disabled = pawn.WorkTypeIsDisabled(workType);
                    if (!disabled)
                    {
                        active = pawn.workSettings.WorkIsActive(workType);
                        priority = pawn.workSettings.GetPriority(workType);
                    }
                }
                catch
                {
                }
                work.Add(Dto.Obj(
                    Dto.Field("defName", workType.defName),
                    Dto.Field("label", ReadUtil.DefLabel(workType)),
                    Dto.Field("naturalPriority", workType.naturalPriority),
                    Dto.Field("disabled", disabled),
                    Dto.Field("active", active),
                    Dto.Field("priority", priority)));
            }
            return work;
        }

        public static object SerializeSchedule(Pawn pawn)
        {
            if (pawn.timetable == null)
            {
                return null;
            }
            Area area = pawn.playerSettings == null ? null : pawn.playerSettings.AreaRestrictionInPawnCurrentMap;
            return Dto.Obj(
                Dto.Field("hours", WorkSweep.Schedule(pawn)),
                Dto.Field("allowedArea", SerializeAllowedArea(area, pawn.MapHeld)));
        }

        public static object SerializeAssignments(Pawn pawn)
        {
            Pawn_PlayerSettings settings = pawn.playerSettings;
            return Dto.Obj(
                Dto.Field("schedule", SerializeSchedule(pawn)),
                Dto.Field("policies", Dto.Obj(
                    Dto.Field("apparel", pawn.outfits == null ? null : SerializePolicy(pawn.outfits.CurrentApparelPolicy)),
                    Dto.Field("food", pawn.foodRestriction == null ? null : SerializePolicy(pawn.foodRestriction.CurrentFoodPolicy)),
                    Dto.Field("drug", pawn.drugs == null ? null : SerializePolicy(pawn.drugs.CurrentPolicy)),
                    Dto.Field("reading", pawn.reading == null ? null : SerializePolicy(pawn.reading.CurrentPolicy)))),
                Dto.Field("medicalCare", settings == null ? null : Dto.Obj(
                    Dto.Field("value", settings.medCare.ToString()),
                    Dto.Field("label", MedicalCareUtility.GetLabel(settings.medCare)))),
                Dto.Field("selfTend", settings == null ? (object)null : settings.selfTend),
                Dto.Field("hostilityResponse", settings == null || !settings.UsesConfigurableHostilityResponse ? null : settings.hostilityResponse.ToString()),
                Dto.Field("allowedArea", settings == null ? null : SerializeAllowedArea(settings.AreaRestrictionInPawnCurrentMap, pawn.MapHeld)),
                Dto.Field("carryMedicine", SerializeCarryMedicine(pawn)),
                Dto.Field("forcedApparel", ForcedApparel(pawn)),
                Dto.Field("prisonerInteraction", pawn.guest == null ? null : ReadUtil.Def(pawn.guest.ExclusiveInteractionMode)),
                Dto.Field("animal", PawnDetails.AnimalSettings(pawn)),
                Dto.Field("feeding", PawnDetails.Feeding(pawn)));
        }

        // What the pawn was ordered to wear and so keeps on, or null.
        public static string[] ForcedApparel(Pawn pawn)
        {
            return pawn.outfits == null || !pawn.outfits.forcedHandler.SomethingIsForced
                ? null
                : pawn.outfits.forcedHandler.ForcedApparel.Select(apparel => apparel.LabelCap.StripTags()).ToArray();
        }

        public static object SerializeAssignmentOptions(Map map)
        {
            InventoryStockGroupDef medicineGroup = InventoryStockGroupDefOf.Medicine;
            return Dto.Obj(
                Dto.Field("assignmentKinds", PawnAssignmentCommandService.KindNames),
                Dto.Field("timeAssignments", DefDatabase<TimeAssignmentDef>.AllDefsListForReading
                    .OrderBy(def => def.defName)
                    .Select(def => ReadUtil.Def(def))
                    .ToArray()),
                Dto.Field("policies", Dto.Obj(
                    Dto.Field("apparel", Current.Game == null || Current.Game.outfitDatabase == null ? new object[0] : Current.Game.outfitDatabase.AllOutfits.Select(SerializePolicy).ToArray()),
                    Dto.Field("food", Current.Game == null || Current.Game.foodRestrictionDatabase == null ? new object[0] : Current.Game.foodRestrictionDatabase.AllFoodRestrictions.Select(SerializePolicy).ToArray()),
                    Dto.Field("drug", Current.Game == null || Current.Game.drugPolicyDatabase == null ? new object[0] : Current.Game.drugPolicyDatabase.AllPolicies.Select(SerializePolicy).ToArray()),
                    Dto.Field("reading", Current.Game == null || Current.Game.readingPolicyDatabase == null ? new object[0] : Current.Game.readingPolicyDatabase.AllReadingPolicies.Select(SerializePolicy).ToArray()))),
                Dto.Field("medicalCare", Enum.GetValues(typeof(MedicalCareCategory))
                    .Cast<MedicalCareCategory>()
                    .Select(value => Dto.Obj(
                        Dto.Field("value", value.ToString()),
                        Dto.Field("label", MedicalCareUtility.GetLabel(value))))
                    .ToArray()),
                Dto.Field("hostilityResponse", Enum.GetNames(typeof(HostilityResponseMode))),
                Dto.Field("allowedAreas", map == null ? new object[0] : map.areaManager.AllAreas
                    .Where(area => area.AssignableAsAllowed())
                    .OrderBy(area => area.Label)
                    .Select(area => SerializeAllowedArea(area, map))
                    .ToArray()),
                Dto.Field("medicineCarry", Dto.Obj(
                    Dto.Field("minCount", 0),
                    Dto.Field("maxCount", 3),
                    Dto.Field("medicineOptions", medicineGroup == null || medicineGroup.thingDefs == null ? new object[0] : medicineGroup.thingDefs
                        .OrderBy(def => def.defName)
                        .Select(def => ReadUtil.Def(def))
                        .ToArray()))),
                Dto.Field("prisonerInteractionModes", DefDatabase<PrisonerInteractionModeDef>.AllDefsListForReading
                    .Where(def => !def.isNonExclusiveInteraction)
                    .OrderBy(def => def.defName)
                    .Select(def => ReadUtil.Def(def))
                    .ToArray()),
                Dto.Field("prisonerSwitches", DefDatabase<PrisonerInteractionModeDef>.AllDefsListForReading
                    .Where(def => def.isNonExclusiveInteraction)
                    .OrderBy(def => def.defName)
                    .Select(def => ReadUtil.Def(def))
                    .ToArray()),
                Dto.Field("slaveInteractionModes", DefDatabase<SlaveInteractionModeDef>.AllDefsListForReading
                    .OrderBy(def => def.listOrder)
                    .Select(def => ReadUtil.Def(def))
                    .ToArray()));
        }

        public static object SerializePolicy(Policy policy)
        {
            return policy == null
                ? null
                : Dto.Obj(
                    Dto.Field("id", policy.GetUniqueLoadID()),
                    Dto.Field("numericId", policy.id.ToString()),
                    Dto.Field("label", policy.label),
                    Dto.Field("renamableLabel", policy.RenamableLabel));
        }

        public static object SerializeAllowedArea(Area area, Map map)
        {
            return area == null
                ? null
                : Dto.Obj(
                    Dto.Field("id", AllowedAreaId(area, map)),
                    Dto.Field("numericId", area.ID.ToString()),
                    Dto.Field("label", area.Label));
        }

        public static string AllowedAreaId(Area area, Map map)
        {
            return area == null ? null : "area:" + (map == null ? "" : map.uniqueID.ToString()) + ":" + area.ID;
        }

        public static object SerializeCarryMedicine(Pawn pawn)
        {
            if (pawn == null || pawn.inventoryStock == null || InventoryStockGroupDefOf.Medicine == null)
            {
                return null;
            }

            // Not GetCurrentEntryFor, which adds the default entry to the pawn for its save.
            InventoryStockGroupDef group = InventoryStockGroupDefOf.Medicine;
            InventoryStockEntry entry;
            bool set = pawn.inventoryStock.stockEntries.TryGetValue(group, out entry);
            return Dto.Obj(
                Dto.Field("count", set ? entry.count : group.min),
                Dto.Field("thing", ReadUtil.Def(set ? entry.thingDef : group.DefaultThingDef)));
        }

        public static object SerializeTraining(Pawn pawn)
        {
            return SerializeTraining(pawn, null);
        }

        public static object SerializeTraining(Pawn pawn, Dictionary<string, bool> wantedOverride)
        {
            if (pawn == null || pawn.training == null || !pawn.IsAnimal)
            {
                return null;
            }

            return DefDatabase<TrainableDef>.AllDefsListForReading
                .OrderBy(def => def.listPriority)
                .ThenBy(def => def.defName)
                .Select(def => SerializeTrainable(pawn, def, wantedOverride))
                .ToArray();
        }

        private static object SerializeTrainable(Pawn pawn, TrainableDef trainable, Dictionary<string, bool> wantedOverride)
        {
            bool wanted;
            if (wantedOverride == null || !wantedOverride.TryGetValue(trainable.defName, out wanted))
            {
                wanted = pawn.training.GetWanted(trainable);
            }

            bool canBeTrained = false;
            bool assignable = false;
            string rejectionReason = null;
            try
            {
                canBeTrained = pawn.training.CanBeTrained(trainable);
                AcceptanceReport report = pawn.training.CanAssignToTrain(trainable);
                assignable = report.Accepted;
                rejectionReason = report.Accepted ? null : report.Reason;
            }
            catch
            {
            }

            return Dto.Obj(
                Dto.Field("defName", trainable.defName),
                Dto.Field("label", ReadUtil.DefLabel(trainable)),
                Dto.Field("wanted", wanted),
                Dto.Field("learned", pawn.training.HasLearned(trainable)),
                Dto.Field("canBeTrained", canBeTrained),
                Dto.Field("assignable", assignable),
                Dto.Field("rejectionReason", rejectionReason));
        }

        public static object SerializeGear(Pawn pawn)
        {
            List<object> equipment = new List<object>();
            if (pawn.equipment != null)
            {
                foreach (ThingWithComps thing in pawn.equipment.AllEquipmentListForReading)
                {
                    equipment.Add(ThingSummary(thing));
                }
            }
            List<object> apparel = new List<object>();
            if (pawn.apparel != null)
            {
                foreach (Apparel thing in pawn.apparel.WornApparel)
                {
                    apparel.Add(ApparelSummary(thing));
                }
            }
            return Dto.Obj(
                Dto.Field("equipment", equipment),
                Dto.Field("apparel", apparel),
                Dto.Field("temperature", PawnDetails.TemperatureRanges(pawn)));
        }

        private static object ApparelSummary(Apparel apparel)
        {
            var dto = (Dictionary<string, object>)ThingSummary(apparel);
            string condition = PawnDetails.Condition(apparel);
            if (condition != null)
            {
                dto["condition"] = condition;
            }
            if (apparel.WornByCorpse)
            {
                dto["wornByCorpse"] = true;
            }
            return dto;
        }

        public static object SerializeInventory(Pawn pawn)
        {
            if (pawn.inventory == null || pawn.inventory.innerContainer == null)
            {
                return new object[0];
            }
            return pawn.inventory.innerContainer
                .Select(ThingSummary)
                .ToArray();
        }

        private static object ThingSummary(Thing thing)
        {
            if (thing == null)
            {
                return null;
            }
            Dictionary<string, object> dto = SummaryDto.Thing(thing);
            dto["stackCount"] = thing.stackCount;
            dto["hitPoints"] = thing.HitPoints;
            dto["quality"] = ReadUtil.QualityLabel(thing);
            return dto;
        }

        internal sealed class PawnRole
        {
            public readonly Pawn Pawn;
            public readonly string Role;

            public PawnRole(Pawn pawn, string role)
            {
                Pawn = pawn;
                Role = role;
            }
        }
    }
}
