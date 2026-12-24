using System;
using System.Collections.Generic;
using System.Linq;

// order_pawn, order_pawns and choose_pawn_action: the decisions that need no loaded map.
internal static partial class Program
{
    private const string OrderService = "RiMCP.Command.PawnOrderCommandService";
    private const string RefusalType = "RiMCP.Command.OrderRefusals";
    private const string DangerRules = "RiMCP.Command.OrderDangerRules";
    private const float TurretRange = 28.9f;
    private const float AlarmRadius = 12.9f;
    private const float FirstTurretDistance = 9.24f;
    private const float TurretSpacing = 2f;
    private const int CrowdedTurrets = 5;
    private const int WarnedOrder = 3;
    private const string OutOfCommand = "Cannot go: Out of command range";

    private static void RegisterPawnOrderChecks()
    {
        Test("O1_refusals_grouped", CheckRefusalsGrouped);
        Test("O1_none_refused", CheckNoneRefused);
        Test("O2_rejected_reason", CheckRejectedReason);
        Test("O3_enters_reach", CheckEntersReach);
        Test("O3_warning_text", CheckWarningText);
        Test("O3_warnings_lifted", CheckWarningsLifted);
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

    private static void CheckEntersReach()
    {
        Func<bool, bool, bool, bool> enters = (atStart, onWay, atEnd) => (bool)Invoke(DangerRules, "Enters", atStart, onWay, atEnd);
        Check(enters(false, false, true) && enters(true, true, true), "an order that ends in reach warns, wherever it starts");
        Check(enters(false, true, false), "walking through reach warns");
        Check(!enters(true, true, false), "walking out of reach does not");
        Check(!enters(false, false, false), "staying clear does not");
    }

    private static object OrderDanger(string label, float distance, float reach, bool asleep, bool wakes, bool atEnd)
    {
        Type type = mod.GetType(DangerRules + "+Danger", true);
        object danger = Activator.CreateInstance(type, true);
        type.GetField("Id").SetValue(danger, label.Replace(" ", ""));
        type.GetField("Label").SetValue(danger, label);
        type.GetField("Distance").SetValue(danger, distance);
        type.GetField("Reach").SetValue(danger, reach);
        type.GetField("Asleep").SetValue(danger, asleep);
        type.GetField("Wakes").SetValue(danger, wakes);
        type.GetField("AtEnd").SetValue(danger, atEnd);
        return danger;
    }

    private static string WarningText(params object[] dangers)
    {
        Array typed = Array.CreateInstance(mod.GetType(DangerRules + "+Danger", true), dangers.Length);
        Array.Copy(dangers, typed, dangers.Length);
        var warnings = (object[])Invoke(DangerRules, "Warnings", typed);
        return warnings == null ? "null" : string.Join("\n", warnings.Cast<Dictionary<string, object>>().Select(row => row["code"] + " " + row["text"]));
    }

    private static void CheckWarningText()
    {
        Check(WarningText() == "null", "no danger leaves the field out");
        string mixed = WarningText(
            OrderDanger("Proximity activator", AlarmRadius, AlarmRadius, true, true, false),
            OrderDanger("Mini-turret", FirstTurretDistance, TurretRange, true, false, true));
        Check(mixed == "hostileInReach This order ends within reach of hostiles: Mini-turret 9.2 cells away (asleep, range 28.9).\n"
            + "wakesHostiles The way there passes close enough to wake sleeping hostiles: Proximity activator 12.9 cells away (wakes them within 12.9).", "where the order ends comes first: " + mixed);
        string crowd = WarningText(Enumerable.Range(0, CrowdedTurrets).Reverse()
            .Select(i => OrderDanger("T" + i, 1f + i * TurretSpacing, TurretRange, false, false, true)).ToArray());
        Check(crowd == "hostileInReach This order ends within reach of hostiles: T0 1 cells away (range 28.9); T1 3 cells away (range 28.9); T2 5 cells away (range 28.9); and 2 more.", "the nearest three are named: " + crowd);
    }

    private static void CheckWarningsLifted()
    {
        var warned = new Dictionary<string, object> { { "outcome", "jobIssued" }, { "warnings", new object[] { "near a turret" } } };
        Type type = mod.GetType("RiMCP.Command.OrderOutcome", true);
        Array outcomes = Array.CreateInstance(type, 2);
        outcomes.SetValue(Activator.CreateInstance(type, WarnedOrder, true, null, new Dictionary<string, object> { { "pawnId", "Human1" }, { "result", warned } }), 0);
        outcomes.SetValue(Activator.CreateInstance(type, WarnedOrder + 1, false, "No path", new Dictionary<string, object> { { "pawnId", "Human2" } }), 1);
        var lifted = ((object[])Invoke(OrderService, "LiftWarnings", outcomes)).Cast<Dictionary<string, object>>().ToList();
        Check(lifted.Count == 1 && Equals(lifted[0]["order"], WarnedOrder) && Equals(lifted[0]["pawnId"], "Human1"), "only the warned order has a row");
        Check(!warned.ContainsKey("warnings"), "a lifted warning is not repeated in the order's result");
    }
}
