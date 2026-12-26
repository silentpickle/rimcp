using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using RiMCP.Command;
using Verse;

namespace RiMCP.Read
{
    // What the pawn inspector's Needs, Social, Gear and Bio tabs show that get_pawn would
    // otherwise leave out: every mood thought as the Needs tab groups it, opinions and a
    // prisoner's recruitment, temperature ranges and worn-out apparel, backstories and the work a
    // pawn can never do.
    internal static class PawnDetails
    {
        // ThoughtWorker_ApparelDamaged: below these hit point fractions apparel is frayed or
        // tattered, and the wearer minds.
        public const float FrayedBelow = 0.5f;
        public const float TatteredBelow = 0.2f;
        private const int MoodDigits = 1;
        private const float LeastResistance = 0.1f;
        private const float Percent = 100f;
        private static readonly List<Thought> groups = new List<Thought>();
        private static readonly List<Thought> members = new List<Thought>();

        internal sealed class MoodThought
        {
            public string DefName;
            public string Label;
            public float Mood;
            public int Count;

            public string Describe()
            {
                string count = Count > 1 ? " x" + Count : "";
                return Label + count + " " + Mood.ToString("+0;-0");
            }
        }

        // Every thought that moves the pawn's mood, grouped and summed as the Needs tab shows
        // them (memories and situational thoughts alike), worst first. Thoughts the tab hides, such as
        // an addict's before withdrawal, are left out by the game's own test.
        public static List<MoodThought> MoodThoughts(Pawn pawn)
        {
            ThoughtHandler thoughts = pawn.needs?.mood?.thoughts;
            if (thoughts == null)
            {
                return new List<MoodThought>();
            }
            groups.Clear();
            thoughts.GetDistinctMoodThoughtGroups(groups);
            groups.RemoveAll(group => !group.VisibleInNeedsTab);
            List<MoodThought> result = groups.Select(group => Group(thoughts, group)).OrderBy(thought => thought.Mood).ToList();
            groups.Clear();
            return result;
        }

        private static MoodThought Group(ThoughtHandler thoughts, Thought group)
        {
            members.Clear();
            thoughts.GetMoodThoughts(group, members);
            var thought = new MoodThought
            {
                DefName = group.def?.defName,
                Label = LabelOr(() => group.LabelCap.StripTags(), group.def?.defName),
                Mood = (float)Math.Round(thoughts.MoodOffsetOfGroup(group), MoodDigits),
                Count = members.Count
            };
            members.Clear();
            return thought;
        }

        // The game's label, or the fallback when it has none. The label getter is game or mod code that can also
        // throw: resentment of a leader names the leader, and a captive's beaten faction may have no leader.
        private static string LabelOr(Func<string> label, string fallback)
        {
            string text;
            try
            {
                text = label();
            }
            catch (NullReferenceException)
            {
                return fallback;
            }
            return string.IsNullOrEmpty(text) ? fallback : text;
        }

        // The biggest mood penalties, for saying why a pawn is near a break.
        public static string[] TopPenalties(Pawn pawn, int limit)
        {
            return MoodThoughts(pawn).Where(thought => thought.Mood < 0f).Take(limit).Select(thought => thought.Describe()).ToArray();
        }

        public static object SerializeMoodThoughts(Pawn pawn)
        {
            return MoodThoughts(pawn).Select(thought => Dto.Obj(
                Dto.Field("defName", thought.DefName),
                Dto.Field("label", thought.Label),
                Dto.Field("moodOffset", thought.Mood),
                Dto.Field("count", thought.Count > 1 ? (int?)thought.Count : null))).ToArray();
        }

        // This pawn's opinion of each other colonist, slave or prisoner on its map or in its caravan,
        // lowest first.
        public static object Opinions(Pawn pawn)
        {
            IEnumerable<Pawn> company = pawn.relations == null ? null : Company(pawn);
            if (company == null)
            {
                return null;
            }
            return company
                .Where(other => other != pawn)
                .Select(other => new { other, opinion = pawn.relations.OpinionOf(other) })
                .OrderBy(entry => entry.opinion)
                .Select(entry => Dto.Obj(
                    Dto.Field("pawnId", ReadUtil.ThingId(entry.other)),
                    Dto.Field("name", ReadUtil.PawnName(entry.other)),
                    Dto.Field("relation", RelationLabel(pawn, entry.other)),
                    Dto.Field("opinion", entry.opinion),
                    Dto.Field("ofThisPawn", entry.other.relations == null ? (int?)null : entry.other.relations.OpinionOf(pawn))))
                .ToArray();
        }

