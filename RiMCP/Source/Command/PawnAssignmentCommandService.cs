using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Read;
using Verse;

namespace RiMCP.Command
{
    internal static partial class PawnAssignmentCommandService
    {
        private static readonly Dictionary<string, Func<CommandContext, string, SetPawnAssignmentBody, CommandResult>> Kinds =
            new Dictionary<string, Func<CommandContext, string, SetPawnAssignmentBody, CommandResult>>
            {
                { PawnSettingRules.Schedule, SetSchedule },
                { "policy", SetPolicy },
                { PawnSettingRules.MedicalCare, SetMedicalCare },
                { PawnSettingRules.SelfTend, SetSelfTend },
                { PawnSettingRules.HostilityResponse, SetHostilityResponse },
                { PawnSettingRules.AllowedArea, SetAllowedArea },
                { PawnSettingRules.CarryMedicine, SetCarryMedicine },
                { PawnSettingRules.ClearForcedApparel, ClearForcedApparel },
                { PawnSettingRules.PrisonerInteraction, SetPrisonerInteraction },
                { PawnSettingRules.SlaveInteraction, SetSlaveInteraction },
                { PawnSettingRules.Master, SetMaster },
                { PawnSettingRules.FollowDrafted, (context, pawnId, body) => SetSwitch(context, pawnId, body, PawnSettingRules.FollowDrafted) },
                { PawnSettingRules.FollowFieldwork, (context, pawnId, body) => SetSwitch(context, pawnId, body, PawnSettingRules.FollowFieldwork) },
                { PawnSettingRules.AnimalDig, (context, pawnId, body) => SetSwitch(context, pawnId, body, PawnSettingRules.AnimalDig) },
                { PawnSettingRules.AnimalForage, (context, pawnId, body) => SetSwitch(context, pawnId, body, PawnSettingRules.AnimalForage) },
                { PawnSettingRules.AutoSlaughter, SetAutoSlaughter },
                { PawnSettingRules.Banish, Banish },
                { PawnSettingRules.Containment, SetContainment },
                { PawnSettingRules.ExtractBioferrite, SetExtraction },
                { PawnSettingRules.BabyFeeder, SetBabyFeeder },
                { PawnSettingRules.BabyFood, SetBabyFood },
            };

        public static string[] KindNames
        {
            get { return Kinds.Keys.ToArray(); }
        }

        public static BridgeResponse SetAssignment(BridgeRequest request, RouteMatch route)
        {
            string assignmentKind = NormalizeAssignmentKind(route["assignmentKind"]);
            SetPawnAssignmentBody body = CommandUtil.ReadBody<SetPawnAssignmentBody>(request);

            CommandContext context = CommandUtil.ContextFor(body.MapId);
            CommandUtil.RequireMap(context);
            CommandResult result = Apply(context, route["pawnId"], assignmentKind, body);
            return CommandEnvelope.Ok(context, result.Changed, result.Data);
        }

        private static CommandResult Apply(CommandContext context, string pawnId, string assignmentKind, SetPawnAssignmentBody body)
        {
            return Kinds[assignmentKind](context, pawnId, body);
        }

        private static CommandResult SetSchedule(CommandContext context, string pawnId, SetPawnAssignmentBody body)
        {
            if (body.Assignments == null || body.Assignments.Length == 0)
            {
                throw new CommandException(HttpStatus.BadRequest, "Missing required field 'assignments'.");
            }

            Pawn pawn = ResolveFor(context, pawnId, PawnSettingRules.Schedule);
            Attempt(pawn, "schedule");
            object previousSchedule = WorkSweep.Schedule(pawn);
            ScheduleAssignment[] assignments = ParseScheduleAssignments(body.Assignments);
            int changedHours = 0;
            foreach (ScheduleAssignment assignment in assignments)
            {
                for (int hour = assignment.StartHour; hour < assignment.EndHour; hour++)
                {
                    if (pawn.timetable.GetAssignment(hour) == assignment.Assignment)
                    {
                        continue;
                    }

                    changedHours++;
                    pawn.timetable.SetAssignment(hour, assignment.Assignment);
                }
            }

            Report(pawn, "schedule", changedHours + (changedHours == 1 ? " hour changed" : " hours changed"), changedHours > 0);
            return new CommandResult(changedHours > 0, Dto.Obj(
                Dto.Field("assignmentKind", "schedule"),
                Dto.Field("pawn", CommandUtil.PawnSummary(pawn)),
                Dto.Field("previousSchedule", previousSchedule),
                Dto.Field("schedule", WorkSweep.Schedule(pawn)),
                Dto.Field("changedHours", changedHours)));
        }

