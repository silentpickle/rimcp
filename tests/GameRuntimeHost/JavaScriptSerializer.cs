using System;
using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text.Json;

// The harness is built for .NET Framework, whose JavaScriptSerializer modern .NET dropped. This has the two
// members the harness calls, with the same shapes: Dictionary for objects, ArrayList for arrays, int first for numbers.
namespace System.Web.Script.Serialization;

/// <summary>The part of .NET Framework's JavaScriptSerializer the harness uses.</summary>
[SuppressMessage("Maintainability", "CA1515", Justification = "The harness, another assembly, calls it.")]
[SuppressMessage("Performance", "CA1822", Justification = "The harness calls these on an instance.")]
public sealed class JavaScriptSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        IncludeFields = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    // .NET Framework also escaped these three, which JSON allows only inside strings.
    public string Serialize(object value) => JsonSerializer.Serialize(value, Options)
        .Replace("'", "\\u0027").Replace("<", "\\u003c").Replace(">", "\\u003e");

    public T Deserialize<T>(string input)
    {
        using JsonDocument document = JsonDocument.Parse(input);
        return (T)Value(document.RootElement)!;
    }

    private static object? Value(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().ToDictionary(each => each.Name, each => Value(each.Value)),
        JsonValueKind.Array => new ArrayList(element.EnumerateArray().Select(Value).ToArray()),
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number => Number(element),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null,
    };

    private static object Number(JsonElement element)
    {
        if (element.TryGetInt32(out int small)) return small;
        if (element.TryGetInt64(out long large)) return large;
        return element.TryGetDecimal(out decimal exact) ? exact : element.GetDouble();
    }
}
