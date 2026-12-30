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
        private const string None = "none";
        private const string NotOurs = "Pawn is not a colony animal.";

        private static readonly AnimalOrder[] Orders =
        {
            new AnimalOrder { Action = "hunt", Mark = () => DesignationDefOf.Hunt, Tool = () => new Designator_Hunt(), Why = NotHunted },
            new AnimalOrder { Action = "tame", Mark = () => DesignationDefOf.Tame, Tool = () => new Designator_Tame(), Why = NotTamed },
            new AnimalOrder { Action = Slaughter, Mark = () => DesignationDefOf.Slaughter, Tool = () => new Designator_Slaughter(), Why = NotSlaughtered },
            new AnimalOrder { Action = Release, Mark = () => DesignationDefOf.ReleaseAnimalToWild, Tool = () => new Designator_ReleaseAnimalToWild(), Why = NotReleased }
        };

        // One of the game's orders on an animal. Its own tool says which animals it takes and marks them.
        // Why: docs/DESIGN.md#orders-on-animals
        private sealed class AnimalOrder
        {
            public string Action;
            public Func<DesignationDef> Mark;
            public Func<Designator> Tool;
            // Why the tool refused an animal, for when it doesn't say; null when that isn't known either.
            public Func<Pawn, string> Why;
        }

        public static BridgeResponse SetDesignation(BridgeRequest request, RouteMatch route)
        {
            string pawnId = route["pawnId"];
            SetAnimalDesignationBody body = CommandUtil.ReadBody<SetAnimalDesignationBody>(request);
            string action = NormalizeAction(body.Action);
            // Null to clear the marks.
            AnimalOrder order = Orders.FirstOrDefault(each => each.Action == action);

            CommandContext context = CommandUtil.ContextFor(body.MapId);
            CommandUtil.RequireMap(context);

            Pawn pawn = CommandUtil.ResolveSpawnedPawn(context, pawnId);
            AgentLog.About(order == null ? "Clear the orders on " + AgentLog.Name(pawn) : "Mark " + AgentLog.Name(pawn) + " to " + action, pawn);
            CommandUtil.RequireAnimalOrWildPerson(pawn);
            if (order != null && pawn.Position.Fogged(context.Map))
            {
                throw new CommandException(HttpStatus.Conflict, "Animal is in an unexplored area.");
            }

            List<DesignationDef> previous = CurrentAnimalDesignations(context.Map, pawn);
            bool changed = order == null ? previous.Count > 0 : !previous.Contains(order.Mark());
            if (changed && order == null)
            {
                RemoveAnimalDesignations(context.Map, pawn);
            }
            else if (changed)
            {
                ShownMap.During(context.Map, () => Give(order, pawn, body.Accept));
            }
            Log(order, pawn, changed);

            return CommandEnvelope.Ok(context, changed, Dto.Obj(
                Dto.Field("pawn", CommandUtil.PawnSummary(pawn)),
                Dto.Field("previousDesignations", previous.Select(def => def.defName).ToArray()),
                Dto.Field("designation", CurrentAnimalDesignation(context.Map, pawn)),
                Dto.Field("warning", action == Slaughter || action == Release ? BondWarning(pawn, action) : null)));
        }

        // The game's tool judges the animal and marks it, taking off the marks that don't go with it.
        private static void Give(AnimalOrder order, Pawn pawn, bool? accept)
        {
            Designator tool = order.Tool();
            string refusal = Refusal(order, tool, pawn);
            if (refusal != null)
            {
                throw new CommandException(HttpStatus.Conflict, refusal);
            }
            RequireFactionConsent(pawn, order.Action, accept);
            tool.DesignateThing(pawn);
        }

        // Null when the game's tool takes the animal; else its reason, or ours where it gives none.
        private static string Refusal(AnimalOrder order, Designator tool, Pawn pawn)
        {
            AcceptanceReport report = tool.CanDesignateThing(pawn);
            if (report.Accepted)
            {
                return null;
            }
            return string.IsNullOrWhiteSpace(report.Reason) ? order.Why(pawn) ?? OrderReasons.Unsaid : report.Reason.StripTags();
        }

        private static void Log(AnimalOrder order, Pawn pawn, bool changed)
        {
            string name = AgentLog.Name(pawn);
            if (changed)
            {
                AgentLog.Done(order == null ? "Cleared the orders on " + name : "Marked " + name + " to " + order.Action, pawn);
                return;
            }
            AgentLog.NoChange(order == null ? name + " had no orders" : name + " was already marked to " + order.Action, pawn);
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
            var changedDefs = allTrainables.Where(def => previousWanted[def.defName] != currentWanted[def.defName]).ToList();
            object[] changedTrainables = changedDefs
                .Select(def => Dto.Obj(
                    Dto.Field("trainable", CommandUtil.DefSummary(def)),
                    Dto.Field("previousWanted", previousWanted[def.defName]),
                    Dto.Field("wanted", currentWanted[def.defName])))
                .ToArray();

            List<string> trainingChanges = changedDefs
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
            if (normalized != None && Orders.All(order => order.Action != normalized))
            {
                throw new CommandException(HttpStatus.BadRequest, "Animal designation action must be hunt, tame, slaughter, release, or none.");
            }
            return normalized;
        }

        private static string NotHunted(Pawn pawn)
        {
            if (pawn.IsColonyAnimal)
            {
                return "Colony animals cannot be designated for hunting; use slaughter instead.";
            }
            if (pawn.IsPrisonerInPrisonCell())
            {
                return "Animal is a prisoner in a prison cell.";
            }
            return pawn.Faction?.def.humanlikeFaction == true ? "Animal belongs to another faction; hunting it would harm relations." : null;
        }

        private static string NotTamed(Pawn pawn)
        {
            if (pawn.IsColonyAnimal)
            {
                return "Colony animals are already tamed.";
            }
            return pawn.health.hediffSet.HasHediff(HediffDefOf.Scaria) ? "Animals with scaria cannot be tamed." : "Animal cannot be tamed.";
        }

        private static string NotSlaughtered(Pawn pawn)
        {
            if (!pawn.IsColonyAnimal)
            {
                return NotOurs;
            }
            return pawn.InAggroMentalState ? "Animal is in an aggressive mental state." : null;
        }

        private static string NotReleased(Pawn pawn)
        {
            if (!pawn.IsColonyAnimal)
            {
                return NotOurs;
            }
            return pawn.RaceProps.canReleaseToWild ? null : "The game does not let this kind of animal be released to the wild.";
        }

        private static List<DesignationDef> CurrentAnimalDesignations(Map map, Pawn pawn)
        {
            return AnimalDesignationDefs().Where(def => map.designationManager.DesignationOn(pawn, def) != null).ToList();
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

        private static IEnumerable<DesignationDef> AnimalDesignationDefs()
        {
            return Orders.Select(order => order.Mark());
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