        private static CommandResult SetPolicy(CommandContext context, string pawnId, SetPawnAssignmentBody body)
        {
            string policyKind = NormalizePolicyKind(body.PolicyKind);
            if (string.IsNullOrWhiteSpace(body.PolicyId))
            {
                throw new CommandException(HttpStatus.BadRequest, "Missing required field 'policyId'.");
            }

            Pawn pawn = ResolveFor(context, pawnId, policyKind + " policy");
            Attempt(pawn, policyKind + " policy");
            Policy previous;
            Policy current;
            switch (policyKind)
            {
                case "apparel":
                    ApparelPolicy apparelPolicy = ResolvePolicy(Current.Game.outfitDatabase == null ? null : Current.Game.outfitDatabase.AllOutfits, body.PolicyId, "Apparel policy");
                    previous = pawn.outfits.CurrentApparelPolicy;
                    pawn.outfits.CurrentApparelPolicy = apparelPolicy;
                    current = pawn.outfits.CurrentApparelPolicy;
                    break;
                case "food":
                    FoodPolicy foodPolicy = ResolvePolicy(Current.Game.foodRestrictionDatabase == null ? null : Current.Game.foodRestrictionDatabase.AllFoodRestrictions, body.PolicyId, "Food policy");
                    previous = pawn.foodRestriction.CurrentFoodPolicy;
                    pawn.foodRestriction.CurrentFoodPolicy = foodPolicy;
                    current = pawn.foodRestriction.CurrentFoodPolicy;
                    break;
                case "drug":
                    DrugPolicy drugPolicy = ResolvePolicy(Current.Game.drugPolicyDatabase == null ? null : Current.Game.drugPolicyDatabase.AllPolicies, body.PolicyId, "Drug policy");
                    previous = pawn.drugs.CurrentPolicy;
                    pawn.drugs.CurrentPolicy = drugPolicy;
                    current = pawn.drugs.CurrentPolicy;
                    break;
                case "reading":
                    ReadingPolicy readingPolicy = ResolvePolicy(Current.Game.readingPolicyDatabase == null ? null : Current.Game.readingPolicyDatabase.AllReadingPolicies, body.PolicyId, "Reading policy");
                    previous = pawn.reading.CurrentPolicy;
                    pawn.reading.CurrentPolicy = readingPolicy;
                    current = pawn.reading.CurrentPolicy;
                    break;
                default:
                    throw new CommandException(HttpStatus.BadRequest, "Unknown policy kind.");
            }

            Report(pawn, policyKind + " policy", current == null ? "none" : current.label, previous != current);
            return new CommandResult(previous != current, Dto.Obj(
                Dto.Field("assignmentKind", "policy"),
                Dto.Field("policyKind", policyKind),
                Dto.Field("pawn", CommandUtil.PawnSummary(pawn)),
                Dto.Field("previousPolicy", PawnReadService.SerializePolicy(previous)),
                Dto.Field("policy", PawnReadService.SerializePolicy(current))));
        }

        private static CommandResult SetMedicalCare(CommandContext context, string pawnId, SetPawnAssignmentBody body)
        {
            Pawn pawn = ResolveFor(context, pawnId, PawnSettingRules.MedicalCare);
            Attempt(pawn, "medical care");
            Pawn_PlayerSettings settings = pawn.playerSettings;
            MedicalCareCategory care = ParseEnum<MedicalCareCategory>(body.Care, "care", "Medical care");
            MedicalCareCategory previous = settings.medCare;
            settings.medCare = care;
            Report(pawn, "medical care", settings.medCare.GetLabel(), previous != settings.medCare);

            return new CommandResult(previous != settings.medCare, Dto.Obj(
                Dto.Field("assignmentKind", "medicalCare"),
                Dto.Field("pawn", CommandUtil.PawnSummary(pawn)),
                Dto.Field("previousMedicalCare", previous.ToString()),
                Dto.Field("medicalCare", settings.medCare.ToString())));
        }

