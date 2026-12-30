using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using Verse;

// Characterization pins for Json.Serialize and BridgeRouter.Dispatch: their whole output today,
// so splitting either one cannot change what an agent receives.
internal static partial class Program
{
    private static void RegisterRouterJsonChecks()
    {
        Test("J1_json_values", CheckJsonValues);
        Test("G1_dispatch_guards", CheckDispatchGuards);
        RegisterRequestBodyChecks();
    }

    // One row per value kind: its label and what Json.Serialize writes, or the exception it throws.
    private static readonly string[] JsonGolden =
    {
        "null -> null",
        "escapes -> \"a\\\"b\\\\c\\b\\f\\n\\r\\t\\u0000\\u0001\\u001f é\"",
        "empty string -> \"\"",
        "true -> true",
        "false -> false",
        "char -> \"x\"",
        "quote char -> \"\\\"\"",
        "control char -> \"\\u001f\"",
        "float -> 1.5",
        "float tenth -> 0.1",
        "float NaN -> null",
        "float infinity -> null",
        "double -> 2.25",
        "double NaN -> null",
        "double negative infinity -> null",
        "int -> -7",
        "long -> 9007199254740993",
        "short -> -300",
        "byte -> 255",
        "uint -> 4000000000",
        "ulong -> 18446744073709551615",
        "ushort -> 65535",
        "sbyte -> -8",
        "decimal -> 1.50",
        "enum -> \"Monday\"",
        "dictionary -> {\"a\":1,\"c\":\"x\"}",
        "empty dictionary -> {}",
        "all-null dictionary -> {}",
        "int-keyed dictionary -> !JsonSerializationException: Unsupported JSON object key type: System.Int32",
        "list -> [1,null,\"a\",true]",
        "empty list -> []",
        "array -> [1.5,2]",
        "nested -> {\"rows\":[{\"id\":\"T1\",\"tags\":[\"a\",\"b\"]},{\"skip\":false}],\"n\":3}",
        "object -> !JsonSerializationException: Unsupported JSON value type: System.Object",
        "dictionary holding an object -> !JsonSerializationException: Unsupported JSON value type: System.Object",
    };

    private static IEnumerable<KeyValuePair<string, object>> JsonCases()
    {
        yield return Case("null", null);
        yield return Case("escapes", "a\"b\\c\b\f\n\r\t\u0000\u0001\u001f é");
        yield return Case("empty string", "");
        yield return Case("true", true);
        yield return Case("false", false);
        yield return Case("char", 'x');
        yield return Case("quote char", '"');
        yield return Case("control char", '\u001f');
        yield return Case("float", 1.5f);
        yield return Case("float tenth", 0.1f);
        yield return Case("float NaN", float.NaN);
        yield return Case("float infinity", float.PositiveInfinity);
        yield return Case("double", 2.25d);
        yield return Case("double NaN", double.NaN);
        yield return Case("double negative infinity", double.NegativeInfinity);
        yield return Case("int", -7);
        yield return Case("long", 9007199254740993L);
        yield return Case("short", (short)-300);
        yield return Case("byte", (byte)255);
        yield return Case("uint", 4000000000u);
        yield return Case("ulong", ulong.MaxValue);
        yield return Case("ushort", ushort.MaxValue);
        yield return Case("sbyte", (sbyte)-8);
        yield return Case("decimal", 1.50m);
        yield return Case("enum", DayOfWeek.Monday);
        yield return Case("dictionary", new Dictionary<string, object> { { "a", 1 }, { "b", null }, { "c", "x" } });
        yield return Case("empty dictionary", new Dictionary<string, object>());
        yield return Case("all-null dictionary", new Dictionary<string, object> { { "a", null } });
        yield return Case("int-keyed dictionary", new Dictionary<int, object> { { 1, "x" } });
        yield return Case("list", new List<object> { 1, null, "a", true });
        yield return Case("empty list", new List<object>());
        yield return Case("array", new object[] { 1.5f, 2 });
        yield return Case("nested", new Dictionary<string, object>
        {
            { "rows", new object[] { new Dictionary<string, object> { { "id", "T1" }, { "tags", TwoTags } }, new Dictionary<string, object> { { "skip", false } } } },
            { "n", 3 },
        });
        yield return Case("object", new object());
        yield return Case("dictionary holding an object", new Dictionary<string, object> { { "a", new object() } });
    }

