using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;

// Operations that run a step per frame: retries, cancelling, and stopping at a safe step.
internal static partial class Program
{
    private static void RegisterOperationChecks()
    {
        Test("operations run one at a time, a step per frame, and stop at a safe step when cancelled or revoked", CheckOperationRunner);
        Test("operation retries return the original operation or an expired answer, for the last 1,000 requests", CheckOperationRetries);
    }

    private static void RegisterBusyOperationChecks()
    {
        Test("while the game changes only operation status answers, and cancelling follows the target's group", CheckBusyRouterAndCancel);
    }

    private static void RegisterOperationStopChecks()
    {
        Test("a stop asked for during an operation's last native step is reported, not lost", CheckStopAtLastNativeStep);
        Test("the master switch stops every operation, and stopping one follows its own tool", CheckOperationStopsFollowAccess);
        Test("while the game is held for a replacement, changes wait, and retries pass the load guard", CheckHeldGameAndRetries);
    }

    // Operations: a step factory for tests, built as the internal Func<Operation, IEnumerable<string>>.
    private static Delegate Steps(Func<object, IEnumerable<string>> body)
    {
        Type operation = mod.GetType("RiMCP.Command.Operation", true);
        ParameterExpression parameter = Expression.Parameter(operation, "operation");
        Expression call = Expression.Invoke(Expression.Constant(body), Expression.Convert(parameter, typeof(object)));
        return Expression.Lambda(typeof(Func<,>).MakeGenericType(operation, typeof(IEnumerable<string>)), call, parameter).Compile();
    }

    private static Type Runner()
    {
        return mod.GetType("RiMCP.Command.OperationRunner", true);
    }

    private static object StartOperation(string tool, string group, string requestId, string fingerprint, Func<object, IEnumerable<string>> body)
    {
        try { return Runner().GetMethod("Start", Static).Invoke(null, new object[] { tool, group, requestId, fingerprint, Steps(body) }); }
        catch (TargetInvocationException e) { throw e.InnerException ?? e; }
    }

    private static void RunnerUpdate()
    {
        Runner().GetMethod("Update", Static).Invoke(null, null);
    }

    private static object OperationById(string id)
    {
        return Runner().GetMethod("Find", Static).Invoke(null, new object[] { id });
    }

    private static string OperationState(object operation)
    {
        return Field<string>(operation, "State");
    }

    private static string OperationId(object operation)
    {
        return Field<string>(operation, "Id");
    }

    private static void SetOperationField(object operation, string name, object value)
    {
        operation.GetType().GetField(name).SetValue(operation, value);
    }

    private static IEnumerable<string> TwoSteps(List<string> log)
    {
        log.Add("a");
        yield return "a";
        log.Add("b");
        yield return "b";
    }

    private static IEnumerable<string> Finish()
    {
        yield break;
    }

