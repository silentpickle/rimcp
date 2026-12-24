using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using RiMCP.Bridge;
using RiMCP.Read;
using Verse;

namespace RiMCP.Command
{
    // order_pawns: several order_pawn calls in one request, given in order with the same checks.
    // Each entry gets order_pawn's own result, or the reason it was refused; one refusal does not
    // stop the rest. An item claimed by an earlier equip or wear entry is refused for later ones.
    internal static partial class PawnOrderCommandService
    {
        public const int MaxBatchOrders = 20;
        private const string BatchTool = "order_pawns";
        private const string RejectedOutcome = "rejected";
        internal const string WaitingOutcome = "awaitingInput";
        private static readonly HashSet<string> ClaimingOrders = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "equip", "wear" };

        public static BridgeResponse OrderPawns(BridgeRequest request, RouteMatch route)
        {
            OrderPawnsBody body = CommandUtil.ReadBody<OrderPawnsBody>(request);
            string requestId = CommandUtil.ValidateRequestId(body.RequestId);
            RequireBatch(body.Orders);
            CommandContext context = CommandUtil.ContextFor(body.MapId);
            CommandUtil.RequireCurrentMap(context);
            RequestKey key = RequestKey.For(BatchTool, requestId, context.Map, body.Orders.Select(Fingerprint).ToArray());
            return CommandReceipts.Once(context, key, () => GiveAll(context, body.MapId, body.Orders));
        }

        private static void RequireBatch(OrderEntryBody[] orders)
        {
            if (orders == null || orders.Length == 0)
            {
                throw new CommandException(HttpStatus.BadRequest, "Missing required field 'orders'.");
            }
            if (orders.Length > MaxBatchOrders)
            {
                throw new CommandException(HttpStatus.BadRequest, "Give at most " + MaxBatchOrders + " orders per call.");
            }
            if (orders.Any(entry => entry == null || string.IsNullOrWhiteSpace(entry.PawnId) || string.IsNullOrWhiteSpace(entry.Order)))
            {
                throw new CommandException(HttpStatus.BadRequest, "Every entry in 'orders' needs pawnId and order.");
            }
        }

        private static string Fingerprint(OrderEntryBody entry)
        {
            return string.Join(",", new[] { entry.PawnId, entry.Order, entry.TargetId, entry.X.ToString(), entry.Z.ToString(), (entry.Queue == true).ToString() });
        }

        private static CommandResult GiveAll(CommandContext context, string mapId, OrderEntryBody[] orders)
        {
            Dictionary<string, int> claims = new Dictionary<string, int>();
            List<OrderOutcome> outcomes = new List<OrderOutcome>();
            for (int index = 0; index < orders.Length; index++)
            {
                outcomes.Add(GiveEntry(context, mapId, orders[index], index, claims));
            }
            int given = outcomes.Count(outcome => outcome.Given);
            int waiting = outcomes.Count(outcome => outcome.Waiting);
            return new CommandResult(outcomes.Any(outcome => outcome.Changed), Dto.Obj(
                Dto.Field("given", given),
                Dto.Field("waiting", waiting == 0 ? (int?)null : waiting),
                Dto.Field("refused", outcomes.Count - given - waiting),
                Dto.Field("refusals", OrderRefusals.Group(outcomes.Where(outcome => outcome.Refusal != null)
                    .Select(outcome => new OrderRefusals.Refusal(outcome.Index, PawnName(context.Map, orders[outcome.Index].PawnId), outcome.Refusal)))),
                Dto.Field("warnings", LiftWarnings(outcomes)),
                Dto.Field("results", outcomes.Select(outcome => outcome.Dto).ToArray())));
        }

        // Each order's warnings, moved from its result to the top of the reply, where they are seen.
        internal static object[] LiftWarnings(IEnumerable<OrderOutcome> outcomes)
        {
            List<object> lifted = new List<object>();
            foreach (OrderOutcome outcome in outcomes)
            {
                object result;
                outcome.Dto.TryGetValue("result", out result);
                Dictionary<string, object> data = result as Dictionary<string, object>;
                object warnings = null;
                if (data == null || !data.TryGetValue("warnings", out warnings))
                {
                    continue;
                }
                data.Remove("warnings");
                lifted.Add(Dto.Obj(Dto.Field("order", outcome.Index), Dto.Field("pawnId", outcome.Dto["pawnId"]), Dto.Field("warnings", warnings)));
            }
            return lifted.Count == 0 ? null : lifted.ToArray();
        }

        private static string PawnName(Map map, string pawnId)
        {
            Pawn pawn = PawnReadService.FindPawn(map, pawnId);
            return pawn == null ? pawnId : AgentLog.Name(pawn);
        }

        // Give reports some refusals, such as a target out of range, as outcome "rejected" with a
        // reason in its result rather than by throwing, so both count as not given.
        internal static string RejectedReason(Dictionary<string, object> data)
        {
            object outcome;
            object reason;
            data.TryGetValue("outcome", out outcome);
            data.TryGetValue("reason", out reason);
            return (outcome as string) == RejectedOutcome ? reason as string ?? "" : null;
        }

