using System.Collections.Generic;
using System.Linq;
using RiMCP.Read;

namespace RiMCP.Command
{
    // Who order_pawns refused and why, with pawns refused for the same reason on one row.
    internal static class OrderRefusals
    {
        private const string NoReason = "The game gave no reason.";

        internal sealed class Refusal
        {
            public readonly int Index;
            public readonly string Pawn;
            public readonly string Reason;

            public Refusal(int index, string pawn, string reason)
            {
                Index = index;
                Pawn = pawn;
                Reason = string.IsNullOrWhiteSpace(reason) ? NoReason : reason.Trim();
            }
        }

        // Rows in the order the reasons first came up, or null when nothing was refused.
        public static object[] Group(IEnumerable<Refusal> refusals)
        {
            object[] rows = refusals.GroupBy(refusal => refusal.Reason).Select(Row).ToArray();
            return rows.Length == 0 ? null : rows;
        }

        private static object Row(IGrouping<string, Refusal> same)
        {
            return Dto.Obj(
                Dto.Field("reason", same.Key),
                Dto.Field("pawns", same.Select(refusal => refusal.Pawn).ToArray()),
                Dto.Field("orders", same.Select(refusal => refusal.Index).ToArray()));
        }
    }
}
