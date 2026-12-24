using System;
using System.Collections.Generic;
using System.Linq;
using RiMCP.Util;

namespace RiMCP.Read
{
    // How much of each section one get_events reply shows.
    internal struct EventShare
    {
        // Culprits listed for each alert, or EventBudget.NoAlerts.
        public int Culprits;
        public int Letters;
        public int History;
    }

    // Shortens the sections of a get_events reply until it fits, so none of them is dropped whole.
    // Why: docs/DESIGN.md#what-get_events-leaves-out
    internal static class EventBudget
    {
        public const int MaxCulprits = 10;
        public const int NoAlerts = -1;
        private const int FewCulprits = 3;
        // Room for the envelope around the data.
        private const int EnvelopeBytes = 512;
        // History entries kept while letters are cut, so a reader always moves on in both.
        private const int HistoryFloor = 5;
        private static readonly int[] CulpritLevels = { MaxCulprits, FewCulprits, 0, NoAlerts };

        public static EventShare Fit(int letters, int history, Func<EventShare, bool> fits)
        {
            EventShare everything = Share(MaxCulprits, letters, history);
            if (fits(everything))
            {
                return everything;
            }
            int floor = Math.Min(HistoryFloor, history);
            int culprits = Culprits(Math.Min(1, letters), floor, fits);
            int shownLetters = Most(letters, count => fits(Share(culprits, count, floor)));
            return Share(culprits, shownLetters, Most(history, count => fits(Share(culprits, shownLetters, count))));
        }

        public static bool Fits(object data, int maxBytes)
        {
            return ReadReplyBudget.Fits(Json.Serialize(data), maxBytes - EnvelopeBytes);
        }

        // Letters after the one an earlier page ended with, in the order the game numbered them.
        public static List<T> After<T>(IEnumerable<T> letters, Func<T, int> id, int? after)
        {
            return letters.Where(letter => after == null || id(letter) > after.Value).OrderBy(id).ToList();
        }

        // The most culprits that leave room for a letter and some History. When no letter fits even
        // so, the most that leave room for History.
        private static int Culprits(int letters, int history, Func<EventShare, bool> fits)
        {
            foreach (int room in new[] { letters, 0 })
            {
                foreach (int level in CulpritLevels.Where(level => fits(Share(level, room, history))))
                {
                    return level;
                }
            }
            return NoAlerts;
        }

        private static EventShare Share(int culprits, int letters, int history)
        {
            return new EventShare { Culprits = culprits, Letters = letters, History = history };
        }

        // The largest count up to all that fits, or 0. Replies only grow with the count.
        private static int Most(int all, Func<int, bool> fits)
        {
            int low = 0;
            int high = all;
            while (low < high)
            {
                int middle = high - (high - low) / 2;
                if (fits(middle))
                {
                    low = middle;
                    continue;
                }
                high = middle - 1;
            }
            return low;
        }
    }
}
