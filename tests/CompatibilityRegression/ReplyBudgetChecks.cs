using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;

// Play time, byte budgets on replies, and read revisions.
internal static partial class Program
{
    private const int MinimumReplyBudget = 1024;
    private const int FirstCursor = 5;
    private const int NextCursor = FirstCursor + 1;
    private const int ThreeRows = 3;
    private const int MultibyteRowChars = 300;

    private static void RegisterReplyBudgetChecks()
    {
        Test("L1_wall_accounting", CheckPlayTime);
        Test("L2_page_cursor", CheckPageReplyBudget);
        Test("L2_oversized_row", CheckNestedReplyBudget);
        Test("L2_byte_boundary", CheckExactReplyBudget);
        Test("L2_digest_blocking", CheckDigestBlockingDecisions);
        // Revisions address projected rows and reset across loads, selectors and byte limits.
        Test("L4_read_revisions", CheckReadRevisions);
    }

    private static void CheckPlayTime()
    {
        const long pausedAt = 10;
        const long nextLoadAt = pausedAt + pausedAt;
        const double halfRunning = 0.5;
        Type type = mod.GetType("RiMCP.Read.PlayTime", true);
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        object clock = Activator.CreateInstance(type, true);
        MethodInfo observe = type.GetMethod("Observe", instance);
        PropertyInfo share = type.GetProperty("RunningShare", instance);
        observe.Invoke(clock, new object[] { "first", 0L, true });
        Check(share.GetValue(clock, null) == null, "no share before any time elapses");
        observe.Invoke(clock, new object[] { "first", pausedAt, false });
        observe.Invoke(clock, new object[] { "first", nextLoadAt, false });
        Check((double)share.GetValue(clock, null) == halfRunning, "count paused time in the denominator");
        observe.Invoke(clock, new object[] { "second", nextLoadAt, false });
        Check(share.GetValue(clock, null) == null, "a new load starts with no samples");
    }

    private static void CheckPageReplyBudget()
    {
        string row = new string('é', MultibyteRowChars);
        string[] rows = { row, row + "b", row + "c" };
        int originalCursor = FirstCursor + ThreeRows;
        var fields = new Dictionary<string, object> { { "entries", rows } };
        var source = new Dictionary<string, object> { { "data", fields }, { "truncated", true }, { "nextCursor", originalCursor } };
        string body = BudgetedReply(source, MinimumReplyBudget, "entries");
        var reply = Json.Deserialize<Dictionary<string, object>>(body);
        var budget = (Dictionary<string, object>)reply["budget"];
        Check(System.Text.Encoding.UTF8.GetByteCount(body) <= MinimumReplyBudget, "UTF-8 payload must fit");
        Check((int)reply["nextCursor"] == NextCursor && (bool)reply["truncated"], "cursor must advance past only delivered rows");
        Check((int)budget["omittedRows"] == ThreeRows - 1 && (string)budget["rowsField"] == "entries", "omitted rows must be described");
        Check(Rows(Data(reply)["entries"]).Cast<string>().SequenceEqual(rows.Take(1)), "return a whole prefix in its original order");
        Check((int)source["nextCursor"] == originalCursor && ReferenceEquals(fields["entries"], rows), "capping must leave its input intact");
    }

    private static void CheckNestedReplyBudget()
    {
        var rooms = new Dictionary<string, object>
        {
            { "items", new[] { new string('x', MinimumReplyBudget), "small later row" } },
            { "truncated", true }, { "nextCursor", NextCursor }
        };
        var source = new Dictionary<string, object> { { "data", new Dictionary<string, object> { { "rooms", rooms } } } };
        var reply = Json.Deserialize<Dictionary<string, object>>(BudgetedReply(source, MinimumReplyBudget, "rooms"));
        var page = (Dictionary<string, object>)Data(reply)["rooms"];
        var budget = (Dictionary<string, object>)reply["budget"];
        Check(Rows(page["items"]).Count == 0 && !page.ContainsKey("nextCursor"), "an oversized first row must not be skipped or returned as a repeating cursor");
        Check((bool)page["truncated"] && (string)budget["rowsField"] == "rooms.items", "describe the nested omitted rows");
    }

    private static void CheckExactReplyBudget()
    {
        var fields = new Dictionary<string, object> { { "value", "" } };
        var source = new Dictionary<string, object> { { "data", fields }, { "truncated", false } };
        int padding = MinimumReplyBudget - BudgetedReply(source, MinimumReplyBudget).Length;
        fields["value"] = new string('x', padding);
        string exact = BudgetedReply(source, MinimumReplyBudget);
        Check(exact.Length == MinimumReplyBudget && !exact.Contains("budget"), "accept a reply exactly at the limit");
        fields["value"] += "x";
        var capped = Json.Deserialize<Dictionary<string, object>>(BudgetedReply(source, MinimumReplyBudget));
        var budget = (Dictionary<string, object>)capped["budget"];
        Check((bool)capped["truncated"] && !Data(capped).ContainsKey("value"), "omit a section one byte over the limit");
        Check(Rows(budget["omittedFields"]).Cast<string>().SequenceEqual(new[] { "value" }), "name the omitted section");
    }

