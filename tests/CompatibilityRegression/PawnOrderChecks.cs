using System;
using System.Collections.Generic;
using System.Linq;

// order_pawn, order_pawns and choose_pawn_action: the decisions that need no loaded map.
internal static partial class Program
{
    private const string OrderService = "RiMCP.Command.PawnOrderCommandService";
    private const string RefusalType = "RiMCP.Command.OrderRefusals";
    private const string OutOfCommand = "Cannot go: Out of command range";

    private static void RegisterPawnOrderChecks()
    {
        Test("O1_refusals_grouped", CheckRefusalsGrouped);
        Test("O1_none_refused", CheckNoneRefused);
        Test("O2_rejected_reason", CheckRejectedReason);
    }

    private static object GroupRefusals(params object[][] refusals)
    {
        Type row = mod.GetType(RefusalType + "+Refusal", true);
        Array rows = Array.CreateInstance(row, refusals.Length);
        for (int i = 0; i < refusals.Length; i++)
        {
            rows.SetValue(Activator.CreateInstance(row, refusals[i]), i);
        }
        return Invoke(RefusalType, "Group", rows);
    }

    private static string RefusalText(object row)
    {
        var data = (Dictionary<string, object>)row;
        return data["reason"] + ": " + string.Join(",", (string[])data["pawns"]) + " @" + string.Join(",", (int[])data["orders"]);
    }

    private static void CheckRefusalsGrouped()
    {
        object[] rows = (object[])GroupRefusals(
            new object[] { 0, "Militor 1", OutOfCommand },
            new object[] { 2, "Sera", "No path" },
            new object[] { 3, "Militor 2", OutOfCommand + " " },
            new object[] { 4, "Nose", null });
        string actual = string.Join("|", rows.Select(RefusalText));
        string expected = OutOfCommand + ": Militor 1,Militor 2 @0,3|No path: Sera @2|The game gave no reason.: Nose @4";
        Check(actual == expected, "refused pawns are named under one row per reason: " + actual);
    }

    private static void CheckNoneRefused()
    {
        Check(GroupRefusals() == null, "nothing refused leaves the field out");
    }

    private static string RejectedReason(string outcome, string reason)
    {
        var data = new Dictionary<string, object> { { "outcome", outcome } };
        if (reason != null)
        {
            data["reason"] = reason;
        }
        return (string)Invoke(OrderService, "RejectedReason", data);
    }

    private static void CheckRejectedReason()
    {
        Check(RejectedReason("rejected", OutOfCommand) == OutOfCommand, "a rejected order gives its reason");
        Check(RejectedReason("rejected", null)?.Length == 0, "a rejected order without a reason still counts as refused");
        Check(RejectedReason("jobIssued", null) == null, "a given order has no refusal");
        Check(RejectedReason("awaitingInput", "The game is asking") == null, "an order waiting for an answer is not refused");
    }
}
