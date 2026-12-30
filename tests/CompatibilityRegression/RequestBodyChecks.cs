using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

// What the router makes of a command's body: the fields it reads itself, and JSON that is broken or of the wrong type.
internal static partial class Program
{
    private const string SpeedPath = "/v1/time/speed";
    private const string BlueprintPath = "/v1/blueprints";

    private static void RegisterRequestBodyChecks()
    {
        Test("G2_body_outcomes", CheckBodyOutcomes);
        Test("G3_body_keys", CheckBodyKeys);
        Test("G4_unknown_keys", CheckUnknownKeys);
    }

    // Bodies for a call that has no preview.
    private static readonly string[] PlainBodies =
    {
        "", " ", "null", "{}", "5", "\"x\"", "true", "{not json", "{\"speed\":\"Paused\"", "{\"speed\":\"Paused\"} trailing",
        "{\"requestId\":5}", "{\"requestId\":null}", "{\"requestId\":{\"a\":1}}", "{\"requestId\":[1]}", "{\"requestId\":\"a\",\"requestId\":\"b\"}",
        "{\"expectedLoadId\":5}", "{\"expectedLoadId\":null}", "{\"expectedLoadId\":\"earlier\"}", "{\"expectedLoadId\":{\"a\":1}}",
        "{\"expectedLoadId\":\"a\",\"expectedLoadId\":\"b\"}",
    };

    // Bodies for a call that can preview. While the game is held, a preview is answered and a change is not.
    private static readonly string[] PreviewBodies =
    {
        "{}", "{\"preview\":true}", "{\"preview\":false}", "{\"preview\":1}", "{\"preview\":0}", "{\"preview\":\"true\"}", "{\"preview\":\" true \"}", "{\"preview\":\"True\"}",
        "{\"preview\":\"yes\"}", "{\"preview\":null}", "{\"preview\":{}}", "{\"preview\":{\"a\":1}}", "{\"preview\":true,\"preview\":false}", "{\"preview\":true", "{\"preview\":true,",
        // The JSON reader fails on this one with an IndexOutOfRangeException.
        "{\"preview\":true,\"q\":0[{\"x\":1.5}],\"r\":null}",
    };

    // Each body's status with everything allowed, while the game is held, and with the tool off.
    private static readonly string[] BodyGolden =
    {
        "speed  -> 400 logged, 409 logged, 403 logged",
        "speed   -> 400 logged, 409 logged, 403 logged",
        "speed null -> 400 logged, 409 logged, 403 logged",
        "speed {} -> 400 logged, 409 logged, 403 logged",
        "speed 5 -> 400 logged, 400 logged, 403 logged",
        "speed \"x\" -> 400 logged, 400 logged, 403 logged",
        "speed true -> 400 logged, 400 logged, 403 logged",
        "speed {not json -> 400 logged, 400 logged, 403 logged",
        "speed {\"speed\":\"Paused\" -> 409 logged, 409 logged, 403 logged",
        "speed {\"speed\":\"Paused\"} trailing -> 400 logged, 400 logged, 403 logged",
        "speed {\"requestId\":5} -> 400 logged, 409 logged, 403 logged",
        "speed {\"requestId\":null} -> 400 logged, 409 logged, 403 logged",
        "speed {\"requestId\":{\"a\":1}} -> 400 logged, 400 logged, 403 logged",
        "speed {\"requestId\":[1]} -> 400 logged, 400 logged, 403 logged",
        "speed {\"requestId\":\"a\",\"requestId\":\"b\"} -> 400 logged, 400 logged, 403 logged",
        "speed {\"expectedLoadId\":5} -> 409 logged, 409 logged, 403 logged",
        "speed {\"expectedLoadId\":null} -> 400 logged, 409 logged, 403 logged",
        "speed {\"expectedLoadId\":\"earlier\"} -> 409 logged, 409 logged, 403 logged",
        "speed {\"expectedLoadId\":{\"a\":1}} -> 400 logged, 400 logged, 403 logged",
        "speed {\"expectedLoadId\":\"a\",\"expectedLoadId\":\"b\"} -> 400 logged, 400 logged, 403 logged",
        "blueprint {} -> 400 logged, 409 logged, 403 logged",
        "blueprint {\"preview\":true} -> 400, 400, 403",
        "blueprint {\"preview\":false} -> 400 logged, 409 logged, 403 logged",
        "blueprint {\"preview\":1} -> 400, 400, 403",
        "blueprint {\"preview\":0} -> 400 logged, 409 logged, 403 logged",
        "blueprint {\"preview\":\"true\"} -> 400, 400, 403",
        "blueprint {\"preview\":\" true \"} -> 400, 400, 403",
        "blueprint {\"preview\":\"True\"} -> 400 logged, 409 logged, 403 logged",
        "blueprint {\"preview\":\"yes\"} -> 400 logged, 409 logged, 403 logged",
        "blueprint {\"preview\":null} -> 400 logged, 409 logged, 403 logged",
        "blueprint {\"preview\":{}} -> 400 logged, 409 logged, 403 logged",
        "blueprint {\"preview\":{\"a\":1}} -> 400 logged, 409 logged, 403 logged",
        "blueprint {\"preview\":true,\"preview\":false} -> 400 logged, 409 logged, 403 logged",
        "blueprint {\"preview\":true -> 400, 400, 403",
        "blueprint {\"preview\":true, -> 400, 400, 403",
        "blueprint {\"preview\":true,\"q\":0[{\"x\":1.5}],\"r\":null} -> 400 logged, 400 logged, 403 logged",
    };