        private static CommandResult SetSelfTend(CommandContext context, string pawnId, SetPawnAssignmentBody body)
        {
            CommandUtil.RequireField(body.Enabled, "enabled");

            Pawn pawn = ResolveFor(context, pawnId, PawnSettingRules.SelfTend);
            Attempt(pawn, "self-tend");
            Pawn_PlayerSettings settings = pawn.playerSettings;
            bool previous = settings.selfTend;
            // As HealthCardUtility: the toggle turns itself off again for a pawn that can never do Doctor work.
            if (body.Enabled.Value && !previous && pawn.WorkTypeIsDisabled(WorkTypeDefOf.Doctor))
            {
                throw new CommandException(HttpStatus.Conflict, "Pawn can never do Doctor work, so self-tend cannot be enabled.");
            }
            settings.selfTend = body.Enabled.Value;
            Report(pawn, "self-tend", settings.selfTend ? "on" : "off", previous != settings.selfTend);

            Dictionary<string, object> data = Dto.Obj(
                Dto.Field("assignmentKind", "selfTend"),
                Dto.Field("pawn", CommandUtil.PawnSummary(pawn)),
                Dto.Field("previousSelfTend", previous),
                Dto.Field("selfTend", settings.selfTend));
            if (settings.selfTend && pawn.workSettings != null && pawn.workSettings.EverWork && pawn.workSettings.GetPriority(WorkTypeDefOf.Doctor) == 0)
            {
                data["warning"] = "Doctor work is disabled for this pawn, so it will not self-tend until Doctor has a priority.";
            }
            return new CommandResult(previous != settings.selfTend, data);
        }

        private static CommandResult SetHostilityResponse(CommandContext context, string pawnId, SetPawnAssignmentBody body)
        {
            Pawn pawn = ResolveFor(context, pawnId, PawnSettingRules.HostilityResponse);
            Attempt(pawn, "hostility response");
            Pawn_PlayerSettings settings = pawn.playerSettings;
            HostilityResponseMode mode = ParseEnum<HostilityResponseMode>(body.Mode, "mode", "Hostility response mode");
            HostilityResponseMode previous = settings.hostilityResponse;
            settings.hostilityResponse = mode;
            Report(pawn, "hostility response", settings.hostilityResponse.GetLabel(), previous != settings.hostilityResponse);

            return new CommandResult(previous != settings.hostilityResponse, Dto.Obj(
                Dto.Field("assignmentKind", "hostilityResponse"),
                Dto.Field("pawn", CommandUtil.PawnSummary(pawn)),
                Dto.Field("previousHostilityResponse", previous.ToString()),
                Dto.Field("hostilityResponse", settings.hostilityResponse.ToString())));
        }

