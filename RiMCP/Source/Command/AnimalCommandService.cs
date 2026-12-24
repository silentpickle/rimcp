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
    internal static class AnimalCommandService
    {
        private const string Slaughter = "slaughter";
        private const string Release = "release";

        public static BridgeResponse SetDesignation(BridgeRequest request, RouteMatch route)
        {
            string pawnId = route["pawnId"];
            SetAnimalDesignationBody body = CommandUtil.ReadBody<SetAnimalDesignationBody>(request);
            string action = NormalizeAction(body.Action);

            CommandContext context = CommandUtil.ContextFor(body.MapId);
            CommandUtil.RequireMap(context);

            Pawn pawn = CommandUtil.ResolveSpawnedPawn(context, pawnId);
            string animalOrder = action == "none" ? "Clear the orders on " + AgentLog.Name(pawn) : "Mark " + AgentLog.Name(pawn) + " to " + action;
            AgentLog.About(animalOrder, pawn);
            CommandUtil.RequireAnimalOrWildPerson(pawn);

            DesignationDef target = DesignationForAction(action);
            ValidateDesignationAction(context.Map, pawn, action);
            RequireFactionConsent(pawn, action, body.Accept);

            List<DesignationDef> previous = CurrentAnimalDesignations(context.Map, pawn);
            bool hadTarget = target != null && previous.Contains(target);
            bool hadOnlyTarget = target != null && hadTarget && previous.Count == 1;
            bool changed = target == null ? previous.Count > 0 : !hadOnlyTarget;

            if (changed)
            {
                RemoveAnimalDesignations(context.Map, pawn);
                if (target != null)
                {
                    context.Map.designationManager.AddDesignation(new Designation(new LocalTargetInfo(pawn), target, null));
                }
                AgentLog.Done(target == null ? "Cleared the orders on " + AgentLog.Name(pawn) : "Marked " + AgentLog.Name(pawn) + " to " + action, pawn);
            }
            else
            {
                AgentLog.NoChange(target == null ? AgentLog.Name(pawn) + " had no orders" : AgentLog.Name(pawn) + " was already marked to " + action, pawn);
            }

            return CommandEnvelope.Ok(context, changed, Dto.Obj(
                Dto.Field("pawn", CommandUtil.PawnSummary(pawn)),
                Dto.Field("previousDesignations", previous.Select(def => def.defName).ToArray()),
                Dto.Field("designation", CurrentAnimalDesignation(context.Map, pawn)),
                Dto.Field("warning", action == Slaughter || action == Release ? BondWarning(pawn, action) : null)));
        }

        // The Animals tab asks before the colony kills or frees an animal that belongs to another faction.
        private static void RequireFactionConsent(Pawn pawn, string action, bool? accept)
        {
            if ((action != Slaughter && action != Release) || pawn.HomeFaction == null || pawn.HomeFaction == Faction.OfPlayer)
            {
                return;
            }
            string question = action == Slaughter ? "AnimalSlaughterConfirm" : "AnimalReleaseConfirm";
            Consent.Require(accept, question.Translate(pawn.Named("PAWN"), pawn.HomeFaction.Named("FACTION")).Resolve().StripTags());
        }

        // The message the game shows when the animal is bonded to someone, or null.
        private static string BondWarning(Pawn pawn, string action)
        {
            Pawn bonded = pawn.relations?.GetFirstDirectRelationPawn(PawnRelationDefOf.Bond, other => !other.Dead);
            if (bonded == null)
            {
                return null;
            }
            string message = action == Slaughter ? "MessageSlaughteringBondedAnimal" : "MessageReleaseBondedAnimal";
            return message.Translate(pawn.LabelShort, bonded.LabelShort, pawn.Named("DESIGNATED"), bonded.Named("BONDED")).Resolve().StripTags();
        }

        public static BridgeResponse SetTraining(BridgeRequest request, RouteMatch route)
        {
            string pawnId = route["pawnId"];
            SetAnimalTrainingBody body = CommandUtil.ReadBody<SetAnimalTrainingBody>(request);
            if (body.Assignments == null || body.Assignments.Length == 0)
            {
                throw new CommandException(HttpStatus.BadRequest, "Missing required field 'assignments'.");
            }

            CommandContext context = CommandUtil.ContextFor(body.MapId);
            CommandUtil.RequireMap(context);

            Pawn pawn = CommandUtil.ResolveSpawnedPawn(context, pawnId);
            AgentLog.About("Change " + AgentLog.Name(pawn) + "'s training", pawn);
            CommandUtil.RequireColonyAnimal(pawn);
            if (pawn.training == null)
            {
                throw new CommandException(HttpStatus.Conflict, "Animal has no training tracker.");
            }

            List<TrainableDef> allTrainables = DefDatabase<TrainableDef>.AllDefsListForReading
                .OrderBy(def => def.listPriority)
                .ThenBy(def => def.defName)
                .ToList();
            Dictionary<string, bool> previousWanted = WantedByDefName(pawn, allTrainables);
            List<TrainingAssignment> assignments = ParseTrainingAssignments(pawn, body.Assignments);

            foreach (TrainingAssignment assignment in assignments)
            {
                pawn.training.SetWantedRecursive(assignment.Trainable, assignment.Wanted);
            }

            Dictionary<string, bool> currentWanted = WantedByDefName(pawn, allTrainables);
            object[] changedTrainables = allTrainables
                .Where(def => previousWanted[def.defName] != currentWanted[def.defName])
                .Select(def => Dto.Obj(
                    Dto.Field("trainable", CommandUtil.DefSummary(def)),
                    Dto.Field("previousWanted", previousWanted[def.defName]),
                    Dto.Field("wanted", currentWanted[def.defName])))
                .ToArray();

            List<string> trainingChanges = allTrainables
                .Where(def => previousWanted[def.defName] != currentWanted[def.defName])
                .Select(def => ReadUtil.DefLabel(def) + (currentWanted[def.defName] ? " on" : " off"))
                .ToList();
            if (trainingChanges.Count > 0)
            {
                AgentLog.Done("Set " + AgentLog.Name(pawn) + "'s training: " + string.Join(", ", trainingChanges.ToArray()), pawn);
            }
            else
            {
                AgentLog.NoChange(AgentLog.Name(pawn) + "'s training was already set", pawn);
            }
            return CommandEnvelope.Ok(context, changedTrainables.Length > 0, Dto.Obj(
                Dto.Field("pawn", CommandUtil.PawnSummary(pawn)),
                Dto.Field("previousTraining", PawnReadService.SerializeTraining(pawn, previousWanted)),
                Dto.Field("training", PawnReadService.SerializeTraining(pawn)),
                Dto.Field("changedTrainables", changedTrainables)));
        }

        private static string NormalizeAction(string action)
        {
            if (string.IsNullOrWhiteSpace(action))
            {
                throw new CommandException(HttpStatus.BadRequest, "Missing required field 'action'.");
            }
            string normalized = action.Trim().ToLowerInvariant();
            if (normalized != "hunt" && normalized != "tame" && normalized != Slaughter && normalized != Release && normalized != "none")
            {
                throw new CommandException(HttpStatus.BadRequest, "Animal designation action must be hunt, tame, slaughter, release, or none.");
            }
            return normalized;
        }

        private static DesignationDef DesignationForAction(string action)
        {
            switch (action)
            {
                case "hunt":
                    return DesignationDefOf.Hunt;
                case "tame":
                    return DesignationDefOf.Tame;
                case Slaughter:
                    return DesignationDefOf.Slaughter;
                case Release:
                    return DesignationDefOf.ReleaseAnimalToWild;
                default:
                    return null;
            }
        }

        // Mirrors CanDesignateThing on Designator_Hunt, Designator_Tame, Designator_Slaughter and Designator_ReleaseAnimalToWild.
        private static void ValidateDesignationAction(Map map, Pawn pawn, string action)
        {
            if (action != "none" && pawn.Position.Fogged(map))
            {
                throw new CommandException(HttpStatus.Conflict, "Animal is in an unexplored area.");
            }
            switch (action)
            {
                case "hunt":
                    if (pawn.IsColonyAnimal)
                    {
                        throw new CommandException(HttpStatus.Conflict, "Colony animals cannot be designated for hunting; use slaughter instead.");
                    }
                    if (pawn.Faction != null && pawn.Faction.def.humanlikeFaction)
                    {
                        throw new CommandException(HttpStatus.Conflict, "Animal belongs to another faction; hunting it would harm relations.");
                    }
                    if (pawn.IsPrisonerInPrisonCell())
                    {
                        throw new CommandException(HttpStatus.Conflict, "Animal is a prisoner in a prison cell.");
                    }
                    return;
                case "tame":
                    if (pawn.IsColonyAnimal)
                    {
                        throw new CommandException(HttpStatus.Conflict, "Colony animals are already tamed.");
                    }
                    if (!TameUtility.CanTame(pawn))
                    {
                        throw new CommandException(HttpStatus.Conflict, "Animal cannot be tamed.");
                    }
                    if (pawn.health.hediffSet.HasHediff(HediffDefOf.Scaria))
                    {
                        throw new CommandException(HttpStatus.Conflict, "Animals with scaria cannot be tamed.");
                    }
                    return;
                case Release:
                case Slaughter:
                    ValidateLoss(pawn, action);
                    return;
                default:
                    return;
            }
        }

        // Slaughtering or releasing one of the colony's own.
        private static void ValidateLoss(Pawn pawn, string action)
        {
            CommandUtil.RequireColonyAnimal(pawn);
            if (action == Release && !pawn.RaceProps.canReleaseToWild)
            {
                throw new CommandException(HttpStatus.Conflict, "The game does not let this kind of animal be released to the wild.");
            }
            if (action == Slaughter && pawn.InAggroMentalState)
            {
                throw new CommandException(HttpStatus.Conflict, "Animal is in an aggressive mental state.");
            }
        }

        private static List<DesignationDef> CurrentAnimalDesignations(Map map, Pawn pawn)
        {
            List<DesignationDef> defs = new List<DesignationDef>();
            foreach (DesignationDef def in AnimalDesignationDefs())
            {
                if (map.designationManager.DesignationOn(pawn, def) != null)
                {
                    defs.Add(def);
                }
            }
            return defs;
        }

        private static object CurrentAnimalDesignation(Map map, Pawn pawn)
        {
            List<DesignationDef> defs = CurrentAnimalDesignations(map, pawn);
            return defs.Count == 0
                ? null
                : SummaryDto.Def(defs[0]);
        }

        private static void RemoveAnimalDesignations(Map map, Pawn pawn)
        {
            foreach (DesignationDef def in AnimalDesignationDefs())
            {
                map.designationManager.TryRemoveDesignationOn(pawn, def);
            }
        }

        private static DesignationDef[] AnimalDesignationDefs()
        {
            return new[]
            {
                DesignationDefOf.Hunt,
                DesignationDefOf.Tame,
                DesignationDefOf.Slaughter,
                DesignationDefOf.ReleaseAnimalToWild
            };
        }

        private static List<TrainingAssignment> ParseTrainingAssignments(Pawn pawn, SetAnimalTrainingAssignmentBody[] bodies)
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<TrainingAssignment> assignments = new List<TrainingAssignment>();
            for (int i = 0; i < bodies.Length; i++)
            {
                SetAnimalTrainingAssignmentBody body = bodies[i];
                if (body == null)
                {
                    throw new CommandException(HttpStatus.BadRequest, "Training assignment at index " + i + " is null.");
                }
                if (!body.Wanted.HasValue)
                {
                    throw new CommandException(HttpStatus.BadRequest, "Missing required field 'assignments[" + i + "].wanted'.");
                }

                TrainableDef trainable = CommandUtil.ResolveDef<TrainableDef>(body.TrainableDefName, "assignments[" + i + "].trainableDefName", "Trainable");
                if (!seen.Add(trainable.defName))
                {
                    throw new CommandException(HttpStatus.BadRequest, "Duplicate training assignment for '" + trainable.defName + "'.");
                }
                if (body.Wanted.Value && !pawn.training.GetWanted(trainable))
                {
                    AcceptanceReport report = pawn.training.CanAssignToTrain(trainable);
                    if (!report.Accepted)
                    {
                        throw new CommandException(HttpStatus.Conflict, "Trainable cannot be assigned: " + report.Reason);
                    }
                }

                assignments.Add(new TrainingAssignment(trainable, body.Wanted.Value));
            }
            return assignments;
        }

        private static Dictionary<string, bool> WantedByDefName(Pawn pawn, List<TrainableDef> trainables)
        {
            Dictionary<string, bool> wanted = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (TrainableDef trainable in trainables)
            {
                wanted[trainable.defName] = pawn.training.GetWanted(trainable);
            }
            return wanted;
        }

        [DataContract]
        private sealed class SetAnimalDesignationBody
        {
            [DataMember(Name = "mapId")]
            public string MapId { get; set; }

            [DataMember(Name = "action")]
            public string Action { get; set; }

            [DataMember(Name = "accept")]
            public bool? Accept { get; set; }
        }

        [DataContract]
        private sealed class SetAnimalTrainingBody
        {
            [DataMember(Name = "mapId")]
            public string MapId { get; set; }

            [DataMember(Name = "assignments")]
            public SetAnimalTrainingAssignmentBody[] Assignments { get; set; }
        }

        [DataContract]
        private sealed class SetAnimalTrainingAssignmentBody
        {
            [DataMember(Name = "trainableDefName")]
            public string TrainableDefName { get; set; }

            [DataMember(Name = "wanted")]
            public bool? Wanted { get; set; }
        }

        private sealed class TrainingAssignment
        {
            public readonly TrainableDef Trainable;
            public readonly bool Wanted;

            public TrainingAssignment(TrainableDef trainable, bool wanted)
            {
                Trainable = trainable;
                Wanted = wanted;
            }
        }
    }
}
