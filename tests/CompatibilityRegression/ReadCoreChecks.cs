using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using RimWorld;
using RiMCP.Regression;
using Verse;

// The def subclasses below exist only as types for the kind pins, which create them without constructors.
[assembly: System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes",
    Justification = "Created with FormatterServices.GetUninitializedObject; their constructors need Unity.",
    Scope = "namespaceanddescendants", Target = "~N:RiMCP.Regression")]

// Pins for read code that runs without a map: the History cursor, read revisions and def kinds.
// Each compares the whole result with what the code returned when the pin was written.
internal static partial class Program
{
    private const int BadCursorStatus = 400;
    private const string BadCursorMessage = "Field 'since' must be history.cursor from an earlier get_events call.";
    private const string CursorType = "RiMCP.Read.HistoryCursor";
    private const string CursorVersion = "2";
    // Load ids of three lengths, so encoded cursors need no, one and two padding characters.
    private static readonly string[] PaddingLoads = { "load-a", "load-ab", "load-abc" };
    private const int PinRowCount = 40;
    // Row text long enough that the budget pins sit inside maxBytes' allowed range.
    private const int PinRowPadding = 40;
    private const int DigestBytes = 16;
    private static readonly string[] PinRows = { "a", "b", "c" };
    private static readonly string[] PinChangedRows = { "c", "new a", "d" };
    private static readonly string[] PinChangedIds = { "C", "A", "D" };
    private static readonly string[] PinReorderedRows = { "c", "a" };
    private static readonly string[] PinReorderedIds = { "C", "A" };
    private static readonly string[] PinOneRow = { "a" };
    private static readonly string[] PinOneId = { "A" };

    private static void RegisterReadCoreChecks()
    {
        Test("Q1_cursor_round", CheckCursorRoundTrip);
        Test("Q1_cursor_refusals", CheckCursorRefusals);
        Test("Q1_cursor_numbers", CheckCursorNumbers);
        Test("Q1_cursor_culture", CheckCursorCulture);
        Test("Q2_revision_flow", CheckRevisionFlow);
        Test("Q2_revision_refusals", CheckRevisionRefusals);
        Test("Q2_revision_budget", CheckRevisionBudget);
        Test("Y1_def_kinds", CheckDefKinds);
    }

    // History cursor --------------------------------------------------------------------------

    private static object NewCursor(string load, int issue, int frame, int look, int message, int tick, params string[] ids)
    {
        Type type = mod.GetType(CursorType, true);
        object cursor = Activator.CreateInstance(type, true);
        type.GetField("LoadId").SetValue(cursor, load);
        type.GetField("IssueTick").SetValue(cursor, issue);
        type.GetField("Frame").SetValue(cursor, frame);
        type.GetField("Look").SetValue(cursor, look);
        type.GetField("MessageId").SetValue(cursor, message);
        type.GetField("Tick").SetValue(cursor, tick);
        var set = (HashSet<string>)type.GetField("Ids").GetValue(cursor);
        foreach (string id in ids)
        {
            set.Add(id);
        }
        return cursor;
    }

    private static string DescribeCursor(object cursor)
    {
        Type type = cursor.GetType();
        var ids = ((HashSet<string>)type.GetField("Ids").GetValue(cursor)).OrderBy(id => id, StringComparer.Ordinal);
        return string.Join("|", new[]
        {
            (string)type.GetField("LoadId").GetValue(cursor),
            type.GetField("IssueTick").GetValue(cursor).ToString(),
            type.GetField("Frame").GetValue(cursor).ToString(),
            type.GetField("Look").GetValue(cursor).ToString(),
            type.GetField("MessageId").GetValue(cursor).ToString(),
            type.GetField("Tick").GetValue(cursor).ToString(),
            string.Join(",", ids.ToArray()),
        });
    }

    private static string EncodeCursor(object cursor)
    {
        return (string)cursor.GetType().GetMethod("Encode").Invoke(cursor, null);
    }

    private static object DecodeCursor(string text)
    {
        return Invoke(CursorType, "Decode", text);
    }