        private static CommandResult SetAllowedArea(CommandContext context, string pawnId, SetPawnAssignmentBody body)
        {
            if (string.IsNullOrWhiteSpace(body.AreaId))
            {
                throw new CommandException(HttpStatus.BadRequest, "Missing required field 'areaId'.");
            }

            Pawn pawn = ResolveFor(context, pawnId, PawnSettingRules.AllowedArea);
            Attempt(pawn, "allowed area");
            Pawn_PlayerSettings settings = pawn.playerSettings;
            Map map = pawn.MapHeld;
            if (map == null)
            {
                throw new CommandException(HttpStatus.Conflict, "An allowed area belongs to a map, and " + AgentLog.Name(pawn) + " is not on one.");
            }

            Area previous = settings.AreaRestrictionInPawnCurrentMap;
            Area current = ResolveAllowedArea(map, body.AreaId);
            settings.AreaRestrictionInPawnCurrentMap = current;
            string note = current == null ? null : PawnSettingRules.AreaNote(pawn, current);
            Report(pawn, "allowed area", settings.AreaRestrictionInPawnCurrentMap == null ? "unrestricted" : settings.AreaRestrictionInPawnCurrentMap.Label, previous != settings.AreaRestrictionInPawnCurrentMap);

            return new CommandResult(previous != settings.AreaRestrictionInPawnCurrentMap, Dto.Obj(
                Dto.Field("assignmentKind", "allowedArea"),
                Dto.Field("pawn", CommandUtil.PawnSummary(pawn)),
                Dto.Field("previousAllowedArea", PawnReadService.SerializeAllowedArea(previous, map)),
                Dto.Field("allowedArea", PawnReadService.SerializeAllowedArea(settings.AreaRestrictionInPawnCurrentMap, map)),
                Dto.Field("respectedNow", current == null ? (bool?)null : note == null),
                Dto.Field("note", note)));
        }

        private static CommandResult SetCarryMedicine(CommandContext context, string pawnId, SetPawnAssignmentBody body)
        {
            if (!body.Count.HasValue)
            {
                throw new CommandException(HttpStatus.BadRequest, "Missing required field 'count'.");
            }
            if (body.Count.Value < 0 || body.Count.Value > PawnReadService.MaxMedicineCarried)
            {
                throw new CommandException(HttpStatus.BadRequest, "Medicine carry count must be between 0 and " + PawnReadService.MaxMedicineCarried + ".");
            }

            Pawn pawn = ResolveFor(context, pawnId, PawnSettingRules.CarryMedicine);
            Attempt(pawn, "medicine to carry");

            InventoryStockGroupDef group = InventoryStockGroupDefOf.Medicine;
            if (group == null)
            {
                throw new CommandException(HttpStatus.Conflict, "Medicine inventory stock group is unavailable.");
            }

            int previousCount = pawn.inventoryStock.GetDesiredCountForGroup(group);
            ThingDef previousThing = pawn.inventoryStock.GetDesiredThingForGroup(group);
            object previous = PawnReadService.SerializeCarryMedicine(pawn);
            ThingDef medicine = ResolveMedicine(group, body.MedicineDefName);
            if (medicine != null)
            {
                pawn.inventoryStock.SetThingForGroup(group, medicine);
            }
            pawn.inventoryStock.SetCountForGroup(group, body.Count.Value);

            int currentCount = pawn.inventoryStock.GetDesiredCountForGroup(group);
            ThingDef currentThing = pawn.inventoryStock.GetDesiredThingForGroup(group);
            object current = PawnReadService.SerializeCarryMedicine(pawn);
            bool changed = previousCount != currentCount || previousThing != currentThing;
            Report(pawn, "medicine to carry", currentCount + (currentThing == null ? "" : " " + currentThing.label), changed);
            return new CommandResult(changed, Dto.Obj(
                Dto.Field("assignmentKind", "carryMedicine"),
                Dto.Field("pawn", CommandUtil.PawnSummary(pawn)),
                Dto.Field("previousCarryMedicine", previous),
                Dto.Field("carryMedicine", current)));
        }

        // The Assign tab's Clear button beside the apparel policy: what the pawn was ordered to wear
        // stays on until then, whatever the policy says.
        private static CommandResult ClearForcedApparel(CommandContext context, string pawnId, SetPawnAssignmentBody body)
        {
            Pawn pawn = ResolveFor(context, pawnId, PawnSettingRules.ClearForcedApparel);
            Attempt(pawn, "forced apparel");
            string[] cleared = PawnReadService.ForcedApparel(pawn);
            pawn.outfits.forcedHandler.Reset();
            Report(pawn, "forced apparel", "none", cleared != null);
            return new CommandResult(cleared != null, Dto.Obj(
                Dto.Field("assignmentKind", PawnSettingRules.ClearForcedApparel),
                Dto.Field("pawn", CommandUtil.PawnSummary(pawn)),
                Dto.Field("cleared", cleared)));
        }

