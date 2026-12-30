using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// Calls whose reply waits for the game: they hold no thread of the pool, and each ends in one reply and one log line.
internal static partial class Program
{
    // Waits beyond the workers the pool starts at once. After those it adds about one or two a second.
    private const int WaitsBeyondWorkers = 16;
    private const int QuickReplyMilliseconds = 2000;
    private const int WaitingReplyMilliseconds = 15000;
    private const int FrameMilliseconds = 5;

    private static void RegisterWaitingReplyChecks()
    {
        Test("N2_many_waits", CheckManyWaits);
        Test("N2_wait_ends", CheckWaitEnds);
        Test("N2_late_failure", CheckLateFailure);
        Test("N2_stopped_wait", CheckStoppedWait);
    }

    // More calls wait for one operation than the pool has workers, and another call is still answered at once.
    private static void CheckManyWaits()
    {
        int workers;
        int ports;
        ThreadPool.GetMinThreads(out workers, out ports);
        object log = NewLog();
        MethodInfo dispatch = mod.GetType("RiMCP.Bridge.BridgeRuntime", true).GetMethod("DispatchAsync", Static);
        int port = FreePort();
        object server = StartServer(port, log, type => Delegate.CreateDelegate(type, dispatch));
        bool released = false;
        SetAccess("full", AllGroups());
        Runner().GetMethod("Reset", Static).Invoke(null, null);
        var waits = new List<TcpClient>();
        try
        {
            object operation = StartOperation("generate_world", "gameSetup", null, null, running => HoldUntil(running, () => released));
            RunnerUpdate();
            string path = "/v1/operations/" + OperationId(operation) + "?waitSeconds=30";
            for (int i = 0; i < workers + WaitsBeyondWorkers; i++)
            {
                waits.Add(new TcpClient());
                Ask(waits[i], port, path);
            }
            using (var quick = new TcpClient())
            {
                Ask(quick, port, "/v1/tools");
                Check(FramesUntil(() => quick.Available > 0, QuickReplyMilliseconds), waits.Count + " waiting calls kept another one from being answered");
                Check(Told(quick).StartsWith("HTTP/1.1 200", StringComparison.Ordinal), "the other call was refused");
            }
            Check(waits.All(wait => wait.Available == 0), "a call was answered before what it waits for");
            released = true;
            Check(FramesUntil(() => waits.All(wait => wait.Available > 0), WaitingReplyMilliseconds), waits.Count(wait => wait.Available == 0) + " waiting calls were never answered");
            string[] replies = waits.Select(Told).ToArray();
            Check(replies.All(reply => reply.StartsWith("HTTP/1.1 200", StringComparison.Ordinal) && reply.Contains("\"state\":\"succeeded\"")), "a wait ended in another reply: " + replies.FirstOrDefault(reply => !reply.Contains("\"state\":\"succeeded\"")));
            string line = "log: GET " + path + " -> 200";
            Check(LogLines(log, waits.Count + 2).Count(each => each.StartsWith(line, StringComparison.Ordinal)) == waits.Count, "each wait should have one line in the bridge log");
        }
        finally
        {
            waits.ForEach(wait => wait.Dispose());
            StopServer(server);
            Runner().GetMethod("Reset", Static).Invoke(null, null);
        }
    }

    private const double LongWait = 30;
    private const double ShortWait = 0.1;
    private const int BegunMilliseconds = 100;

    // How a wait ends, and the reply each gives: Done is set, time runs out, the main thread stops, the rebuild fails,
    // and a rebuilt reply that waits itself, which is waited for once more and no further.
    private static void CheckWaitEnds()
    {
        var set = new ManualResetEventSlim(true);
        var never = new ManualResetEventSlim(false);
        Func<object> rebuilt = () => Named("rebuilt");
        Check(Settled(Waiting("first", set, LongWait, rebuilt)) == "200 rebuilt", "an event that was set gave another reply");
        Check(Settled(Waiting("first", never, ShortWait, rebuilt)) == "200 rebuilt", "a wait that ran out gave another reply");
        Check(Settled(Waiting("first", set, LongWait, () => { throw new InvalidOperationException("broke"); })) == "500 {\"error\":\"InvalidOperationException: broke\"}", "a failed rebuild gave another reply");
        Check(Settled(Waiting("first", set, LongWait, () => Waiting("second", set, LongWait, () => Waiting("third", never, LongWait, rebuilt)))) == "200 third", "a reply is waited for twice");
        try
        {
            Check(Settled(Waiting("first", never, LongWait, rebuilt), () => Invoke("RiMCP.Bridge.BridgeRuntime", "SetApplicationFocused", false)) == "200 first", "a game that went to the background lost the first reply");
        }
        finally
        {
            Invoke("RiMCP.Bridge.BridgeRuntime", "SetApplicationFocused", true);
        }
    }

    // The reply of both waits, with the game's frames played here meanwhile. What ends the wait may come once it has begun.
    private static string Settled(object response, Action end = null)
    {
        Task<object> settling = Task.Run(() => Result(Invoke("RiMCP.Bridge.BridgeRuntime", "SettleBoth", response)));
        if (end != null)
        {
            Check(!FramesUntil(() => settling.IsCompleted, BegunMilliseconds), "a wait ended by itself");
            end();
        }
        Check(FramesUntil(() => settling.IsCompleted, QuickReplyMilliseconds), "a wait did not end");
        return Field<int>(settling.Result, "StatusCode") + " " + Field<string>(settling.Result, "Body");
    }

    private static object Named(string name)
    {
        return Invoke("RiMCP.Bridge.BridgeResponse", "Json", OkStatus, name);
    }

