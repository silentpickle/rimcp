using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;

// The HTTP bridge's listen loop when its listener fails underneath it.
internal static partial class Program
{
    private const int BridgeLogLines = 12;
    // Long enough for a listen thread to notice its listener closed; a spinning one never ends.
    private const int ListenerExitMilliseconds = 2000;
    private const int OkStatus = 200;
    // More requests than the bridge lets wait for the main thread.
    private const int FullQueue = 1000;
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static void RegisterBridgeServerChecks()
    {
        Test("N1_listener_exit", CheckListenerExit);
        Test("N1_busy_rebuild", CheckBusyRebuild);
    }

    // A listener that closes while the bridge is not stopping ends the listen thread, marks the
    // bridge stopped so applying settings starts a new one, and says so once in the bridge log.
    private static void CheckListenerExit()
    {
        Type serverType = mod.GetType("RiMCP.Bridge.BridgeServer", true);
        Type logType = mod.GetType("RiMCP.Bridge.RecentLog", true);
        object log = Activator.CreateInstance(logType, Instance, null, new object[] { BridgeLogLines }, null);
        object server = Activator.CreateInstance(serverType, Instance, null, new object[] { FreePort(), "token", null, log, null }, null);
        serverType.GetMethod("Start", Instance).Invoke(server, null);
        Thread thread = (Thread)serverType.GetField("thread", Instance).GetValue(server);
        try
        {
            ((HttpListener)serverType.GetField("listener", Instance).GetValue(server)).Close();
            bool ended = thread.Join(ListenerExitMilliseconds);
            string[] lines = ((IEnumerable<string>)logType.GetProperty("Lines", Instance).GetValue(log, null)).ToArray();
            Check(ended, "the listen thread kept running after its listener closed (" + thread.ThreadState + "): " + string.Join(" | ", lines));
            Check(!(bool)serverType.GetProperty("IsRunning", Instance).GetValue(server, null), "a bridge whose listener closed still reports running");
            Check(lines.Count(line => line.StartsWith("Bridge listener stopped", StringComparison.Ordinal)) == 1, "the bridge log should say once that the listener stopped: " + string.Join(" | ", lines));
        }
        finally
        {
            serverType.GetMethod("Stop", Instance).Invoke(server, null);
        }
    }

    // A wait that ends while the queue is full still answers with the first reply, which names the run to check.
    private static void CheckBusyRebuild()
    {
        Type runtime = mod.GetType("RiMCP.Bridge.BridgeRuntime", true);
        object dispatcher = runtime.GetField("Dispatcher", Static).GetValue(null);
        FieldInfo queued = dispatcher.GetType().GetField("queuedWorkItems", Instance);
        object first = Invoke("RiMCP.Bridge.BridgeResponse", "Json", OkStatus, "{\"runId\":7}");
        Type replyType = mod.GetType("RiMCP.Bridge.DeferredReply", true);
        object deferred = Activator.CreateInstance(replyType, new object[] { new ManualResetEventSlim(true), 0d, null });
        first.GetType().GetField("Deferred").SetValue(first, deferred);
        queued.SetValue(dispatcher, FullQueue);
        try
        {
            object settled = Invoke("RiMCP.Bridge.BridgeRuntime", "Settle", first);
            Check(ReferenceEquals(settled, first), "a full queue lost the run: " + settled.GetType().GetField("Body").GetValue(settled));
        }
        finally
        {
            queued.SetValue(dispatcher, 0);
        }
    }

    private static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }
}
