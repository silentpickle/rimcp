#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using RiMCP.Settings;
using RiMCP.Util;

namespace RiMCP.Bridge
{
    internal sealed class BridgeServer
    {
        private const int MaxRequestBodyBytes = 16 * 1024;

        private readonly Func<BridgeRequest, Task<BridgeResponse>> dispatch;
        private readonly RecentLog log;
        private readonly Func<AccessState> access;
        // Callers that passed the token, by the helper's session id, or by address for other
        // callers, with when each was last seen. The helper's access poll keeps an idle one counted.
        private readonly Dictionary<string, DateTime> recentClients = new Dictionary<string, DateTime>();
        private static readonly TimeSpan RecentClientWindow = TimeSpan.FromMinutes(1);
        // Null until Start.
        private HttpListener? listener;
        private Thread? thread;
        private volatile bool stopping;
        // Changed on the main thread while requests are checked on others.
        private volatile string token;

        public BridgeServer(int port, string token, Func<BridgeRequest, Task<BridgeResponse>> dispatch, RecentLog log, Func<AccessState> access)
        {
            Port = port;
            this.token = token;
            this.dispatch = dispatch;
            this.log = log;
            this.access = access;
        }

        public int Port { get; private set; }
        public bool IsRunning { get; private set; }
        public DateTime? LastRequestUtc { get; private set; }

        public int RecentClientCount
        {
            get
            {
                lock (recentClients)
                {
                    DateTime cutoff = DateTime.UtcNow - RecentClientWindow;
                    List<string> stale = new List<string>();
                    foreach (KeyValuePair<string, DateTime> seen in recentClients)
                    {
                        if (seen.Value < cutoff)
                        {
                            stale.Add(seen.Key);
                        }
                    }
                    stale.ForEach(key => recentClients.Remove(key));
                    return recentClients.Count;
                }
            }
        }

        public void UpdateToken(string newToken)
        {
            token = newToken;
        }

        public void Start()
        {
            stopping = false;
            HttpListener opened = new HttpListener();
            listener = opened;
            opened.Prefixes.Add("http://127.0.0.1:" + Port + "/");
            opened.Start();
            IsRunning = true;
            log.Add("Bridge started on 127.0.0.1:" + Port);

            thread = new Thread(() => ListenLoop(opened));
            thread.IsBackground = true;
            thread.Name = "RiMCP";
            thread.Start();
        }

        public void Stop()
        {
            stopping = true;
            IsRunning = false;
            try
            {
                if (listener != null)
                {
                    listener.Close();
                }
            }
            catch
            {
            }
            log.Add("Bridge stopped");
        }

        // Runs until Stop, or until the listener fails under it; then the bridge reports stopped, so
        // applying settings starts a new one, instead of retrying a dead listener forever.
        private void ListenLoop(HttpListener opened)
        {
            while (!stopping)
            {
                HttpListenerContext? context = NextContext(opened);
                if (context == null)
                {
                    break;
                }
                ThreadPool.QueueUserWorkItem(state => { _ = HandleContext(context); });
            }
        }

        // The next request, or null once the listener is closed or stopped. GetContext throws only
        // then: a single broken connection fails on its own request or response instead. Mono keeps
        // IsListening true after Close, so the exception is the signal.
        private HttpListenerContext? NextContext(HttpListener opened)
        {
            try
            {
                return opened.GetContext();
            }
            catch (HttpListenerException ex)
            {
                return ListenerEnded(ex);
            }
            catch (ObjectDisposedException ex)
            {
                return ListenerEnded(ex);
            }
            catch (InvalidOperationException ex)
            {
                return ListenerEnded(ex);
            }
        }

        private HttpListenerContext? ListenerEnded(Exception ex)
        {
            if (!stopping)
            {
                IsRunning = false;
                log.Add("Bridge listener stopped (" + ex.GetType().Name + ": " + ex.Message + "); it starts again when RimMCP's settings are applied");
            }
            return null;
        }

        // Holds no thread while the reply waits for the game.
        private async Task HandleContext(HttpListenerContext context)
        {
            try
            {
                await ProcessContext(context).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                if (!stopping)
                {
                    log.Add("Bridge request failed: " + ex.GetType().Name + ": " + ex.Message);
                }
            }
            finally
            {
                try
                {
                    context.Response.Close();
                }
                catch
                {
                    // The client or listener may already have closed the connection.
                }
            }
        }

        private void Seen(HttpListenerRequest request)
        {
            string? session = request.Headers["X-RimMCP-Session"];
            string client = !string.IsNullOrWhiteSpace(session) ? "session " + session.Trim()
                : request.RemoteEndPoint == null ? "unknown" : request.RemoteEndPoint.Address.ToString();
            lock (recentClients)
            {
                recentClients[client] = DateTime.UtcNow;
            }
        }

        private async Task ProcessContext(HttpListenerContext context)
        {
            // The proxy's access poll keeps a client counted, but is not activity.
            bool poll = context.Request.HttpMethod == "GET" && context.Request.Url.AbsolutePath.TrimEnd('/') == "/v1/access";
            if (!poll)
            {
                LastRequestUtc = DateTime.UtcNow;
            }
            BridgeResponse response = await Answer(context.Request).ConfigureAwait(false);
            WriteResponse(context, response);
            if (!poll || response.StatusCode != HttpStatus.Ok)
            {
                LogRequest(context.Request, response);
            }
        }