    private static void CheckBodyOutcomes()
    {
        var states = new List<string[]>();
        Runner().GetMethod("Reset", Static).Invoke(null, null);
        try
        {
            SetAccess("full", AllGroups());
            states.Add(BodyOutcomes());
            StartOperation("load_game", "gameSetup", "held-1", "fp", operation => HoldUntil(operation, () => false));
            RunnerUpdate();
            states.Add(BodyOutcomes());
            SetAccess("readOnly", ReadOnlyGroups);
            states.Add(BodyOutcomes());
        }
        finally
        {
            Runner().GetMethod("Reset", Static).Invoke(null, null);
            SetAccess("full", AllGroups());
        }
        IEnumerable<string> bodies = PlainBodies.Select(body => "speed " + body).Concat(PreviewBodies.Select(body => "blueprint " + body));
        ExpectGolden(bodies.Select((body, row) => body + " -> " + string.Join(", ", states.Select(state => state[row]).ToArray())).ToArray(), BodyGolden);
    }

    private static string[] BodyOutcomes()
    {
        return PlainBodies.Select(body => BodyOutcome("PUT", SpeedPath, body)).Concat(PreviewBodies.Select(body => BodyOutcome("POST", BlueprintPath, body))).ToArray();
    }

    // The status, and whether the call went into the agent log. The deserializer's wording differs between runtimes.
    private static string BodyOutcome(string method, string path, string body)
    {
        FieldInfo lastEntry = mod.GetType("RiMCP.Command.AgentLog", true).GetField("lastId", Static);
        int before = (int)lastEntry.GetValue(null);
        object reply = Reply(method, path, body);
        return (int)reply.GetType().GetField("StatusCode").GetValue(reply) + ((int)lastEntry.GetValue(null) == before ? "" : " logged");
    }

    private const string SpeedTakes = "set_game_speed has no body field {0}; it takes speed, expectedLoadId.";

    // A key the tool doesn't have is refused by name, after access and before anything the game would say.
    private static void CheckUnknownKeys()
    {
        SetAccess("full", AllGroups());
        ExpectError("PUT", SpeedPath, "{\"speed\":\"Paused\",\"sped\":1}", BadRequest400, string.Format(CultureInfo.InvariantCulture, SpeedTakes, "sped"));
        ExpectError("PUT", SpeedPath, "{\"Speed\":1,\"a b\":{\"speed\":2},\"\":3}", BadRequest400, string.Format(CultureInfo.InvariantCulture, SpeedTakes, "Speed, a b, "));
        // It would run although its caller asked for a preview.
        ExpectError("PUT", SpeedPath, "{\"speed\":\"Paused\",\"preview\":true}", BadRequest400, string.Format(CultureInfo.InvariantCulture, SpeedTakes, "preview"));
        ExpectError("POST", "/v1/operations/op-none/cancel", "{\"force\":true}", BadRequest400, "cancel_operation has no body field force; it takes nothing in its body.");
        ExpectError("PUT", "/v1/settings", "{\"speed\":1}", BadRequest400, "set_game_settings has no body field speed; it takes storytellerDefName, difficultyDefName, runInBackground, pauseOnLoad, automaticPauseMode, autosaveIntervalDays, volumeMaster, volumeMusic, expectedLoadId.");
        ExpectError("PUT", SpeedPath, "{\"speed\":\"Paused\",\"requestId\":\"r1\",\"expectedLoadId\":null}", Conflict, "No game is loaded.");
        SetAccess("readOnly", ReadOnlyGroups);
        try
        {
            ExpectError("PUT", SpeedPath, "{\"sped\":1}", Forbidden, "set_game_speed is disabled: the Time group is off in RimMCP settings (access: Read only).");
        }
        finally
        {
            SetAccess("full", AllGroups());
        }
    }

