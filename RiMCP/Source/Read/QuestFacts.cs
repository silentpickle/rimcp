using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RiMCP.Read
{
    // What a quest tells the player about itself and its time.
    internal static class QuestFacts
    {
        // How the game ends a length of time in a quest's text.
        private const string PhraseStart = ">";
        private const string PhraseEnd = "</color>";

        // A quest the Quests tab leaves out has no name on any screen, only a developer's, which can give away more
        // than the player knows.
        public static Dictionary<string, object> Row(Quest quest)
        {
            bool hidden = quest.hidden || quest.hiddenInUI;
            return Dto.Obj(
                Dto.Field("id", quest.id),
                Dto.Field("name", hidden ? null : quest.name),
                Dto.Field("hidden", hidden ? (object)true : null));
        }

        public static IEnumerable<T> Running<T>(Quest quest) where T : QuestPartActivable
        {
            return quest.PartsListForReading.OfType<T>().Where(part => part.State == QuestPartState.Enabled);
        }

        // The countdowns under a quest under way, in the Quests tab's order, or null for none.
        public static object[] Timers(Quest quest)
        {
            if (quest.State != QuestState.Ongoing)
            {
                return null;
            }
            object[] rows = Running<QuestPartActivable>(quest).OrderBy(part => part.EnableTick)
                .Select(TimerRow).Where(row => row != null).ToArray();
            return rows.Length == 0 ? null : rows;
        }

        private static object TimerRow(QuestPartActivable part)
        {
            string text = part.ExpiryInfoPart;
            if (text.NullOrEmpty())
            {
                return null;
            }
            QuestPart_Delay delay = part as QuestPart_Delay;
            return Dto.Obj(
                Dto.Field("text", text.StripTags()),
                Dto.Field("ticks", delay == null ? null : Left(delay.TicksLeft)),
                Dto.Field("urgent", delay != null && delay.isBad ? (object)true : null));
        }

        // A countdown can stand at nothing while it waits for a home map; that is not "now".
        public static int? Left(int? ticks)
        {
            return ticks > 0 ? ticks : null;
        }

        // Whether the quest's description or one of its letters names this length of time. The game colors each one it
        // writes, so the whole phrase is found: "3 days" is not in "13 days".
        public static bool Names(Quest quest, int ticks)
        {
            string phrase = PhraseStart + ticks.ToStringTicksToPeriod(allowYears: false) + PhraseEnd;
            return Has(quest.description, phrase)
                || quest.PartsListForReading.OfType<QuestPart_Letter>().Select(part => part.letter).OfType<ChoiceLetter>().Any(letter => Has(letter.Text, phrase));
        }

        private static bool Has(TaggedString text, string phrase)
        {
            return text.RawText != null && text.RawText.IndexOf(phrase, StringComparison.Ordinal) >= 0;
        }
    }
}