    private static KeyValuePair<string, object> Case(string label, object value)
    {
        return new KeyValuePair<string, object>(label, value);
    }

    private static void CheckJsonValues()
    {
        MethodInfo serialize = mod.GetType("RiMCP.Util.Json", true).GetMethod("Serialize", Static);
        string[] rows = JsonCases().Select(item => item.Key + " -> " + Written(serialize, item.Value)).ToArray();
        ExpectGolden(rows, JsonGolden);
    }

    private static string Written(MethodInfo serialize, object value)
    {
        try
        {
            return (string)serialize.Invoke(null, new[] { value });
        }
        catch (TargetInvocationException e)
        {
            return "!" + e.InnerException.GetType().Name + ": " + e.InnerException.Message;
        }
    }

    private static void ExpectGolden(string[] rows, string[] golden)
    {
        for (int i = 0; i < Math.Max(rows.Length, golden.Length); i++)
        {
            string row = i < rows.Length ? rows[i] : "(missing)";
            string want = i < golden.Length ? golden[i] : "(missing)";
            Check(row == want, "row " + i + " changed:\n  was " + want + "\n  now " + row);
        }
    }

    // Each guard in the order Dispatch applies it, with the full reply (status and body). Operation
    // and load ids, which differ from run to run, are replaced by <op> and <load>.
    private static readonly string[] DispatchGolden =
    {
        "disabled change -> 403 {\"error\":\"RimMCP is disabled in its settings.\"}",
        "disabled read -> 403 {\"error\":\"RimMCP is disabled in its settings.\"}",
        "group off -> 403 {\"error\":\"set_game_speed is disabled: the Time group is off in RimMCP settings (access: Read only).\"}",
        "tool off in an on group -> 403 {\"error\":\"set_game_speed is turned off in RimMCP settings (access: Custom).\"}",
        "unknown endpoint -> 404 {\"error\":\"Unknown endpoint.\"}",
        "wrong method -> 405 {\"error\":\"Method not allowed for endpoint.\"}",
        "include on a tool without one -> 400 {\"error\":\"get_research takes no include.\"}",
        "unknown include section -> 400 {\"error\":\"get_game_log has no include section nope; it has stackTrace.\"}",
        "known include section -> 200",
        "include on a change is not checked -> 409 {\"error\":\"No game is loaded.\"}",
        "read while changing games -> 503 {\"error\":\"RimWorld is loading, saving, or changing games (operation <op>, load_game), so the game cannot be read or changed right now. Check progress with get_operation, then try again.\"}",
        "change while changing games -> 503 {\"error\":\"RimWorld is loading, saving, or changing games (operation <op>, load_game), so the game cannot be read or changed right now. Check progress with get_operation, then try again.\"}",
        "operation status while changing games -> 200",
        "tool list while changing games -> 200",
        "change in multiplayer -> 409 {\"error\":\"RimMCP does not change the game or control time during a Multiplayer session, so every player's game stays in sync. Reads still work.\"}",
        "read in multiplayer -> 200 {\"schemaVersion\":\"1\",\"tick\":0,\"truncated\":false,\"data\":{\"projects\":[{\"defName\":\"RegressionAlpha\",\"label\":\"RegressionAlpha\",\"techLevel\":\"Undefined\",\"baseCost\":100},{\"defName\":\"RegressionBeta\",\"label\":\"RegressionBeta\",\"techLevel\":\"Undefined\",\"baseCost\":100},{\"defName\":\"RegressionGamma\",\"label\":\"RegressionGamma\",\"techLevel\":\"Undefined\",\"baseCost\":100}]}}",
        "preview in multiplayer -> 400 {\"error\":\"Missing required field 'placements'.\"}",
        "preview_launch in multiplayer -> 409 {\"error\":\"No map is loaded.\"}",
        "preview_caravan_draft in multiplayer -> 409 {\"error\":\"Load or select the caravan's origin map.\"}",
        "set_operation preview in multiplayer -> 409 {\"error\":\"No active map is loaded.\"}",
        "clear_notifications preview in multiplayer -> 409 {\"error\":\"No game is loaded.\"}",
        "clear_notifications in multiplayer -> 409 {\"error\":\"RimMCP does not change the game or control time during a Multiplayer session, so every player's game stays in sync. Reads still work.\"}",
        "change while held -> 409 {\"error\":\"Operation <op> (load_game) saved the colony and is about to replace the game, so the game is held unchanged until then. Check it with get_operation.\"}",
        "other tool reusing the held requestId -> 409 {\"error\":\"Operation <op> (load_game) saved the colony and is about to replace the game, so the game is held unchanged until then. Check it with get_operation.\"}",
        "retry of the holding operation -> 409 {\"error\":\"requestId 'held-1' was already used for a different load_game call (operation <op>).\"}",
        "preview while held -> 400 {\"error\":\"Missing required field 'placements'.\"}",
        "read while held -> 200 {\"schemaVersion\":\"1\",\"tick\":0,\"truncated\":false,\"data\":{\"projects\":[{\"defName\":\"RegressionAlpha\",\"label\":\"RegressionAlpha\",\"techLevel\":\"Undefined\",\"baseCost\":100},{\"defName\":\"RegressionBeta\",\"label\":\"RegressionBeta\",\"techLevel\":\"Undefined\",\"baseCost\":100},{\"defName\":\"RegressionGamma\",\"label\":\"RegressionGamma\",\"techLevel\":\"Undefined\",\"baseCost\":100}]}}",
        "answering a confirmation while held -> 409 {\"error\":\"The player answers this question on screen. With Unattended game setup on, a RimMCP setting, agents answer.\"}",
        "cancel while held -> 200 {\"schemaVersion\":\"1\",\"programState\":\"Entry\",\"changed\":true,\"data\":{\"operationId\":\"<op>\",\"tool\":\"load_game\",\"state\":\"running\",\"done\":false,\"step\":\"holding\",\"requestId\":\"held-1\",\"elapsedSeconds\":<s>,\"cancel\":\"The operation stops at its next step.\"}}",
        "retry naming an earlier load -> 409 {\"error\":\"requestId 'held-1' was already used for a different load_game call (operation <op>).\"}",
        "new request naming an earlier load -> 409 {\"error\":\"This command expected load an-earlier-load, but the loaded game is none. Another save was loaded; read the colony again before acting.\"}",
        "earlier load with no game -> 409 {\"error\":\"This command expected load earlier, but the loaded game is none. Another save was loaded; read the colony again before acting.\"}",
        "earlier load -> 409 {\"error\":\"This command expected load earlier, but the loaded game is <load>. Another save was loaded; read the colony again before acting.\"}",
        "the loaded game's id -> 409 {\"error\":\"No game is loaded.\"}",
        "no expected load -> 409 {\"error\":\"No game is loaded.\"}",
        "malformed body -> 400",
    };

