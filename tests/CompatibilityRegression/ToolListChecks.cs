using System;
using System.Collections.Generic;
using System.Linq;

// The fingerprint that tells a running proxy its tool list is out of date: the same for the same list, and given by
// both endpoints the proxy reads. The proxy's own tests cover what it does with it.
internal static partial class Program
{
    private const int FingerprintLength = 64;

    private static void RegisterToolListChecks()
    {
        Test("TF1_list_fingerprint", CheckToolListFingerprint);
        Test("TF2_canonical_text", CheckCanonicalText);
    }

    private static string CanonicalText(object value)
    {
        var text = new System.Text.StringBuilder();
        Invoke("RiMCP.Shared.ToolManifest", "WriteCanonical", text, value);
        return text.ToString();
    }

    private static void CheckToolListFingerprint()
    {
        string first = (string)Invoke("RiMCP.Shared.ToolManifest", "ComputeFingerprint");
        Check(first.Length == FingerprintLength && first.All(Uri.IsHexDigit), "the fingerprint is a SHA-256");
        Check(first == (string)Invoke("RiMCP.Shared.ToolManifest", "ComputeFingerprint"), "the same list has the same fingerprint");
    }

    private static void CheckCanonicalText()
    {
        Func<string, object, Dictionary<string, object>> field = (name, value) => new Dictionary<string, object> { { name, value } };
        string plain = CanonicalText(field("name", "a"));
        Check(plain != CanonicalText(field("name", "b")), "a value counts");
        Check(plain != CanonicalText(field("label", "a")), "a field's name counts");
        Check(CanonicalText("a,b".Split(',')) != CanonicalText("ab".Split(',')), "items don't run together");
        Check(CanonicalText(field("x", null)) != CanonicalText(new Dictionary<string, object>()), "an empty field still counts");
    }
}
