#nullable enable
using System.Collections.Generic;

namespace RiMCP.Shared
{
    internal sealed class ToolSpec
    {
        public readonly string HandlerId;
        // Access group from ToolGroups; null for bridge routes that are always reachable. Those have
        // no name or description either.
        public readonly string? Group;
        public readonly string? Name;
        public readonly string? Description;
        public readonly string Method;
        public readonly string PathTemplate;
        public readonly string[] QueryKeys;
        public readonly string[] BodyKeys;
        public readonly Dictionary<string, object> InputSchema;
        public readonly Dictionary<string, object> Annotations;
        public readonly bool ExposeAsMcp;

        public ToolSpec(string handlerId, string? group, string? name, string? description, string method, string pathTemplate, string[] queryKeys, string[] bodyKeys, Dictionary<string, object>? inputSchema, Dictionary<string, object>? annotations, bool exposeAsMcp)
        {
            HandlerId = handlerId;
            Group = group;
            Name = name;
            Description = description;
            Method = method;
            PathTemplate = pathTemplate;
            QueryKeys = queryKeys;
            BodyKeys = bodyKeys;
            InputSchema = inputSchema ?? new Dictionary<string, object>();
            Annotations = annotations ?? new Dictionary<string, object>();
            ExposeAsMcp = exposeAsMcp;
        }

        // The name of one of ToolManifest.McpTools.
        public string McpName
        {
            // ToolManifest.Validate refuses a manifest with an unnamed MCP tool.
            get { return Name!; }
        }

        public bool ReadsOnly
        {
            get { return Annotations.TryGetValue(ToolManifest.ReadOnlyHint, out object? hint) && hint is true; }
        }

        public Dictionary<string, object?> ToDto()
        {
            return J(
                F("handlerId", HandlerId),
                F("group", Group),
                F("name", Name),
                F("description", Description),
                F("method", Method),
                F("pathTemplate", PathTemplate),
                F("queryKeys", QueryKeys),
                F("bodyKeys", BodyKeys),
                F("inputSchema", InputSchema),
                F("annotations", Annotations),
                F("exposeAsMcp", ExposeAsMcp));
        }

        private static KeyValuePair<string, object?> F(string name, object? value)
        {
            return new KeyValuePair<string, object?>(name, value);
        }

        private static Dictionary<string, object?> J(params KeyValuePair<string, object?>[] fields)
        {
            Dictionary<string, object?> dto = new Dictionary<string, object?>();
            foreach (KeyValuePair<string, object?> field in fields)
            {
                dto[field.Key] = field.Value;
            }
            return dto;
        }
    }

    internal sealed class ToolProperty
    {
        public readonly string Name;
        public readonly Dictionary<string, object> Schema;

        public ToolProperty(string name, Dictionary<string, object> schema)
        {
            Name = name;
            Schema = schema;
        }
    }
}
