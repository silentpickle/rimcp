using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using RimWorld.Planet;
using Verse;

// Targets for buttons, options and answers: the aims a call gives, the game's own targeter answered
// step by step, and what needs irreversible. Pawns, permits and launches need a game, so they are
// checked live.
internal static partial class Program
{
    private const string PressType = "RiMCP.Command.AimedPress";
    private const string IrreversibleType = "RiMCP.Command.Irreversible";
    private const int AimCell = 10;
    private const int OtherCell = 12;
    private const int WorldPlace = 7;
    // A layer the checks have no world for; the game takes it as the surface.
    private const int NoLayer = -1;
    private const string TooWeak = "Too weak to hack";

    // An order that was taken came back as refused with no reason, so it would have been given twice.
    private static void CheckOrderTaken()
    {
        Func<string, bool, string> explained = (refusal, aimed) => (string)Invoke("RiMCP.Command.AimedPress", "Explained", refusal, aimed, (Func<string>)(() => " Give one."));
        Check(explained(null, true) == null, "a target the game took is no refusal");
        Check(explained(null, false) == null, "nor is a step that needed none");
        Check(explained("It asks.", false) == "It asks. Give one.", "without a target the refusal says how to give one");
        Check(explained("Too far.", true) == "Too far.", "with one it is the game's own");
    }

    private static void RegisterAimedPressChecks()
    {
        Test("AP1_aim_shapes", CheckAimShapes);
        Test("AP2_aim_chain", CheckAimChain);
        Test("AP3_validator_reason", CheckValidatorReason);
        Test("AP4_missing_aim", CheckMissingAim);
        Test("AP5_world_aim", CheckWorldAim);
        Test("AP6_step_outcome", CheckStepOutcome);
        Test("AP7_irreversible_actions", CheckIrreversibleActions);
        Test("AP8_costly_arrivals", CheckCostlyArrivals);
        Test("AP9_known_types", CheckKnownAimTypes);
        Test("AP10_caravan_shuttle", CheckCaravanShuttleButtons);
        Test("AP11_install_facing", CheckInstallFacing);
        Test("AP12_waiting_orders", CheckWaitingOrders);
        Test("AP13_awake_hostiles", CheckAwakeHostiles);
        Test("AP14_order_taken", CheckOrderTaken);
    }

    private static object AimBody(params object[] fieldsAndValues)
    {
        object body = Activator.CreateInstance(mod.GetType("RiMCP.Command.AimedBody", true));
        for (int i = 0; i < fieldsAndValues.Length; i += 2)
        {
            body.GetType().GetProperty((string)fieldsAndValues[i]).SetValue(body, fieldsAndValues[i + 1], null);
        }
        return body;
    }

    private static object AimsOf(object body)
    {
        try { return body.GetType().GetMethod("Aims").Invoke(body, null); }
        catch (TargetInvocationException e) { throw e.InnerException ?? e; }
    }

    private static void CheckAimShapes()
    {
        Check(!Field<bool>(AimsOf(AimBody()), "Irreversible"), "nothing is agreed to unless the call says so");
        Check(Field<bool>(AimsOf(AimBody("Irreversible", true)), "Irreversible"), "irreversible true agrees");
        ExpectCommandError(BadRequest400, () => AimsOf(AimBody("AimId", "Human1", "AimX", AimCell, "AimZ", AimCell)));
        ExpectCommandError(BadRequest400, () => AimsOf(AimBody("AimX", AimCell)));
        ExpectCommandError(BadRequest400, () => AimsOf(AimBody("Aim2X", AimCell, "Aim2Z", AimCell)));
        ExpectCommandError(BadRequest400, () => AimsOf(AimBody("AimTile", "7", "AimWorldObjectId", WorldPlace)));
        Func<object, string> key = body => (string)body.GetType().GetMethod("AimKey").Invoke(body, null);
        Check(key(AimBody("AimX", AimCell, "AimZ", OtherCell)) != key(AimBody("AimX", OtherCell, "AimZ", AimCell)), "another cell is another request");
        Check(key(AimBody("AimId", "Human1")) != key(AimBody("Aim2Id", "Human1")), "so is the same thing as another target");
    }

    private static object StepOnMap(Targeter targeter, LocalTargetInfo aim)
    {
        return Invoke("RiMCP.Command.MapAims", "Give", targeter, aim, null);
    }

    private static LocalTargetInfo CellAim(int x)
    {
        return new LocalTargetInfo(new IntVec3(x, 0, AimCell));
    }

