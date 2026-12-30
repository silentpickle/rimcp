using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.Serialization;
using Verse;

// What every call shares: the load guard, receipts for retries, and include and list fields.
internal static partial class Program
{
    private static void RegisterCallChecks()
    {
        Test("receipts and ended dialogs of another game are dropped, so it is not kept in memory", CheckOtherGamesForgotten);
        Test("an include section a tool does not list is refused with the ones it has", CheckIncludeRefusals);
    }

    private static void RegisterLoadGuardChecks()
    {
        Test("load ids change with every loaded game and guard commands", CheckLoadGuard);
    }

    private static void RegisterReceiptChecks()
    {
        Test("a retry returns the first result whatever its outcome, without running again, and refuses a reused id", CheckReceipts);
        Test("list query fields split on commas, and unknown defNames are refused", CheckListQueryFieldsSplitOnCommas);
    }

    private static void CheckListQueryFieldsSplitOnCommas()
    {
        DefDatabase<ThingCategoryDef>.Add(Category("RegressionChunks"));
        MethodInfo fromUri = mod.GetType("RiMCP.Read.ReadRequest", true).GetMethod("FromUri", Static);
        Func<string, object> request = query => fromUri.Invoke(null, new object[] { new Uri("http://127.0.0.1/v1/things?" + query) });
        object known = request("excludeCategory=RegressionChunks,%20RegressionChunks&layers=");
        string[] items = (string[])known.GetType().GetMethod("List").Invoke(known, new object[] { "excludeCategory" });
        Check(items.Length == 2 && items.All(item => item == "RegressionChunks"), "list items must be split and trimmed");
        Check(((string[])known.GetType().GetMethod("List").Invoke(known, new object[] { "layers" })).Length == 0, "an empty list field has no items");
        MethodInfo defList = known.GetType().GetMethod("DefList").MakeGenericMethod(typeof(ThingCategoryDef));
        Check(((IList)defList.Invoke(known, new object[] { "excludeCategory" })).Count == 2, "known categories must resolve");
        object unknown = request("excludeCategory=RegressionChunks,NoSuchCategory");
        ExpectBridgeError(400, () => defList.Invoke(unknown, new object[] { "excludeCategory" }));
    }

    private static void CheckIncludeRefusals()
    {
        SetAccess("full", AllGroups());
        MethodInfo handle = mod.GetType("RiMCP.Bridge.BridgeRouter", true).GetMethod("Handle", Static);
        Func<string, object> read = path => handle.Invoke(null, new[] { Request(path) });
        object unknown = read("/v1/pawns?include=skills,mood");
        Check(Field<int>(unknown, "StatusCode") == 400 && Field<string>(unknown, "Body").Contains("no include section mood") && Field<string>(unknown, "Body").Contains("thoughts"),
            "an unknown section is refused with the tool's sections: " + Field<string>(unknown, "Body"));
        object none = read("/v1/bills/Bill_1?include=skills");
        Check(Field<int>(none, "StatusCode") == 400 && Field<string>(none, "Body").Contains("get_bill takes no include"), "a tool without sections refuses any: " + Field<string>(none, "Body"));
        object known = read("/v1/pawns?include=Skills");
        Check(Field<int>(known, "StatusCode") != 400, "a listed section passes, in any case: " + Field<int>(known, "StatusCode"));
    }

    private static void CheckOtherGamesForgotten()
    {
        // The harness has no game loaded, so a null game is the current one.
        Type receiptsType = mod.GetType("RiMCP.Command.CommandReceipts", true);
        IList receipts = (IList)receiptsType.GetField("receipts", Static).GetValue(null);
        Type receiptType = receiptsType.GetNestedType("Receipt", BindingFlags.NonPublic);
        Func<object, object> receipt = game =>
        {
            object made = Activator.CreateInstance(receiptType, true);
            receiptType.GetField("Game").SetValue(made, game);
            return made;
        };
        receipts.Clear();
        receipts.Add(receipt(new object()));
        receipts.Add(receipt(null));
        receiptsType.GetMethod("ForgetOtherGames", Static).Invoke(null, null);
        Check(receipts.Count == 1 && receiptType.GetField("Game").GetValue(receipts[0]) == null, "only the loaded game's receipts must be kept: " + receipts.Count);
        receipts.Clear();

        Type interactionsType = mod.GetType("RiMCP.Command.Interactions", true);
        Type interactionType = mod.GetType("RiMCP.Command.Interaction", true);
        IList kept = (IList)interactionsType.GetField("kept", Static).GetValue(null);
        Func<object, string, object> interaction = (game, state) =>
        {
            object made = Activator.CreateInstance(interactionType, true);
            interactionType.GetField("Game").SetValue(made, game);
            interactionType.GetField("State").SetValue(made, state);
            return made;
        };
        kept.Clear();
        kept.Add(interaction(new object(), "ended"));
        kept.Add(interaction(new object(), "open"));
        kept.Add(interaction(null, "answered"));
        interactionsType.GetMethod("ForgetOtherGames", Static).Invoke(null, null);
        Check(kept.Count == 2, "an ended dialog of another game must be dropped, and one still open kept until it is ended: " + kept.Count);
        kept.Clear();
    }

