using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RiMCP.Read
{
    // An illness that kills unless immunity comes first, and which of the two is ahead at today's pace.
    internal sealed class IllnessProbe : DangerProbe
    {
        private const int RoundDays = 1;

        internal sealed class Case
        {
            public Pawn Pawn;
            public string Illness;
            public float Severity;
            public float Immunity;
            // Null when it isn't getting closer.
            public float? DaysToDeath;
            public float? DaysToImmunity;
            public bool NeedsTending;

            public bool Losing
            {
                get { return Loses(DaysToDeath, DaysToImmunity); }
            }
        }

        public readonly List<Case> Found = new List<Case>();

        public static bool Loses(float? daysToDeath, float? daysToImmunity)
        {
            return daysToDeath != null && (daysToImmunity == null || daysToImmunity > daysToDeath);
        }

        public static DangerLevel LevelOf(float? daysToDeath, float? daysToImmunity)
        {
            if (!Loses(daysToDeath, daysToImmunity))
            {
                return DangerLevel.Minor;
            }
            return daysToDeath < 1f ? DangerLevel.Extreme : DangerLevel.Major;
        }

        // Days until a rising value gets there, or null when it doesn't rise.
        public static float? DaysUntil(float left, float perDay)
        {
            return perDay > 0f ? Math.Max(0f, left) / perDay : (float?)null;
        }

        public override void Read(Map map, IList<Pawn> core, FoodSummary food)
        {
            Found.AddRange(core.Where(pawn => !pawn.Dead && pawn.health?.hediffSet != null)
                .SelectMany(pawn => pawn.health.hediffSet.hediffs.OfType<HediffWithComps>().Select(hediff => Assess(pawn, hediff)))
                .Where(found => found != null));
        }

        // Null for anything that can't kill, that immunity can't beat, or that is already beaten.
        private static Case Assess(Pawn pawn, HediffWithComps hediff)
        {
            HediffComp_Immunizable illness = hediff.TryGetComp<HediffComp_Immunizable>();
            if (illness == null || !hediff.Visible || illness.FullyImmune || illness.Props.immunityPerDaySick <= 0f || hediff.def.lethalSeverity <= 0f)
            {
                return null;
            }
            // The game starts counting immunity on its next tick.
            ImmunityRecord record = pawn.health.immunity.GetImmunityRecord(hediff.def);
            if (record == null)
            {
                return null;
            }
            float worse = hediff.comps.OfType<HediffComp_SeverityModifierBase>().Sum(comp => comp.SeverityChangePerDay());
            float immune = record.ImmunityChangePerTick(pawn, true, hediff) * GenDate.TicksPerDay;
            return new Case
            {
                Pawn = pawn,
                Illness = hediff.LabelBaseCap,
                Severity = hediff.Severity,
                Immunity = illness.Immunity,
                DaysToDeath = DaysUntil(hediff.def.lethalSeverity - hediff.Severity, worse),
                DaysToImmunity = DaysUntil(1f - illness.Immunity, immune),
                NeedsTending = hediff.TendableNow()
            };
        }

        public override void AddRows(List<Dictionary<string, object>> rows)
        {
            if (Found.Count == 0)
            {
                return;
            }
            List<Case> worstFirst = Found.OrderByDescending(found => LevelOf(found.DaysToDeath, found.DaysToImmunity)).ThenBy(found => found.DaysToDeath ?? float.MaxValue).ToList();
            Case worst = worstFirst[0];
            rows.Add(DangerSnapshot.Row("medical", "illness", LevelOf(worst.DaysToDeath, worst.DaysToImmunity),
                worst.Losing ? "An illness will kill before immunity comes, at today's pace." : "Core pawns are ill, and ahead of it at today's pace.",
                Found.Count, "list_pawns?filter=core&include=health", worstFirst.Take(MaxExamples).Select(Describe)));
        }

        private static object Describe(Case found)
        {
            return DangerSnapshot.PawnExample(found.Pawn,
                Dto.Field("illness", found.Illness),
                Dto.Field("losing", found.Losing),
                Dto.Field("severityPercent", Percent(found.Severity)),
                Dto.Field("immunityPercent", Percent(found.Immunity)),
                Dto.Field("daysToDeath", Days(found.DaysToDeath)),
                Dto.Field("daysToImmunity", Days(found.DaysToImmunity)),
                Dto.Field("needsTending", found.NeedsTending ? (object)true : null));
        }

        private static int Percent(float share)
        {
            return (int)Math.Round(FirePlan.Percent * share);
        }

        private static double? Days(float? days)
        {
            return days == null ? (double?)null : Math.Round(days.Value, RoundDays);
        }
    }

    // Someone in a mental break now, and whether it makes them attack.
    internal sealed class MentalStateProbe : DangerProbe
    {
        internal sealed class Broken
        {
            public Pawn Pawn;
            public string State;
            public bool Violent;
        }

        public readonly List<Broken> Found = new List<Broken>();

        public override void Read(Map map, IList<Pawn> core, FoodSummary food)
        {
            Found.AddRange(core.Where(pawn => pawn.InMentalState && !pawn.Downed).Select(pawn => new Broken
            {
                Pawn = pawn, State = pawn.MentalStateDef.defName, Violent = pawn.MentalStateDef.IsAggro
            }));
        }

        public override void AddRows(List<Dictionary<string, object>> rows)
        {
            if (Found.Count == 0)
            {
                return;
            }
            bool violent = Found.Any(entry => entry.Violent);
            rows.Add(DangerSnapshot.Row("mood", "inMentalBreak", violent ? DangerLevel.Major : DangerLevel.Minor,
                violent ? "Someone in a mental break attacks others." : "Core pawns are in a mental break and take no orders.",
                Found.Count, "list_pawns?filter=core&include=needs", Found.OrderByDescending(entry => entry.Violent).Take(MaxExamples)
                    .Select(entry => DangerSnapshot.PawnExample(entry.Pawn, Dto.Field("state", entry.State),
                        Dto.Field("violent", entry.Violent ? (object)true : null), Dto.Field("position", Where(entry.Pawn))))));
        }

        internal static object Where(Pawn pawn)
        {
            return pawn.Spawned ? ReadUtil.Cell(pawn.Position) : null;
        }
    }

    // Colonists with no way, doors included, to where most of the others are, as when a wall closes a
    // room's only way out.
    internal sealed class CutOffProbe : DangerProbe
    {
        public List<Pawn> Found = new List<Pawn>();

        public override void Read(Map map, IList<Pawn> core, FoodSummary food)
        {
            if (map.IsPlayerHome)
            {
                Found = Apart(map.mapPawns.FreeColonistsSpawned.ToList(), (one, other) =>
                    map.reachability.CanReach(one.Position, other.Position, Verse.AI.PathEndMode.OnCell, TraverseMode.PassDoors, Danger.Deadly));
            }
        }

        // Everyone outside the biggest set of people who can reach each other.
        internal static List<T> Apart<T>(IEnumerable<T> people, Func<T, T, bool> reaches)
        {
            var parts = new List<List<T>>();
            foreach (T person in people)
            {
                List<T> part = parts.FirstOrDefault(known => reaches(person, known[0]));
                if (part == null)
                {
                    parts.Add(part = new List<T>());
                }
                part.Add(person);
            }
            return parts.OrderByDescending(part => part.Count).Skip(1).SelectMany(part => part).ToList();
        }

        public override void AddRows(List<Dictionary<string, object>> rows)
        {
            if (Found.Count == 0)
            {
                return;
            }
            rows.Add(DangerSnapshot.Row("access", "cutOff", DangerLevel.Major, "Colonists have no way to where the others are, even through doors.",
                Found.Count, "get_map_view", Found.Take(MaxExamples).Select(pawn => DangerSnapshot.PawnExample(pawn, Dto.Field("position", MentalStateProbe.Where(pawn))))));
        }
    }
}