    // As a button that asks who, then where.
    private static void CheckAimChain()
    {
        var targeter = new Targeter();
        var got = new List<int>();
        Action<LocalTargetInfo> second = target => got.Add(target.Cell.x);
        targeter.BeginTargeting(null, target => { got.Add(target.Cell.x); targeter.BeginTargeting(null, second, null, null); }, null, null);
        object first = StepOnMap(targeter, CellAim(AimCell));
        Check(Field<string>(first, "Refusal") == null && targeter.IsTargeting, "the game's second question stays open for the next target");
        object last = StepOnMap(targeter, CellAim(OtherCell));
        Check(Field<string>(last, "Refusal") == null && !targeter.IsTargeting, "targeting ends when nothing more is asked");
        Check(got.SequenceEqual(new[] { AimCell, OtherCell }), "each question gets its own target: " + string.Join(",", got));
    }

    private static void CheckValidatorReason()
    {
        var targeter = new Targeter();
        var button = new HackLikeButton(AimCell, TooWeak);
        button.Begin(targeter);
        object refused = StepOnMap(targeter, CellAim(OtherCell));
        Check(Field<string>(refused, "Refusal") == TooWeak, "the refusal is the game's own reason: " + Field<string>(refused, "Refusal"));
        Check(!targeter.IsTargeting && button.Hacked.Count == 0, "a target the game refuses does nothing and ends targeting");
        button.Begin(targeter);
        StepOnMap(targeter, CellAim(AimCell));
        Check(button.Hacked.SequenceEqual(new[] { AimCell }), "one it accepts is given");
        foreach (Type type in new[] { typeof(CompHackable), typeof(CompSealable) })
        {
            int reports = type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Count(method => (bool)Invoke("RiMCP.Command.MapAims", "TakesTarget", method));
            Check(reports == 1, type.Name + " has one method that says why someone can't: " + reports);
        }
    }

    private static void CheckMissingAim()
    {
        var targeter = new Targeter();
        bool ran = false;
        targeter.BeginTargeting(null, target => ran = true, null, null);
        object missing = StepOnMap(targeter, LocalTargetInfo.Invalid);
        Check(Field<string>(missing, "Refusal").Contains("give one") && !ran && !targeter.IsTargeting, "without a target nothing runs: " + Field<string>(missing, "Refusal"));
        object aims = AimsOf(AimBody());
        Func<string> how = () => (string)aims.GetType().GetMethod("HowTo").Invoke(aims, null);
        Action ask = () => aims.GetType().GetMethod("Next").Invoke(aims, new object[] { null });
        ask();
        Check(how() == " Give it as aimId, or as aimX and aimZ.", "the first target is aimId: " + how());
        ask();
        Check(how() == " Give it as aim2Id, or as aim2X and aim2Z.", "the second is aim2Id: " + how());
        ask();
        Check(how().Contains("more targets"), "a third can't be given: " + how());
    }

    private static object StepOnWorld(WorldTargeter targeter, GlobalTargetInfo aim)
    {
        return Invoke("RiMCP.Command.WorldAims", "Give", targeter, aim, true);
    }

    private static void CheckWorldAim()
    {
        var targeter = new WorldTargeter();
        var got = new List<int>();
        bool answer = true;
        Func<GlobalTargetInfo, bool> choose = target => { got.Add(target.Tile.tileId); return answer; };
        var place = new GlobalTargetInfo(new PlanetTile(WorldPlace, NoLayer));
        targeter.BeginTargeting(choose, true);
        Check(Field<string>(StepOnWorld(targeter, place), "Refusal") == null && !targeter.IsTargeting && got.Count == 1, "a place the game takes ends targeting");
        targeter.BeginTargeting(choose, true);
        string missing = Field<string>(StepOnWorld(targeter, GlobalTargetInfo.Invalid), "Refusal");
        Check(missing.Contains("aimTile") && !targeter.IsTargeting && got.Count == 1, "without a place nothing runs, and the reply says how to give one: " + missing);
        targeter.BeginTargeting(choose, false);
        Check(Field<string>(StepOnWorld(targeter, place), "Refusal").Contains("not an empty tile") && got.Count == 1, "an empty tile is no target where only things are");
        answer = false;
        targeter.BeginTargeting(choose, true);
        Check(Field<string>(StepOnWorld(targeter, place), "Refusal") != null && !targeter.IsTargeting, "a no from the game is a refusal");
        targeter.BeginTargeting(choose, true, null, false, null, null, target => false);
        int before = got.Count;
        Check(Field<string>(StepOnWorld(targeter, place), "Refusal") != null && got.Count == before, "a place that can't be selected is never chosen");
    }

