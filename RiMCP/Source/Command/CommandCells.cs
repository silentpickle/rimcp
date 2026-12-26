using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;
using RiMCP.Bridge;
using RiMCP.Read;
using Verse;

namespace RiMCP.Command
{
    // A rectangle of cells: (x, z) is the south-west corner, extending east and north.
    [DataContract]
    internal sealed class CellRectBody
    {
        [DataMember(Name = "x")]
        public int? X { get; set; }

        [DataMember(Name = "z")]
        public int? Z { get; set; }

        [DataMember(Name = "width")]
        public int? Width { get; set; }

        [DataMember(Name = "height")]
        public int? Height { get; set; }
    }

    internal static class CommandCells
    {
        public const int MaxSide = 60;
        public const int MaxCells = 3600;

        // Cells of the rectangles, without duplicates, in the order given. Cells outside the map
        // are counted rather than returned.
        public static List<IntVec3> FromRects(CellRectBody[] rects, Map map, string field, out int outside)
        {
            List<IntVec3> cells = new List<IntVec3>();
            HashSet<IntVec3> seen = new HashSet<IntVec3>();
            outside = 0;
            if (rects == null)
            {
                return cells;
            }
            for (int i = 0; i < rects.Length; i++)
            {
                CellRect rect = Checked(rects[i], "Field '" + field + "[" + i + "]'");
                if (cells.Count + outside + rect.Area > MaxCells)
                {
                    throw new CommandException(HttpStatus.BadRequest, "The rectangles cover more than " + MaxCells + " cells; split the change into smaller calls.");
                }
                List<IntVec3> inside = Columns(rect).Where(cell => cell.InBounds(map)).ToList();
                outside += rect.Area - inside.Count;
                cells.AddRange(inside.Where(seen.Add));
            }
            return cells;
        }

        private static CellRect Checked(CellRectBody rect, string name)
        {
            if (rect == null || !rect.X.HasValue || !rect.Z.HasValue)
            {
                throw new CommandException(HttpStatus.BadRequest, name + " needs x and z.");
            }
            int width = rect.Width ?? 1;
            int height = rect.Height ?? 1;
            if (width < 1 || height < 1 || width > MaxSide || height > MaxSide)
            {
                throw new CommandException(HttpStatus.BadRequest, name + " width and height must be 1 to " + MaxSide + ".");
            }
            return new CellRect(rect.X.Value, rect.Z.Value, width, height);
        }

        // Column by column, where CellRect's own Cells go row by row.
        private static IEnumerable<IntVec3> Columns(CellRect rect)
        {
            return Enumerable.Range(rect.minX, rect.Width).SelectMany(x => Enumerable.Range(rect.minZ, rect.Height).Select(z => new IntVec3(x, 0, z)));
        }

    }

    // Outcomes for a batch of cells. Every rejected cell is listed with its reason, up to a cap;
    // the counts always cover all of them.
    internal sealed class CellOutcomes
    {
        private const int MaxListed = 200;
        // How many distinct refusal reasons a reply and the agent log keep.
        private const int MaxReasons = 3;
        // How many cells Refusals gives for each reason.
        private const int MaxCellsPerReason = 10;
        private readonly List<object> rejected = new List<object>();
        private readonly List<string> reasons = new List<string>();
        private readonly Dictionary<string, List<IntVec3>> byReason = new Dictionary<string, List<IntVec3>>();
        private int rejectedCount;
        public int Applied;
        public int AlreadySatisfied;
        public int Outside;

        public int RejectedCount
        {
            get { return rejectedCount; }
        }

        // The first few distinct reasons, for the agent log.
        public string Reasons
        {
            get { return string.Join("; ", reasons.ToArray()); }
        }

        // Keeps the first few distinct reasons; later or repeated ones are only counted.
        public static void NoteReason(List<string> reasons, string reason)
        {
            if (reason != null && reasons.Count < MaxReasons && !reasons.Contains(reason))
            {
                reasons.Add(reason);
            }
        }

        public void Reject(IntVec3 cell, string reason)
        {
            rejectedCount++;
            NoteReason(reasons, reason);
            List<IntVec3> same;
            if (!byReason.TryGetValue(reason, out same))
            {
                byReason[reason] = same = new List<IntVec3>();
            }
            same.Add(cell);
            if (rejected.Count < MaxListed)
            {
                rejected.Add(Dto.Obj(Dto.Field("x", cell.x), Dto.Field("z", cell.z), Dto.Field("reason", reason)));
            }
        }

        // The rejected cells by reason, the commonest first, with the first few cells of each; null when there are none.
        public object[] Refusals()
        {
            return byReason.Count == 0 ? null : byReason.OrderByDescending(each => each.Value.Count).Select(each => (object)Dto.Obj(
                Dto.Field("reason", each.Key),
                Dto.Field("count", each.Value.Count),
                Dto.Field("cells", each.Value.Take(MaxCellsPerReason).Select(cell => Dto.Obj(Dto.Field("x", cell.x), Dto.Field("z", cell.z))).ToArray()))).ToArray();
        }

