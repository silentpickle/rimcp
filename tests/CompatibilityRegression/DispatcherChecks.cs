using System;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

// The main-thread queue: its frame budget and its timeouts.
internal static partial class Program
{
    private static int dispatcherRuns;

    private static void RegisterDispatcherChecks()
    {
        Test("dispatcher spreads a burst across frames within its time budget", CheckDispatcherBudget);
        Test("a request timed out while queued never runs, and one already started returns its reply", CheckDispatcherTimeouts);
    }

    private static void CheckDispatcherBudget()
    {
        // Three handlers that each take longer than a 4 ms frame budget: every frame must run
        // exactly one of them and record how long it held the main thread.
        Type dispatcherType = mod.GetType("RiMCP.Bridge.MainThreadDispatcher", true);
        Type responseType = mod.GetType("RiMCP.Bridge.BridgeResponse", true);
        Delegate slow = Expression.Lambda(typeof(Func<>).MakeGenericType(responseType), Expression.Block(
            Expression.Call(typeof(Thread).GetMethod("Sleep", new[] { typeof(int) }), Expression.Constant(10)),
            Expression.Call(responseType.GetMethod("Json", Static), Expression.Constant(200), Expression.Constant("{}")))).Compile();
        object dispatcher = Activator.CreateInstance(dispatcherType, true);
        Func<int> queued = () => (int)dispatcherType.GetProperty("QueuedCount").GetValue(dispatcher);
        Task<object>[] callers = Enumerable.Range(0, 3)
            .Select(_ => Task.Run(() => dispatcherType.GetMethod("Invoke").Invoke(dispatcher, new object[] { slow, 10000 })))
            .ToArray();
        for (int wait = 0; queued() < 3 && wait < 500; wait++) Thread.Sleep(10);
        Thread.Sleep(50);
        Check(queued() == 3, "expected three queued requests");
        for (int expected = 2; expected >= 0; expected--)
        {
            dispatcherType.GetMethod("ProcessQueued").Invoke(dispatcher, new object[] { 16, 4.0 });
            Check(queued() == expected, "each frame must stop after the budget is spent; " + queued() + " left, expected " + expected);
        }
        Check(Task.WaitAll(callers, 5000), "callers must complete");
        foreach (Task<object> caller in callers)
        {
            object ms = responseType.GetField("MainThreadMs").GetValue(caller.Result);
            Check(ms != null && (double)ms >= 9, "response must record main-thread time");
        }
    }

    private static object CountedRun(int sleepMs)
    {
        Interlocked.Increment(ref dispatcherRuns);
        Thread.Sleep(sleepMs);
        return mod.GetType("RiMCP.Bridge.BridgeResponse", true).GetMethod("Json", Static).Invoke(null, new object[] { 200, "{}" });
    }

    private static void CheckDispatcherTimeouts()
    {
        Type dispatcherType = mod.GetType("RiMCP.Bridge.MainThreadDispatcher", true);
        Type responseType = mod.GetType("RiMCP.Bridge.BridgeResponse", true);
        Func<int, Delegate> handler = sleepMs => Expression.Lambda(typeof(Func<>).MakeGenericType(responseType),
            Expression.Convert(Expression.Call(typeof(Program).GetMethod("CountedRun", Static), Expression.Constant(sleepMs)), responseType)).Compile();
        object dispatcher = Activator.CreateInstance(dispatcherType, true);
        MethodInfo invoke = dispatcherType.GetMethod("Invoke");
        MethodInfo process = dispatcherType.GetMethod("ProcessQueued");
        Func<int> queued = () => (int)dispatcherType.GetProperty("QueuedCount").GetValue(dispatcher);
        dispatcherRuns = 0;

        object timedOut = invoke.Invoke(dispatcher, new object[] { handler(0), 50 });
        process.Invoke(dispatcher, new object[] { 16, 4.0 });
        Check(Field<int>(timedOut, "StatusCode") == 504 && Field<string>(timedOut, "Body").Contains("did not run") && dispatcherRuns == 0,
            "a request timed out in the queue must say it did not run, and never run: runs " + dispatcherRuns);

        Task<object> caller = Task.Run(() => invoke.Invoke(dispatcher, new object[] { handler(300), 50 }));
        for (int wait = 0; queued() < 1 && wait < 500; wait++) Thread.Sleep(5);
        process.Invoke(dispatcher, new object[] { 16, 4.0 });
        Check(caller.Wait(5000) && Field<int>(caller.Result, "StatusCode") == 200 && dispatcherRuns == 1,
            "a request started before its timeout must return its own reply: runs " + dispatcherRuns);
    }
}