        // The reply, whatever goes wrong while making it.
        private async Task<BridgeResponse> Answer(HttpListenerRequest request)
        {
            try
            {
                return Refusal(request) ?? await Respond(request).ConfigureAwait(false);
            }
            catch (RequestBodyTooLargeException ex)
            {
                return BridgeResponse.Error(HttpStatus.PayloadTooLarge, ex.Message);
            }
            catch (Exception ex)
            {
                return BridgeResponse.Error(HttpStatus.InternalServerError, ex.GetType().Name + ": " + ex.Message);
            }
        }

        // Null for a caller that may ask.
        private BridgeResponse? Refusal(HttpListenerRequest request)
        {
            if (!IsOriginAllowed(request.Headers["Origin"]))
            {
                return BridgeResponse.Error(HttpStatus.Forbidden, "Origin is not allowed.");
            }
            return IsAuthorized(request) ? null : BridgeResponse.Error(HttpStatus.Unauthorized, "Missing or invalid bearer token.");
        }

        private async Task<BridgeResponse> Respond(HttpListenerRequest request)
        {
            Seen(request);
            if (request.HttpMethod == "GET" && request.Url.AbsolutePath == "/health")
            {
                return Health();
            }
            return await dispatch(new BridgeRequest(request.HttpMethod, request.Url, ReadBody(request),
                AgentClients.Describe(request.Headers["X-RimMCP-Client"], request.Headers["X-RimMCP-Session"], request.Headers["X-RimMCP-Role"]))).ConfigureAwait(false);
        }

        private BridgeResponse Health()
        {
            AccessState current = access();
            return BridgeResponse.Json(HttpStatus.Ok, Json.Object(
                Json.Prop("status", Json.String("ok")),
                Json.Prop("readOnly", Json.Bool(!current.AllowsChanges)),
                Json.Prop("commands", Json.Bool(current.AllowsChanges)),
                Json.Prop("accessPreset", Json.String(current.Preset)),
                Json.Prop("port", Json.Number(Port))));
        }

        private void LogRequest(HttpListenerRequest request, BridgeResponse response)
        {
            string timing = response.MainThreadMs.HasValue
                ? " (" + response.MainThreadMs.Value.ToString("0.0", CultureInfo.InvariantCulture) + " ms)"
                : "";
            log.Add(request.HttpMethod + " " + request.Url.PathAndQuery + " -> " + response.StatusCode + timing);
        }

        private static string? ReadBody(HttpListenerRequest request)
        {
            if (request.HttpMethod == "GET" || request.InputStream == null)
            {
                return null;
            }
            if (request.ContentLength64 > MaxRequestBodyBytes)
            {
                throw new RequestBodyTooLargeException("Request body is too large.");
            }

            Encoding encoding = request.ContentEncoding ?? Encoding.UTF8;
            using (MemoryStream body = new MemoryStream())
            {
                byte[] buffer = new byte[4096];
                int total = 0;
                int read;
                while ((read = request.InputStream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    total += read;
                    if (total > MaxRequestBodyBytes)
                    {
                        throw new RequestBodyTooLargeException("Request body is too large.");
                    }
                    body.Write(buffer, 0, read);
                }
                return encoding.GetString(body.ToArray());
            }
        }

        private sealed class RequestBodyTooLargeException : Exception
        {
            public RequestBodyTooLargeException(string message) : base(message)
            {
            }
        }

        private bool IsAuthorized(HttpListenerRequest request)
        {
            string expected = token;
            return !string.IsNullOrEmpty(expected) && SameText(request.Headers["Authorization"] ?? "", "Bearer " + expected);
        }

        // Takes as long for a wrong text as for the right one of its length, so timing doesn't tell how much
        // of it was right. .NET Framework has no FixedTimeEquals.
        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
        private static bool SameText(string given, string expected)
        {
            byte[] left = Encoding.UTF8.GetBytes(given);
            byte[] right = Encoding.UTF8.GetBytes(expected);
            int difference = left.Length ^ right.Length;
            for (int i = 0; i < left.Length; i++)
            {
                difference |= left[i] ^ right[i % right.Length];
            }
            return difference == 0;
        }

        private static bool IsOriginAllowed(string? origin)
        {
            if (string.IsNullOrEmpty(origin))
            {
                return true;
            }

            Uri uri;
            if (!Uri.TryCreate(origin, UriKind.Absolute, out uri))
            {
                return false;
            }

            return string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(uri.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase);
        }

        private static void WriteResponse(HttpListenerContext context, BridgeResponse response)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(response.Body);
            context.Response.StatusCode = response.StatusCode;
            context.Response.ContentType = response.ContentType + "; charset=utf-8";
            if (response.MainThreadMs.HasValue)
            {
                context.Response.AddHeader("X-RimMCP-Main-Thread-Ms", response.MainThreadMs.Value.ToString("0.###", CultureInfo.InvariantCulture));
            }
            context.Response.ContentLength64 = bytes.Length;
            using (Stream output = context.Response.OutputStream)
            {
                output.Write(bytes, 0, bytes.Length);
            }
        }
    }
}
