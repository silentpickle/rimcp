using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;

// The HTTP bridge's listen loop when its listener fails underneath it.
internal static partial class Program
{
    private const int BridgeLogLines = 12;
    // Long enough for a listen thread to notice its listener closed; a spinning one never ends.
    private const int ListenerExitMilliseconds = 2000;
    private const int OkStatus = 200;
    private const int AllLogLines = 100;
    // BridgeServer takes this many bytes of body.
    private const int LargestBody = 16 * 1024;
    // More requests than the bridge lets wait for the main thread.
    private const int FullQueue = 1000;
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static void RegisterBridgeServerChecks()
    {
        Test("N1_listener_exit", CheckListenerExit);
        Test("N1_busy_rebuild", CheckBusyRebuild);
        Test("N1_http_replies", CheckHttpReplies);
        Test("N1_token_match", CheckTokenMatch);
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

    // Every way a request ends, over HTTP: its reply, and its line in the bridge log. The proxy's access poll leaves a
    // line only when it fails.
    private static readonly string[] HttpGolden =
    {
        "foreign origin -> 403 {\"error\":\"Origin is not allowed.\"}",
        "own origin -> 200 echo GET /v1/research",
        "no token -> 401 {\"error\":\"Missing or invalid bearer token.\"}",
        "wrong token -> 401 {\"error\":\"Missing or invalid bearer token.\"}",
        "health -> 200 {\"status\":\"ok\",\"readOnly\":false,\"commands\":true,\"accessPreset\":\"full\",\"port\":<port>}",
        "health needs the token -> 401 {\"error\":\"Missing or invalid bearer token.\"}",
        "access poll -> 200 echo GET /v1/access",
        "access poll without the token -> 401 {\"error\":\"Missing or invalid bearer token.\"}",
        "body -> 200 echo POST /v1/body {\"a\":1}",
        "largest body -> 200 echo POST /v1/large",
        "body too large -> 413 {\"error\":\"Request body is too large.\"}",
        "handler fails -> 500 {\"error\":\"InvalidOperationException: broke\"}",
        "log: Bridge started on 127.0.0.1:<port>",
        "log: GET /health -> 200",
        "log: GET /health -> 401",
        "log: GET /v1/access -> 401",
        "log: GET /v1/fail?q=1 -> 500",
        "log: GET /v1/research -> 200",
        "log: GET /v1/research -> 401",
        "log: GET /v1/research -> 401",
        "log: GET /v1/research -> 403",
        "log: POST /v1/body -> 200",
        "log: POST /v1/large -> 200",
        "log: POST /v1/large -> 413",
        "clients: 1",
    };

    private static void CheckHttpReplies()
    {
        Type serverType = mod.GetType("RiMCP.Bridge.BridgeServer", true);
        object log = Activator.CreateInstance(mod.GetType("RiMCP.Bridge.RecentLog", true), Instance, null, new object[] { AllLogLines }, null);
        ParameterInfo[] parameters = serverType.GetConstructors(Instance).Single().GetParameters();
        ParameterExpression request = Expression.Parameter(mod.GetType("RiMCP.Bridge.BridgeRequest", true));
        Delegate dispatch = Expression.Lambda(parameters[2].ParameterType, Expression.Convert(
            Expression.Invoke(Expression.Constant((Func<object, object>)EchoRequest), request), mod.GetType("RiMCP.Bridge.BridgeResponse", true)), request).Compile();
        Delegate access = FullAccess(parameters[4].ParameterType);
        int port = FreePort();
        object server = Activator.CreateInstance(serverType, Instance, null, new object[] { port, "token", dispatch, log, access }, null);
        serverType.GetMethod("Start", Instance).Invoke(server, null);
        var rows = new List<string>();
        try
        {
            Action<string, string, string, string, string, string> send = (label, method, path, token, origin, body) =>
                rows.Add(label + " -> " + HttpReply("http://127.0.0.1:" + port + path, method, token == null ? null : "Bearer " + token, origin, body));
            send("foreign origin", "GET", "/v1/research", "token", "https://example.com", null);
            send("own origin", "GET", "/v1/research", "token", "http://127.0.0.1:" + port, null);
            send("no token", "GET", "/v1/research", null, null, null);
            send("wrong token", "GET", "/v1/research", "other", null, null);
            send("health", "GET", "/health", "token", null, null);
            send("health needs the token", "GET", "/health", null, null, null);
            send("access poll", "GET", "/v1/access", "token", null, null);
            send("access poll without the token", "GET", "/v1/access", null, null, null);
            send("body", "POST", "/v1/body", "token", null, "{\"a\":1}");
            send("largest body", "POST", "/v1/large", "token", null, new string('x', LargestBody));
            send("body too large", "POST", "/v1/large", "token", null, new string('x', LargestBody + 1));
            send("handler fails", "GET", "/v1/fail?q=1", "token", null, null);
        }
        finally
        {
            rows.AddRange(LogLines(log, HttpGolden.Count(row => row.StartsWith("log: ", StringComparison.Ordinal))));
            rows.Add("clients: " + serverType.GetProperty("RecentClientCount", Instance).GetValue(server, null));
            serverType.GetMethod("Stop", Instance).Invoke(server, null);
        }
        ExpectGolden(rows.Select(row => row.Replace(port.ToString(CultureInfo.InvariantCulture), "<port>")).ToArray(), HttpGolden);
    }

    // Which Authorization header passes for a token: only the whole one, and none while the token is empty.
    private static readonly string[][] TokenCases =
    {
        new[] { "token", "Bearer token", "in" },
        new[] { "token", "Bearer toke", "out" },
        new[] { "token", "Bearer tokens", "out" },
        new[] { "token", "Bearer tokenBearer token", "out" },
        new[] { "token", "Bearer Token", "out" },
        new[] { "token", "bearer token", "out" },
        new[] { "token", "token", "out" },
        new[] { "token", null, "out" },
        new[] { "other", "Bearer token", "out" },
        new[] { "other", "Bearer other", "in" },
        new[] { "", "Bearer ", "out" },
        new[] { "", null, "out" },
        new[] { null, "Bearer ", "out" },
    };

    // One running server, given each token in turn, as when the player makes a new one.
    private static void CheckTokenMatch()
    {
        Type serverType = mod.GetType("RiMCP.Bridge.BridgeServer", true);
        object log = Activator.CreateInstance(mod.GetType("RiMCP.Bridge.RecentLog", true), Instance, null, new object[] { AllLogLines }, null);
        ParameterInfo[] parameters = serverType.GetConstructors(Instance).Single().GetParameters();
        int port = FreePort();
        object server = Activator.CreateInstance(serverType, Instance, null, new object[] { port, "first", null, log, FullAccess(parameters[4].ParameterType) }, null);
        serverType.GetMethod("Start", Instance).Invoke(server, null);
        try
        {
            foreach (string[] item in TokenCases)
            {
                serverType.GetMethod("UpdateToken", Instance).Invoke(server, new object[] { item[0] });
                string reply = HttpReply("http://127.0.0.1:" + port + "/health", "GET", item[1], null, null);
                Check(reply.StartsWith(item[2] == "in" ? "200 " : "401 ", StringComparison.Ordinal), "token '" + item[0] + "' with header '" + item[1] + "' answered " + reply);
            }
        }
        finally
        {
            serverType.GetMethod("Stop", Instance).Invoke(server, null);
        }
    }

    private static Delegate FullAccess(Type accessor)
    {
        return Expression.Lambda(accessor, Expression.Constant(
            Activator.CreateInstance(mod.GetType("RiMCP.Settings.AccessState", true), Instance, null, new object[] { "full", AllGroups(), 1, true }, null))).Compile();
    }

    // The log's lines in alphabetical order: a request's line is written after its reply is sent, so two can cross.
    private static IEnumerable<string> LogLines(object log, int expected)
    {
        Func<string[]> lines = () => ((IEnumerable<string>)log.GetType().GetProperty("Lines", Instance).GetValue(log, null)).ToArray();
        SpinWait.SpinUntil(() => lines().Length >= expected, ListenerExitMilliseconds);
        return lines().Select(line => "log: " + line).OrderBy(line => line, StringComparer.Ordinal);
    }

    // Answers with what it was sent, a long body left out.
    private static object EchoRequest(object request)
    {
        var uri = Field<Uri>(request, "Uri");
        if (uri.AbsolutePath == "/v1/fail")
        {
            throw new InvalidOperationException("broke");
        }
        string body = Field<string>(request, "Body");
        string shown = body == null || body.Length == LargestBody ? "" : " " + body;
        return Invoke("RiMCP.Bridge.BridgeResponse", "Json", OkStatus, "echo " + Field<string>(request, "Method") + " " + uri.AbsolutePath + shown);
    }

    private static string HttpReply(string url, string method, string authorization, string origin, string body)
    {
        var request = (HttpWebRequest)WebRequest.Create(new Uri(url));
        request.Method = method;
        if (authorization != null)
        {
            request.Headers["Authorization"] = authorization;
        }
        if (origin != null)
        {
            request.Headers["Origin"] = origin;
        }
        if (body != null)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(body);
            request.GetRequestStream().Write(bytes, 0, bytes.Length);
        }
        using (var response = (HttpWebResponse)Answered(request))
        using (var reader = new StreamReader(response.GetResponseStream()))
        {
            return (int)response.StatusCode + " " + reader.ReadToEnd();
        }
    }

    // .NET throws for an error status, with the reply inside.
    private static WebResponse Answered(HttpWebRequest request)
    {
        try
        {
            return request.GetResponse();
        }
        catch (WebException e) when (e.Response != null)
        {
            return e.Response;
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
