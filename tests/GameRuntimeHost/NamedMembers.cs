using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;

namespace RiMCP.GameRuntimeHost;

/// <summary>Members the mod looks up by name, as in <c>typeof(Selector).GetField("selected", ...)</c>.</summary>
internal static class NamedMembers
{
    private const int NameStep = 2;
    private const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public
        | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    private static readonly HashSet<string> Lookups =
        ["GetField", "GetMethod", "GetProperty", "GetNestedType", "GetEvent", "GetMember", "GetConstructor"];

    public static IEnumerable<string> Missing(IEnumerable<MethodBase> methods) => methods.SelectMany(MissingIn).Distinct();

    private static IEnumerable<string> MissingIn(MethodBase method)
    {
        List<Instruction> code = IlReader.Read(method);
        for (int start = 0; start + NameStep < code.Count; start++)
        {
            if (!IsLookup(method, code, start)) continue;
            Type type = method.Module.ResolveType(code[start].Operand);
            string name = method.Module.ResolveString(code[start + NameStep].Operand);
            if (!Has(type, name)) yield return type + "." + name + " in " + method.DeclaringType + "." + method.Name;
        }
    }

    // typeof(T), a literal, then whatever loads the flags and argument types, up to the lookup's own call.
    private static bool IsLookup(MethodBase method, List<Instruction> code, int start) =>
        code[start].Code == OpCodes.Ldtoken
        && code[start + 1].Code == OpCodes.Call
        && code[start + NameStep].Code == OpCodes.Ldstr
        && code.Skip(start + NameStep).Where(each => each.Code.OperandType == OperandType.InlineMethod)
            .Select(each => Called(method, each)).FirstOrDefault(name => name != nameof(Type.GetTypeFromHandle)) is string called
        && Lookups.Contains(called);

    private static string? Called(MethodBase method, Instruction call)
    {
        try
        {
            return method.Module.ResolveMethod(call.Operand, TypeArguments(method), MethodArguments(method))?.Name;
        }
        catch (Exception e) when (e is MissingMemberException or TypeLoadException)
        {
            // The reference scan reports it.
            return null;
        }
    }

    private static Type[]? TypeArguments(MethodBase method) => method.DeclaringType?.GetGenericArguments();

    private static Type[]? MethodArguments(MethodBase method) => method.IsGenericMethod ? method.GetGenericArguments() : null;

    private static bool Has(Type type, string name)
    {
        for (Type? each = type; each != null; each = each.BaseType)
            if (each.GetMember(name, Any).Length > 0) return true;
        return false;
    }
}