    private static void CheckLoadGuard()
    {
        Type context = mod.GetType("RiMCP.Bridge.GameContext", true);
        Func<string> loadId = () => (string)context.GetProperty("LoadId", Static).GetValue(null);
        MethodInfo handle = mod.GetType("RiMCP.Bridge.BridgeRouter", true).GetMethod("Handle", Static);
        Func<string, object> put = body => handle.Invoke(null, new[] { Request("/v1/time/speed", "PUT", body) });
        Func<object, string> bodyOf = response => (string)response.GetType().GetField("Body").GetValue(response);
        try
        {
            Check(loadId() == null, "no game means no load id");
            Current.Game = (Game)FormatterServices.GetUninitializedObject(typeof(Game));
            string first = loadId();
            Check(first != null && loadId() == first, "a load id must stay the same while the game stays loaded");
            Current.Game = (Game)FormatterServices.GetUninitializedObject(typeof(Game));
            string second = loadId();
            Check(second != null && second != first, "another load must get a new id");

            object stale = put("{\"speed\":\"Paused\",\"expectedLoadId\":\"" + first + "\"}");
            Check((int)stale.GetType().GetField("StatusCode").GetValue(stale) == 409 && bodyOf(stale).Contains("Another save was loaded"), "a command planned for an earlier load must be refused: " + bodyOf(stale));
            // The matching id passes the guard and reaches the handler, which needs a playing game.
            Check(!bodyOf(put("{\"speed\":\"Paused\",\"expectedLoadId\":\"" + second + "\"}")).Contains("Another save was loaded"), "the current load id must pass the guard");
            Check(!bodyOf(put("{\"speed\":\"Paused\"}")).Contains("Another save was loaded"), "the guard is optional");
        }
        finally
        {
            Current.Game = null;
        }
    }

    // A retry that finds a receipt must not act again: a player may have changed what the command
    // would now do, so acting again could undo the player. Every outcome is kept for that reason.
    private static void CheckReceipts()
    {
        Type resultType = mod.GetType("RiMCP.Command.CommandResult", true);
        MethodInfo once = mod.GetType("RiMCP.Command.CommandReceipts", true).GetMethod("Once", Static);
        MethodInfo keyFor = mod.GetType("RiMCP.Command.RequestKey", true).GetMethod("For", Static);
        object context = FormatterServices.GetUninitializedObject(mod.GetType("RiMCP.Command.CommandContext", true));
        Map first = (Map)FormatterServices.GetUninitializedObject(typeof(Map));
        Map second = (Map)FormatterServices.GetUninitializedObject(typeof(Map));
        first.uniqueID = 1;
        second.uniqueID = 2;
        Func<string, string, Map, object[], object> key = (tool, id, map, arguments) => keyFor.Invoke(null, new object[] { tool, id, map, arguments });
        int runs = 0;
        // Runs a command through Once that would answer with outcome now, or fail when it is null.
        Func<object, string, Dictionary<string, object>> run = (requestKey, outcome) =>
        {
            Func<object> command = () =>
            {
                runs++;
                if (outcome == null)
                {
                    throw (Exception)Activator.CreateInstance(mod.GetType("RiMCP.Command.CommandException", true), 409, "Refused.");
                }
                return Activator.CreateInstance(resultType, outcome == "jobIssued", new Dictionary<string, object> { { "outcome", outcome } });
            };
            Delegate typed = Expression.Lambda(typeof(Func<>).MakeGenericType(resultType), Expression.Convert(Expression.Invoke(Expression.Constant(command)), resultType)).Compile();
            object response = once.Invoke(null, new[] { context, requestKey, typed });
            return Json.Deserialize<Dictionary<string, object>>((string)response.GetType().GetField("Body").GetValue(response));
        };
        Func<Dictionary<string, object>, string> outcomeOf = envelope => (string)Data(envelope)["outcome"];

        // The pawn was already moving there; then the player sent it elsewhere, so the order would
        // now issue a job. The retry, its arguments normalised, must answer as before instead.
        run(key("order_pawn", "move-1", first, new object[] { "Human1", "move", 10, " Crops " }), "alreadySatisfied");
        Dictionary<string, object> retry = run(key("order_pawn", "move-1", first, new object[] { "Human1", "move", 10, "Crops" }), "jobIssued");
        Check(runs == 1 && outcomeOf(retry) == "alreadySatisfied" && !(bool)retry["changed"], "a retry must return the first outcome without acting again");
        run(key("order_pawn", "attack-1", first, new object[] { "Human1", "attack" }), "rejected");
        Check(outcomeOf(run(key("order_pawn", "attack-1", first, new object[] { "Human1", "attack" }), "jobIssued")) == "rejected" && runs == 2, "a rejected outcome is kept too");
        Check(outcomeOf(run(key("place_blueprint", "move-1", first, Array.Empty<object>()), "applied")) == "applied" && runs == 3, "receipts are per tool");

        // A request that failed changed nothing and keeps nothing, so trying it again runs it.
        ExpectCommandError(409, () => run(key("order_pawn", "tend-1", first, new object[] { "Human1", "tend" }), null));
        Check(outcomeOf(run(key("order_pawn", "tend-1", first, new object[] { "Human1", "tend" }), "jobIssued")) == "jobIssued" && runs == 5, "a failed request must not be kept");
        Check(key("order_pawn", null, first, Array.Empty<object>()) == null, "no requestId means no key");
        run(null, "jobIssued");
        run(null, "jobIssued");
        Check(runs == 7, "without a requestId the command runs every time");

        int kept = (int)mod.GetType("RiMCP.Command.CommandReceipts", true).GetField("MaxReceipts", Static).GetValue(null);
        string described = (string)((Dictionary<string, object>)ToolProperties(Tool("order_pawn"))["requestId"])["description"];
        Check(described.Contains("last " + kept + " calls"), "the requestId description must say how many results are kept: " + described);

        ExpectCommandError(409, () => run(key("order_pawn", "move-1", first, new object[] { "Human1", "move", 11, "Crops" }), "jobIssued"));
        ExpectCommandError(409, () => run(key("order_pawn", "move-1", second, new object[] { "Human1", "move", 10, "Crops" }), "jobIssued"));
        Check(runs == 7, "a reused requestId is refused before the command runs");
    }
}