    private static void CheckOperationRunner()
    {
        Runner().GetMethod("Reset", Static).Invoke(null, null);
        try
        {
            List<string> log = new List<string>();
            object first = StartOperation("save_game", "gameSetup", null, null, _ => TwoSteps(log));
            Check(OperationState(first) == "queued" && log.Count == 0, "starting queues the operation; its steps run on later frames");
            ExpectCommandError(409, () => StartOperation("load_game", "gameSetup", null, null, _ => Finish()));
            RunnerUpdate();
            Check(OperationState(first) == "running" && Field<string>(first, "Step") == "a", "each frame runs one step");
            RunnerUpdate();
            RunnerUpdate();
            Check(OperationState(first) == "succeeded" && log.SequenceEqual(new[] { "a", "b" }) && (bool)first.GetType().GetProperty("Done").GetValue(first), "the operation succeeds after its last step");

            // A step can end the operation with another outcome.
            Type ended = mod.GetType("RiMCP.Command.OperationEnded", true);
            object failing = StartOperation("save_game", "gameSetup", null, null, _ => Throws((Exception)Activator.CreateInstance(ended, "unverified", "log hidden")));
            RunnerUpdate();
            Check(OperationState(failing) == "unverified" && Field<string>(failing, "Message") == "log hidden", "a step's OperationEnded sets the outcome");

            // Cancelled before it starts, it never runs; cancelling a finished one changes nothing.
            log.Clear();
            object queued = StartOperation("save_game", "gameSetup", null, null, _ => TwoSteps(log));
            MethodInfo cancel = Runner().GetMethod("Cancel", Static);
            Check((bool)cancel.Invoke(null, new object[] { queued, "stop" }) && OperationState(queued) == "cancelled" && log.Count == 0, "a queued operation cancels at once");
            Check(!(bool)cancel.Invoke(null, new object[] { first, "stop" }), "cancelling a finished operation reports that it had finished");

            // A native step cannot be interrupted: cancellation waits for it, then stops before the next.
            log.Clear();
            object native = StartOperation("leave_game", "gameSetup", null, null, operation => NativeThenMore(operation, log));
            RunnerUpdate();
            Check(Field<bool>(native, "InNativeStep"), "the operation is in its native step");
            cancel.Invoke(null, new object[] { native, "stop" });
            RunnerUpdate();
            Check(OperationState(native) == "running" && log.Contains("native done"), "the native step finishes despite the cancellation");
            RunnerUpdate();
            Check(OperationState(native) == "cancelled" && !log.Contains("after"), "the operation stops at the next step boundary");

            // Revocation affects only its group; a queued operation never starts.
            object observe = StartOperation("find_starting_sites", "observe", null, null, _ => TwoSteps(new List<string>()));
            MethodInfo revoke = Runner().GetMethod("Revoke", Static);
            revoke.Invoke(null, new object[] { "gameSetup", "access off" });
            Check(OperationState(observe) == "queued", "revoking Game setup leaves other groups' operations alone");
            revoke.Invoke(null, new object[] { "observe", "access off" });
            Check(OperationState(observe) == "revoked" && Field<string>(observe, "Message") == "access off", "a queued operation of the revoked group never starts");

            // Only finished operations are evicted, oldest first, past the limit.
            Runner().GetMethod("Reset", Static).Invoke(null, null);
            int max = (int)Runner().GetField("MaxCompleted", Static).GetValue(null);
            List<string> ids = new List<string>();
            for (int i = 0; i < max + 8; i++)
            {
                object operation = StartOperation("save_game", "gameSetup", null, null, _ => Finish());
                ids.Add(OperationId(operation));
                RunnerUpdate();
            }
            Check(ids.Take(8).All(id => OperationById(id) == null) && ids.Skip(8).All(id => OperationById(id) != null), "the last " + max + " finished operations are kept");
        }
        finally
        {
            Runner().GetMethod("Reset", Static).Invoke(null, null);
        }
    }

    private static IEnumerable<string> Throws(Exception exception)
    {
        throw exception;
#pragma warning disable CS0162
        yield break;
#pragma warning restore CS0162
    }

    // A native step that is the operation's last: nothing runs after it.
    private static IEnumerable<string> NativeLast(object operation, Func<bool> released)
    {
        SetOperationField(operation, "InNativeStep", true);
        while (!released())
        {
            yield return "native";
        }
        SetOperationField(operation, "InNativeStep", false);
    }

    private static IEnumerable<string> HoldUntil(object operation, Func<bool> released)
    {
        operation.GetType().GetField("ProtectsGame", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).SetValue(operation, true);
        while (!released())
        {
            yield return "holding";
        }
    }

    private static void CheckStopAtLastNativeStep()
    {
        Runner().GetMethod("Reset", Static).Invoke(null, null);
        try
        {
            bool released = false;
            object leaving = StartOperation("leave_game", "gameSetup", null, null, operation => NativeLast(operation, () => released));
            RunnerUpdate();
            Runner().GetMethod("Cancel", Static).Invoke(null, new object[] { leaving, "Cancelled with cancel_operation." });
            Check(OperationState(leaving) == "running", "a native step finishes before a cancellation");
            released = true;
            RunnerUpdate();
            Check(OperationState(leaving) == "cancelled" && Field<string>(leaving, "Message").Contains("already finished"), "a cancellation waiting on the last native step is reported, with what stands: " + OperationState(leaving) + ", " + Field<string>(leaving, "Message"));

            bool loaded = false;
            object loading = StartOperation("load_game", "gameSetup", null, null, operation => NativeLast(operation, () => loaded));
            RunnerUpdate();
            Runner().GetMethod("Revoke", Static).Invoke(null, new object[] { "gameSetup", "Game setup access was turned off." });
            loaded = true;
            RunnerUpdate();
            Check(OperationState(loading) == "revoked" && Field<string>(loading, "Message").Contains("already finished"), "a revocation waiting on the last native step is reported too: " + OperationState(loading));
        }
        finally
        {
            Runner().GetMethod("Reset", Static).Invoke(null, null);
        }
    }

