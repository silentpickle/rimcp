using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;

namespace RiMCP.GameRuntimeHost;

/// <summary>One instruction; <c>Operand</c> is the token of those that carry one.</summary>
internal readonly record struct Instruction(OpCode Code, int Operand);

/// <summary>Splits a method's body into instructions.</summary>
internal static class IlReader
{
    private const byte TwoByteMark = 0xFE;
    private const int ByteBits = 8;
    private const int IntSize = 4;

    private static readonly Dictionary<short, OpCode> Codes = typeof(OpCodes)
        .GetFields(BindingFlags.Static | BindingFlags.Public)
        .Select(field => (OpCode)field.GetValue(null)!).ToDictionary(code => code.Value);

    private static readonly Dictionary<OperandType, int> Sizes = new()
    {
        [OperandType.InlineNone] = 0,
        [OperandType.ShortInlineBrTarget] = 1,
        [OperandType.ShortInlineI] = 1,
        [OperandType.ShortInlineVar] = 1,
        [OperandType.InlineVar] = sizeof(short),
        [OperandType.InlineI8] = sizeof(long),
        [OperandType.InlineR] = sizeof(double),
    };

    public static List<Instruction> Read(MethodBase method)
    {
        byte[] body = method.GetMethodBody()?.GetILAsByteArray() ?? [];
        var found = new List<Instruction>();
        for (int at = 0; at < body.Length;)
        {
            OpCode code = Codes[body[at] == TwoByteMark ? (short)((TwoByteMark << ByteBits) | body[at + 1]) : body[at]];
            at += code.Size;
            int size = SizeOf(code, body, at);
            found.Add(new Instruction(code, size == IntSize ? BitConverter.ToInt32(body, at) : 0));
            at += size;
        }
        return found;
    }

    /// <summary>The name of the method an instruction calls, or null when the game no longer has it.</summary>
    public static string? Called(MethodBase method, Instruction call)
    {
        try
        {
            return method.Module.ResolveMethod(call.Operand, TypeArguments(method), MethodArguments(method))?.Name;
        }
        catch (Exception e) when (e is MissingMemberException or TypeLoadException)
        {
            // MemberScan's references rule reports it.
            return null;
        }
    }

    private static Type[]? TypeArguments(MethodBase method) => method.DeclaringType?.GetGenericArguments();

    private static Type[]? MethodArguments(MethodBase method) => method.IsGenericMethod ? method.GetGenericArguments() : null;

    private static int SizeOf(OpCode code, byte[] body, int at) => code.OperandType == OperandType.InlineSwitch
        ? IntSize + IntSize * BitConverter.ToInt32(body, at)
        : Sizes.GetValueOrDefault(code.OperandType, IntSize);
}