    private static void ExpectError(string method, string path, string body, int status, string message)
    {
        object reply = Reply(method, path, body);
        string said = Field<string>(reply, "ErrorMessage");
        Check(Field<int>(reply, "StatusCode") == status && said == message, body + " answered " + Field<int>(reply, "StatusCode") + " " + said);
    }

    // Keys the router reads itself, whatever the tool.
    private static readonly string[] RouterKeys = { "expectedLoadId", "requestId" };

    // A body that several tools read has fields that some of them have no use for, so their tools don't list them.
    private static readonly string[] UnlistedGolden =
    {
        "build-roof def",
        "build-roof sections",
        "build-roof smooth",
        "cancel-setup expectedRevision",
        "commit-launch view",
        "leave-game name",
        "preview-caravan-draft expectedRevision",
        "preview-launch action",
        "preview-launch arrival",
        "preview-launch declareWar",
        "preview-launch leaveBehind",
        "preview-launch loseContents",
        "preview-launch x",
        "preview-launch z",
        "set-building-toggle aim2Id",
        "set-building-toggle aim2X",
        "set-building-toggle aim2Z",
        "set-building-toggle aimId",
        "set-building-toggle aimTile",
        "set-building-toggle aimWorldObjectId",
        "set-building-toggle aimX",
        "set-building-toggle aimZ",
        "set-building-toggle destinationX",
        "set-building-toggle destinationZ",
        "set-building-toggle irreversible",
        "set-building-toggle rotation",
        "set-building-toggle targetId",
        "set-building-toggle times",
        "set-building-toggle x",
        "set-building-toggle z",
        "smooth-walls def",
        "smooth-walls sections",
        "smooth-walls smooth",
    };

    // The manifest lists every field a command's handler reads, and no field that nothing reads: the router refuses the
    // rest. The handlers' own code says which body each one reads.
    private static void CheckBodyKeys()
    {
        var unlisted = new List<string>();
        var wrong = new List<string>();
        var handlers = (IDictionary)mod.GetType("RiMCP.Bridge.BridgeRouter", true).GetField("Handlers", Static).GetValue(null);
        foreach (object spec in (IEnumerable)mod.GetType("RiMCP.Shared.ToolManifest", true).GetProperty("All", Static).GetValue(null))
        {
            if (Field<string>(spec, "Method") == "GET")
            {
                continue;
            }
            string id = Field<string>(spec, "HandlerId");
            string[] listed = Field<string[]>(spec, "BodyKeys").Except(RouterKeys).ToArray();
            string[] read = KeysRead(((Delegate)handlers[id]).Method).Except(RouterKeys).ToArray();
            wrong.AddRange(listed.Except(read).Select(key => id + " lists " + key + ", which it never reads"));
            unlisted.AddRange(read.Except(listed).Select(key => id + " " + key));
        }
        Check(wrong.Count == 0, string.Join("; ", wrong.ToArray()));
        ExpectGolden(unlisted.OrderBy(row => row, StringComparer.Ordinal).ToArray(), UnlistedGolden);
    }

    private static string[] KeysRead(MethodInfo handler)
    {
        if (handler.DeclaringType.Name == "GameSettingsCommandService")
        {
            // It reads its body by a table of its own.
            return ((IDictionary)handler.DeclaringType.GetField("FieldReaders", Static).GetValue(null)).Keys.Cast<string>().ToArray();
        }
        return BodiesRead(handler).SelectMany(body => body.GetProperties(Instance))
            .Select(property => property.GetCustomAttribute<DataMemberAttribute>()).Where(member => member != null)
            .Select(member => member.Name).Distinct().ToArray();
    }

    // The types a handler, or a method of its class that it calls, passes to CommandUtil.ReadBody.
    private static IEnumerable<Type> BodiesRead(MethodInfo handler)
    {
        MethodInfo[] calls = Called(handler).ToArray();
        return calls.Concat(calls.Where(call => call.DeclaringType == handler.DeclaringType).SelectMany(Called))
            .Where(call => call.Name == "ReadBody" && call.IsGenericMethod).Select(call => call.GetGenericArguments()[0]).Distinct();
    }

    private const byte CallOpcode = 0x28;
    private const int TokenSize = 4;

    // Every method called by a call instruction. Bytes that only look like one name no method, or one that matters to nobody.
    private static IEnumerable<MethodInfo> Called(MethodInfo method)
    {
        byte[] code = method.GetMethodBody().GetILAsByteArray();
        return Enumerable.Range(0, Math.Max(0, code.Length - TokenSize)).Where(at => code[at] == CallOpcode)
            .Select(at => MethodAt(method.Module, BitConverter.ToInt32(code, at + 1))).Where(called => called != null);
    }

    private static MethodInfo MethodAt(Module module, int token)
    {
        try
        {
            return module.ResolveMethod(token) as MethodInfo;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
