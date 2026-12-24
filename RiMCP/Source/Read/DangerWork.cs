using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;

namespace RiMCP.Read
{
    internal sealed class WorkFailure
    {
        public string Failure;
        public string WorkType;
        public Pawn Pawn;
        public string Victim;
        public Pawn Best;
        public int Count = 1;
    }

    // A work failure the game reported lately (a botched construction, food poisoning from an
    // incompetent cook, a failed taming) by someone other than the best-skilled capable pawn: the
    // work should go to the best-skilled pawn who can do it.
    internal sealed class WorkFailureProbe : DangerProbe
    {
        // Failures within the last day count.
        public const int RecentTicks = GenDate.TicksPerDay;

        private sealed class Source
        {
            public string Failure;
            public string WorkType;
            public Func<Map, List<Pawn>, IEnumerable<WorkFailure>> Collect;
        }

        private static readonly Source[] Sources =
        {
            new Source { Failure = "constructionFailed", WorkType = "Construction", Collect = FailureLog.Constructions },
            new Source { Failure = "foodPoisoning", WorkType = "Cooking", Collect = FailureLog.Poisonings },
            new Source { Failure = "tameFailed", WorkType = "Handling", Collect = FailureLog.Tamings }
        };

        public readonly List<WorkFailure> Found = new List<WorkFailure>();

        // The failure is a mismatch when someone better could do the work: the failing pawn, or
        // when the game does not name them (a poisoned meal), anyone doing it, is not the best.
        public static bool Mismatch(string failer, string best, IEnumerable<string> doers)
        {
            if (best == null)
            {
                return false;
            }
            return failer != null ? failer != best : doers.Any(doer => doer != best);
        }

        public override void Read(Map map, IList<Pawn> core, FoodSummary food)
        {
            if (!map.IsPlayerHome || Find.TickManager == null)
            {
                return;
            }
            List<Pawn> colonists = map.mapPawns.FreeColonistsSpawned.ToList();
            foreach (Source source in Sources)
            {
                WorkTypeDef work = DefDatabase<WorkTypeDef>.GetNamedSilentFail(source.WorkType);
                if (work != null)
                {
                    Note(work, source.Collect(map, colonists).ToList(), colonists);
                }
            }
        }

        private void Note(WorkTypeDef work, List<WorkFailure> failures, List<Pawn> colonists)
        {
            Pawn best = failures.Count == 0 ? null : WorkSkill.BestCapable(colonists, work);
            string[] doers = colonists.Where(pawn => ColonyDangers.WorkActive(pawn, work)).Select(ReadUtil.PawnName).ToArray();
            foreach (WorkFailure failure in failures.Where(failure => Mismatch(ReadUtil.PawnName(failure.Pawn), ReadUtil.PawnName(best), doers)))
            {
                failure.WorkType = work.defName;
                failure.Best = best;
                Merge(failure);
            }
        }

        private void Merge(WorkFailure failure)
        {
            WorkFailure same = Found.FirstOrDefault(found => found.Failure == failure.Failure && found.Pawn == failure.Pawn && found.Victim == failure.Victim);
            if (same != null)
            {
                same.Count++;
                return;
            }
            Found.Add(failure);
        }

        public static string WorkTypeOf(string failure)
        {
            return Sources.FirstOrDefault(source => source.Failure == failure)?.WorkType;
        }

        public override void AddRows(List<Dictionary<string, object>> rows)
        {
            if (Found.Count == 0)
            {
                return;
            }
            rows.Add(DangerSnapshot.Row("work", "workMismatch", DangerLevel.Minor,
                "Work failed lately in the hands of someone other than the best-skilled capable pawn: give cooking, construction and handling to the best-skilled pawn who can do them.",
                Found.Sum(failure => failure.Count), "list_work?include=suggestions", Found.Take(MaxExamples).Select(Example)));
        }

        private static object Example(WorkFailure failure)
        {
            return Dto.Obj(
                Dto.Field("failure", failure.Failure),
                Dto.Field("workType", failure.WorkType ?? WorkTypeOf(failure.Failure)),
                Dto.Field("pawnId", failure.Pawn == null ? null : ReadUtil.ThingId(failure.Pawn)),
                Dto.Field("pawn", ReadUtil.PawnName(failure.Pawn)),
                Dto.Field("victim", failure.Victim),
                Dto.Field("times", failure.Count > 1 ? (object)failure.Count : null),
                Dto.Field("bestSkilledId", failure.Best == null ? null : ReadUtil.ThingId(failure.Best)),
                Dto.Field("bestSkilled", ReadUtil.PawnName(failure.Best)));
        }
    }

