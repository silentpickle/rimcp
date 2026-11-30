using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RiMCP.Command
{
    // What a starting colonist must be: minimum skills (optionally with a passion), traits wanted
    // or excluded, work types it must be able to do, and an age range. Unmet lists every criterion a
    // pawn fails, so a reroll search can say what is still missing.
    internal sealed class PawnCriteria
    {
        public List<SkillNeed> Skills = new List<SkillNeed>();
        public List<TraitDef> Traits = new List<TraitDef>();
        public List<TraitDef> ExcludeTraits = new List<TraitDef>();
        public List<WorkTypeDef> CanDo = new List<WorkTypeDef>();
        public List<XenotypeDef> Xenotypes = new List<XenotypeDef>();
        public int? MinAge;
        public int? MaxAge;

        public sealed class SkillNeed
        {
            public SkillDef Skill;
            public int Min;
            public Passion Passion;
        }

        public bool Empty
        {
            get { return Skills.Count == 0 && Traits.Count == 0 && ExcludeTraits.Count == 0 && CanDo.Count == 0 && Xenotypes.Count == 0 && !MinAge.HasValue && !MaxAge.HasValue; }
        }

        public List<string> Unmet(Pawn pawn)
        {
            List<string> unmet = new List<string>();
            foreach (Action<Pawn, List<string>> check in new Action<Pawn, List<string>>[] { AddUnmetSkills, AddMissingTraits, AddExcludedTraits, AddDisabledWork, AddWrongXenotype, AddWrongAge })
            {
                check(pawn, unmet);
            }
            return unmet;
        }

        private void AddUnmetSkills(Pawn pawn, List<string> unmet)
        {
            foreach (SkillNeed need in Skills)
            {
                SkillRecord record = pawn.skills == null ? null : pawn.skills.GetSkill(need.Skill);
                int level = record == null || record.TotallyDisabled ? -1 : record.Level;
                Passion passion = record == null ? Passion.None : record.passion;
                if (level < need.Min || passion < need.Passion)
                {
                    unmet.Add(SkillText(need, level, passion));
                }
            }
        }

        // "Shooting 8+ with a major passion (has 6, minor)"; a level below zero is a skill the pawn cannot learn.
        private static string SkillText(SkillNeed need, int level, Passion passion)
        {
            string wanted = need.Passion == Passion.None ? "" : " with a " + PassionName(need.Passion) + " passion";
            string has = level < 0 ? "none" : level + (passion == Passion.None ? "" : ", " + PassionName(passion));
            return need.Skill.defName + " " + need.Min + "+" + wanted + " (has " + has + ")";
        }

        private static string PassionName(Passion passion)
        {
            return passion.ToString().ToLowerInvariant();
        }

        private void AddMissingTraits(Pawn pawn, List<string> unmet)
        {
            foreach (TraitDef trait in Traits)
            {
                if (pawn.story == null || !pawn.story.traits.HasTrait(trait))
                {
                    unmet.Add("trait " + trait.defName);
                }
            }
        }

        private void AddExcludedTraits(Pawn pawn, List<string> unmet)
        {
            foreach (TraitDef trait in ExcludeTraits)
            {
                if (pawn.story != null && pawn.story.traits.HasTrait(trait))
                {
                    unmet.Add("no trait " + trait.defName);
                }
            }
        }

        private void AddDisabledWork(Pawn pawn, List<string> unmet)
        {
            foreach (WorkTypeDef work in CanDo)
            {
                if (pawn.WorkTypeIsDisabled(work))
                {
                    unmet.Add("can do " + work.defName);
                }
            }
        }

        private void AddWrongXenotype(Pawn pawn, List<string> unmet)
        {
            if (Xenotypes.Count == 0)
            {
                return;
            }
            // A custom xenotype is none of the defs, whatever it is based on.
            XenotypeDef xenotype = pawn.genes == null || pawn.genes.UniqueXenotype ? null : pawn.genes.Xenotype;
            if (xenotype != null && Xenotypes.Contains(xenotype))
            {
                return;
            }
            string has = pawn.genes == null ? "none" : pawn.genes.UniqueXenotype ? pawn.genes.xenotypeName : pawn.genes.Xenotype.defName;
            unmet.Add("xenotype " + string.Join(" or ", Xenotypes.Select(def => def.defName).ToArray()) + " (is " + has + ")");
        }

        private void AddWrongAge(Pawn pawn, List<string> unmet)
        {
            int age = pawn.ageTracker == null ? 0 : pawn.ageTracker.AgeBiologicalYears;
            if (MinAge.HasValue && age < MinAge.Value)
            {
                unmet.Add("age " + MinAge.Value + "+ (is " + age + ")");
            }
            if (MaxAge.HasValue && age > MaxAge.Value)
            {
                unmet.Add("age up to " + MaxAge.Value + " (is " + age + ")");
            }
        }
    }
}