        private static IEnumerable<Pawn> Company(Pawn pawn)
        {
            return pawn.MapHeld != null
                ? PawnReadService.PawnsForFilter(pawn.MapHeld, "core").Select(role => role.Pawn)
                : pawn.GetCaravan()?.PawnsListForReading.Where(member => member.RaceProps.Humanlike);
        }

        // What the other is to this pawn, as the Social tab words it: the closest relation, including
        // ones the game works out, such as siblings and cousins, which are in no pawn's own list.
        public static string RelationLabel(Pawn pawn, Pawn other)
        {
            PawnRelationDef relation = other.relations == null ? null : pawn.GetMostImportantRelation(other);
            return relation == null ? null : relation.GetGenderSpecificLabelCap(other);
        }

        // A prisoner's recruitment state: what the warden is set to do, and how far along it is.
        public static object Prisoner(Pawn pawn)
        {
            if (!pawn.IsPrisonerOfColony || pawn.guest == null)
            {
                return null;
            }
            // Wild people are tamed with designate_animal, not recruited.
            bool wild = WildManUtility.IsWildMan(pawn);
            return Dto.Obj(
                Dto.Field("wildMan", wild ? (object)true : null),
                Dto.Field("tameDesignated", wild ? (object)TameDesignated(pawn) : null),
                Dto.Field("interactionMode", pawn.guest.ExclusiveInteractionMode?.defName),
                Dto.Field("alsoOn", SwitchedOn(pawn)),
                Dto.Field("convertTo", pawn.guest.ideoForConversion?.name),
                Dto.Field("resistance", Resistance(pawn.guest.resistance, !wild && pawn.guest.Recruitable)),
                Dto.Field("will", Will(pawn.guest.will, !wild && ModsConfig.IdeologyActive)));
        }

        // As the Prisoner tab writes it: no number for someone who can't be recruited, and what is left never reads as 0.
        internal static object Resistance(float resistance, bool shown)
        {
            return shown ? (object)Math.Round(resistance > 0f ? Math.Max(LeastResistance, resistance) : 0f, MoodDigits, MidpointRounding.AwayFromZero) : null;
        }

        internal static object Will(float will, bool shown)
        {
            return shown && will >= 0f ? (object)Math.Round(will, MoodDigits, MidpointRounding.AwayFromZero) : null;
        }

        // The modes that run beside the main one, such as hemogen farm; null when none is on.
        private static string[] SwitchedOn(Pawn pawn)
        {
            string[] on = DefDatabase<PrisonerInteractionModeDef>.AllDefsListForReading
                .Where(mode => mode.isNonExclusiveInteraction && pawn.guest.IsInteractionEnabled(mode))
                .Select(mode => mode.defName).ToArray();
            return on.Length == 0 ? null : on;
        }

        // The Slave tab: what the warden does, how far suppression has fallen, and how often the slave would rebel.
        public static object Slave(Pawn pawn)
        {
            if (!pawn.IsSlaveOfColony || pawn.guest == null)
            {
                return null;
            }
            Need_Suppression suppression = pawn.needs?.TryGetNeed<Need_Suppression>();
            float rebellionDays = SlaveRebellionUtility.InitiateSlaveRebellionMtbDays(pawn);
            return Dto.Obj(
                Dto.Field("interactionMode", pawn.guest.slaveInteractionMode?.defName),
                Dto.Field("suppressionPercent", suppression == null ? (int?)null : (int)Math.Round(suppression.CurLevelPercentage * Percent)),
                Dto.Field("rebellionMtbDays", rebellionDays < 0f ? (double?)null : Math.Round(rebellionDays, MoodDigits)),
                Dto.Field("faction", pawn.SlaveFaction?.Name));
        }