    // Reading the game's own reports of failures. Messages are matched against the active
    // language's text for their key, so this works in any language the game is played in.
    internal static class FailureLog
    {
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly FieldInfo InteractionDef = typeof(PlayLogEntry_Interaction).GetField("intDef", Fields);
        private static readonly FieldInfo Initiator = typeof(PlayLogEntry_Interaction).GetField("initiator", Fields);
        private static readonly FieldInfo Sentences = typeof(PlayLogEntry_Interaction).GetField("extraSentencePacks", Fields);

        // Frame.FailConstruction: "MessageConstructionFailed", naming the worker.
        public static IEnumerable<WorkFailure> Constructions(Map map, List<Pawn> colonists)
        {
            return RecentMessages("MessageConstructionFailed")
                .Select(text => new WorkFailure { Failure = "constructionFailed", Pawn = NamedColonist(text, colonists) })
                .Where(failure => failure.Pawn != null);
        }

        // FoodUtility.AddFoodPoisoningHediff: "MessageFoodPoisoning", naming the eater and the
        // cause; only an incompetent cook is a cooking failure. The cook is not named.
        public static IEnumerable<WorkFailure> Poisonings(Map map, List<Pawn> colonists)
        {
            string cause = FoodPoisonCause.IncompetentCook.ToStringHuman();
            return RecentMessages("MessageFoodPoisoning")
                .Where(text => text.IndexOf(cause, StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(text => new WorkFailure { Failure = "foodPoisoning", Victim = ReadUtil.PawnName(NamedColonist(text, colonists)) });
        }

        // InteractionWorker_RecruitAttempt: a failed taming sends no message, but its play log
        // entry is a TameAttempt with the rejected sentence.
        public static IEnumerable<WorkFailure> Tamings(Map map, List<Pawn> colonists)
        {
            if (InteractionDef == null || Initiator == null || Sentences == null || Find.PlayLog == null)
            {
                return Enumerable.Empty<WorkFailure>();
            }
            int since = Find.TickManager.TicksAbs - WorkFailureProbe.RecentTicks;
            return Find.PlayLog.AllEntries.OfType<PlayLogEntry_Interaction>()
                .Where(entry => entry.Tick >= since && TameFailed(entry))
                .Select(entry => Initiator.GetValue(entry) as Pawn)
                .Where(colonists.Contains)
                .Select(pawn => new WorkFailure { Failure = "tameFailed", Pawn = pawn });
        }

        private static bool TameFailed(PlayLogEntry_Interaction entry)
        {
            var sentences = Sentences.GetValue(entry) as List<RulePackDef>;
            return InteractionDef.GetValue(entry) == InteractionDefOf.TameAttempt && sentences != null && sentences.Contains(RulePackDefOf.Sentence_RecruitAttemptRejected);
        }

        private static IEnumerable<string> RecentMessages(string key)
        {
            TaggedString template;
            if (Find.Archive == null || LanguageDatabase.activeLanguage == null || !LanguageDatabase.activeLanguage.TryGetTextFromKey(key, out template))
            {
                return Enumerable.Empty<string>();
            }
            int since = Find.TickManager.TicksGame - WorkFailureProbe.RecentTicks;
            return Find.Archive.ArchivablesListForReading.OfType<Message>()
                .Where(message => ((IArchivable)message).CreatedTicksGame >= since && message.text != null)
                .Select(message => message.text.StripTags())
                .Where(text => MessageTemplates.Matches(text, template.RawText));
        }

        private static Pawn NamedColonist(string text, List<Pawn> colonists)
        {
            string name = MessageTemplates.NamedIn(text, colonists.Select(pawn => pawn.LabelShort));
            return name == null ? null : colonists.FirstOrDefault(pawn => pawn.LabelShort == name);
        }
    }

    internal static class MessageTemplates
    {
        // The text has every literal part of the template, in order. Placeholders are {...}.
        public static bool Matches(string text, string template)
        {
            string[] parts = System.Text.RegularExpressions.Regex.Split(template, @"\{[^}]*\}")
                .Where(part => part.Trim().Length > 0).ToArray();
            if (parts.Length == 0)
            {
                return false;
            }
            int at = 0;
            foreach (string part in parts)
            {
                int found = text.IndexOf(part, at, StringComparison.Ordinal);
                if (found < 0)
                {
                    return false;
                }
                at = found + part.Length;
            }
            return true;
        }

        // The longest of the names the text contains, or null.
        public static string NamedIn(string text, IEnumerable<string> names)
        {
            return names.Where(name => !string.IsNullOrEmpty(name) && text.IndexOf(name, StringComparison.Ordinal) >= 0)
                .OrderByDescending(name => name.Length).FirstOrDefault();
        }
    }

    // A bill whose skill range leaves out every colonist who has its work on, so nobody will do
    // it although the work is covered. When nobody has the work on, the bill's noWorker blocker
    // says so instead.
    internal sealed class BillSkillProbe : DangerProbe
    {
        internal sealed class SkillFloorBill
        {
            public Bill Bill;
            public string Label;
            public string WorkType;
            public string Skill;
            public IntRange Range;
            public List<Pawn> Workers = new List<Pawn>();
            public List<int> Levels = new List<int>();
        }

        public readonly List<SkillFloorBill> Found = new List<SkillFloorBill>();

        public static bool ExcludesAll(IntRange range, IList<int> levels)
        {
            return levels.Count > 0 && levels.All(level => level < range.min || level > range.max);
        }

        public override void Read(Map map, IList<Pawn> core, FoodSummary food)
        {
            if (!map.IsPlayerHome)
            {
                return;
            }
            List<Pawn> colonists = map.mapPawns.FreeColonistsSpawned.ToList();
            bool AnyMech(WorkTypeDef work) => map.mapPawns.SpawnedColonyMechs.Any(mech => ColonyDangers.WorkActive(mech, work));
            foreach (ProductionReadService.BillRecord record in ProductionReadService.BillRecords(map))
            {
                SkillFloorBill found = Check(record, colonists, AnyMech);
                if (found != null)
                {
                    Found.Add(found);
                }
            }
        }

        private static SkillFloorBill Check(ProductionReadService.BillRecord record, List<Pawn> colonists, Func<WorkTypeDef, bool> anyMech)
        {
            Bill bill = record.Bill;
            SkillDef skill = bill.recipe?.workSkill;
            int? count;
            // The game ignores the skill range of a bill given to one pawn.
            if (skill == null || bill.PawnRestriction != null || record.Workbench == null || BillStatus.StateOf(bill, out count) != "active")
            {
                return null;
            }
            WorkTypeDef work = BillStatus.WorkTypeFor(record.Workbench);
            if (work == null || anyMech(work))
            {
                return null;
            }
            List<Pawn> workers = colonists.Where(pawn => pawn.skills != null && ColonyDangers.WorkActive(pawn, work)).ToList();
            List<int> levels = workers.Select(pawn => pawn.skills.GetSkill(skill).Level).ToList();
            if (!ExcludesAll(bill.allowedSkillRange, levels))
            {
                return null;
            }
            return new SkillFloorBill { Bill = bill, Label = bill.LabelCap, WorkType = work.defName, Skill = skill.defName, Range = bill.allowedSkillRange, Workers = workers, Levels = levels };
        }

        public override void AddRows(List<Dictionary<string, object>> rows)
        {
            if (Found.Count == 0)
            {
                return;
            }
            rows.Add(DangerSnapshot.Row("production", "billSkillFloor", DangerLevel.Minor,
                "Bills allow a skill range that leaves out everyone who has their work on, so nobody will do them: widen the range with set_bill.",
                Found.Count, "list_production", Found.Take(MaxExamples).Select(Example)));
        }

        private static object Example(SkillFloorBill found)
        {
            return Dto.Obj(
                Dto.Field("billId", found.Bill == null ? null : found.Bill.GetUniqueLoadID()),
                Dto.Field("label", found.Label),
                Dto.Field("workType", found.WorkType),
                Dto.Field("skill", found.Skill),
                Dto.Field("skillRange", Dto.Obj(Dto.Field("min", found.Range.min), Dto.Field("max", found.Range.max))),
                Dto.Field("workers", found.Workers.Select((pawn, index) => Dto.Obj(
                    Dto.Field("name", ReadUtil.PawnName(pawn)), Dto.Field("level", found.Levels[index]))).ToArray()));
        }
    }

    // A colony with a research bench and something to study, and no project chosen: the game's own
    // Need research project alert.
    internal sealed class ResearchProbe : DangerProbe
    {
        public bool NoProject;

        public override void Read(Map map, IList<Pawn> core, FoodSummary food)
        {
            NoProject = map.IsPlayerHome && new Alert_NeedResearchProject().GetReport().active;
        }

        public override void AddRows(List<Dictionary<string, object>> rows)
        {
            if (!NoProject)
            {
                return;
            }
            rows.Add(DangerSnapshot.Row("work", "noResearchProject", DangerLevel.Minor,
                "No research project is chosen, so researchers have nothing to do: choose one with set_research_project.",
                1, "get_research?availableOnly=true", null));
        }
    }
}
