using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

// order_pawn, order_pawns and choose_pawn_action: the decisions that need no loaded map.
internal static partial class Program
{
    private const string OrderService = "RiMCP.Command.PawnOrderCommandService";
    private const string RefusalType = "RiMCP.Command.OrderRefusals";
    private const float LightBonus = 0.1f;
    private const float AimInLight = 0.82f;
    private const float DeepDark = -0.9f;
    private const float ExecutionEdge = 3.9f;
    private const float PastExecution = 4f;
    private const float ExecutionBonus = 7.5f;
    private const float MeleeHit = 0.8f;
    private const float MeleeDodge = 0.25f;
    private const float MeleeLands = 0.6f;
    private const float SureHit = 1.3f;
    private const string AimedType = "RiMCP.Command.AimedOptions";
    private const string NoTarget = "It asks for a target (pawns, buildings); give one.";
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
        Test("O4_asks_target", CheckAsksTarget);
        Test("O4_aim_outcome", CheckAimOutcome);
        Test("O4_aim_refusal", CheckAimRefusal);
        Test("O4_refused_turret", CheckRefusedTurret);
        Test("O5_wait_reason", CheckWaitReason);
        Test("O6_light_offset", CheckLightOffset);
        Test("O6_execution_edges", CheckExecutionEdges);
        Test("O7_melee_chance", CheckMeleeChance);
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
        Check(mixed == "hostileInReach This order stops within reach of hostiles: Mini-turret 9.2 cells away (asleep, range 28.9).\n"
            + "wakesHostiles The way there passes close enough to wake sleeping hostiles: Proximity activator 12.9 cells away (wakes them within 12.9).", "where the order stops comes first: " + mixed);
        string crowd = WarningText(Enumerable.Range(0, CrowdedTurrets).Reverse()
            .Select(i => OrderDanger("T" + i, 1f + i * TurretSpacing, TurretRange, false, false, true)).ToArray());
        Check(crowd == "hostileInReach This order stops within reach of hostiles: T0 1 cells away (range 28.9); T1 3 cells away (range 28.9); T2 5 cells away (range 28.9); and 2 more.", "the nearest three are named: " + crowd);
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

    private static void CheckAsksTarget()
    {
        FloatMenuOption wear = (FloatMenuOption)FormatterServices.GetUninitializedObject(typeof(FloatMenuOption));
        wear.action = Log.Clear;
        object origin = Invoke("RiMCP.Command.GameActions", "ForOption", new FloatMenuOptionProvider_DressOtherPawn(), wear, null);
        Check(Field<string>(origin, "Unsupported") == null && Field<bool>(origin, "AsksTarget"), "dressing someone is offered, and says it asks for a target");
        object strip = Invoke("RiMCP.Command.GameActions", "ForOption", new FloatMenuOptionProvider_Strip(), wear, null);
        Check(!Field<bool>(strip, "AsksTarget") && Field<bool>(strip, "MayAskTarget"), "any other option may still ask");
        Check((bool)Invoke(AimedType, "Asks", "FloatMenuOptionProvider_FromThing", "CompPushable"), "a thing's own option is known by the type whose code it runs");
    }

    // Texts starting with ! are refusals.
    private static Dictionary<string, object> AimOutcome(params string[] texts)
    {
        Type said = mod.GetType(AimedType + "+Said", true);
        Array heard = Array.CreateInstance(said, texts.Length);
        for (int i = 0; i < texts.Length; i++)
        {
            object message = Activator.CreateInstance(said, true);
            said.GetField("Text").SetValue(message, texts[i].TrimStart('!'));
            said.GetField("Refuses").SetValue(message, texts[i].StartsWith("!", StringComparison.Ordinal));
            heard.SetValue(message, i);
        }
        return (Dictionary<string, object>)Invoke(AimedType, "Outcome", heard, "Nose");
    }

    private static void CheckAimOutcome()
    {
        Dictionary<string, object> quiet = AimOutcome();
        Check(Equals(quiet["targeting"], "given") && Equals(quiet["target"], "Nose") && !quiet.ContainsKey("gameSays"), "a quiet game took the target");
        Dictionary<string, object> warned = AimOutcome("The platform is too weak.");
        Check(Equals(warned["targeting"], "given") && Equals(warned["gameSays"], "The platform is too weak."), "a warning is passed on and the target stands");
        Dictionary<string, object> refused = AimOutcome("Aside.", "!Would replace locked apparel.");
        Check(Equals(refused["targeting"], "refused") && Equals(refused["reason"], "Would replace locked apparel."), "the game's rejection is the reason");
    }