    // A reply that waits, then is built again.
    private static object Waiting(string name, ManualResetEventSlim done, double seconds, Func<object> rebuild)
    {
        object response = Named(name);
        Type responseType = response.GetType();
        Delegate reply = Expression.Lambda(typeof(Func<>).MakeGenericType(responseType), Expression.Convert(Expression.Invoke(Expression.Constant(rebuild)), responseType)).Compile();
        responseType.GetField("Deferred").SetValue(response, Activator.CreateInstance(mod.GetType("RiMCP.Bridge.DeferredReply", true), done, seconds, reply));
        return response;
    }

    // A call that fails after its wait is answered and logged once, like one that fails at once.
    private static void CheckLateFailure()
    {
        object log = NewLog();
        object source = NewSource();
        int port = FreePort();
        object server = StartServer(port, log, type => Dispatcher(type, request => TaskOf(source)));
        try
        {
            using (var call = new TcpClient())
            {
                Ask(call, port, "/v1/late");
                source.GetType().GetMethod("SetException", new[] { typeof(Exception) }).Invoke(source, new object[] { new InvalidOperationException("late") });
                string reply = Told(call);
                Check(reply.StartsWith("HTTP/1.1 500", StringComparison.Ordinal) && reply.EndsWith("{\"error\":\"InvalidOperationException: late\"}", StringComparison.Ordinal), "a late failure answered " + reply);
            }
            string[] lines = LogLines(log, 2).ToArray();
            Check(lines.Length == 2 && lines[1] == "log: GET /v1/late -> 500", "a late failure left these lines: " + string.Join(" | ", lines));
        }
        finally
        {
            StopServer(server);
        }
    }

    // The bridge stops while a call waits: the connection closes, and the reply that comes later harms nothing.
    private static void CheckStoppedWait()
    {
        object log = NewLog();
        object source = NewSource();
        int port = FreePort();
        using (var asked = new ManualResetEventSlim(false))
        using (var call = new TcpClient())
        {
            object server = StartServer(port, log, type => Dispatcher(type, request =>
            {
                asked.Set();
                return TaskOf(source);
            }));
            Ask(call, port, "/v1/late");
            Check(asked.Wait(QuickReplyMilliseconds), "the call never came");
            StopServer(server);
            source.GetType().GetMethod("SetResult").Invoke(source, new[] { Named("late") });
            Check(call.Client.Poll(QuickReplyMilliseconds * MicrosecondsPerMillisecond, SelectMode.SelectRead), "the connection stayed open");
        }
        string[] lines = LogLines(log, 2).ToArray();
        Check(!lines.Any(line => line.Contains("failed")), "stopping during a wait was logged as a failure: " + string.Join(" | ", lines));
    }

    private const int MicrosecondsPerMillisecond = 1000;

    // A TaskCompletionSource of the mod's own reply type.
    private static object NewSource()
    {
        return Activator.CreateInstance(typeof(TaskCompletionSource<>).MakeGenericType(mod.GetType("RiMCP.Bridge.BridgeResponse", true)));
    }

    private static object TaskOf(object source)
    {
        return source.GetType().GetProperty("Task").GetValue(source);
    }

    private static object Finished(object response)
    {
        object source = NewSource();
        source.GetType().GetMethod("SetResult").Invoke(source, new[] { response });
        return TaskOf(source);
    }

    private static object Result(object task)
    {
        return task.GetType().GetProperty("Result").GetValue(task);
    }

    // The server's dispatch, answered by a function that knows none of the mod's types.
    private static Delegate Dispatcher(Type type, Func<object, object> answer)
    {
        MethodInfo invoke = type.GetMethod("Invoke");
        ParameterExpression request = Expression.Parameter(invoke.GetParameters()[0].ParameterType);
        return Expression.Lambda(type, Expression.Convert(Expression.Invoke(Expression.Constant(answer), request), invoke.ReturnType), request).Compile();
    }

    private static object NewLog()
    {
        return Activator.CreateInstance(mod.GetType("RiMCP.Bridge.RecentLog", true), Instance, null, new object[] { AllLogLines }, null);
    }

    private static object StartServer(int port, object log, Func<Type, Delegate> dispatch)
    {
        Type serverType = mod.GetType("RiMCP.Bridge.BridgeServer", true);
        ParameterInfo[] parameters = serverType.GetConstructors(Instance).Single().GetParameters();
        object server = Activator.CreateInstance(serverType, Instance, null, new object[] { port, "token", dispatch(parameters[2].ParameterType), log, FullAccess(parameters[4].ParameterType) }, null);
        serverType.GetMethod("Start", Instance).Invoke(server, null);
        return server;
    }

    private static void StopServer(object server)
    {
        server.GetType().GetMethod("Stop", Instance).Invoke(server, null);
    }

    // Plays the game's frames, on this thread, until something is so. False when it never was.
    private static bool FramesUntil(Func<bool> done, int milliseconds)
    {
        return SpinWait.SpinUntil(() =>
        {
            Invoke("RiMCP.Bridge.BridgeRuntime", "ProcessMainThreadQueue");
            RunnerUpdate();
            Thread.Sleep(FrameMilliseconds);
            return done();
        }, milliseconds);
    }

    // Sends a request without a thread that waits for its reply.
    private static void Ask(TcpClient client, int port, string path)
    {
        client.ReceiveTimeout = WaitingReplyMilliseconds;
        client.Connect(IPAddress.Loopback, port);
        byte[] request = Encoding.ASCII.GetBytes("GET " + path + " HTTP/1.1\r\nHost: 127.0.0.1:" + port + "\r\nAuthorization: Bearer token\r\nConnection: close\r\n\r\n");
        client.GetStream().Write(request, 0, request.Length);
    }

    private static string Told(TcpClient client)
    {
        using (var reader = new StreamReader(client.GetStream()))
        {
            return reader.ReadToEnd();
        }
    }
}