    private static void CheckOperationStopsFollowAccess()
    {
        Type runtime = mod.GetType("RiMCP.Bridge.BridgeRuntime", true);
        MethodInfo handle = mod.GetType("RiMCP.Bridge.BridgeRouter", true).GetMethod("Handle", Static);
        Func<object, int> status = response => (int)response.GetType().GetField("StatusCode").GetValue(response);
        Runner().GetMethod("Reset", Static).Invoke(null, null);
        try
        {
            SetAccess("full", AllGroups());
            List<string> log = new List<string>();
            object search = StartOperation("find_starting_sites", "observe", null, null, _ => TwoSteps(log));
            runtime.GetMethod("Disable", Static).Invoke(null, null);
            Check(OperationState(search) == "revoked" && log.Count == 0, "turning agents off stops an Observe operation too, before it runs");
            SetAccess("full", AllGroups());

            MethodInfo apply = runtime.GetMethod("ApplyAccess", Static, null, new[] { typeof(string), typeof(IEnumerable<string>), typeof(IEnumerable<string>), typeof(IEnumerable<string>) }, null);
            apply.Invoke(null, new object[] { "custom", AllGroups().Where(group => group != "gameSetup").ToArray(), new[] { "save_game" }, Array.Empty<string>() });
            object saving = StartOperation("save_game", "gameSetup", null, null, _ => TwoSteps(log));
            object stopped = handle.Invoke(null, new[] { Request("/v1/operations/" + OperationId(saving) + "/cancel", "POST", "{}") });
            Check(status(stopped) == 200 && OperationState(saving) == "cancelled", "a tool turned on by itself can be stopped, though its group is off");
            object loading = StartOperation("load_game", "gameSetup", null, null, _ => TwoSteps(log));
            object refused = handle.Invoke(null, new[] { Request("/v1/operations/" + OperationId(loading) + "/cancel", "POST", "{}") });
            Check(status(refused) == 403, "stopping a tool that is off is refused");
        }
        finally
        {
            Runner().GetMethod("Reset", Static).Invoke(null, null);
            SetAccess("full", AllGroups());
        }
    }