    private static string AimRefusal(Dictionary<string, object> targeting, bool aimed, bool took, string caution = null)
    {
        return (string)Invoke(AimedType, "Refusal", targeting, aimed, took, caution);
    }

    private static void CheckAimRefusal()
    {
        var cancelled = new Dictionary<string, object> { { "targeting", "cancelled" }, { "reason", NoTarget } };
        Check(AimRefusal(null, false, false) == null, "an option that asked for nothing is not refused");
        Check(AimRefusal(cancelled, false, false) == NoTarget + " Give it as aimId, or as aimX and aimZ.", "a missing aim says how to give it");
        Check(AimRefusal(cancelled, false, false, "It hunts everyone.").EndsWith(" It hunts everyone.", StringComparison.Ordinal), "a missing aim also says what the option will do");
        Check(AimRefusal(cancelled, true, false) == NoTarget, "a wrong aim gives the reason alone");
        Check(AimRefusal(AimOutcome(), true, true) == null, "a target the pawn acts on is not refused");
        Check(AimRefusal(AimOutcome(), true, false) != null, "a target nothing came of is reported");
    }

    private static void CheckRefusedTurret()
    {
        object targeter = FormatterServices.GetUninitializedObject(typeof(Targeter));
        FieldInfo following = typeof(Targeter).GetField("actionWhenFinished", BindingFlags.Instance | BindingFlags.NonPublic);
        Check(following != null, "the game keeps the step that follows targeting where RimMCP drops it");
        following.SetValue(targeter, (Action)Log.Clear);
        Invoke("RiMCP.Command.Targets", "DropFollowing", targeter);
        Check(following.GetValue(targeter) == null, "a turret that took no aim sends nobody to fire it");
    }

    private static void CheckWaitReason()
    {
        Func<bool, bool, bool, bool, string> reason = (fire, job, stage, finish) =>
            (string)mod.GetType("RiMCP.Command.OrderedJob", true).GetMethods(Static)
                .First(method => method.Name == "WaitReason" && method.GetParameters().Length > 1).Invoke(null, new object[] { fire, job, stage, finish });
        string[] actual = { reason(true, false, false, true), reason(false, false, false, true), reason(false, true, false, true), reason(false, true, true, true), reason(false, true, true, false) };
        string[] starts =
        {
            "The pawn is on fire;",
            "The game does not let the player interrupt this job;",
            "The game does not let the player interrupt this job at this stage;",
            "The game finishes this job before a new order.",
            "The game put this job first;"
        };
        Check(actual.Zip(starts, (text, start) => text.StartsWith(start, StringComparison.Ordinal)).All(same => same), "each cause has its own reason, in the game's order: " + string.Join("|", actual));
    }

    private static void CheckLightOffset()
    {
        Func<float, float> hit = offset => (float)Fight("HitChance", AimClear, offset, 1f, 1f, 0f);
        Check(Near(hit(LightBonus), AimInLight), "the light's offset is added to the aim, not multiplied");
        Check(Near(hit(DeepDark), AimFloor), "darkness cannot take aim below the game's floor");
    }

    private static void CheckExecutionEdges()
    {
        Check(Near((float)Fight("ExecutionFactor", true, ExecutionEdge), ExecutionBonus), "a target lying at the edge distance is executed");
        Check(Near((float)Fight("ExecutionFactor", true, PastExecution), 1f), "one just past it is not");
        Check(Near((float)Fight("ExecutionFactor", false, 1f), 1f), "a standing target never is");
    }

    private static void CheckMeleeChance()
    {
        Check(Near((float)Fight("MeleeChance", MeleeHit, MeleeDodge), MeleeLands), "a blow lands when it hits and is not dodged");
        Check(Near((float)Fight("MeleeChance", SureHit, 0f), 1f), "a chance over one is a sure hit");
        Check(Near((float)Fight("MeleeChance", MeleeHit, SureHit), 0f), "a sure dodge stops every blow");
    }
}
