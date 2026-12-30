#nullable enable
using System;
using System.Collections.Generic;
using RiMCP.Shared;

namespace RiMCP.Bridge
{
    internal sealed class RouteMatch
    {
        public readonly Dictionary<string, string> Values;

        public RouteMatch(Dictionary<string, string> values)
        {
            Values = values;
        }

        public string this[string name]
        {
            get { return Values[name]; }
        }
    }

    internal sealed class BridgeRoute
    {
        public delegate BridgeResponse Handler(BridgeRequest request, RouteMatch match);

        private readonly string[] templateSegments;

        private BridgeRoute(ToolSpec spec, Handler handle)
        {
            Spec = spec;
            Method = spec.Method;
            Template = NormalizePath(spec.PathTemplate);
            Handle = handle;
            templateSegments = SplitPath(Template);
        }

        public string Method { get; private set; }
        public string Template { get; private set; }
        public Handler Handle { get; private set; }
        // The manifest entry this route serves, for its access group and tool name.
        public ToolSpec Spec { get; private set; }

        public static BridgeRoute Create(ToolSpec spec, Handler handle)
        {
            return new BridgeRoute(spec, handle);
        }

        public bool MethodMatches(string method)
        {
            return string.Equals(Method, method, StringComparison.OrdinalIgnoreCase);
        }

        // The path's values, or null when it is another route's.
        public RouteMatch? MatchPath(string path)
        {
            string[] pathSegments = SplitPath(NormalizePath(path));
            if (pathSegments.Length != templateSegments.Length)
            {
                return null;
            }

            Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < templateSegments.Length; i++)
            {
                string templateSegment = templateSegments[i];
                if (IsCapture(templateSegment))
                {
                    string name = templateSegment.Substring(1, templateSegment.Length - 2);
                    values[name] = Uri.UnescapeDataString(pathSegments[i]);
                    continue;
                }

                if (!string.Equals(templateSegment, pathSegments[i], StringComparison.Ordinal))
                {
                    return null;
                }
            }

            return new RouteMatch(values);
        }

        private static bool IsCapture(string segment)
        {
            return segment.Length > 2 && segment[0] == '{' && segment[segment.Length - 1] == '}';
        }

        private static string NormalizePath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return "/";
            }

            path = path.TrimEnd('/');
            return path.Length == 0 ? "/" : path;
        }

        private static string[] SplitPath(string path)
        {
            string trimmed = path.Trim('/');
            return trimmed.Length == 0 ? new string[0] : trimmed.Split('/');
        }
    }
}
