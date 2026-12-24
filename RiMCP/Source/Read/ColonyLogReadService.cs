using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Util;
using Verse;

namespace RiMCP.Read
{
    // Where a reader of the colony's log got to, in one loaded game. The game numbers social and
    // combat entries from one counter as it makes them.
    internal sealed class LogCursor
    {
        private const char Separator = ':';

        public readonly string LoadId;
        public readonly int EntryId;

        public LogCursor(string loadId, int entryId)
        {
            LoadId = loadId;
            EntryId = entryId;
        }

        public string Encode()
        {
            return LoadId + Separator + EntryId.ToString(CultureInfo.InvariantCulture);
        }

        public static LogCursor Decode(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }
            int split = text.LastIndexOf(Separator);
            int entryId;
            if (split <= 0 || !int.TryParse(text.Substring(split + 1), NumberStyles.None, CultureInfo.InvariantCulture, out entryId))
            {
                throw new BridgeException(HttpStatus.BadRequest, "Field 'since' must be the cursor from an earlier get_colony_log call.");
            }
            return new LogCursor(text.Substring(0, split).Trim(), entryId);
        }
    }

    internal static class LogRules
    {
        // PlayLog.Capacity: past it, the game drops the oldest social entries.
        private const int SocialCapacity = 150;

        // A full social log whose oldest entry is newer than the cursor may have dropped some between.
        public static bool MayHaveLost(int socialCount, int oldestSocialId, int cursorId)
        {
            return socialCount >= SocialCapacity && oldestSocialId > cursorId;
        }

        // Items in order until the limit or the byte budget; always one, so a reader moves on.
        public static List<T> Fill<T>(IEnumerable<T> source, int limit, int budget, Func<T, int> size)
        {
            List<T> taken = new List<T>();
            int used = 0;
            foreach (T item in source)
            {
                used += size(item);
                if (taken.Count >= limit || taken.Count > 0 && used > budget)
                {
                    break;
                }
                taken.Add(item);
            }
            return taken;
        }
    }

    internal sealed class LogLine
    {
        public readonly LogEntry Entry;
        // The fight a combat entry belongs to; null for a social entry.
        public readonly Battle Battle;

        public LogLine(LogEntry entry, Battle battle)
        {
            Entry = entry;
            Battle = battle;
        }
    }

    // The Log tab's social and combat entries, as the game words them: a pawn's own, and the whole
    // colony's as a feed. Changes nothing.
    internal static class ColonyLogReadService
    {
        private const string Social = "social";
        private const string Combat = "combat";
        private const int DefaultEntries = 30;
        private const int PawnEntries = 20;
        // Room in the reply for everything but the entries.
        private const int EnvelopeBytes = 1000;
        // A field's name and punctuation, or a row's comma.
        private const int FieldBytes = 12;
        // The part of that room battle names may take, so naming a fight never pushes out an entry.
        private const int NameBytes = 500;

        public static BridgeResponse GetColonyLog(BridgeRequest request, RouteMatch route)
        {
            ReadContext context = ReadContext.From(request);
            if (Current.ProgramState != ProgramState.Playing || Current.Game == null)
            {
                throw new BridgeException(HttpStatus.Conflict, "No game is loaded.");
            }
            LogCursor since = LogCursor.Decode(context.Request.Get("since"));
            bool reset = since != null && since.LoadId != GameContext.LoadId;
            int? after = since == null || reset ? (int?)null : since.EntryId;
            List<LogLine> fresh = AllLines().Where(line => !after.HasValue || line.Entry.LogID > after.Value).OrderBy(line => line.Entry.LogID).ToList();
            return ReadEnvelope.Ok(context, Page(context.Request, fresh, after, reset));
        }

        private static Dictionary<string, object> Page(ReadRequest request, List<LogLine> fresh, int? after, bool reset)
        {
            string kind = Kind(request.Get("kind"));
            bool all = request.OptionalBool("showAll") ?? false;
            List<LogLine> wanted = fresh.Where(line => (kind == null || KindOf(line) == kind) && Readable(line.Entry)).ToList();
            List<LogLine> shown = wanted.Where(line => all || line.Entry.ShowInCompactView()).ToList();
            int limit = request.OptionalInt("limit") ?? DefaultEntries;
            int budget = ReadReplyBudget.MaxBytes(request) - EnvelopeBytes;
            // A first read takes the latest entries; a later one carries on from where it was.
            IEnumerable<LogLine> source = after.HasValue ? shown : Enumerable.Reverse(shown);
            List<KeyValuePair<LogLine, Dictionary<string, object>>> page = LogRules.Fill(source.Select(Row), limit, budget, row => Bytes(row.Value) + FieldBytes)
                .OrderBy(row => row.Key.Entry.LogID).ToList();
            bool more = after.HasValue && page.Count < shown.Count;
            int covered = more ? page[page.Count - 1].Key.Entry.LogID : Math.Max(after ?? 0, fresh.Select(line => line.Entry.LogID).DefaultIfEmpty(0).Max());
            NameBattles(page, NameBytes);
            return Dto.Obj(
                Dto.Field("entries", page.Select(row => row.Value).ToArray()),
                Dto.Field("more", more),
                Dto.Field("minorHidden", wanted.Count == shown.Count ? null : (object)(wanted.Count - shown.Count)),
                Dto.Field("reset", reset ? (object)true : null),
                Dto.Field("incomplete", after.HasValue && Lost(after.Value) ? (object)true : null),
                Dto.Field("cursor", new LogCursor(GameContext.LoadId, covered).Encode()));
        }

        private static string Kind(string kind)
        {
            if (string.IsNullOrEmpty(kind) || kind == Social || kind == Combat)
            {
                return string.IsNullOrEmpty(kind) ? null : kind;
            }
            throw new BridgeException(HttpStatus.BadRequest, "Field 'kind' must be social or combat.");
        }

        private static bool Lost(int after)
        {
            List<LogEntry> social = Find.PlayLog.AllEntries;
            return social.Count > 0 && LogRules.MayHaveLost(social.Count, social.Min(entry => entry.LogID), after);
        }

        internal static int Bytes(object row)
        {
            return Encoding.UTF8.GetByteCount(Json.Serialize(row));
        }

        private static IEnumerable<LogLine> AllLines()
        {
            return Find.PlayLog.AllEntries.Select(entry => new LogLine(entry, null))
                .Concat(Find.BattleLog.Battles.SelectMany(battle => battle.Entries.Select(entry => new LogLine(entry, battle))));
        }

        private static string KindOf(LogLine line)
        {
            return line.Battle == null ? Social : Combat;
        }

        // The latest entries on one pawn's Log tab, newest first, told from its side.
        public static object ForPawn(Pawn pawn)
        {
            List<LogLine> lines = AllLines().Where(line => line.Entry.Concerns(pawn) && line.Entry.ShowInCompactView())
                .OrderByDescending(line => line.Entry.LogID).ToList();
            List<KeyValuePair<LogLine, Dictionary<string, object>>> rows = lines.Take(PawnEntries)
                .Select(line => new KeyValuePair<LogLine, Dictionary<string, object>>(line, Describe(line, pawn))).ToList();
            NameBattles(rows, int.MaxValue);
            return Dto.Obj(Dto.Field("entries", rows.Select(row => row.Value).ToArray()), Dto.Field("total", lines.Count));
        }

        // The feed has no pawn of its own, so each entry is told from the side of the first in it
        // the player can see.
        private static KeyValuePair<LogLine, Dictionary<string, object>> Row(LogLine line)
        {
            List<Pawn> pawns = Concerned(line.Entry);
            Dictionary<string, object> row = Describe(line, pawns.FirstOrDefault(pawn => !Hidden(pawn)));
            row["pawnIds"] = pawns.Where(pawn => !Hidden(pawn)).Select(ReadUtil.ThingId).ToArray();
            return new KeyValuePair<LogLine, Dictionary<string, object>>(line, row);
        }

        private static Dictionary<string, object> Describe(LogLine line, Pawn side)
        {
            return Dto.Obj(
                Dto.Field("tick", GenDate.TickAbsToGame(line.Entry.Tick)),
                Dto.Field("kind", KindOf(line)),
                Dto.Field("text", GameText.Clean(line.Entry.ToGameStringFromPOV(side))));
        }

        // Names each fight on its first entry, as the tab heads it. The game makes a name up from its
        // shared random numbers, which a read must leave as they were.
        private static void NameBattles(List<KeyValuePair<LogLine, Dictionary<string, object>>> rows, int spare)
        {
            HashSet<Battle> named = new HashSet<Battle>();
            Rand.PushState();
            try
            {
                foreach (KeyValuePair<LogLine, Dictionary<string, object>> row in rows.Where(row => row.Key.Battle != null && named.Add(row.Key.Battle)))
                {
                    spare = NameBattle(row, spare);
                }
            }
            finally
            {
                Rand.PopState();
            }
        }

        // Gives the bytes left for names; a name that does not fit is left out.
        private static int NameBattle(KeyValuePair<LogLine, Dictionary<string, object>> row, int spare)
        {
            string name = GameText.Clean(row.Key.Battle.GetName());
            int left = spare - Bytes(name) - FieldBytes;
            if (left < 0)
            {
                return spare;
            }
            row.Value["battle"] = name;
            return left;
        }

        private static List<Pawn> Concerned(LogEntry entry)
        {
            return entry.GetConcerns().OfType<Pawn>().Distinct().ToList();
        }

        // An entry only about pawns the player cannot see is on no tab the player could open.
        private static bool Readable(LogEntry entry)
        {
            List<Pawn> pawns = Concerned(entry);
            return pawns.Count == 0 || pawns.Any(pawn => !Hidden(pawn));
        }

        private static bool Hidden(Pawn pawn)
        {
            return pawn.Spawned && (pawn.Position.Fogged(pawn.Map) || pawn.IsHiddenFromPlayer());
        }
    }
}