    private static void CheckDigestBlockingDecisions()
    {
        var dialog = new Dictionary<string, object>
        {
            { "interactionId", "dialog-7" }, { "page", 11 }, { "title", "Visitors from Xigoba Coalition" },
            { "question", "No guest beds. " + new string('é', 160) }, { "canCancel", false },
            { "options", new[] { new Dictionary<string, object>
                { { "id", "3" }, { "text", "Refuse visitors until I have guest beds" } } } }
        };
        var fields = new Dictionary<string, object>
        {
            { "paused", true }, { "blockedBy", new[] { "Dialog_NodeTree" } },
            { "blockingDetails", new[] { new Dictionary<string, object>
                { { "window", "Dialog_NodeTree" }, { "needsPlayer", false }, { "dialog", dialog } } } },
            { "advance", new Dictionary<string, object> { { "status", "interrupted" }, { "endReason", "error: observer failed" } } },
            { "movers", new string('x', 500) }, { "recentLetters", new string('x', 1500) }
        };
        var source = new Dictionary<string, object> { { "data", fields } };
        var priorities = (string[])mod.GetType("RiMCP.Read.DigestReadService", true).GetField("PriorityFields", Static).GetValue(null);

        string body = BudgetedReply(source, 2048, detailSection: "recentLetters", priorityFields: priorities);
        var reply = Json.Deserialize<Dictionary<string, object>>(body);
        var kept = Data(reply);
        Check(Encoding.UTF8.GetByteCount(body) <= 2048 && (bool)reply["truncated"], "apply the digest's UTF-8 byte cap");
        Check(kept.ContainsKey("blockingDetails") && kept.ContainsKey("advance"), "retain the full prompt and run failure ahead of recent letters");

        var advance = (Dictionary<string, object>)fields["advance"];
        advance["recentEvents"] = new string('x', 1450);
        body = BudgetedReply(source, 2048, detailSection: "recentLetters", priorityFields: priorities);
        reply = Json.Deserialize<Dictionary<string, object>>(body);
        Check(Data(reply).ContainsKey("blockingDetails") && !Data(reply).ContainsKey("advance"),
            "keep the decision when a long advance summary and the prompt cannot both fit");

        advance.Remove("recentEvents");
        dialog["question"] = new string('é', 1400);
        body = BudgetedReply(source, 2048, detailSection: "recentLetters", priorityFields: priorities);
        reply = Json.Deserialize<Dictionary<string, object>>(body);
        var budget = (Dictionary<string, object>)reply["budget"];
        Check(Encoding.UTF8.GetByteCount(body) <= 2048 && Data(reply).ContainsKey("blockedBy"), "keep the window name when the full prompt does not fit");
        Check(Data(reply).ContainsKey("advance") && Rows(budget["omittedFields"]).Contains("blockingDetails"), "report the omitted prompt explicitly");
    }

    private static void CheckReadRevisions()
    {
        string Read(string load, string query, string[] ids, string[] rows)
        {
            var data = new Dictionary<string, object> { { "pawns", rows } };
            var envelope = new Dictionary<string, object>
            {
                { "data", data }, { "truncated", false }, { "loadId", load }, { "mapId", "2" }
            };
            var uri = new Uri("http://localhost/v1/pawns?" + query);
            object request = Invoke("RiMCP.Read.ReadRequest", "FromUri", uri);
            return (string)Invoke("RiMCP.Read.ReadRevisions", "TrySerialize", request, envelope, "pawns", data, "pawns", ids);
        }

        var before = Json.Deserialize<Dictionary<string, object>>(Read("revision-a", "trackRevision=true&fields=name",
            new[] { "A", "B" }, new[] { "A's name", "B's name" }));
        string token = (string)before["revision"];
        Check(Rows(before["rowIds"]).Cast<string>().SequenceEqual(new[] { "A", "B" }), "a projection without ids still names its rows");
        var changed = Json.Deserialize<Dictionary<string, object>>(Read("revision-a", "since=" + token + "&fields=name",
            new[] { "C", "A" }, new[] { "C's name", "new name" }));
        var delta = (Dictionary<string, object>)changed["listDelta"];
        Check((bool)changed["delta"] && Rows(delta["removed"]).Cast<string>().SequenceEqual(new[] { "B" }), "report a removed row");
        Check(Rows(delta["upsert"]).Cast<Dictionary<string, object>>().Select(row => row["id"].ToString()).SequenceEqual(new[] { "C", "A" }), "upsert new and changed rows");
        Check(Rows(delta["order"]).Cast<string>().SequenceEqual(new[] { "C", "A" }), "report changed order");

        var wrongSelector = Json.Deserialize<Dictionary<string, object>>(Read("revision-a", "since=" + token + "&fields=id",
            new[] { "A" }, new[] { "A" }));
        Check((bool)wrongSelector["reset"] && !wrongSelector.ContainsKey("delta"), "a different selector starts a full snapshot");
        string capped = Read("revision-a", "since=" + token + "&fields=name&maxBytes=1024",
            new[] { "A" }, new[] { new string('x', 2000) });
        Check(capped == null, "an incomplete payload must not earn a revision");
        var otherLoad = Json.Deserialize<Dictionary<string, object>>(Read("revision-b", "since=" + token + "&fields=name",
            new[] { "A" }, new[] { "A's name" }));
        Check((bool)otherLoad["reset"] && !otherLoad.ContainsKey("delta"), "a revision from another load starts over");
    }

    private static string BudgetedReply(Dictionary<string, object> source, int maxBytes, string field = null,
        string detailSection = null, string[] priorityFields = null)
    {
        var uri = new Uri("http://localhost/v1/example?cursor=" + FirstCursor + "&maxBytes=" + maxBytes);
        object request = Invoke("RiMCP.Read.ReadRequest", "FromUri", uri);
        return (string)Invoke("RiMCP.Read.ReadReplyBudget", "Serialize", source, request, field, detailSection, priorityFields);
    }
}