    private static void CheckDispatchGuards()
    {
        var rows = new List<string>();
        Type runtime = mod.GetType("RiMCP.Bridge.BridgeRuntime", true);
        FieldInfo multiplayer = mod.GetType("RiMCP.Bridge.GameContext", true).GetField("multiplayerCheck", Static);
        Runner().GetMethod("Reset", Static).Invoke(null, null);
        try
        {
            SetAccess("full", AllGroups());
            DispatchAccessRows(rows, runtime);
            DispatchIncludeRows(rows);
            DispatchBusyRows(rows);
            DispatchMultiplayerRows(rows, multiplayer);
            DispatchHeldRows(rows);
            DispatchLoadRows(rows);
        }
        finally
        {
            multiplayer.SetValue(null, null);
            Current.Game = null;
            Runner().GetMethod("Reset", Static).Invoke(null, null);
            SetAccess("full", AllGroups());
        }
        ExpectGolden(rows.ToArray(), DispatchGolden);
    }

    private static readonly string[] ReadOnlyGroups = { "observe", "diagnostics" };
    private static readonly string[] SpeedToolOff = { "set_game_speed" };
    private static readonly string[] TwoTags = { "a", "b" };

    private static void DispatchAccessRows(List<string> rows, Type runtime)
    {
        runtime.GetMethod("Disable", Static).Invoke(null, null);
        rows.Add(Sent("disabled change", "PUT", "/v1/time/speed", "{\"speed\":\"Paused\"}"));
        rows.Add(Sent("disabled read", "GET", "/v1/research"));
        SetAccess("readOnly", ReadOnlyGroups);
        rows.Add(Sent("group off", "PUT", "/v1/time/speed", "{\"speed\":\"Paused\"}"));
        MethodInfo apply = runtime.GetMethod("ApplyAccess", Static, null, new[] { typeof(string), typeof(IEnumerable<string>), typeof(IEnumerable<string>), typeof(IEnumerable<string>) }, null);
        apply.Invoke(null, new object[] { "custom", AllGroups(), Array.Empty<string>(), SpeedToolOff });
        rows.Add(Sent("tool off in an on group", "PUT", "/v1/time/speed", "{\"speed\":\"Paused\"}"));
        SetAccess("full", AllGroups());
        rows.Add(Sent("unknown endpoint", "GET", "/v1/nowhere"));
        rows.Add(Sent("wrong method", "DELETE", "/v1/research"));
    }