    private static object MadeStep(string target, string refusal, params string[] said)
    {
        Type type = mod.GetType(PressType + "+Step", true);
        object step = Activator.CreateInstance(type, true);
        type.GetField("Target").SetValue(step, target);
        type.GetField("Refusal").SetValue(step, refusal);
        Type saidType = mod.GetType(AimedType + "+Said", true);
        foreach (string text in said)
        {
            object message = Activator.CreateInstance(saidType, true);
            saidType.GetField("Text").SetValue(message, text);
            saidType.GetField("Refuses").SetValue(message, refusal == text);
            ((IList)type.GetField("Said").GetValue(step)).Add(message);
        }
        return step;
    }

    private static Dictionary<string, object> StepsOutcome(params object[] steps)
    {
        IList list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(mod.GetType(PressType + "+Step", true)));
        steps.ToList().ForEach(step => list.Add(step));
        return (Dictionary<string, object>)Invoke(PressType, "Outcome", list);
    }

    private static void CheckStepOutcome()
    {
        Dictionary<string, object> two = StepsOutcome(MadeStep("Nose", null), MadeStep("a cell", null, "Sent."));
        Check(Equals(two["targeting"], "given") && Equals(two["target"], "Nose") && ((object[])two["then"]).SequenceEqual(new object[] { "a cell" }) && Equals(two["gameSays"], "Sent."), "both targets and what the game said are given");
        Check(!StepsOutcome(MadeStep("Nose", null)).ContainsKey("then"), "one target has no next one");
        Dictionary<string, object> cut = StepsOutcome(MadeStep("Nose", null), MadeStep(null, "It asks for a target."));
        Check(Equals(cut["targeting"], "cancelled") && Equals(cut["reason"], "It asks for a target."), "a second question left open cancels the press");
        Dictionary<string, object> refused = StepsOutcome(MadeStep("Nose", "Downed.", "Downed."));
        Check(Equals(refused["targeting"], "refused") && Equals(refused["reason"], "Downed."), "the game's answer to a target is a refusal");
    }

    private static string Activation(string described, params Type[] actsOn)
    {
        return (string)Invoke(IrreversibleType, "Activation", actsOn, null, (Func<string>)(() => described));
    }

    private static void CheckIrreversibleActions()
    {
        Check(Activation("Destroy the <b>golden cube</b>.", typeof(CompGoldenCube)) == "Destroy the golden cube.", "the warning is the game's own text for the button");
        Check(!string.IsNullOrEmpty(Activation("", typeof(CompGoldenCube))), "a button the game does not explain still warns");
        Check(Activation("Hack it.", typeof(CompHackable)) == null && Activation("Hack it.") == null, "other buttons need no agreement");
        Func<string, bool, string> refusal = (warning, agreed) => (string)Invoke(IrreversibleType, "Refusal", warning, agreed);
        Check(refusal("Wakes it.", false).StartsWith("Wakes it.", StringComparison.Ordinal) && refusal("Wakes it.", false).Contains("irreversible true"), "without agreement the warning is the refusal");
        Check(refusal("Wakes it.", true) == null && refusal(null, false) == null, "agreeing, or nothing to agree to, goes ahead");
    }

    private static void CheckCostlyArrivals()
    {
        Func<Type, string> cost = arrival => (string)Invoke(IrreversibleType, "Arrival", arrival);
        Check(cost(typeof(TransportersArrivalAction_AttackSettlement)).Contains("act of war"), "an attack says so");
        Check(cost(typeof(TransportersArrivalAction_GiveGift)).Contains("gift"), "so does giving the load away");
        Check(cost(typeof(TransportersArrivalAction_FormCaravan)) == null && cost(null) == null, "other arrivals need no agreement");
    }

    // Those the harness can build; a few need Unity modules it doesn't load.
    private static HashSet<string> GameTypeNames()
    {
        Type[] types;
        try { types = typeof(Pawn).Assembly.GetTypes(); }
        catch (ReflectionTypeLoadException e) { types = e.Types; }
        return new HashSet<string>(types.Where(type => type != null).Select(type => type.Name));
    }

    // A type the game renamed would lose its warning or its hint without a sound.
    private static void CheckKnownAimTypes()
    {
        HashSet<string> names = GameTypeNames();
        IEnumerable<string> known = new[] { new[] { IrreversibleType, "Activations" }, new[] { AimedType, "AskingButtons" }, new[] { AimedType, "AlwaysAsk" } }
            .SelectMany(table => (IEnumerable<string>)mod.GetType(table[0], true).GetField(table[1], Static).GetValue(null));
        string unknown = known.FirstOrDefault(name => !names.Contains(name));
        Check(unknown == null, "every type named is in the game: " + unknown);
        foreach (string[] kept in new[]
        {
            new[] { "RiMCP.Command.MapAims", "Action" }, new[] { "RiMCP.Command.MapAims", "Parameters" }, new[] { "RiMCP.Command.MapAims", "Validator" }, new[] { "RiMCP.Command.MapAims", "Ends" },
            new[] { "RiMCP.Command.WorldAims", "Action" }, new[] { "RiMCP.Command.WorldAims", "TakesTiles" }, new[] { "RiMCP.Command.WorldAims", "CanSelect" }, new[] { "RiMCP.Command.WorldAims", "Label" },
            new[] { "RiMCP.Command.WaitingShuttle", "LaunchJob" }, new[] { "RiMCP.Command.PodCraft", "OptionsAt" }
        })
        {
            Check(mod.GetType(kept[0], true).GetField(kept[1], Static).GetValue(null) != null, "the game still has what " + kept[0] + "." + kept[1] + " reads");
        }
    }

    private static void CheckCaravanShuttleButtons()
    {
        Func<string, string> reason = method => (string)Invoke("RiMCP.Command.CaravanButtons", "CaravanReason", method);
        Check(reason("<GetRefuelGizmo>b__0") == null, "refueling from the cargo asks for a count, which answer_dialog gives");
        Check(reason("<GetLaunchGizmo>b__0").Contains("commit_launch"), "launching has its own tool");
        Check(reason("<GetGizmos>b__1").Contains("order_caravan") && reason(null).Contains("order_caravan"), "so have pause and split");
        MethodInfo[] methods = typeof(Caravan).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic);
        Check(methods.Any(method => method.Name == "GetRefuelGizmo") && methods.Any(method => method.Name == "GetLaunchGizmo"), "the game still makes both buttons in methods of those names");
    }

    private static void CheckInstallFacing()
    {
        Check(mod.GetType("RiMCP.Command.Installing", true).GetField("Facing", Static).GetValue(null) != null, "the game still keeps the facing where RimMCP sets it");
        ThingDef bed = (ThingDef)FormatterServices.GetUninitializedObject(typeof(ThingDef));
        Func<string, Rot4> facing = rotation => (Rot4)Invoke("RiMCP.Command.Installing", "FacingOf", bed, null, rotation);
        bed.rotatable = false;
        Check(facing("east") == Rot4.North, "what can't be turned faces north");
        bed.rotatable = true;
        bed.defaultPlacingRot = Rot4.South;
        Check(facing("east") == Rot4.East && facing(null) == Rot4.South, "the facing asked for, or the usual one");
        ExpectCommandError(BadRequest400, () => facing("up"));
    }

    private static void CheckWaitingOrders()
    {
        Type type = mod.GetType("RiMCP.Command.OrderOutcome", true);
        Func<string, string, string> state = (outcome, refusal) =>
        {
            var row = new Dictionary<string, object> { { "result", new Dictionary<string, object> { { "outcome", outcome } } } };
            object made = Activator.CreateInstance(type, 0, false, refusal, row);
            return type.GetProperty("Given").GetValue(made, null) + " " + type.GetProperty("Waiting").GetValue(made, null);
        };
        Check(state("jobIssued", null) == "True False", "an order the pawn took is given");
        Check(state("awaitingInput", null) == "False True", "one the game asks about waits, and is not given yet");
        Check(state("rejected", "No path") == "False False", "a refused one is neither");
    }

    private static void CheckAwakeHostiles()
    {
        object shooter = OrderDanger("Raider", FirstTurretDistance, TurretRange, false, false, true);
        shooter.GetType().GetField("Note").SetValue(shooter, "awake and may move");
        string text = WarningText(shooter);
        Check(text == "hostileInReach This order stops within reach of hostiles: Raider 9.2 cells away (awake and may move, range 28.9).", "an awake shooter says it may move: " + text);
    }
}

// Like the game's hack and seal buttons: the validator answers yes or no, and a method beside it says
// why. On its own, as the game's are, because the reason is looked for in the outermost type.
internal sealed class HackLikeButton
{
    private readonly int allowed;
    private readonly string reason;
    public readonly List<int> Hacked = new List<int>();

    public HackLikeButton(int allowed, string reason)
    {
        this.allowed = allowed;
        this.reason = reason;
    }

    public void Begin(Targeter targeter)
    {
        targeter.BeginTargeting(null, target => Hacked.Add(target.Cell.x), null, target => Validate(target).Accepted);
    }

    private AcceptanceReport Validate(LocalTargetInfo target)
    {
        return target.Cell.x == allowed ? AcceptanceReport.WasAccepted : new AcceptanceReport(reason);
    }
}
