using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Util;
using Verse;

namespace RiMCP.Read
{
    // What the Bio and Genes tabs and the info card's Records show that no other section of get_pawn
    // has: who the pawn is by title, kind and power, and what it has done in its life.
    internal static class PawnBio
    {
        private const int Digits = 2;

        // Each part is left out when the pawn has none, or its expansion is off.
        private static readonly KeyValuePair<string, Func<Pawn, object>>[] Parts =
        {
            Part("title", pawn => pawn.story == null ? null : pawn.story.TitleCap),
            Part("royalTitle", RoyalTitle),
            Part("royalty", RoyaltyRead.Describe),
            Part("xenotype", pawn => Genes(pawn) == null ? null : pawn.genes.XenotypeLabelCap),
            Part("genes", pawn => Genes(pawn)),
            Part("certainty", Certainty),
            Part("abilities", Abilities),
            Part("inspiration", pawn => pawn.Inspiration == null ? null : ReadUtil.DefLabel(pawn.Inspiration.def)),
            Part("growthTier", GrowthTier),
            Part("guilty", pawn => pawn.guilt != null && pawn.guilt.IsGuilty ? (object)true : null),
            Part("records", Records),
        };

        public static Dictionary<string, object> Describe(Pawn pawn)
        {
            return Dto.Obj(Parts.Select(part => Dto.Field(part.Key, part.Value(pawn))).ToArray());
        }

        private static KeyValuePair<string, Func<Pawn, object>> Part(string name, Func<Pawn, object> read)
        {
            return new KeyValuePair<string, Func<Pawn, object>>(name, read);
        }

        private static string RoyalTitle(Pawn pawn)
        {
            RoyalTitle title = ModsConfig.RoyaltyActive && pawn.royalty != null ? pawn.royalty.MostSeniorTitle : null;
            return title == null || title.def == null ? null : GameText.Clean(title.def.GetLabelCapFor(pawn));
        }

        private static string[] Genes(Pawn pawn)
        {
            return !ModsConfig.BiotechActive || pawn.genes == null ? null
                : pawn.genes.GenesListForReading.Where(gene => gene.Active).Select(gene => gene.LabelCap).ToArray();
        }

        private static object Certainty(Pawn pawn)
        {
            return ModsConfig.IdeologyActive && pawn.ideo != null && pawn.Ideo != null ? (object)Math.Round(pawn.ideo.Certainty, Digits) : null;
        }

        private static object Abilities(Pawn pawn)
        {
            if (pawn.abilities == null || pawn.abilities.AllAbilitiesForReading.Count == 0)
            {
                return null;
            }
            return pawn.abilities.AllAbilitiesForReading.Select(ability => Dto.Obj(
                Dto.Field("label", ReadUtil.DefLabel(ability.def)),
                Dto.Field("cooldownTicks", ability.OnCooldown ? (object)ability.CooldownTicksRemaining : null))).ToArray();
        }

        private static object GrowthTier(Pawn pawn)
        {
            return ModsConfig.BiotechActive && pawn.ageTracker != null && pawn.DevelopmentalStage.Child() ? (object)pawn.ageTracker.GrowthTier : null;
        }

        // The counts, such as kills and operations; time spent at each job is left out, and so is any
        // still at nothing.
        private static object Records(Pawn pawn)
        {
            if (pawn.records == null)
            {
                return null;
            }
            Dictionary<string, object> counts = DefDatabase<RecordDef>.AllDefsListForReading.Where(def => def.type != RecordType.Time)
                .Select(def => new { def.defName, count = Math.Round(pawn.records.GetValue(def), Digits) })
                .Where(record => record.count > 0).ToDictionary(record => record.defName, record => (object)record.count);
            return counts.Count == 0 ? null : counts;
        }
    }
}