        private static OrderOutcome GiveEntry(CommandContext context, string mapId, OrderEntryBody entry, int index, Dictionary<string, int> claims)
        {
            string conflict = ClaimConflict(entry, claims);
            if (conflict != null)
            {
                return OrderOutcome.Refused(index, entry.PawnId, HttpStatus.Conflict, conflict);
            }
            PawnOrder order = Orders.FirstOrDefault(candidate => string.Equals(candidate.Name, entry.Order.Trim(), StringComparison.OrdinalIgnoreCase));
            if (order == null)
            {
                return OrderOutcome.Refused(index, entry.PawnId, HttpStatus.BadRequest, "order must be one of: " + string.Join(", ", Orders.Select(candidate => candidate.Name).ToArray()) + ".");
            }
            bool queue = entry.Queue == true;
            if (queue && order.QueuedJob == null)
            {
                return OrderOutcome.Refused(index, entry.PawnId, HttpStatus.BadRequest, "A " + order.Name + " order cannot be queued.");
            }
            OrderOutcome given = GiveChecked(context, order, ToBody(mapId, entry), entry.PawnId, queue, index);
            if (given.Refusal == null)
            {
                Claim(entry, index, claims);
            }
            return given;
        }

        // Give throws a BridgeException for a refusal, as order_pawn reports it; here it becomes
        // this entry's outcome so the remaining orders are still given.
        private static OrderOutcome GiveChecked(CommandContext context, PawnOrder order, OrderPawnBody body, string pawnId, bool queue, int index)
        {
            try
            {
                CommandResult result = Give(context, order, body, pawnId, queue);
                return new OrderOutcome(index, result.Changed, RejectedReason((Dictionary<string, object>)result.Data), Dto.Obj(Dto.Field("index", index), Dto.Field("pawnId", pawnId), Dto.Field("result", result.Data)));
            }
            catch (BridgeException ex)
            {
                return OrderOutcome.Refused(index, pawnId, ex.StatusCode, ex.Message);
            }
        }

        private static string ClaimConflict(OrderEntryBody entry, Dictionary<string, int> claims)
        {
            int earlier;
            if (!ClaimingOrders.Contains(entry.Order.Trim()) || entry.TargetId == null || !claims.TryGetValue(entry.TargetId, out earlier))
            {
                return null;
            }
            return "Item " + entry.TargetId + " is already claimed by orders[" + earlier + "] in this call.";
        }

        private static void Claim(OrderEntryBody entry, int index, Dictionary<string, int> claims)
        {
            if (ClaimingOrders.Contains(entry.Order.Trim()) && entry.TargetId != null && !claims.ContainsKey(entry.TargetId))
            {
                claims[entry.TargetId] = index;
            }
        }

        private static OrderPawnBody ToBody(string mapId, OrderEntryBody entry)
        {
            return new OrderPawnBody { MapId = mapId, Order = entry.Order, TargetId = entry.TargetId, X = entry.X, Z = entry.Z, Queue = entry.Queue };
        }

        [DataContract]
        private sealed class OrderPawnsBody
        {
            [DataMember(Name = "mapId")]
            public string MapId { get; set; }

            [DataMember(Name = "orders")]
            public OrderEntryBody[] Orders { get; set; }

            [DataMember(Name = "requestId")]
            public string RequestId { get; set; }
        }

        [DataContract]
        private sealed class OrderEntryBody
        {
            [DataMember(Name = "pawnId")]
            public string PawnId { get; set; }

            [DataMember(Name = "order")]
            public string Order { get; set; }

            [DataMember(Name = "targetId")]
            public string TargetId { get; set; }

            [DataMember(Name = "x")]
            public int? X { get; set; }

            [DataMember(Name = "z")]
            public int? Z { get; set; }

            [DataMember(Name = "queue")]
            public bool? Queue { get; set; }
        }
    }

    // One entry's outcome in a batch call: its dto, and whether it changed the game.
    internal sealed class BatchOutcome
    {
        public readonly bool Changed;
        public readonly Dictionary<string, object> Dto;

        public BatchOutcome(bool changed, Dictionary<string, object> dto)
        {
            Changed = changed;
            Dto = dto;
        }
    }

    // One order's outcome in order_pawns: given, refused with Refusal, or waiting for the answer to a
    // question in its result's dialogs.
    internal sealed class OrderOutcome
    {
        public readonly int Index;
        public readonly bool Changed;
        public readonly string Refusal;
        public readonly Dictionary<string, object> Dto;

        public OrderOutcome(int index, bool changed, string refusal, Dictionary<string, object> dto)
        {
            Index = index;
            Changed = changed;
            Refusal = refusal;
            Dto = dto;
        }

        public bool Waiting
        {
            get
            {
                object value;
                Dictionary<string, object> result = Dto.TryGetValue("result", out value) ? value as Dictionary<string, object> : null;
                return Refusal == null && result != null && result.TryGetValue("outcome", out value) && (value as string) == PawnOrderCommandService.WaitingOutcome;
            }
        }

        public bool Given
        {
            get { return Refusal == null && !Waiting; }
        }

        public static OrderOutcome Refused(int index, string pawnId, int status, string reason)
        {
            return new OrderOutcome(index, false, reason, RiMCP.Read.Dto.Obj(
                RiMCP.Read.Dto.Field("index", index),
                RiMCP.Read.Dto.Field("pawnId", pawnId),
                RiMCP.Read.Dto.Field("refused", reason),
                RiMCP.Read.Dto.Field("status", status)));
        }
    }
}