        public object ToDto()
        {
            return Dto.Obj(
                Dto.Field("applied", Applied),
                Dto.Field("alreadySatisfied", AlreadySatisfied),
                Dto.Field("rejectedCount", rejectedCount),
                Dto.Field("rejected", rejected.ToArray()),
                Dto.Field("rejectedListTruncated", rejectedCount > rejected.Count ? (object)true : null),
                Dto.Field("outsideMap", Outside > 0 ? (object)Outside : null));
        }
    }

    // The identity of a command for retries: the tool, the caller's requestId, the map, and the
    // arguments as submitted. Defaults the game would pick from the colony's current state,
    // such as a building's material, stay out of it, so an identical retry still matches after the
    // colony changes.
    internal sealed class RequestKey
    {
        public readonly string Tool;
        public readonly string RequestId;
        public readonly string Fingerprint;

        private RequestKey(string tool, string requestId, string fingerprint)
        {
            Tool = tool;
            RequestId = requestId;
            Fingerprint = fingerprint;
        }

        // Null without a requestId: such a call has no receipt.
        public static RequestKey For(string tool, string requestId, Map map, params object[] arguments)
        {
            if (requestId == null)
            {
                return null;
            }
            string mapId = map == null ? "-" : map.uniqueID.ToString(CultureInfo.InvariantCulture);
            return new RequestKey(tool, requestId, "map " + mapId + "|" + string.Join("|", arguments.Select(Normalize).ToArray()));
        }

        private static string Normalize(object argument)
        {
            CellRectBody[] rects = argument as CellRectBody[];
            if (rects != null)
            {
                return string.Join(";", rects.Select(rect => rect == null ? "null" : rect.X + "," + rect.Z + "," + (rect.Width ?? 1) + "," + (rect.Height ?? 1)).ToArray());
            }
            if (argument is bool)
            {
                return (bool)argument ? "true" : "false";
            }
            return argument == null ? "" : Convert.ToString(argument, CultureInfo.InvariantCulture).Trim();
        }
    }

    // What a command did: whether it changed the game, and the result it answers with.
    internal sealed class CommandResult
    {
        public readonly bool Changed;
        public readonly object Data;

        public CommandResult(bool changed, object data)
        {
            Changed = changed;
            Data = data;
        }
    }

    // Results of recent commands that took a requestId, in the loaded game, so a retry returns the
    // original result even after the game has moved on, and a requestId reused for a different call
    // is refused. Main thread only.
    internal static class CommandReceipts
    {
        public const int MaxReceipts = 64;
        private static readonly List<Receipt> receipts = new List<Receipt>();

        // Runs a command once per key. Whatever it answers is kept, alreadySatisfied and rejected
        // outcomes too, and a retry gets that answer back, marked unchanged, without the command
        // running again: so a retry never redoes or undoes what a player did in between. A command
        // that fails with an error changed nothing and keeps nothing. Without a key it just runs.
        public static BridgeResponse Once(CommandContext context, RequestKey key, Func<CommandResult> run)
        {
            object kept = Find(key);
            if (kept != null)
            {
                AgentLog.Replayed();
                return CommandEnvelope.Ok(context, false, kept);
            }
            CommandResult result = run();
            Record(key, result.Data);
            return CommandEnvelope.Ok(context, result.Changed, result.Data);
        }

        // For a command that turned out refused after its first reply: it changed nothing and keeps nothing.
        public static void Forget(RequestKey key)
        {
            receipts.RemoveAll(receipt => ReferenceEquals(receipt.Key, key));
        }

        public static void ForgetOtherGames()
        {
            receipts.RemoveAll(receipt => !ReferenceEquals(receipt.Game, Current.Game));
        }

        private static object Find(RequestKey key)
        {
            if (key == null)
            {
                return null;
            }
            receipts.RemoveAll(receipt => !ReferenceEquals(receipt.Game, Current.Game));
            Receipt found = receipts.LastOrDefault(receipt => receipt.Key.Tool == key.Tool && receipt.Key.RequestId == key.RequestId);
            if (found != null && found.Key.Fingerprint != key.Fingerprint)
            {
                throw new CommandException(HttpStatus.Conflict, "requestId '" + key.RequestId + "' was already used for a different " + key.Tool + " call.");
            }
            return found == null ? null : found.Data;
        }

        private static void Record(RequestKey key, object data)
        {
            if (key == null)
            {
                return;
            }
            receipts.Add(new Receipt { Game = Current.Game, Key = key, Data = data });
            if (receipts.Count > MaxReceipts)
            {
                receipts.RemoveAt(0);
            }
        }

        private sealed class Receipt
        {
            public object Game;
            public RequestKey Key;
            public object Data;
        }
    }
}
