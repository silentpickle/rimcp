using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Read;
using RiMCP.Util;
using Verse;

namespace RiMCP.Command
{
    // set_operation: the Health tab's Operations list. Operations are booked by the call the tab makes.
    // Why: docs/DESIGN.md#operations
    internal static class SurgeryCommandService
    {
        private const string Tool = "set_operation";
        private const string AddAction = "add";
        private const string MoveAction = "move";

        private static readonly Dictionary<string, Func<Pawn, SetOperationBody, CommandResult>> Actions = new Dictionary<string, Func<Pawn, SetOperationBody, CommandResult>>
        {
            { AddAction, Add },
            { "remove", Remove },
            { MoveAction, Move },
            { "suspend", (pawn, body) => Suspend(pawn, body, true) },
            { "resume", (pawn, body) => Suspend(pawn, body, false) }
        };

        public static BridgeResponse Set(BridgeRequest request, RouteMatch route)
        {
            SetOperationBody body = CommandUtil.ReadBody<SetOperationBody>(request);
            string invalid = Invalid(body);
            if (invalid != null)
            {
                throw new CommandException(HttpStatus.BadRequest, invalid);
            }
            string requestId = CommandUtil.ValidateRequestId(body.RequestId);
            CommandContext context = CommandUtil.ContextFor(body.MapId);
            CommandUtil.RequireMap(context);
            string pawnId = route["pawnId"];
            if (body.Preview)
            {
                return CommandEnvelope.Ok(context, false, Preview(CommandUtil.ResolveSpawnedPawn(context, pawnId), body));
            }
            RequestKey key = RequestKey.For(Tool, requestId, context.Map, pawnId, body.Action, body.Id, body.Recipe, body.Part, body.Position, body.Accept);
            return CommandReceipts.Once(context, key, () => Run(CommandUtil.ResolveSpawnedPawn(context, pawnId), body));
        }

        // Null when the arguments fit the action.
        private static string Invalid(SetOperationBody body)
        {
            if (body.Action == null || !Actions.ContainsKey(body.Action))
            {
                return "Field 'action' must be one of " + string.Join(", ", Actions.Keys.ToArray()) + ".";
            }
            if (body.Action == AddAction)
            {
                return string.IsNullOrWhiteSpace(body.Recipe) ? "Action add needs recipe, from list_operations' offered rows." : null;
            }
            if (body.Preview)
            {
                return "Only action add has a preview.";
            }
            if (string.IsNullOrWhiteSpace(body.Id))
            {
                return "Action " + body.Action + " needs id, from list_operations' booked rows.";
            }
            return body.Action == MoveAction && !body.Position.HasValue ? "Action move needs position, from 1." : null;
        }

        private static CommandResult Run(Pawn pawn, SetOperationBody body)
        {
            AgentLog.About("Change " + AgentLog.Name(pawn) + "'s operations", pawn);
            return Actions[body.Action](pawn, body);
        }

        private static Dictionary<string, object> Preview(Pawn pawn, SetOperationBody body)
        {
            SurgeryOption option = Offered(pawn, body);
            List<OperationWarning> warnings = OperationWarnings.For(pawn, option.Recipe, option.Part);
            SurgeryDoctor doctor = new SurgeryDoctors(pawn).Best(option.Recipe, option.Part);
            return Dto.Obj(
                Dto.Field("preview", true),
                Dto.Field("patient", SurgeryReadService.Patient(pawn)),
                Dto.Field("recipe", option.Recipe.defName),
                Dto.Field("label", option.Label),
                Dto.Field("part", SurgeryOptions.PartRow(pawn, option.Part)),
                Dto.Field("needsAccept", warnings.Any(warning => warning.NeedsAccept)),
                Dto.Field("warnings", Rows(warnings)),
                Dto.Field("doctor", doctor == null ? null : doctor.Row()),
                Dto.Field("deathIfFailsPercent", SurgeryDoctors.DeathIfFailsPercent(pawn, option.Recipe)),
                Dto.Field("noDoctor", doctor == null ? (object)true : null));
        }

        private static object[] Rows(IEnumerable<OperationWarning> warnings)
        {
            return warnings.Select(warning => warning.Row()).ToArray();
        }

        private static CommandResult Add(Pawn pawn, SetOperationBody body)
        {
            SurgeryOption option = Offered(pawn, body);
            List<OperationWarning> warnings = OperationWarnings.For(pawn, option.Recipe, option.Part);
            string refusal = OperationWarnings.AcceptRefusal(warnings, body.Accept);
            if (refusal != null)
            {
                throw new CommandException(HttpStatus.Conflict, refusal);
            }
            // With its messages on, the game opens a window when nobody has the skill; the warning says so instead.
            bool sendMessages = warnings.All(warning => warning.Kind != OperationWarnings.NoSkill);
            Bill_Medical bill = HealthCardUtility.CreateSurgeryBill(pawn, option.Recipe, option.Part, null, sendMessages);
            AgentLog.Done("Booked the operation '" + GameText.Clean(bill.LabelCap) + "' on " + AgentLog.Name(pawn), pawn);
            return Changed(pawn, bill.GetUniqueLoadID(), warnings);
        }

        private static CommandResult Remove(Pawn pawn, SetOperationBody body)
        {
            Bill_Medical bill = Booked(pawn, body.Id);
            string label = GameText.Clean(bill.LabelCap);
            pawn.BillStack.Delete(bill);
            AgentLog.Done("Cancelled the operation '" + label + "' on " + AgentLog.Name(pawn), pawn);
            return Changed(pawn, body.Id);
        }

