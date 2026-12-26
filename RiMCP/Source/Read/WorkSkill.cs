using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RiMCP.Read
{
    // Who is best at a kind of work: the highest average level in its relevant skills, then the
    // most passion, then the lowest id so the answer is stable.
    internal static class WorkSkill
    {
        // A capable pawn this many levels better than everyone doing the work now is worth
        // suggesting. RimMCP's choice, not a game number: four levels is a clear step in work
        // speed and quality, and smaller gaps change with a few days of practice.
        public const float BetterBy = 4f;
        private const int LastCoveringPriority = 2;

        public static float Level(Pawn pawn, WorkTypeDef work)
        {
            if (pawn.skills == null || work.relevantSkills.Count == 0)
            {
                return 0f;
            }
            return (float)work.relevantSkills.Average(skill => pawn.skills.GetSkill(skill).Level);
        }

        private static int Passion(Pawn pawn, WorkTypeDef work)
        {
            return pawn.skills == null ? 0 : work.relevantSkills.Sum(skill => (int)pawn.skills.GetSkill(skill).passion);
        }

        public static Pawn BestCapable(IEnumerable<Pawn> pawns, WorkTypeDef work)
        {
            return pawns.Where(pawn => pawn.skills != null && !pawn.WorkTypeIsDisabled(work))
                .OrderByDescending(pawn => Level(pawn, work))
                .ThenByDescending(pawn => Passion(pawn, work))
                .ThenBy(pawn => pawn.thingIDNumber)
                .FirstOrDefault();
        }

        // Whether someone with the work at this priority does it soon enough to count. While manual
        // priorities are off, the game gives every active work the same number.
        public static bool Covers(int priority, bool manual)
        {
            return priority > 0 && (!manual || priority <= LastCoveringPriority);
        }

        // Why to give the work to the best capable pawn, or null: nobody covers it, or the best
        // is well above everyone who does.
        public static string SuggestionReason(bool bestCovers, int covering, float bestCoveringLevel, float bestLevel)
        {
            if (bestCovers)
            {
                return null;
            }
            if (covering == 0)
            {
                return "uncovered";
            }
            return bestLevel - bestCoveringLevel >= BetterBy ? "betterSkilled" : null;
        }
    }
}