    // The raw form Encode makes, for hand-built cursors written with '|' between parts.
    private static string RawCursor(string parts)
    {
        string raw = parts.Replace('|', '\n');
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(raw)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static void CheckCursorRoundTrip()
    {
        var remainders = new HashSet<int>();
        foreach (string load in PaddingLoads)
        {
            object cursor = NewCursor(load, 10, 20, 3, 44, 55, "Letter_9", "Letter_10");
            string text = EncodeCursor(cursor);
            remainders.Add(text.Length % 4);
            Check(DescribeCursor(DecodeCursor(text)) == DescribeCursor(cursor), "a cursor did not survive encoding: " + load);
            // Uneven space, so padding counted before trimming would be wrong.
            Check(DescribeCursor(DecodeCursor(" " + text + "\t\n")) == DescribeCursor(cursor), "surrounding space is trimmed");
        }
        Check(remainders.Count == PaddingLoads.Length, "the pin needs cursors that drop zero, one and two padding characters");
        object empty = NewCursor(null, 0, 0, 0, -1, 0);
        Check(DescribeCursor(DecodeCursor(EncodeCursor(empty))) == "|0|0|0|-1|0|", "a cursor without load or ids decodes to an empty load: " + DescribeCursor(DecodeCursor(EncodeCursor(empty))));
        string sevenParts = RawCursor(CursorVersion + "|L|1|2|3|4|5");
        Check(DescribeCursor(DecodeCursor(sevenParts)) == "L|1|2|3|4|5|", "seven parts, the fewest, decode");
        string withIds = RawCursor(CursorVersion + "|L|1|2|3|4|5|b|a|b");
        Check(DescribeCursor(DecodeCursor(withIds)) == "L|1|2|3|4|5|a,b", "parts after the seventh are ids, without duplicates");
        string plusSlash = EncodeCursor(NewCursor("ÿþ>?", 1, 1, 1, 1, 1));
        Check(plusSlash.IndexOf('-') >= 0 || plusSlash.IndexOf('_') >= 0, "the pin needs a cursor whose base64 has + or /");
        Check(DescribeCursor(DecodeCursor(plusSlash)) == "ÿþ>?|1|1|1|1|1|", "url-safe characters map back");
    }

    private static void CheckCursorCulture()
    {
        object cursor = NewCursor("L", 1, 2, 3, -1, 5);
        string plain = EncodeCursor(cursor);
        CultureInfo before = CultureInfo.CurrentCulture;
        CultureInfo odd = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        odd.NumberFormat.NegativeSign = "~";
        object read;
        CultureInfo.CurrentCulture = odd;
        try
        {
            Check(EncodeCursor(cursor) == plain, "a cursor is written the same in every culture");
            read = DecodeCursor(plain);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
        Check(DescribeCursor(read) == DescribeCursor(cursor), "a cursor is read the same in every culture");
    }

    private static void CheckCursorRefusals()
    {
        string[] refused =
        {
            null,
            "",
            "   ",
            "!!!!",
            "a",
            RawCursor(CursorVersion + "|L|1|2|3|4"),
            RawCursor("1|L|1|2|3|4|5"),
            RawCursor("|L|1|2|3|4|5"),
            RawCursor(CursorVersion + "|L|x|2|3|4|5"),
            RawCursor(CursorVersion + "|L|1|x|3|4|5"),
            RawCursor(CursorVersion + "|L|1|2|x|4|5"),
            RawCursor(CursorVersion + "|L|1|2|3|x|5"),
            RawCursor(CursorVersion + "|L|1|2|3|4|x"),
            RawCursor(CursorVersion + "|L|1|2|3|4|99999999999"),
            RawCursor(CursorVersion + "|L|1|2|3|4|"),
            RawCursor(CursorVersion + "|L|1.5|2|3|4|5"),
        };
        foreach (string text in refused)
        {
            ExpectCursorRefusal(text);
        }
    }

    private static void ExpectCursorRefusal(string text)
    {
        string shown = text ?? "null";
        MethodInfo decode = mod.GetType(CursorType, true).GetMethod("Decode", Static);
        Exception refusal = null;
        try
        {
            decode.Invoke(null, new object[] { text });
        }
        catch (TargetInvocationException e)
        {
            refusal = e.InnerException;
        }
        Check(refusal != null, "cursor " + shown + " was accepted");
        Check(refusal.GetType().FullName == "RiMCP.Bridge.BridgeException", "cursor " + shown + " threw " + refusal.GetType().Name);
        int status = (int)refusal.GetType().GetField("StatusCode").GetValue(refusal);
        Check(status == BadCursorStatus && refusal.Message == BadCursorMessage, "cursor " + shown + " was refused with " + status + ": " + refusal.Message);
    }

    // Numbers parse as int.Parse does: signs and surrounding space are allowed.
    private static void CheckCursorNumbers()
    {
        string text = RawCursor(CursorVersion + "|L|+1| 2|3 |-4|2147483647");
        Check(DescribeCursor(DecodeCursor(text)) == "L|1|2|3|-4|2147483647|", "signed and spaced numbers: " + DescribeCursor(DecodeCursor(text)));
        string lowest = RawCursor(CursorVersion + "|L|-2147483648|0|0|0|0");
        Check(DescribeCursor(DecodeCursor(lowest)) == "L|-2147483648|0|0|0|0|", "the lowest int decodes");
        ExpectCursorRefusal(RawCursor(CursorVersion + "|L|2147483648|0|0|0|0"));
    }

    // Read revisions --------------------------------------------------------------------------

    private static readonly Dictionary<string, string> RevisionGolden = new Dictionary<string, string>
    {
        { "untracked", "null" },
        { "first", "a3e6c418eebaf0d3b445fc63db03e9de" },
        { "same", "051cfd98bd8175b57a76f20a7c47310d" },
        { "changed", "f3c733641e78d908fa060578f4766f05" },
        { "reorderOnly", "8f06cdebc74eccadc41fcf1e227ac061" },
        { "unknown", "87e6074a51bbcbd5c7d78c46a044ec2a" },
        { "otherTool", "9b3f2b2f57672f585d7008b85cc05dc4" },
        { "otherMap", "8a86ccf184684bccb4614f2255c145b5" },
        // since, trackRevision and maxBytes are not part of the selector, and keys ignore case.
        { "ignoredKeys", "051cfd98bd8175b57a76f20a7c47310d" },
        { "sectionsFirst", "0dd9648f66dadf9a53fd121f394b9f25" },
        { "sectionsChanged", "32e6d3194b68dd8e718c3e696611382e" },
        { "sectionsSame", "1ba64096e2c268339a545b73969bb2a9" },
        { "otherLoad", "d143bb44395bda79427858729ba5411e" },
        { "backToLoad", "b019bf660413891fe5701835673f970f" },
    };

    private static string Revise(string load, string query, string tool, Dictionary<string, object> data, string pageField,
        string[] ids, string map = "2", Dictionary<string, object> envelopeOut = null)
    {
        var envelope = envelopeOut ?? new Dictionary<string, object>();
        envelope["data"] = data;
        envelope["truncated"] = false;
        envelope["loadId"] = load;
        envelope["mapId"] = map;
        object request = Invoke("RiMCP.Read.ReadRequest", "FromUri", new Uri("http://localhost/v1/pawns?" + query));
        return (string)Invoke("RiMCP.Read.ReadRevisions", "TrySerialize", request, envelope, tool, data, pageField, ids);
    }

    private static Dictionary<string, object> PawnPage(string[] rows, string extra = null)
    {
        var data = new Dictionary<string, object> { { "pawns", rows } };
        if (extra != null)
        {
            data["summary"] = extra;
        }
        return data;
    }

    private static string Digest(string text)
    {
        if (text == null)
        {
            return "null";
        }
        using (SHA256 sha = SHA256.Create())
        {
            byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
            return BitConverter.ToString(hash, 0, DigestBytes).Replace("-", "");
        }
    }

    private static string RevisionOf(string reply)
    {
        const string key = "\"revision\":\"";
        int start = reply.IndexOf(key, StringComparison.Ordinal) + key.Length;
        return reply.Substring(start, reply.IndexOf('"', start) - start);
    }

    private static bool Says(string reply, string field)
    {
        return reply.IndexOf("\"" + field + "\":true", StringComparison.Ordinal) >= 0;
    }

    private static void Golden(Dictionary<string, string> golden, string step, string reply)
    {
        string digest = Digest(reply);
        Check(string.Equals(golden[step], digest, StringComparison.OrdinalIgnoreCase), "step " + step + " changed: digest " + digest + ", reply " + (reply ?? "null"));
    }

    private static void CheckRevisionFlow()
    {
        const string load = "pin-revisions";
        string[] ids = { "A", "B", "C" };
        Golden(RevisionGolden, "untracked", Revise(load, "fields=name", "pawns", PawnPage(PinRows, "s"), "pawns", ids));
        string first = Revise(load, "trackRevision=true&fields=name", "pawns", PawnPage(PinRows, "s"), "pawns", ids);
        Golden(RevisionGolden, "first", first);
        string token = RevisionOf(first);
        string same = Revise(load, "since=" + token + "&fields=name", "pawns", PawnPage(PinRows, "s"), "pawns", ids);
        Golden(RevisionGolden, "same", same);
        string changed = Revise(load, "since=" + token + "&fields=name", "pawns", PawnPage(PinChangedRows, "s2"), "pawns", PinChangedIds);
        Golden(RevisionGolden, "changed", changed);
        // Rows only moved or dropped, none changed: still a list delta.
        Golden(RevisionGolden, "reorderOnly", Revise(load, "since=" + token + "&fields=name", "pawns", PawnPage(PinReorderedRows, "s"), "pawns", PinReorderedIds));
        Golden(RevisionGolden, "unknown", Revise(load, "since=nope&fields=name", "pawns", PawnPage(PinOneRow, "s"), "pawns", PinOneId));
        Golden(RevisionGolden, "otherTool", Revise(load, "since=" + token + "&fields=name", "list_things", PawnPage(PinRows, "s"), "pawns", ids));
        Golden(RevisionGolden, "otherMap", Revise(load, "since=" + token + "&fields=name", "pawns", PawnPage(PinRows, "s"), "pawns", ids, "3"));
        Golden(RevisionGolden, "ignoredKeys", Revise(load, "since=" + token + "&FIELDS=name&maxBytes=4096&trackRevision=false", "pawns", PawnPage(PinRows, "s"), "pawns", ids));

        var sections = new Dictionary<string, object> { { "colony", "x" }, { "weather", "rain" } };
        string sectionsFirst = Revise(load, "trackRevision=true", "colony", sections, null, null);
        Golden(RevisionGolden, "sectionsFirst", sectionsFirst);
        var fewer = new Dictionary<string, object> { { "colony", "y" } };
        Golden(RevisionGolden, "sectionsChanged", Revise(load, "since=" + RevisionOf(sectionsFirst), "colony", fewer, null, null));
        Golden(RevisionGolden, "sectionsSame", Revise(load, "since=" + RevisionOf(sectionsFirst), "colony", sections, null, null));

        Golden(RevisionGolden, "otherLoad", Revise(load + "-b", "since=" + token + "&fields=name", "pawns", PawnPage(PinRows, "s"), "pawns", ids));
        // Another load forgets every revision, so returning to the first load starts over too.
        Golden(RevisionGolden, "backToLoad", Revise(load, "since=" + token + "&fields=name", "pawns", PawnPage(PinRows, "s"), "pawns", ids));
    }

    // Row ids that do not match the rows make no revision; with since, the reply is marked reset.
    private static void CheckRevisionRefusals()
    {
        const string load = "pin-refusals";
        var cases = new[]
        {
            new { Query = "trackRevision=true", Ids = new[] { "A", "B" }, Rows = new[] { "a" }, Reset = false },
            new { Query = "since=x", Ids = new[] { "A", "B" }, Rows = new[] { "a" }, Reset = true },
            new { Query = "trackRevision=true", Ids = new[] { "A", "A" }, Rows = new[] { "a", "b" }, Reset = false },
            new { Query = "since=x", Ids = new[] { "A", "A" }, Rows = new[] { "a", "b" }, Reset = true },
        };
        foreach (var each in cases)
        {
            var envelope = new Dictionary<string, object>();
            string reply = Revise(load, each.Query, "pawns", PawnPage(each.Rows), "pawns", each.Ids, "2", envelope);
            Check(reply == null, "mismatched row ids made a revision: " + each.Query);
            Check(envelope.ContainsKey("reset") == each.Reset, "reset marking for " + each.Query + " ids " + string.Join(",", each.Ids));
        }
        var missing = new Dictionary<string, object>();
        Check(Revise(load, "trackRevision=true", "pawns", PawnPage(Array.Empty<string>()), "pawns", null, "2", missing) != null, "no rows and no ids is a page");
    }

    // Replies over maxBytes: a delta that does not fit falls back to a full reply, which fits at
    // exactly maxBytes and not one byte under.
    private static void CheckRevisionBudget()
    {
        const string load = "pin-budget";
        string[] ids = Enumerable.Range(0, PinRowCount).Select(i => "R" + i).ToArray();
        string padding = new string('x', PinRowPadding);
        string[] before = ids.Select(id => id + " before " + padding).ToArray();
        string[] reversed = ids.Reverse().ToArray();
        string[] reversedRows = reversed.Select(id => id + " after " + padding).ToArray();
        string token = RevisionOf(Revise(load, "trackRevision=true", "pawns", PawnPage(before), "pawns", ids));
        string delta = Revise(load, "since=" + token, "pawns", PawnPage(reversedRows), "pawns", reversed);
        Check(Says(delta, "delta"), "an unbudgeted change is a delta");
        // An unknown since gives the same full reset reply the fallback does.
        string full = Revise(load, "since=unknown", "pawns", PawnPage(reversedRows), "pawns", reversed);
        int fullBytes = Encoding.UTF8.GetByteCount(full);
        int deltaBytes = Encoding.UTF8.GetByteCount(delta);
        Check(deltaBytes > fullBytes, "the pin needs a delta larger than its full reply: " + deltaBytes + " vs " + fullBytes);

        string fits = Revise(load, "since=" + token + "&maxBytes=" + fullBytes, "pawns", PawnPage(reversedRows), "pawns", reversed);
        Check(fits != null && Encoding.UTF8.GetByteCount(fits) == fullBytes, "a full reply of exactly maxBytes fits: " + (fits == null ? "null" : Encoding.UTF8.GetByteCount(fits).ToString(CultureInfo.InvariantCulture)));
        Check(!Says(fits, "delta") && Says(fits, "reset"), "an oversized delta falls back to a full reset reply");
        var underEnvelope = new Dictionary<string, object>();
        string under = Revise(load, "since=" + token + "&maxBytes=" + (fullBytes - 1), "pawns", PawnPage(reversedRows), "pawns", reversed, "2", underEnvelope);
        Check(under == null, "a full reply one byte over maxBytes is no revision");
        Check(underEnvelope.ContainsKey("reset") && (bool)underEnvelope["reset"], "the caller's envelope is still marked reset when no revision fits");
        string deltaFits = Revise(load, "since=" + token + "&maxBytes=" + deltaBytes, "pawns", PawnPage(reversedRows), "pawns", reversed);
        Check(deltaFits != null && Says(deltaFits, "delta"), "a delta of exactly maxBytes fits");
    }

    // Def kinds -------------------------------------------------------------------------------

    // A method, not a static field: the harness loads the game's assemblies after Program's fields initialize.
    private static Type[] ListedDefTypes()
    {
        return new[]
        {
            typeof(ThingDef), typeof(RecipeDef), typeof(ResearchProjectDef), typeof(WorkTypeDef), typeof(StatDef),
            typeof(TerrainDef), typeof(BiomeDef), typeof(PawnKindDef), typeof(DesignationCategoryDef), typeof(JobDef),
            typeof(WeatherDef),
        };
    }

    private static readonly string[] ListedKinds =
    {
        "thing", "recipe", "research", "workType", "stat", "terrain", "biome", "pawnKind", "designation", "job", "weather",
    };

    private const int UnlistedSortIndex = 1000;

    // A def without running its constructor, which reaches Unity-backed content the harness lacks.
    private static Def NewDef(Type type)
    {
        return (Def)FormatterServices.GetUninitializedObject(type);
    }

    private static void CheckDefKinds()
    {
        const string service = "RiMCP.Read.DefReadService";
        Type[] listed = ListedDefTypes();
        for (int i = 0; i < listed.Length; i++)
        {
            Type type = listed[i];
            Def def = NewDef(type);
            Check((string)Invoke(service, "KindForDef", def) == ListedKinds[i], type.Name + " instance kind");
            Check((string)Invoke(service, "KindForType", type) == ListedKinds[i], type.Name + " type kind");
            Check((int)Invoke(service, "LegacyKindSortIndex", type) == i, type.Name + " sort index");
        }
        // An instance of a subclass of any listed type is that type's kind.
        Type[] subclasses =
        {
            typeof(RegressionThingDef), typeof(RegressionRecipeDef), typeof(RegressionResearchDef), typeof(RegressionWorkTypeDef),
            typeof(RegressionStatDef), typeof(RegressionTerrainDef), typeof(RegressionBiomeDef), typeof(RegressionPawnKindDef),
            typeof(RegressionDesignationDef), typeof(RegressionJobDef), typeof(RegressionWeatherDef),
        };
        for (int i = 0; i < subclasses.Length; i++)
        {
            Check((string)Invoke(service, "KindForDef", NewDef(subclasses[i])) == ListedKinds[i], subclasses[i].Name + " instance kind");
        }
        // A subclass of a listed type has that type's kind and place, whether asked by a def or by the type.
        Check((string)Invoke(service, "KindForDef", NewDef(typeof(RegressionThingDef))) == "thing", "a ThingDef subclass instance is a thing");
        for (int i = 0; i < subclasses.Length; i++)
        {
            Check((string)Invoke(service, "KindForType", subclasses[i]) == ListedKinds[i], subclasses[i].Name + " type kind");
            Check((int)Invoke(service, "LegacyKindSortIndex", subclasses[i]) == i, subclasses[i].Name + " sort index");
        }
        // However many levels below the listed type it is.
        Check((string)Invoke(service, "KindForDef", NewDef(typeof(RegressionDistantDef))) == "thing", "a distant ThingDef descendant instance is a thing");
        Check((string)Invoke(service, "KindForType", typeof(RegressionDistantDef)) == "thing", "a distant ThingDef descendant type is a thing");
        // Unlisted types are named for themselves, without "Def".
        Check((string)Invoke(service, "KindForDef", NewDef(typeof(HediffDef))) == "hediff", "an unlisted def instance");
        Check((string)Invoke(service, "KindForType", typeof(HediffDef)) == "hediff", "an unlisted def type");
        Check((int)Invoke(service, "LegacyKindSortIndex", typeof(HediffDef)) == UnlistedSortIndex, "an unlisted type sorts last");
        Check((string)Invoke(service, "KindForType", typeof(Def)) == "Def", "a type named only Def keeps its name: " + Invoke(service, "KindForType", typeof(Def)));
        Check((string)Invoke(service, "KindForType", typeof(RegressionDefless)) == "regressionDefless", "a name without the suffix is lowered: " + Invoke(service, "KindForType", typeof(RegressionDefless)));
    }
}

namespace RiMCP.Regression
{
    internal class RegressionThingDef : ThingDef { }

    internal class RegressionNearerDef : RegressionThingDef { }

    internal sealed class RegressionDistantDef : RegressionNearerDef { }

    internal sealed class RegressionDefless : Def { }

    // Subclasses of each def type the kind tables list, for the is-versus-exact-type pins.
    internal sealed class RegressionRecipeDef : RecipeDef { }
    internal sealed class RegressionResearchDef : ResearchProjectDef { }
    internal sealed class RegressionWorkTypeDef : WorkTypeDef { }
    internal sealed class RegressionStatDef : StatDef { }
    internal sealed class RegressionTerrainDef : TerrainDef { }
    internal sealed class RegressionBiomeDef : BiomeDef { }
    internal sealed class RegressionPawnKindDef : PawnKindDef { }
    internal sealed class RegressionDesignationDef : DesignationCategoryDef { }
    internal sealed class RegressionJobDef : JobDef { }
    internal sealed class RegressionWeatherDef : WeatherDef { }
}