    private static void CheckHeldGameAndRetries()
    {
        MethodInfo handle = mod.GetType("RiMCP.Bridge.BridgeRouter", true).GetMethod("Handle", Static);
        Func<object, int> status = response => (int)response.GetType().GetField("StatusCode").GetValue(response);
        Func<object, string> body = response => (string)response.GetType().GetField("Body").GetValue(response);
        Runner().GetMethod("Reset", Static).Invoke(null, null);
        try
        {
            SetAccess("full", AllGroups());
            bool released = false;
            object holding = StartOperation("load_game", "gameSetup", "held-1", "fp", operation => HoldUntil(operation, () => released));
            RunnerUpdate();
            object change = handle.Invoke(null, new[] { Request("/v1/time/speed", "PUT", "{\"speed\":\"Normal\"}") });
            Check(status(change) == 409 && body(change).Contains("held unchanged"), "changes wait while the game is held for a replacement: " + body(change));
            Check(status(handle.Invoke(null, new[] { Request("/v1/research", "GET", null) })) == 200, "reads still answer");
            foreach (string path in new[] { "/v1/blueprints", "/v1/floors", "/v1/roof/build", "/v1/walls/smooth" })
            {
                string logBefore = body(handle.Invoke(null, new[] { Request("/v1/agent-log", "GET", null) }));
                object preview = handle.Invoke(null, new[] { Request(path, "POST", "{\"preview\":true}") });
                Check(status(preview) != 200 && !body(preview).Contains("held unchanged"),
                    "the preview reaches its own map or input validation while held");
                Check(body(handle.Invoke(null, new[] { Request("/v1/agent-log", "GET", null) })) == logBefore,
                    "even a refused preview leaves the agent log unchanged");
                object commit = handle.Invoke(null, new[] { Request(path, "POST", "{\"preview\":false}") });
                Check(status(commit) == 409 && body(commit).Contains("held unchanged"), "the corresponding order stays held");
            }
            object stop = handle.Invoke(null, new[] { Request("/v1/operations/" + OperationId(holding) + "/cancel", "POST", "{}") });
            object again = handle.Invoke(null, new[] { Request("/v1/session/load", "POST", "{\"name\":\"x\",\"requestId\":\"held-1\"}") });
            Check(!body(again).Contains("held unchanged"), "a retry of the holding operation is not refused by the hold: " + body(again));
            Check(status(stop) == 200, "the held operation can still be stopped");
            released = true;
            RunnerUpdate();

            // The operation is recorded for its requestId; a retry naming the earlier load gets past
            // the load guard to the operation registry.
            object retry = handle.Invoke(null, new[] { Request("/v1/session/load", "POST", "{\"name\":\"x\",\"expectedLoadId\":\"an-earlier-load\",\"requestId\":\"held-1\"}") });
            Check(!body(retry).Contains("expected load"), "a retry is not refused by the load guard: " + body(retry));
            object fresh = handle.Invoke(null, new[] { Request("/v1/session/load", "POST", "{\"name\":\"x\",\"expectedLoadId\":\"an-earlier-load\",\"requestId\":\"new-1\"}") });
            Check(status(fresh) == 409 && body(fresh).Contains("expected load"), "a new request naming an earlier load still is");
        }
        finally
        {
            Runner().GetMethod("Reset", Static).Invoke(null, null);
        }
    }

    private static IEnumerable<string> NativeThenMore(object operation, List<string> log)
    {
        SetOperationField(operation, "InNativeStep", true);
        yield return "native";
        SetOperationField(operation, "InNativeStep", false);
        log.Add("native done");
        yield return "native done";
        log.Add("after");
        yield return "after";
    }

    private static void CheckOperationRetries()
    {
        Runner().GetMethod("Reset", Static).Invoke(null, null);
        MethodInfo recall = Runner().GetMethod("Recall", Static);
        Func<string, string, string, object[]> remember = (tool, requestId, fingerprint) =>
        {
            object[] args = { tool, requestId, fingerprint, null };
            try { return new[] { recall.Invoke(null, args), args[3] }; }
            catch (TargetInvocationException e) { throw e.InnerException ?? e; }
        };
        try
        {
            object op = StartOperation("load_game", "gameSetup", "r1", "fp1", _ => Finish());
            object[] again = remember("load_game", "r1", "fp1");
            Check(again[0] != null && ReferenceEquals(again[1], op), "a repeated requestId recalls its operation");
            ExpectCommandError(409, () => remember("load_game", "r1", "fp2"));
            ExpectCommandError(409, () => remember("save_game", "r1", "fp1"));
            Check(remember("load_game", "r2", "fp1")[0] == null, "a new requestId is not recalled");
            RunnerUpdate();

            // Once the detailed record is evicted, the compact record still answers, without the operation.
            int max = (int)Runner().GetField("MaxCompleted", Static).GetValue(null);
            for (int i = 0; i < max; i++)
            {
                StartOperation("save_game", "gameSetup", "churn" + i, "fp", _ => Finish());
                RunnerUpdate();
            }
            object[] expired = remember("load_game", "r1", "fp1");
            Check(expired[0] != null && expired[1] == null && Field<string>(expired[0], "Outcome").StartsWith("succeeded"), "an evicted operation's requestId gets its outcome, not a new run");

            // Past the request records' limit, the oldest request is no longer recognised.
            int records = (int)Runner().GetField("MaxRequestRecords", Static).GetValue(null);
            for (int i = max; i < records; i++)
            {
                StartOperation("save_game", "gameSetup", "churn" + i, "fp", _ => Finish());
                RunnerUpdate();
            }
            Check(remember("load_game", "r1", "fp1")[0] == null && remember("save_game", "churn" + (records - 1), "fp")[0] != null, "the last " + records + " requests are recognised, and no more");
        }
        finally
        {
            Runner().GetMethod("Reset", Static).Invoke(null, null);
        }
    }

