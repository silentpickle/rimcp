using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using RiMCP.Shared;
using RiMCP.Util;

namespace RiMCP.Read
{
    // Main-thread snapshots retain only content hashes and row order. The selector and load are
    // part of the token so a revision can be shared by clients asking for the same view.
    internal static class ReadRevisions
    {
        private const int Retained = 48;
        private static readonly Dictionary<string, Snapshot> snapshots = new Dictionary<string, Snapshot>();
        private static readonly Queue<string> retentionOrder = new Queue<string>();
        private static string load;

        public static string TrySerialize(ReadRequest request, Dictionary<string, object> envelope, string tool,
            Dictionary<string, object> data, string pageField, IEnumerable<string> rowIds)
        {
            string since = request.Get("since");
            if (request.OptionalBool("trackRevision") != true && since == null)
            {
                return null;
            }

            string loadId = envelope.TryGetValue("loadId", out object currentLoad) ? (string)currentLoad : null;
            ResetOnLoadChange(loadId);
            envelope.TryGetValue("mapId", out object map);
            string selector = SelectorKey(request);

            string[] ids = rowIds?.ToArray() ?? Array.Empty<string>();
            object[] rows = pageField == null ? Array.Empty<object>() : ((IEnumerable)data[pageField]).Cast<object>().ToArray();
            if (!RowsMatch(ids, rows))
            {
                if (since != null)
                {
                    envelope["reset"] = true;
                }
                return null;
            }
            var sections = data.Where(field => field.Key != pageField).ToDictionary(field => field.Key, field => field.Value);
            var reading = new Reading(envelope, since, pageField, ids, rows, sections);

            using (SHA256 sha = SHA256.Create())
            {
                string scope = Hash(sha, Json.Serialize(new[] { tool, loadId, map, selector }));
                Snapshot current = BuildSnapshot(sha, scope, reading);
                string revision = Revision(sha, current, envelope);
                var revised = new Dictionary<string, object>(envelope) { ["revision"] = revision };
                reading.Maximum = ReadReplyBudget.MaxBytes(request);
                return TryDelta(reading, current, revised, revision) ?? TryFull(reading, current, revised, revision);
            }
        }

        // Revisions belong to one loaded game: another load forgets them all.
        private static void ResetOnLoadChange(string loadId)
        {
            if (load == loadId)
            {
                return;
            }
            snapshots.Clear();
            retentionOrder.Clear();
            load = loadId;
        }

