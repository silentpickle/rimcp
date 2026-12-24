using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Util;
using Verse;

namespace RiMCP.Read
{
    // What the Study notes tab has written down so far about an entity, the monolith or a strange corpse.
    internal static class StudyNotes
    {
        // Null for a thing without the tab.
        public static object Describe(Thing thing)
        {
            IEnumerable<ChoiceLetter> letters = Letters(thing);
            return letters == null ? null : letters.Select(letter => Dto.Obj(
                Dto.Field("title", GameText.Clean(letter.Label.Resolve())),
                Dto.Field("text", GameText.Clean(letter.Text.Resolve())))).ToArray();
        }

        private static IEnumerable<ChoiceLetter> Letters(Thing thing)
        {
            if (thing is Building_VoidMonolith)
            {
                return Find.Anomaly.QuestlineEnded ? null : Find.Anomaly.MonolithLetters;
            }
            UnnaturalCorpse corpse = thing as UnnaturalCorpse;
            return corpse != null ? corpse.Tracker?.Letters : thing.TryGetComp<CompStudyUnlocks>()?.Letters;
        }
    }
}
