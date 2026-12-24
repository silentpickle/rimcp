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

    private static int SizeOf(OpCode code, byte[] body, int at) => code.OperandType == OperandType.InlineSwitch
        ? IntSize + IntSize * BitConverter.ToInt32(body, at)
        : Sizes.GetValueOrDefault(code.OperandType, IntSize);
}