        // The request's own selector: every query key but since, trackRevision and maxBytes, by name in any case.
        private static string SelectorKey(ReadRequest request)
        {
            return Json.Serialize(request.Query
                .Where(pair => !string.Equals(pair.Key, "since", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(pair.Key, "trackRevision", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(pair.Key, ReplyLimits.Argument, StringComparison.OrdinalIgnoreCase))
                .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(pair => pair.Key.ToLowerInvariant(), pair => pair.Value));
        }

        // One distinct id for each row, or the page cannot be tracked.
        private static bool RowsMatch(string[] ids, object[] rows)
        {
            return ids.Length == rows.Length && ids.Distinct(StringComparer.Ordinal).Count() == ids.Length;
        }

        private static Snapshot BuildSnapshot(SHA256 sha, string scope, Reading reading)
        {
            return new Snapshot(scope, reading.Ids,
                reading.Sections.ToDictionary(field => field.Key, field => Hash(sha, Json.Serialize(field.Value))),
                reading.Ids.Zip(reading.Rows, (id, row) => new { id, digest = Hash(sha, Json.Serialize(row)) })
                    .ToDictionary(item => item.id, item => item.digest));
        }

        private static string Revision(SHA256 sha, Snapshot current, Dictionary<string, object> envelope)
        {
            envelope.TryGetValue("nextCursor", out object next);
            return Hash(sha, Json.Serialize(new object[]
            {
                current.Scope, current.Sections, current.Order, current.Rows, envelope["truncated"], next
            }));
        }

        // What changed since a revision this client was given for the same scope, or null when there is
        // none to compare with or the change does not fit maxBytes.
        private static string TryDelta(Reading reading, Snapshot current, Dictionary<string, object> revised, string revision)
        {
            if (reading.Since == null || !snapshots.TryGetValue(reading.Since, out Snapshot previous) || previous.Scope != current.Scope)
            {
                return null;
            }
            var delta = new Dictionary<string, object>(revised) { ["since"] = reading.Since, ["delta"] = true };
            delta["data"] = reading.Sections.Where(field => Changed(previous.Sections, field.Key, current.Sections[field.Key]))
                .ToDictionary(field => field.Key, field => field.Value);
            string[] removedFields = previous.Sections.Keys.Except(current.Sections.Keys).ToArray();
            if (removedFields.Length > 0)
            {
                delta["removedFields"] = removedFields;
            }
            if (reading.PageField != null)
            {
                AddListDelta(delta, reading, previous, current);
            }

            string change = Json.Serialize(delta);
            if (!ReadReplyBudget.Fits(change, reading.Maximum))
            {
                return null;
            }
            Remember(revision, current);
            return change;
        }

        // Rows added or changed, rows removed, and the new order when it moved; nothing when none did.
        private static void AddListDelta(Dictionary<string, object> delta, Reading reading, Snapshot previous, Snapshot current)
        {
            object[] upsert = reading.Ids.Zip(reading.Rows, (id, value) => new { id, value })
                .Where(row => Changed(previous.Rows, row.id, current.Rows[row.id]))
                .Select(row => (object)Dto.Obj(Dto.Field("id", row.id), Dto.Field("value", row.value))).ToArray();
            string[] removed = previous.Order.Where(id => !current.Rows.ContainsKey(id)).ToArray();
            bool reordered = !previous.Order.SequenceEqual(reading.Ids);
            if (upsert.Length == 0 && removed.Length == 0 && !reordered)
            {
                return;
            }
            delta["listDelta"] = Dto.Obj(Dto.Field("field", reading.PageField), Dto.Field("upsert", upsert),
                Dto.Field("removed", removed), Dto.Field("order", reordered ? reading.Ids : null));
        }

        // The whole page with its revision, marked reset when the client asked for changes since one.
        private static string TryFull(Reading reading, Snapshot current, Dictionary<string, object> revised, string revision)
        {
            if (reading.Since != null)
            {
                revised["reset"] = true;
                reading.Envelope["reset"] = true;
            }
            if (reading.PageField != null)
            {
                revised["rowIds"] = reading.Ids;
            }
            string full = Json.Serialize(revised);
            if (!ReadReplyBudget.Fits(full, reading.Maximum))
            {
                // A byte-capped reply may drop parts or rows. Do not make it a delta baseline.
                return null;
            }
            Remember(revision, current);
            return full;
        }

        private static bool Changed(Dictionary<string, string> previous, string key, string hash)
        {
            return !previous.TryGetValue(key, out string old) || old != hash;
        }

        private static void Remember(string revision, Snapshot snapshot)
        {
            if (snapshots.ContainsKey(revision))
            {
                return;
            }
            if (retentionOrder.Count == Retained)
            {
                snapshots.Remove(retentionOrder.Dequeue());
            }
            snapshots.Add(revision, snapshot);
            retentionOrder.Enqueue(revision);
        }

        private static string Hash(SHA256 sha, string content)
        {
            byte[] digest = sha.ComputeHash(Encoding.UTF8.GetBytes(content));
            return BitConverter.ToString(digest, 0, 16).Replace("-", "").ToLowerInvariant();
        }

        // One read being revised: its envelope, the since it asked about, and the page's rows and other sections.
        private sealed class Reading
        {
            public readonly Dictionary<string, object> Envelope;
            public readonly string Since;
            public readonly string PageField;
            public readonly string[] Ids;
            public readonly object[] Rows;
            public readonly Dictionary<string, object> Sections;
            public int Maximum;

            public Reading(Dictionary<string, object> envelope, string since, string pageField, string[] ids, object[] rows,
                Dictionary<string, object> sections)
            {
                Envelope = envelope;
                Since = since;
                PageField = pageField;
                Ids = ids;
                Rows = rows;
                Sections = sections;
            }
        }

        private sealed class Snapshot
        {
            public readonly string Scope;
            public readonly string[] Order;
            public readonly Dictionary<string, string> Sections;
            public readonly Dictionary<string, string> Rows;

            public Snapshot(string scope, string[] order, Dictionary<string, string> sections, Dictionary<string, string> rows)
            {
                Scope = scope;
                Order = order;
                Sections = sections;
                Rows = rows;
            }
        }
    }
}
