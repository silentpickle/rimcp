using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

// What the router makes of a command's body: the fields it reads itself, and JSON that is broken or of the wrong type.
internal static partial class Program
{
    private const string SpeedPath = "/v1/time/speed";
    private const string BlueprintPath = "/v1/blueprints";

    private static void RegisterRequestBodyChecks()
    {
        Test("G2_body_outcomes", CheckBodyOutcomes);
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
}