        // The Animals tab's settings for one of the colony's animals.
        public static object AnimalSettings(Pawn pawn)
        {
            if (!pawn.IsAnimal || pawn.Faction != Faction.OfPlayer || pawn.playerSettings == null)
            {
                return null;
            }
            Pawn_PlayerSettings settings = pawn.playerSettings;
            AutoSlaughterConfig limits = pawn.MapHeld?.autoSlaughterManager.configs.FirstOrDefault(config => config.animal == pawn.def);
            return Dto.Obj(
                Dto.Field("master", settings.Master == null ? null : Dto.Obj(Dto.Field("id", ReadUtil.ThingId(settings.Master)), Dto.Field("name", ReadUtil.PawnName(settings.Master)))),
                Dto.Field("followDrafted", settings.followDrafted),
                Dto.Field("followFieldwork", settings.followFieldwork),
                Dto.Field("animalDig", settings.animalDig),
                Dto.Field("animalForage", settings.animalForage),
                Dto.Field("autoSlaughter", limits == null ? null : AutoSlaughterLimits.Of(limits).DescribeIfAny()));
        }

        // A baby's Feeding tab, without what it shows for anyone not set apart: feeding as childcare work.
        public static object Feeding(Pawn pawn)
        {
            if (!PawnStanding.HasFeedingTab(pawn))
            {
                return null;
            }
            return Dto.Obj(
                Dto.Field("feeders", pawn.mindState.Autofeeders().Where(feeder => feeder != null).Select(feeder => Dto.Obj(
                    Dto.Field("id", ReadUtil.ThingId(feeder)),
                    Dto.Field("name", ReadUtil.PawnName(feeder)),
                    Dto.Field("mode", pawn.mindState.AutofeedSetting(feeder).ToString()))).ToArray()),
                Dto.Field("foodsNotAllowed", ITab_Pawn_Feeding.BabyConsumableFoods.Where(food => !pawn.foodRestriction.BabyFoodAllowed(food)).Select(food => food.defName).ToArray()));
        }

        private static bool TameDesignated(Pawn pawn)
        {
            Map map = pawn.MapHeld;
            return map != null && map.designationManager.DesignationOn(pawn, DesignationDefOf.Tame) != null;
        }

        // Where the pawn's body and clothes keep it free of heatstroke and hypothermia (safe), and
        // free of mood penalties (comfortable).
        public static object TemperatureRanges(Pawn pawn)
        {
            FloatRange safe = pawn.SafeTemperatureRange();
            FloatRange comfortable = pawn.ComfortableTemperatureRange();
            return Dto.Obj(
                Dto.Field("safeC", Range(safe)),
                Dto.Field("comfortableC", Range(comfortable)));
        }

        private static object Range(FloatRange range)
        {
            return Dto.Obj(Dto.Field("min", Math.Round(range.min, MoodDigits)), Dto.Field("max", Math.Round(range.max, MoodDigits)));
        }

        // frayed or tattered when the wearer minds the damage, as the game's apparel thought does.
        public static string Condition(Apparel apparel)
        {
            if (!apparel.def.useHitPoints || apparel.def.apparel == null || !apparel.def.apparel.careIfDamaged)
            {
                return null;
            }
            return ConditionAt((float)apparel.HitPoints / apparel.MaxHitPoints);
        }

        internal static string ConditionAt(float fraction)
        {
            if (fraction < TatteredBelow)
            {
                return "tattered";
            }
            return fraction < FrayedBelow ? "frayed" : null;
        }

        public static object Backstory(Pawn pawn)
        {
            if (pawn.story == null)
            {
                return null;
            }
            return Dto.Obj(
                Dto.Field("childhood", pawn.story.Childhood?.TitleCapFor(pawn.gender)),
                Dto.Field("adulthood", pawn.story.Adulthood?.TitleCapFor(pawn.gender)));
        }

        // Work types the pawn can never do, from its backstories, traits and genes.
        public static string[] Incapable(Pawn pawn)
        {
            if (pawn.story == null)
            {
                return null;
            }
            string[] disabled = pawn.GetDisabledWorkTypes(permanentOnly: true).Select(work => work.defName).OrderBy(name => name).ToArray();
            return disabled.Length == 0 ? null : disabled;
        }

        // The kinds of work the pawn is incapable of, such as Violent or Caring, as the Bio tab
        // lists them; these also bar actions that are no work type, such as drafting to fight.
        public static string[] IncapableTags(Pawn pawn)
        {
            if (pawn.story == null)
            {
                return null;
            }
            string[] tags = TagNames(pawn.CombinedDisabledWorkTags);
            return tags.Length == 0 ? null : tags;
        }

        internal static string[] TagNames(WorkTags tags)
        {
            return Enum.GetValues(typeof(WorkTags)).Cast<WorkTags>()
                .Where(tag => tag != WorkTags.None && (tags & tag) != 0)
                .Select(tag => tag.ToString())
                .ToArray();
        }
    }
}
