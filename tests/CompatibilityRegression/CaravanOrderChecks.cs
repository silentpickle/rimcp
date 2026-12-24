using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Verse;

// order_caravan before the game is touched: which arguments each action takes, and who must stay and
// leave in a split. Pausing, merging and splitting need caravans on a world map, so they can only be
// checked live (docs/verification.md, Caravan orders).
internal static partial class Program
{
    private const string CaravanOrdersType = "RiMCP.Command.CaravanOrders";
    private const int TooManyCaravans = 101;

    private static void RegisterCaravanOrderChecks()
    {
        Test("CO1_order_arguments", CheckCaravanOrderArguments);
        Test("CO2_order_cargo", CheckCaravanOrderCargo);
        Test("CO3_split_owners", CheckSplitOwners);
        Test("CO4_caravan_buttons", CheckCaravanButtonOrigins);
        Test("CO5_merge_waiting", CheckMergeWaiting);
    }

    private static string ValidateOrder(string action, int[] caravanIds = null, string[] pawnIds = null, Array lines = null, string loadId = "load-1", string button = null)
    {
        object body = Activator.CreateInstance(CommandType("CaravanOrders+OrderBody"));
        Action<string, object> set = (name, value) => body.GetType().GetProperty(name).SetValue(body, value, null);
        set("Action", action);
        set("CaravanIds", caravanIds);
        set("PawnIds", pawnIds);
        set("Lines", lines);
        set("ExpectedLoadId", loadId);
        set("Button", button);
        return (string)Invoke(CaravanOrdersType, "Validate", body);
    }

    private static void CheckCaravanOrderArguments()
    {
        int[] caravans = { 1 };
        string[] pawns = { "Human1" };
        foreach (string action in new[] { "pause", "resume", "stop" })
        {
            Check(ValidateOrder(action) == null, action + " takes nothing else");
            Check(ValidateOrder(action, caravans) != null && ValidateOrder(action, null, pawns) != null, action + " refuses ids meant for another action");
        }
        Check(ValidateOrder("merge", caravans) == null && ValidateOrder("merge") != null, "merge needs caravanIds");
        Check(ValidateOrder("merge", new int[TooManyCaravans]) != null, "too many caravans are refused");
        Check(ValidateOrder("split", null, pawns) == null && ValidateOrder("split") != null, "split needs pawnIds");
        Check(ValidateOrder("split", caravans, pawns) != null, "split takes no caravanIds");
        Check(ValidateOrder("press", button: "Fulfill") == null && ValidateOrder("press") != null && ValidateOrder("press", button: " ") != null, "press needs a button");
        Check(ValidateOrder("pause", button: "Fulfill") != null, "nothing else takes a button");
        Check(ValidateOrder(null) != null && ValidateOrder("Pause") != null, "an unknown action is refused");
        Check(ValidateOrder("pause", loadId: null) != null, "the load is required");
    }

    private static string MergeWaiting(string tool, string subject)
    {
        Type type = CommandType("Interaction");
        object asked = Activator.CreateInstance(type, true);
        type.GetField("Id").SetValue(asked, "dialog-1");
        type.GetField("Tool").SetValue(asked, tool);
        type.GetField("Subject").SetValue(asked, subject);
        Array open = Array.CreateInstance(type, 1);
        open.SetValue(asked, 0);
        return (string)Invoke(CaravanOrdersType, "MergeWaiting", open);
    }

    private static void CheckMergeWaiting()
    {
        Check(MergeWaiting("order_caravan", "Merge caravans").Contains("dialog-1"), "a merge waits for the question of an earlier one, and names it");
        Check(MergeWaiting("order_caravan", "Fulfill") == null, "a pressed button's question does not hold it up");
        Check(MergeWaiting("use_gizmo", "Merge caravans") == null, "nor does another tool's");
    }

    private static void CheckCaravanOrderCargo()
    {
        string[] pawns = { "Human1" };
        Check(ValidateOrder("split", null, pawns, Lines("Steel", 1)) == null, "a split can take cargo");
        Check(ValidateOrder("split", null, pawns, Lines("Steel", 0)) != null, "a zero count is refused");
        Check(ValidateOrder("stop", lines: Lines("Steel", 1)) != null, "nothing else takes cargo");
    }

    // A renamed game type would leave its button unexplained.
    private static void CheckCaravanButtonOrigins()
    {
        var origins = (Dictionary<string, string>)CommandType("CaravanButtons").GetField("Origins", Static).GetValue(null);
        Type[] types;
        try { types = typeof(Pawn).Assembly.GetTypes(); }
        catch (ReflectionTypeLoadException e) { types = e.Types; }
        var names = new HashSet<string>(types.Where(type => type != null).Select(type => type.Name));
        string unknown = origins.Keys.FirstOrDefault(origin => !names.Contains(origin));
        Check(unknown == null, "every origin is a type in the game: " + unknown);
        foreach (string type in new[] { "RoyalTitlePermitWorker_DropResources", "RoyalTitlePermitWorker_CallShuttle", "TradeRequestComp", "CaravanVisitUtility", "FactionGiftUtility" })
        {
            Check(!origins.ContainsKey(type) && Invoke("RiMCP.Command.GameActions", "ButtonOriginReason", type) == null, "a caravan's button from " + type + " can be pressed");
        }
    }

    private static void CheckSplitOwners()
    {
        Func<int, int, string> refusal = (leaving, staying) => (string)Invoke("RiMCP.Command.CaravanSplit", "OwnersRefusal", leaving, staying);
        Check(refusal(1, 1) == null, "one colonist on each side is enough");
        Check(refusal(0, 1).Contains("new caravan"), "the new caravan needs one");
        Check(refusal(1, 0).Contains("left behind"), "so does the one left behind");
    }
}