        private static CommandResult SetPrisonerInteraction(CommandContext context, string pawnId, SetPawnAssignmentBody body)
        {
            PrisonerInteractionModeDef interactionMode = CommandUtil.ResolveDef<PrisonerInteractionModeDef>(
                body.InteractionModeDefName,
                "interactionModeDefName",
                "Prisoner interaction mode");

            Pawn pawn = CommandUtil.ResolveSpawnedPawn(context, pawnId);
            Attempt(pawn, "prisoner interaction");
            CommandUtil.RequireColonyPrisoner(pawn);
            ValidateInteractionMode(pawn, interactionMode);
            if (interactionMode.isNonExclusiveInteraction)
            {
                return ToggleInteraction(pawn, interactionMode, body.Enabled);
            }

            PrisonerInteractionModeDef previous = pawn.guest.ExclusiveInteractionMode;
            if (previous != interactionMode && interactionMode == PrisonerInteractionModeDefOf.Execution)
            {
                Consent.Require(body.Accept, ExecutionText(pawn));
            }
            // Without a target, WorkGiver_Warden_Convert never assigns a warden.
            Ideo target = ConversionTarget(pawn, interactionMode, body.IdeoligionId);
            bool changed = previous != interactionMode || pawn.guest.ideoForConversion != target;
            if (previous != interactionMode)
            {
                pawn.guest.SetExclusiveInteraction(interactionMode);
            }
            pawn.guest.ideoForConversion = target;

            Report(pawn, "prisoner interaction", pawn.guest.ExclusiveInteractionMode == null ? "none" : ReadUtil.DefLabel(pawn.guest.ExclusiveInteractionMode), changed);
            Dictionary<string, object> data = Dto.Obj(
                Dto.Field("assignmentKind", "prisonerInteraction"),
                Dto.Field("pawn", CommandUtil.PawnSummary(pawn)),
                Dto.Field("previousInteractionMode", CommandUtil.DefSummary(previous)),
                Dto.Field("interactionMode", CommandUtil.DefSummary(pawn.guest.ExclusiveInteractionMode)));
            bool kills = interactionMode == PrisonerInteractionModeDefOf.Execution;
            bool enslaves = interactionMode == PrisonerInteractionModeDefOf.Enslave;
            string warning = kills || enslaves ? WardenWarning(pawn.MapHeld, kills, enslaves) : null;
            if (warning != null)
            {
                data["warning"] = warning;
            }
            if (interactionMode == PrisonerInteractionModeDefOf.Convert)
            {
                data["conversionIdeoligion"] = target == null ? null : Dto.Obj(
                    Dto.Field("id", target.GetUniqueLoadID()),
                    Dto.Field("name", target.name));
            }
            return new CommandResult(changed, data);
        }

        private static void Attempt(Pawn pawn, string setting)
        {
            AgentLog.About("Change " + AgentLog.Name(pawn) + "'s " + setting, pawn);
        }

        private static void Report(Pawn pawn, string setting, string value, bool changed)
        {
            if (changed)
            {
                AgentLog.Done("Set " + AgentLog.Name(pawn) + "'s " + setting + " to " + value, pawn);
            }
            else
            {
                AgentLog.NoChange(AgentLog.Name(pawn) + "'s " + setting + " was already " + value, pawn);
            }
        }

        private static string NormalizeAssignmentKind(string assignmentKind)
        {
            if (string.IsNullOrWhiteSpace(assignmentKind))
            {
                throw new CommandException(HttpStatus.BadRequest, "Missing assignment kind.");
            }

            string normalized = assignmentKind.Trim().Replace("_", "").Replace("-", "");
            string kind = Kinds.Keys.FirstOrDefault(name => string.Equals(name, normalized, StringComparison.OrdinalIgnoreCase));
            if (kind == null)
            {
                throw new CommandException(HttpStatus.BadRequest, "Assignment kind must be one of " + string.Join(", ", Kinds.Keys) + ".");
            }
            return kind;
        }