        private static CommandResult Move(Pawn pawn, SetOperationBody body)
        {
            Bill_Medical bill = Booked(pawn, body.Id);
            int offset = MoveOffset(pawn.BillStack.IndexOf(bill), pawn.BillStack.Count, body.Position.Value);
            if (offset == 0)
            {
                return Unchanged(pawn, bill, "already in that place");
            }
            pawn.BillStack.Reorder(bill, offset);
            AgentLog.Done("Moved the operation '" + GameText.Clean(bill.LabelCap) + "' on " + AgentLog.Name(pawn) + " to place " + body.Position.Value, pawn);
            return Changed(pawn, body.Id);
        }

        // How far the game's Reorder moves an operation at index to reach a place counted from 1.
        private static int MoveOffset(int index, int count, int position)
        {
            if (position < 1 || position > count)
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'position' must be from 1 to " + count + ", the number of booked operations.");
            }
            return position - 1 - index;
        }

        private static CommandResult Suspend(Pawn pawn, SetOperationBody body, bool suspended)
        {
            Bill_Medical bill = Booked(pawn, body.Id);
            if (bill.suspended == suspended)
            {
                return Unchanged(pawn, bill, suspended ? "already suspended" : "not suspended");
            }
            bill.suspended = suspended;
            AgentLog.Done((suspended ? "Suspended" : "Resumed") + " the operation '" + GameText.Clean(bill.LabelCap) + "' on " + AgentLog.Name(pawn), pawn);
            return Changed(pawn, body.Id);
        }

        private static CommandResult Changed(Pawn pawn, string id, List<OperationWarning> warnings = null)
        {
            return new CommandResult(true, Dto.Obj(
                Dto.Field("id", id),
                Dto.Field("warnings", warnings == null || warnings.Count == 0 ? null : Rows(warnings)),
                Dto.Field("patient", SurgeryReadService.Patient(pawn)),
                Dto.Field("booked", SurgeryReadService.BookedRows(pawn))));
        }

        private static CommandResult Unchanged(Pawn pawn, Bill_Medical bill, string state)
        {
            AgentLog.NoChange("The operation '" + GameText.Clean(bill.LabelCap) + "' on " + AgentLog.Name(pawn) + " was " + state, pawn);
            return new CommandResult(false, Changed(pawn, bill.GetUniqueLoadID()).Data);
        }

        private static Bill_Medical Booked(Pawn pawn, string id)
        {
            Bill_Medical bill = SurgeryReadService.Bills(pawn).FirstOrDefault(each => each.GetUniqueLoadID() == id);
            if (bill == null)
            {
                throw new CommandException(HttpStatus.NotFound, "No booked operation '" + id + "' on this pawn: it may be done or cancelled. list_operations gives the booked ones.");
            }
            return bill;
        }

        // The Health tab's line for this recipe and part, refused as the tab would.
        private static SurgeryOption Offered(Pawn pawn, SetOperationBody body)
        {
            string refusal = SurgeryOptions.TabRefusal(pawn);
            if (refusal != null)
            {
                throw new CommandException(HttpStatus.Conflict, refusal);
            }
            if (pawn.BillStack.Count >= BillStack.MaxCount)
            {
                throw new CommandException(HttpStatus.Conflict, "This pawn already has the most operations the game allows, " + BillStack.MaxCount + ".");
            }
            RecipeDef recipe = CommandUtil.ResolveDef<RecipeDef>(body.Recipe, "recipe", "Operation");
            if (recipe.Worker is Recipe_ImplantXenogerm || recipe.Worker is Recipe_ImplantEmbryo)
            {
                throw new CommandException(HttpStatus.Conflict, "The game books this from the xenogerm or embryo itself: press its implant button (list_gizmos and use_gizmo with its id), then pick the patient with answer_dialog.");
            }
            List<SurgeryOption> options = SurgeryOptions.For(pawn).Where(option => option.Recipe == recipe).ToList();
            if (options.Count == 0)
            {
                throw new CommandException(HttpStatus.Conflict, "The game doesn't offer " + recipe.LabelCap + " on " + pawn.LabelShortCap + ": " + SurgeryOptions.WhyNotOffered(pawn, recipe) + ".");
            }
            return Pick(pawn, options, body.Part);
        }

        private static SurgeryOption Pick(Pawn pawn, List<SurgeryOption> options, int? part)
        {
            SurgeryOption picked = options.FirstOrDefault(option => PartIndex(pawn, option.Part) == part);
            if (picked == null)
            {
                string offered = string.Join(", ", options.Where(option => option.Part != null).Select(option => PartIndex(pawn, option.Part) + " (" + option.Part.Label + ")").ToArray());
                throw new CommandException(HttpStatus.BadRequest, offered.Length == 0 ? "This operation takes no part." : "Field 'part' must be one this operation is offered on: " + offered + ".");
            }
            if (picked.Disabled != null)
            {
                throw new CommandException(HttpStatus.Conflict, picked.Label + ": " + picked.Disabled + ".");
            }
            return picked;
        }

        private static int? PartIndex(Pawn pawn, BodyPartRecord part)
        {
            return part == null ? (int?)null : pawn.RaceProps.body.GetIndexOfPart(part);
        }

        [DataContract]
        private sealed class SetOperationBody
        {
            [DataMember(Name = "mapId")] public string MapId { get; set; }
            [DataMember(Name = "action")] public string Action { get; set; }
            [DataMember(Name = "id")] public string Id { get; set; }
            [DataMember(Name = "recipe")] public string Recipe { get; set; }
            [DataMember(Name = "part")] public int? Part { get; set; }
            [DataMember(Name = "position")] public int? Position { get; set; }
            [DataMember(Name = "preview")] public bool Preview { get; set; }
            [DataMember(Name = "accept")] public bool Accept { get; set; }
            [DataMember(Name = "requestId")] public string RequestId { get; set; }
        }
    }
}
