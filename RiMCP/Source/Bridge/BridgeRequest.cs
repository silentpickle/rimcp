#nullable enable
using System;

namespace RiMCP.Bridge
{
    internal sealed class BridgeRequest
    {
        // Set once the request was handled: a read is made again when the windows it shows have been read.
        public bool Again;
        public readonly string Method;
        public readonly Uri Uri;
        // Null for a GET.
        public readonly string? Body;
        // Who sent it, as the helper names its client and session; null for other callers.
        public readonly string? Client;
        private RequestEnvelope? envelope;

        // The body's keys and the fields the router reads, parsed on first use.
        public RequestEnvelope Envelope
        {
            get { return envelope ?? (envelope = RequestEnvelope.Read(Body)); }
        }

        public BridgeRequest(string method, Uri uri, string? body) : this(method, uri, body, null)
        {
        }

        public BridgeRequest(string method, Uri uri, string? body, string? client)
        {
            Method = method;
            Uri = uri;
            Body = body;
            Client = client;
        }
    }
}