        private static string NormalizePolicyKind(string policyKind)
        {
            if (string.IsNullOrWhiteSpace(policyKind))
            {
                throw new CommandException(HttpStatus.BadRequest, "Missing required field 'policyKind'.");
            }

            string normalized = policyKind.Trim().ToLowerInvariant();
            if (normalized != "apparel" && normalized != "food" && normalized != "drug" && normalized != "reading")
            {
                throw new CommandException(HttpStatus.BadRequest, "Policy kind must be apparel, food, drug, or reading.");
            }
            return normalized;
        }

        private static Pawn ResolveFor(CommandContext context, string pawnId, string setting)
        {
            Pawn pawn = CommandUtil.ResolveColonyPawn(context, pawnId);
            string refusal = PawnSettingRules.Refusal(setting, PawnStanding.Of(pawn));
            if (refusal != null)
            {
                throw new CommandException(HttpStatus.Conflict, refusal);
            }
            return pawn;
        }

        private static T ParseEnum<T>(string value, string fieldName, string kind) where T : struct
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new CommandException(HttpStatus.BadRequest, "Missing required field '" + fieldName + "'.");
            }

            // Match names only; Enum.TryParse also accepts numbers and comma-separated flag lists.
            string name = Enum.GetNames(typeof(T)).FirstOrDefault(candidate => string.Equals(candidate, value.Trim(), StringComparison.OrdinalIgnoreCase));
            if (name == null)
            {
                throw new CommandException(HttpStatus.BadRequest, kind + " is invalid. Expected one of: " + string.Join(", ", Enum.GetNames(typeof(T))) + ".");
            }
            return (T)Enum.Parse(typeof(T), name);
        }

        private static T ResolvePolicy<T>(IEnumerable<T> policies, string policyId, string kind) where T : Policy
        {
            if (policies == null)
            {
                throw new CommandException(HttpStatus.Conflict, kind + " database is unavailable.");
            }

            T policy = policies.FirstOrDefault(item => PolicyIdMatches(item, policyId));
            if (policy == null)
            {
                throw new CommandException(HttpStatus.NotFound, kind + " not found.");
            }
            return policy;
        }

        private static bool PolicyIdMatches(Policy policy, string policyId)
        {
            return policy != null &&
                (string.Equals(policy.GetUniqueLoadID(), policyId, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(policy.id.ToString(), policyId, StringComparison.OrdinalIgnoreCase));
        }

        private static Area ResolveAllowedArea(Map map, string areaId)
        {
            if (string.Equals(areaId, "unrestricted", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(areaId, "none", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            foreach (Area area in map.areaManager.AllAreas)
            {
                if (!area.AssignableAsAllowed())
                {
                    continue;
                }
                if (string.Equals(PawnReadService.AllowedAreaId(area, map), areaId, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(area.ID.ToString(), areaId, StringComparison.OrdinalIgnoreCase))
                {
                    return area;
                }
            }
            throw new CommandException(HttpStatus.NotFound, "Allowed area not found.");
        }

        private static ThingDef ResolveMedicine(InventoryStockGroupDef group, string medicineDefName)
        {
            if (string.IsNullOrWhiteSpace(medicineDefName))
            {
                return null;
            }

            ThingDef medicine = CommandUtil.ResolveDef<ThingDef>(medicineDefName, "medicineDefName", "Medicine");
            if (group.thingDefs == null || !group.thingDefs.Contains(medicine))
            {
                throw new CommandException(HttpStatus.Conflict, "ThingDef is not a valid carried medicine option.");
            }
            return medicine;
        }

        // Mirrors the mode filter in ITab_Pawn_Visitor. mustBeAwake is deliberately not
        // checked: it gates when wardens run the interaction, not whether it can be selected.
        private static void ValidateInteractionMode(Pawn pawn, PrisonerInteractionModeDef interactionMode)
        {
            foreach (Func<Pawn, PrisonerInteractionModeDef, string> check in InteractionModeChecks)
            {
                string refusal = check(pawn, interactionMode);
                if (refusal != null)
                {
                    throw new CommandException(HttpStatus.Conflict, refusal);
                }
            }
        }

        // The checks in the game's order; each gives its refusal, or null when the mode passes it.
        private static readonly Func<Pawn, PrisonerInteractionModeDef, string>[] InteractionModeChecks =
        {
            WildManModeRefusal,
            RecruitableRefusal,
            BloodfeederRefusal,
            HemogenicRefusal,
            (pawn, interactionMode) => ClassicModeRefusal(interactionMode),
            AnomalyRefusal,
        };

        private static string WildManModeRefusal(Pawn pawn, PrisonerInteractionModeDef interactionMode)
        {
            return !interactionMode.allowOnWildMan && WildManUtility.IsWildMan(pawn) ? WildManRefusal(interactionMode, DefDatabase<PrisonerInteractionModeDef>.AllDefs) : null;
        }

        private static string RecruitableRefusal(Pawn pawn, PrisonerInteractionModeDef interactionMode)
        {
            return interactionMode.hideIfNotRecruitable && !pawn.guest.Recruitable ? "Interaction mode is not available for non-recruitable prisoners." : null;
        }

        private static string BloodfeederRefusal(Pawn pawn, PrisonerInteractionModeDef interactionMode)
        {
            return interactionMode.hideIfNoBloodfeeders && pawn.MapHeld != null && !ColonyHasAnyBloodfeeder(pawn.MapHeld) ? "Interaction mode requires a bloodfeeder in the colony." : null;
        }

        private static string HemogenicRefusal(Pawn pawn, PrisonerInteractionModeDef interactionMode)
        {
            return interactionMode.hideOnHemogenicPawns && ModsConfig.BiotechActive && pawn.genes != null && pawn.genes.HasActiveGene(GeneDefOf.Hemogenic) ? "Interaction mode is not available for hemogenic prisoners." : null;
        }

        private static string ClassicModeRefusal(PrisonerInteractionModeDef interactionMode)
        {
            return !interactionMode.allowInClassicIdeoMode && Find.IdeoManager != null && Find.IdeoManager.classicMode ? "Interaction mode is not available in classic ideoligion mode." : null;
        }

        // The Anomaly checks apply only with Anomaly active, as in ITab_Pawn_Visitor.
        private static string AnomalyRefusal(Pawn pawn, PrisonerInteractionModeDef interactionMode)
        {
            if (!ModsConfig.AnomalyActive)
            {
                return null;
            }
            if (interactionMode.hideIfNotStudiableAsPrisoner && !IsStudiableAsPrisoner(pawn))
            {
                return "Interaction mode requires a prisoner that can be studied.";
            }
            if (interactionMode.hideIfGrayFleshNotAppeared && (Find.Anomaly == null || !Find.Anomaly.hasSeenGrayFlesh))
            {
                return "Interaction mode is not available until gray flesh has appeared.";
            }
            return null;
        }

        // Wild people are tamed like animals, not recruited, as in game; says how, and which
        // prisoner modes they do take.
        internal static string WildManRefusal(PrisonerInteractionModeDef mode, IEnumerable<PrisonerInteractionModeDef> modes)
        {
            string[] allowed = modes
                .Where(candidate => candidate.allowOnWildMan && !candidate.isNonExclusiveInteraction)
                .OrderBy(candidate => candidate.listOrder)
                .Select(candidate => candidate.defName)
                .ToArray();
            string others = allowed.Length == 0 ? "" : " Prisoner modes wild people take: " + string.Join(", ", allowed) + ".";
            return mode.defName + " is not available for wild people: they are tamed, not recruited. Use designate_animal with action tame, and a colonist with Handling on tames them in their cell." + others;
        }

        private static bool ColonyHasAnyBloodfeeder(Map map)
        {
            return ModsConfig.BiotechActive && map.mapPawns.FreeColonistsAndPrisonersSpawned.Any(pawn => pawn.IsBloodfeeder());
        }

        private static bool IsStudiableAsPrisoner(Pawn pawn)
        {
            CompStudiable studiable = pawn.TryGetComp<CompStudiable>();
            return studiable != null && studiable.EverStudiable() && pawn.kindDef.studiableAsPrisoner && !pawn.everLostEgo;
        }

        private static ScheduleAssignment[] ParseScheduleAssignments(SetPawnScheduleAssignmentBody[] bodies)
        {
            bool[] covered = new bool[GenDate.HoursPerDay];
            List<ScheduleAssignment> assignments = new List<ScheduleAssignment>();
            for (int i = 0; i < bodies.Length; i++)
            {
                SetPawnScheduleAssignmentBody body = bodies[i];
                if (body == null)
                {
                    throw new CommandException(HttpStatus.BadRequest, "Schedule assignment at index " + i + " is null.");
                }
                if (!body.StartHour.HasValue)
                {
                    throw new CommandException(HttpStatus.BadRequest, "Missing required field 'assignments[" + i + "].startHour'.");
                }
                if (!body.EndHour.HasValue)
                {
                    throw new CommandException(HttpStatus.BadRequest, "Missing required field 'assignments[" + i + "].endHour'.");
                }

                int start = body.StartHour.Value;
                int end = body.EndHour.Value;
                if (start < 0 || start >= GenDate.HoursPerDay || end <= 0 || end > GenDate.HoursPerDay || start >= end)
                {
                    throw new CommandException(HttpStatus.BadRequest, "Schedule assignment at index " + i + " must use a half-open hour range within 0.." + GenDate.HoursPerDay + ".");
                }
                for (int hour = start; hour < end; hour++)
                {
                    if (covered[hour])
                    {
                        throw new CommandException(HttpStatus.BadRequest, "Schedule assignments overlap at hour " + hour + ".");
                    }
                    covered[hour] = true;
                }

                TimeAssignmentDef assignment = CommandUtil.ResolveDef<TimeAssignmentDef>(body.AssignmentDefName, "assignments[" + i + "].assignmentDefName", "Time assignment");
                assignments.Add(new ScheduleAssignment(start, end, assignment));
            }

            return assignments.ToArray();
        }

        [DataContract]
        private class SetPawnAssignmentBody
        {
            [DataMember(Name = "mapId")]
            public string MapId { get; set; }

            [DataMember(Name = "assignments")]
            public SetPawnScheduleAssignmentBody[] Assignments { get; set; }

            [DataMember(Name = "policyKind")]
            public string PolicyKind { get; set; }

            [DataMember(Name = "policyId")]
            public string PolicyId { get; set; }

            [DataMember(Name = "care")]
            public string Care { get; set; }

            [DataMember(Name = "enabled")]
            public bool? Enabled { get; set; }

            [DataMember(Name = "mode")]
            public string Mode { get; set; }

            [DataMember(Name = "areaId")]
            public string AreaId { get; set; }

            [DataMember(Name = "count")]
            public int? Count { get; set; }

            [DataMember(Name = "medicineDefName")]
            public string MedicineDefName { get; set; }

            [DataMember(Name = "interactionModeDefName")]
            public string InteractionModeDefName { get; set; }

            [DataMember(Name = "ideoligionId")]
            public string IdeoligionId { get; set; }

            [DataMember(Name = "masterId")]
            public string MasterId { get; set; }

            [DataMember(Name = "limits")]
            public AutoSlaughterLimits Limits { get; set; }

            [DataMember(Name = "feederId")]
            public string FeederId { get; set; }

            [DataMember(Name = "foodDefName")]
            public string FoodDefName { get; set; }

            [DataMember(Name = "accept")]
            public bool? Accept { get; set; }
        }

        [DataContract]
        private sealed class SetPawnScheduleAssignmentBody
        {
            [DataMember(Name = "startHour")]
            public int? StartHour { get; set; }

            [DataMember(Name = "endHour")]
            public int? EndHour { get; set; }

            [DataMember(Name = "assignmentDefName")]
            public string AssignmentDefName { get; set; }
        }

        private sealed class ScheduleAssignment
        {
            public readonly int StartHour;
            public readonly int EndHour;
            public readonly TimeAssignmentDef Assignment;

            public ScheduleAssignment(int startHour, int endHour, TimeAssignmentDef assignment)
            {
                StartHour = startHour;
                EndHour = endHour;
                Assignment = assignment;
            }
        }
    }
}
