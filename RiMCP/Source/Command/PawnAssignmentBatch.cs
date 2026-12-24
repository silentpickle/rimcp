using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using RiMCP.Bridge;
using RiMCP.Read;
using RiMCP.Shared;
using Verse;

namespace RiMCP.Command
{
    // set_pawn_assignments: one setting for several pawns. Each pawn goes through
    // set_pawn_assignment's own handler, and a refused pawn does not stop the rest.
    internal static partial class PawnAssignmentCommandService
    {
        private const string BatchTool = "set_pawn_assignments";
        private const int MaxBatchPawns = 100;

        // Pawns named in one list of a reply or a refusal; the count beside it covers them all.
        private const int MaxNamed = 20;

        // Freeing or killing a captive can't be taken back, so each is a choice about one of them.
        private static readonly string[] OneAtATimeKinds = { PawnSettingRules.PrisonerInteraction, PawnSettingRules.SlaveInteraction, PawnSettingRules.Containment };
        private static readonly string[] OneAtATimeModes = { "Release", "Execution", "Emancipate", "Execute" };

        public static BridgeResponse SetAssignments(BridgeRequest request, RouteMatch route)
        {
            SetPawnAssignmentsBody body = CommandUtil.ReadBody<SetPawnAssignmentsBody>(request);
            string requestId = CommandUtil.ValidateRequestId(body.RequestId);
            string kind = NormalizeAssignmentKind(body.AssignmentKind);
            string refusal = BatchRefusal(body.PawnIds, body.Filter, kind, body.InteractionModeDefName ?? body.Mode);
            if (refusal != null)
            {
                throw new CommandException(HttpStatus.BadRequest, refusal);
            }
            CommandContext context = CommandUtil.ContextFor(body.MapId);
            CommandUtil.RequireMap(context);
            RequestKey key = RequestKey.For(BatchTool, requestId, context.Map, kind, request.Body);
            return CommandReceipts.Once(context, key, () => ApplyToAll(context, kind, body));
        }

        // Why the call as a whole is refused, or null.
        internal static string BatchRefusal(string[] pawnIds, string filter, string kind, string interactionMode)
        {
            bool named = NamesPawns(pawnIds);
            if (named == !string.IsNullOrWhiteSpace(filter))
            {
                return "Give either pawnIds or filter.";
            }
            if (named && (pawnIds.Length > MaxBatchPawns || pawnIds.Any(string.IsNullOrWhiteSpace)))
            {
                return "pawnIds takes 1 to " + MaxBatchPawns + " ids, none of them empty.";
            }
            if (!named && !ReadShape.PawnFilters.Contains(filter, StringComparer.OrdinalIgnoreCase))
            {
                return "Unknown pawn filter '" + filter + "'. Supported filters: " + string.Join(", ", ReadShape.PawnFilters) + ".";
            }
            if (kind == PawnSettingRules.Banish)
            {
                return "Banishing can't be taken back, so do it one pawn at a time with set_pawn_assignment.";
            }
            bool oneAtATime = OneAtATimeKinds.Contains(kind) && OneAtATimeModes.Contains(interactionMode, StringComparer.OrdinalIgnoreCase);
            return oneAtATime ? interactionMode + " can't be taken back once done, so set it one at a time with set_pawn_assignment." : null;
        }

        // An empty list names nobody, so the filter decides.
        internal static bool NamesPawns(string[] pawnIds)
        {
            return pawnIds != null && pawnIds.Length > 0;
        }

        private static CommandResult ApplyToAll(CommandContext context, string kind, SetPawnAssignmentsBody body)
        {
            string[] ids = NamesPawns(body.PawnIds) ? body.PawnIds : PawnReadService.EveryoneIn(context.Map, body.Filter).Select(row => ReadUtil.ThingId(row.Pawn)).ToArray();
            List<PawnOutcome> outcomes = ids.Distinct().Select(id => ApplyToOne(context, id, kind, body)).ToList();
            return new CommandResult(outcomes.Any(outcome => outcome.Changed), BatchReply(kind, outcomes));
        }

        // A refused pawn is an exception from the handler, as the single tool reports it; here it
        // becomes that pawn's outcome.
        private static PawnOutcome ApplyToOne(CommandContext context, string pawnId, string kind, SetPawnAssignmentsBody body)
        {
            var outcome = new PawnOutcome { Pawn = pawnId };
            try
            {
                Pawn pawn = CommandUtil.ResolveColonyPawn(context, pawnId);
                outcome.Pawn = AgentLog.Name(pawn) + " (" + ReadUtil.ThingId(pawn) + ")";
                CommandResult result = Apply(context, pawnId, kind, body);
                outcome.Changed = result.Changed;
                outcome.Note = NoteIn(result.Data);
            }
            catch (BridgeException refused)
            {
                outcome.Refusal = refused.Message;
            }
            return outcome;
        }

        // What the single tool's reply warns of: an area the pawn ignores for now, or self-tend with Doctor work off.
        private static string NoteIn(object data)
        {
            var reply = (Dictionary<string, object>)data;
            object note;
            return reply.TryGetValue("note", out note) || reply.TryGetValue("warning", out note) ? note as string : null;
        }

        internal static Dictionary<string, object> BatchReply(string kind, List<PawnOutcome> outcomes)
        {
            return Dto.Obj(
                Dto.Field("assignmentKind", kind),
                Dto.Field("applied", outcomes.Where(outcome => outcome.Changed).Select(outcome => outcome.Pawn).ToArray()),
                Dto.Field("alreadySatisfied", outcomes.Count(outcome => !outcome.Changed && outcome.Refusal == null)),
                Dto.Field("rejectedCount", outcomes.Count(outcome => outcome.Refusal != null)),
                Dto.Field("rejected", ByReason(outcomes, outcome => outcome.Refusal)),
                Dto.Field("notes", ByReason(outcomes, outcome => outcome.Note)));
        }

        // Each reason once, with the pawns it holds for; null when there are none.
        private static object[] ByReason(IEnumerable<PawnOutcome> outcomes, Func<PawnOutcome, string> reason)
        {
            object[] groups = outcomes.Where(outcome => reason(outcome) != null).GroupBy(reason)
                .Select(group => (object)Dto.Obj(
                    Dto.Field("reason", group.Key),
                    Dto.Field("count", group.Count()),
                    Dto.Field("pawns", group.Take(MaxNamed).Select(outcome => outcome.Pawn).ToArray())))
                .ToArray();
            return groups.Length == 0 ? null : groups;
        }

        internal sealed class PawnOutcome
        {
            public string Pawn;
            public bool Changed;
            public string Refusal;
            public string Note;
        }

        [DataContract]
        private sealed class SetPawnAssignmentsBody : SetPawnAssignmentBody
        {
            [DataMember(Name = "pawnIds")]
            public string[] PawnIds { get; set; }

            [DataMember(Name = "filter")]
            public string Filter { get; set; }

            [DataMember(Name = "assignmentKind")]
            public string AssignmentKind { get; set; }

            [DataMember(Name = "requestId")]
            public string RequestId { get; set; }
        }
    }
}