    private static void DispatchIncludeRows(List<string> rows)
    {
        rows.Add(Sent("include on a tool without one", "GET", "/v1/research?include=mods"));
        rows.Add(Sent("unknown include section", "GET", "/v1/debug/log?include=nope,stackTrace"));
        rows.Add(Status("known include section", "GET", "/v1/debug/log?include=stackTrace"));
        rows.Add(Sent("include on a change is not checked", "PUT", "/v1/time/speed?include=nope", "{\"speed\":\"Paused\"}"));
    }

    private static void DispatchBusyRows(List<string> rows)
    {
        bool released = false;
        object loading = StartOperation("load_game", "gameSetup", null, null, operation => LoadingUntil(operation, () => released));
        RunnerUpdate();
        string id = OperationId(loading);
        rows.Add(Sent("read while changing games", "GET", "/v1/research").Replace(id, "<op>"));
        rows.Add(Sent("change while changing games", "PUT", "/v1/time/speed", "{\"speed\":\"Paused\"}").Replace(id, "<op>"));
        rows.Add(Status("operation status while changing games", "GET", "/v1/operations/" + id));
        rows.Add(Status("tool list while changing games", "GET", "/v1/tools"));
        released = true;
        RunnerUpdate();
        RunnerUpdate();
        Runner().GetMethod("Reset", Static).Invoke(null, null);
    }

    private static void DispatchMultiplayerRows(List<string> rows, FieldInfo multiplayer)
    {
        multiplayer.SetValue(null, (Func<bool>)(() => true));
        rows.Add(Sent("change in multiplayer", "PUT", "/v1/time/speed", "{\"speed\":\"Paused\"}"));
        rows.Add(Sent("read in multiplayer", "GET", "/v1/research"));
        rows.Add(Sent("preview in multiplayer", "POST", "/v1/blueprints", "{\"preview\":true}"));
        rows.Add(Sent("preview_launch in multiplayer", "POST", "/v1/launch/preview", "{}"));
        rows.Add(Sent("preview_caravan_draft in multiplayer", "POST", "/v1/caravans/draft/preview", "{}"));
        rows.Add(Sent("set_operation preview in multiplayer", "PUT", "/v1/surgery/Human1", "{\"action\":\"add\",\"recipe\":\"Any\",\"preview\":true}"));
        rows.Add(Sent("clear_notifications preview in multiplayer", "POST", "/v1/notifications/clear", "{\"preview\":true}"));
        rows.Add(Sent("clear_notifications in multiplayer", "POST", "/v1/notifications/clear", "{}"));
        multiplayer.SetValue(null, null);
    }

