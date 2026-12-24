using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace RiMCP.GameRuntimeHost;

/// <summary>Values of the game's enums, which the compiler copied into the mod from 1.6, compared with today's.</summary>
internal static class EnumValues
{
    private const string GameLibrary = "Assembly-CSharp";

    public static IEnumerable<string> Changed(Module mod, string oldManaged)
    {
        MetadataReader metadata = ModuleMetadata.Of(mod);
        HashSet<string> used = [.. metadata.TypeReferences.Select(handle => NameOf(metadata, handle))];
        Assembly game = Assembly.Load(GameLibrary);
        using var file = new PEReader(File.OpenRead(Path.Combine(oldManaged, GameLibrary + ".dll")));
        MetadataReader old = file.GetMetadataReader();
        // A type the game no longer has is reported by the reference scan.
        return old.TypeDefinitions
            .Where(handle => used.Contains(NameOf(old, handle)) && game.GetType(NameOf(old, handle)) is { IsEnum: true })
            .SelectMany(handle => ChangedIn(old, handle, game.GetType(NameOf(old, handle), true)!)).ToList();
    }

    private static string NameOf(MetadataReader metadata, TypeReferenceHandle handle)
    {
        TypeReference type = metadata.GetTypeReference(handle);
        string name = metadata.GetString(type.Name);
        if (type.ResolutionScope.Kind == HandleKind.TypeReference)
            return NameOf(metadata, (TypeReferenceHandle)type.ResolutionScope) + "+" + name;
        return type.Namespace.IsNil ? name : metadata.GetString(type.Namespace) + "." + name;
    }

    private static string NameOf(MetadataReader metadata, TypeDefinitionHandle handle)
    {
        TypeDefinition type = metadata.GetTypeDefinition(handle);
        string name = metadata.GetString(type.Name);
        if (!type.GetDeclaringType().IsNil) return NameOf(metadata, type.GetDeclaringType()) + "+" + name;
        return type.Namespace.IsNil ? name : metadata.GetString(type.Namespace) + "." + name;
    }

    private static IEnumerable<string> ChangedIn(MetadataReader old, TypeDefinitionHandle handle, Type now)
    {
        foreach (FieldDefinitionHandle each in old.GetTypeDefinition(handle).GetFields())
        {
            FieldDefinition field = old.GetFieldDefinition(each);
            if (field.GetDefaultValue().IsNil) continue;
            string name = old.GetString(field.Name);
            Constant constant = old.GetConstant(field.GetDefaultValue());
            string before = old.GetBlobReader(constant.Value).ReadConstant(constant.TypeCode)?.ToString() ?? "";
            string after = now.GetField(name)?.GetRawConstantValue()?.ToString() ?? "gone";
            if (before != after) yield return now + "." + name + " was " + before + ", is " + after;
        }
    }
}
