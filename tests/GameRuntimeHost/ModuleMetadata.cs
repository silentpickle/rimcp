using System;
using System.Reflection;
using System.Reflection.Metadata;

namespace RiMCP.GameRuntimeHost;

/// <summary>The metadata tables of a loaded module.</summary>
internal static class ModuleMetadata
{
    public static unsafe MetadataReader Of(Module module) => module.Assembly.TryGetRawMetadata(out byte* blob, out int length)
        ? new MetadataReader(blob, length)
        : throw new InvalidOperationException(module.Name + " has no metadata.");
}
