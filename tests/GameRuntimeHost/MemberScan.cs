using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Runtime.CompilerServices;

namespace RiMCP.GameRuntimeHost;

/// <summary>Finds what the mod asks of the game by token or by name that the installed game no longer has.</summary>
internal sealed class MemberScan(Assembly mod, string game, string oldManaged)
{
    private const int MaxTypeParameters = 8;
    private const BindingFlags Declared = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public
        | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    private readonly Module module = mod.ManifestModule;

    /// <summary>Prints one MISSING line per problem and a total; 0 when there are none.</summary>
    public int Run()
    {
        (string Rule, Func<IEnumerable<string>> Problems)[] rules =
        [
            ("types", UnloadableTypes),
            ("references", UnresolvedReferences),
            ("overrides", IdleOverrides),
            ("handles", EmptyHandles),
            ("names", () => NamedMembers.Missing(Methods())),
            ("texts", () => TranslationKeys.Missing(Methods(), game)),
            ("enums", () => EnumValues.Changed(module, oldManaged)),
        ];
        int missing = 0;
        foreach ((string rule, Func<IEnumerable<string>> problems) in rules)
        {
            foreach (string problem in problems())
            {
                missing++;
                Console.WriteLine("MISSING " + rule + ": " + problem);
            }
        }
        Console.WriteLine(missing + " missing.");
        return missing == 0 ? 0 : 1;
    }

    private IEnumerable<MethodBase> Methods() => mod.GetTypes()
        .SelectMany(type => type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared)));

    /// <summary>Mod types the runtime can't build, such as one that doesn't override a new abstract method.</summary>
    private IEnumerable<string> UnloadableTypes()
    {
        try
        {
            mod.GetTypes();
            return [];
        }
        catch (ReflectionTypeLoadException e)
        {
            return e.LoaderExceptions.Select(each => each?.Message ?? "unknown type").Distinct();
        }
    }

    /// <summary>Every type, method and field the DLL refers to, resolved as the runtime does on first use.</summary>
    private IEnumerable<string> UnresolvedReferences()
    {
        MetadataReader metadata = ModuleMetadata.Of(module);
        Type[]?[] contexts = [null, .. TypeParameters().Select(Satisfying).Distinct().Select(Filled)];
        IEnumerable<int> tokens = metadata.TypeReferences.Select(handle => MetadataTokens.GetToken(handle))
            .Concat(metadata.MemberReferences.Select(handle => MetadataTokens.GetToken(handle)));
        return tokens.Select(token => Unresolved(token, contexts)).OfType<string>();
    }

    private IEnumerable<Type> TypeParameters() => mod.GetTypes().SelectMany(type => type.GetGenericArguments())
        .Concat(Methods().Where(method => method.IsGenericMethod).SelectMany(method => method.GetGenericArguments()));

    /// <summary>A type that a generic parameter of the mod's accepts.</summary>
    private static Type Satisfying(Type parameter)
    {
        if (parameter.GenericParameterAttributes.HasFlag(GenericParameterAttributes.NotNullableValueTypeConstraint)) return typeof(DayOfWeek);
        Type[] limits = parameter.GetGenericParameterConstraints();
        if (limits.Length == 0) return typeof(object);
        return limits.FirstOrDefault(limit => limit.IsClass) ?? Implementing(limits);
    }

    /// <summary>A class of the game that has every interface asked for.</summary>
    private static Type Implementing(Type[] interfaces) => interfaces[0].Assembly.GetTypes()
        .First(type => type.IsClass && interfaces.All(each => each.IsAssignableFrom(type)));

    private static Type[] Filled(Type type) => [.. Enumerable.Repeat(type, MaxTypeParameters)];

    /// <summary>Why a reference can't be resolved. One in the mod's own generic code needs types put in for its parameters.</summary>
    private string? Unresolved(int token, Type[]?[] contexts)
    {
        string? problem = null;
        foreach (Type[]? context in contexts)
        {
            problem = Problem(token, context);
            if (problem == null) return null;
        }
        return problem;
    }

    private string? Problem(int token, Type[]? context)
    {
        try
        {
            module.ResolveMember(token, context, context);
            return null;
        }
        catch (Exception e) when (e is MissingMemberException or TypeLoadException or ArgumentException or FileNotFoundException)
        {
            return e.Message;
        }
    }

    /// <summary>Overrides whose method the game no longer declares: the runtime accepts them, and nothing calls them.</summary>
    private IEnumerable<string> IdleOverrides() => mod.GetTypes().SelectMany(type => type.GetMethods(Declared))
        .Where(method => method.IsVirtual && !method.Attributes.HasFlag(MethodAttributes.NewSlot) && method.GetBaseDefinition() == method)
        .Select(method => method.DeclaringType + "." + method.Name + " overrides nothing");

    /// <summary>Static fields that hold a member of the game found by name, left null when it isn't there.</summary>
    private IEnumerable<string> EmptyHandles() => mod.GetTypes()
        .Where(type => !type.ContainsGenericParameters)
        .SelectMany(type => type.GetFields(Declared))
        .Where(field => field.IsStatic && field.IsInitOnly && typeof(MemberInfo).IsAssignableFrom(field.FieldType))
        .Select(EmptyHandle).OfType<string>();

    private static string? EmptyHandle(FieldInfo field)
    {
        string name = field.DeclaringType + "." + field.Name;
        try
        {
            RuntimeHelpers.RunClassConstructor(field.DeclaringType!.TypeHandle);
        }
        catch (TypeInitializationException e)
        {
            return name + " could not be set: " + e.InnerException?.Message;
        }
        return field.GetValue(null) == null ? name + " is null" : null;
    }
}