    private static void DispatchHeldRows(List<string> rows)
    {
        bool released = false;
        object holding = StartOperation("load_game", "gameSetup", "held-1", "fp", operation => HoldUntil(operation, () => released));
        RunnerUpdate();
        string id = OperationId(holding);
        rows.Add(Sent("change while held", "PUT", "/v1/time/speed", "{\"speed\":\"Normal\"}").Replace(id, "<op>"));
        rows.Add(Sent("other tool reusing the held requestId", "PUT", "/v1/time/speed", "{\"speed\":\"Normal\",\"requestId\":\"held-1\"}").Replace(id, "<op>"));
        rows.Add(Sent("retry of the holding operation", "POST", "/v1/session/load", "{\"name\":\"x\",\"requestId\":\"held-1\"}").Replace(id, "<op>"));
        rows.Add(Sent("preview while held", "POST", "/v1/blueprints", "{\"preview\":true}").Replace(id, "<op>"));
        rows.Add(Sent("read while held", "GET", "/v1/research").Replace(id, "<op>"));
        rows.Add(Sent("answering a confirmation while held", "POST", "/v1/operations/" + id + "/answer", "{}").Replace(id, "<op>"));
        rows.Add(Sent("cancel while held", "POST", "/v1/operations/" + id + "/cancel", "{}").Replace(id, "<op>"));
        released = true;
        RunnerUpdate();
        rows.Add(Sent("retry naming an earlier load", "POST", "/v1/session/load", "{\"name\":\"x\",\"expectedLoadId\":\"an-earlier-load\",\"requestId\":\"held-1\"}").Replace(id, "<op>"));
        rows.Add(Sent("new request naming an earlier load", "POST", "/v1/session/load", "{\"name\":\"x\",\"expectedLoadId\":\"an-earlier-load\",\"requestId\":\"new-1\"}").Replace(id, "<op>"));
        Runner().GetMethod("Reset", Static).Invoke(null, null);
    }

    private static void DispatchLoadRows(List<string> rows)
    {
        Type context = mod.GetType("RiMCP.Bridge.GameContext", true);
        rows.Add(Sent("earlier load with no game", "PUT", "/v1/time/speed", "{\"speed\":\"Paused\",\"expectedLoadId\":\"earlier\"}"));
        Current.Game = (Game)FormatterServices.GetUninitializedObject(typeof(Game));
        string loaded = (string)context.GetProperty("LoadId", Static).GetValue(null);
        rows.Add(Sent("earlier load", "PUT", "/v1/time/speed", "{\"speed\":\"Paused\",\"expectedLoadId\":\"earlier\"}").Replace(loaded, "<load>"));
        rows.Add(Sent("the loaded game's id", "PUT", "/v1/time/speed", "{\"speed\":\"Paused\",\"expectedLoadId\":\"" + loaded + "\"}"));
        rows.Add(Sent("no expected load", "PUT", "/v1/time/speed", "{\"speed\":\"Paused\"}"));
        // The deserializer's own wording differs between Mono and .NET, so only the status is pinned.
        rows.Add(Status("malformed body", "PUT", "/v1/time/speed", "{not json"));
        Current.Game = null;
    }

    // An operation's age in a reply depends on how fast the harness runs.
    private static readonly Regex ElapsedSeconds = new Regex("\"elapsedSeconds\":[0-9.]+");

    private static object Reply(string method, string path, string body)
    {
        return Invoke("RiMCP.Bridge.BridgeRouter", "Handle", Request(path, method, body ?? (method == "GET" ? null : "{}")));
    }

    private static string Sent(string label, string method, string path, string body = null)
    {
        object reply = Reply(method, path, body);
        string text = ElapsedSeconds.Replace((string)reply.GetType().GetField("Body").GetValue(reply), "\"elapsedSeconds\":<s>");
        return label + " -> " + (int)reply.GetType().GetField("StatusCode").GetValue(reply) + " " + text;
    }

    // For replies whose body holds times or game state: the status alone is pinned.
    private static string Status(string label, string method, string path, string body = null)
    {
        object reply = Reply(method, path, body);
        return label + " -> " + (int)reply.GetType().GetField("StatusCode").GetValue(reply);
    }
}