    private static IEnumerable<string> LoadingUntil(object operation, Func<bool> released)
    {
        SetOperationField(operation, "InNativeStep", true);
        SetOperationField(operation, "ReplacingGame", true);
        while (!released())
        {
            yield return "loading";
        }
        SetOperationField(operation, "InNativeStep", false);
        SetOperationField(operation, "ReplacingGame", false);
        yield return "loaded";
        yield return "after";
    }

    private static void CheckBusyRouterAndCancel()
    {
        MethodInfo handle = mod.GetType("RiMCP.Bridge.BridgeRouter", true).GetMethod("Handle", Static);
        Func<string, string, object> send = (method, path) => handle.Invoke(null, new[] { Request(path, method, method == "GET" ? null : "{}") });
        Func<object, int> status = response => (int)response.GetType().GetField("StatusCode").GetValue(response);
        Func<object, string> body = response => (string)response.GetType().GetField("Body").GetValue(response);
        Runner().GetMethod("Reset", Static).Invoke(null, null);
        try
        {
            SetAccess("full", AllGroups());
            bool released = false;
            object loading = StartOperation("load_game", "gameSetup", null, null, operation => LoadingUntil(operation, () => released));
            string id = OperationId(loading);
            RunnerUpdate();

            object read = send("GET", "/v1/research");
            Check(status(read) == 503 && body(read).Contains("changing games") && body(read).Contains(id), "while the game is replaced, game reads wait: " + body(read));
            object progress = send("GET", "/v1/operations/" + id);
            Dictionary<string, object> data = Data(Json.Deserialize<Dictionary<string, object>>(body(progress)));
            Check(status(progress) == 200 && (string)data["state"] == "running" && (string)data["step"] == "loading", "operation status still answers: " + body(progress));
            Check(status(send("GET", "/v1/operations/op-none")) == 404, "an unknown operation is not found");

            // Stopping a Game setup operation needs Game setup, although the tool itself is Observe.
            // Turning Game setup off also revokes the load, which waits for its native step.
            SetAccess("readOnly", new[] { "observe", "diagnostics" });
            object refused = send("POST", "/v1/operations/" + id + "/cancel");
            Check(status(refused) == 403 && body(refused).Contains("Game setup"), "an Observe-only agent cannot stop a load: " + body(refused));
            SetAccess("full", AllGroups());
            RunnerUpdate();
            Check(OperationState(loading) == "running", "revocation waits for the native step");
            released = true;
            RunnerUpdate();
            RunnerUpdate();
            Check(OperationState(loading) == "revoked" && Field<string>(loading, "Step") == "loaded", "revoked at the step after the native one: " + OperationState(loading) + " at " + Field<string>(loading, "Step"));
            Check(status(send("GET", "/v1/research")) == 200, "game reads answer again");

            // Cancelling during a native step waits for it too, then stops before the next step.
            bool done = false;
            object second = StartOperation("load_game", "gameSetup", null, null, operation => LoadingUntil(operation, () => done));
            RunnerUpdate();
            object stopping = send("POST", "/v1/operations/" + OperationId(second) + "/cancel");
            Check(status(stopping) == 200 && body(stopping).Contains("cannot be interrupted"), "cancelling during the native step says it waits for it: " + body(stopping));
            RunnerUpdate();
            Check(OperationState(second) == "running", "the native step keeps running");
            done = true;
            RunnerUpdate();
            RunnerUpdate();
            Check(OperationState(second) == "cancelled" && Field<string>(second, "Step") == "loaded", "cancelled at the step after the native one: " + OperationState(second) + " at " + Field<string>(second, "Step"));

            // An Observe operation can be stopped with Observe alone.
            object search = StartOperation("find_starting_sites", "observe", null, null, _ => TwoSteps(new List<string>()));
            SetAccess("readOnly", new[] { "observe", "diagnostics" });
            Check(status(send("POST", "/v1/operations/" + OperationId(search) + "/cancel")) == 200 && OperationState(search) == "cancelled", "an Observe-only agent can stop its own search");
        }
        finally
        {
            SetAccess("full", AllGroups());
            Runner().GetMethod("Reset", Static).Invoke(null, null);
        }
    }
}
