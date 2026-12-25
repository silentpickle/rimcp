using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;
using Verse.AI;

namespace RiMCP.Read
{
    // A colonist who will fight or hunt with no weapon: a pawn drops its weapon when downed, and
    // walks on unarmed once it is up again.
    internal sealed class UnarmedProbe : DangerProbe
    {
        internal sealed class Unarmed
        {
            public Pawn Pawn;
            public DangerLevel Level;
            public string Why;
        }

        public readonly List<Unarmed> Found = new List<Unarmed>();

        // Drafted and able to fight is Major; a hunter, who will not hunt without a ranged
        // weapon, is Minor.
        public static DangerLevel LevelOf(bool armed, bool violent, bool drafted, bool hunter)
        {
            if (armed || !violent)
            {
                return DangerLevel.None;
            }
            if (drafted)
            {
                return DangerLevel.Major;
            }
            return hunter ? DangerLevel.Minor : DangerLevel.None;
        }

        public override void Read(Map map, IList<Pawn> core, FoodSummary food)
        {
            foreach (Pawn pawn in core.Where(pawn => pawn.IsColonist && pawn.equipment != null && !pawn.Dead))
            {
                bool hunter = WorkTypeDefOf.Hunting != null && ColonyDangers.WorkActive(pawn, WorkTypeDefOf.Hunting);
                DangerLevel level = LevelOf(pawn.equipment.Primary != null, !pawn.WorkTagIsDisabled(WorkTags.Violent), pawn.Drafted, hunter);
                if (level != DangerLevel.None)
                {
                    Found.Add(new Unarmed { Pawn = pawn, Level = level, Why = pawn.Drafted ? "drafted" : "hunter" });
                }
            }
        }

        public override void AddRows(List<Dictionary<string, object>> rows)
        {
            if (Found.Count == 0)
            {
                return;
            }
            List<Unarmed> worstFirst = Found.OrderByDescending(entry => entry.Level).ToList();
            rows.Add(DangerSnapshot.Row("combat", "unarmedFighter", worstFirst[0].Level,
                "Colonists set to fight or hunt have no weapon, as after being downed: equip one before they go out.",
                Found.Count, "list_pawns?filter=core", worstFirst.Take(MaxExamples)
                    .Select(entry => DangerSnapshot.PawnExample(entry.Pawn, Dto.Field("why", entry.Why)))));
        }
    }

    // Colonists still drafted and standing about with nobody left to fight. A drafted pawn does no
    // work and does not eat or sleep by itself.
    internal sealed class LeftDraftedProbe : DangerProbe
    {
        private const int WholePercent = 100;

        internal sealed class Waiting
        {
            public Pawn Pawn;
            public float? Food;
        }

        public readonly List<Waiting> Found = new List<Waiting>();

        public static bool IsLeft(bool drafted, bool standing, bool enemies)
        {
            return drafted && standing && !enemies;
        }

        public override void Read(Map map, IList<Pawn> core, FoodSummary food)
        {
            bool enemies = GenHostility.AnyHostileActiveThreatToPlayer(map);
            Found.AddRange(core
                .Where(pawn => pawn.IsColonist && pawn.Spawned && !pawn.Downed && IsLeft(pawn.Drafted, pawn.CurJobDef == JobDefOf.Wait_Combat, enemies))
                .Select(pawn => new Waiting { Pawn = pawn, Food = pawn.needs?.food?.CurLevelPercentage }));
        }

        public override void AddRows(List<Dictionary<string, object>> rows)
        {
            if (Found.Count == 0)
            {
                return;
            }
            IEnumerable<Waiting> hungriest = Found.OrderBy(entry => entry.Food ?? 1f).Take(MaxExamples);
            rows.Add(DangerSnapshot.Row("combat", "leftDrafted", DangerLevel.Minor,
                "Colonists stand drafted with no active hostile on the map: until undrafted they do not work, eat or sleep.",
                Found.Count, "list_pawns?filter=core", hungriest.Select(entry => DangerSnapshot.PawnExample(entry.Pawn,
                    Dto.Field("foodPercent", entry.Food == null ? null : (object)(int)(entry.Food.Value * WholePercent))))));
        }
    }

    // A colonist beating down, in melee, a person who is already worn down. Shooting a wounded
    // raider is ordinary combat; subduing to capture is done in melee. Each time a pawn of another faction
    // is downed by violence the game rolls for its death (Pawn_HealthTracker.CheckForStateChange,
    // HealthTuning.DeathOnDownedChance_*), so beating a capture down twice risks killing it.
    internal sealed class SubdueProbe : DangerProbe
    {
        // RimMCP's floor, not a game number: below half its summary health a pawn has lost enough
        // that the next blows may destroy a vital part before it goes down.
        public const float HealthFloor = 0.5f;
        // Downed within this long counts as downed earlier in the same fight.
        public const int RecentDownTicks = GenDate.TicksPerDay;

        internal sealed class Target
        {
            public Pawn Attacker;
            public Pawn Pawn;
            public float Health;
            public bool DownedBefore;
            public DangerLevel Level;
        }

        public readonly List<Target> Found = new List<Target>();

        public static DangerLevel LevelOf(float health, bool downedBefore)
        {
            if (downedBefore)
            {
                return DangerLevel.Major;
            }
            return health < HealthFloor ? DangerLevel.Minor : DangerLevel.None;
        }

        public override void Read(Map map, IList<Pawn> core, FoodSummary food)
        {
            foreach (Pawn attacker in core.Where(pawn => pawn.IsColonist && pawn.Spawned))
            {
                Target target = TargetOf(attacker);
                if (target != null && target.Level != DangerLevel.None)
                {
                    Found.Add(target);
                }
            }
        }

        private static Target TargetOf(Pawn attacker)
        {
            Job job = attacker.CurJob;
            if (job == null || job.def != JobDefOf.AttackMelee)
            {
                return null;
            }
            Pawn pawn = job.targetA.Thing as Pawn;
            return pawn == null ? null : Assess(attacker, pawn);
        }

        // Null for a target that is down, dead or not a person to capture.
        public static Target Assess(Pawn attacker, Pawn pawn)
        {
            if (pawn.Dead || pawn.Downed || pawn.RaceProps == null || !pawn.RaceProps.Humanlike || pawn.health?.summaryHealth == null)
            {
                return null;
            }
            float health = pawn.health.summaryHealth.SummaryHealthPercent;
            bool downedBefore = DownLog.DownedRecently(pawn, RecentDownTicks);
            return new Target { Attacker = attacker, Pawn = pawn, Health = health, DownedBefore = downedBefore, Level = LevelOf(health, downedBefore) };
        }

        // For an attack order's reply: what to know before beating this pawn down, or null. Only
        // an attacker without a ranged weapon fights in melee.
        public static string Warning(Pawn attacker, Pawn pawn)
        {
            bool melee = attacker.equipment?.Primary == null || !attacker.equipment.Primary.def.IsRangedWeapon;
            Target target = pawn == null || !melee ? null : Assess(attacker, pawn);
            return target == null || target.Level == DangerLevel.None ? null : Describe(target);
        }

        private static string Describe(Target target)
        {
            string why = target.DownedBefore ? "was downed within the last day" : "is below half health";
            return ReadUtil.PawnName(target.Pawn) + " " + why + "; downing it again rolls the game's death-on-downed chance once more. To capture, wait for it to be down, or stop.";
        }

        public override void AddRows(List<Dictionary<string, object>> rows)
        {
            if (Found.Count == 0)
            {
                return;
            }
            rows.Add(DangerSnapshot.Row("combat", "repeatSubdue", Found.Max(target => target.Level),
                "Colonists are beating down someone already hurt or downed earlier; each downing can kill: stop or capture.",
                Found.Count, "list_threats", Found.Take(MaxExamples).Select(target => DangerSnapshot.PawnExample(target.Pawn,
                    Dto.Field("attacker", ReadUtil.PawnName(target.Attacker)),
                    Dto.Field("health", System.Math.Round(target.Health, 2)),
                    Dto.Field("downedBefore", target.DownedBefore ? (object)true : null)))));
        }
    }

    // When pawns were last downed, from the game's own combat log: a downing adds a
    // BattleLogEntry_StateTransition with Transition_Downed. Its fields are private, so they are
    // read by name; if a game update renames them, nothing is found.
    internal static class DownLog
    {
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly FieldInfo Subject = typeof(BattleLogEntry_StateTransition).GetField("subjectPawn", Fields);
        private static readonly FieldInfo Transition = typeof(BattleLogEntry_StateTransition).GetField("transitionDef", Fields);

        public static bool DownedRecently(Pawn pawn, int withinTicks)
        {
            if (Subject == null || Transition == null || Find.BattleLog == null || Find.TickManager == null)
            {
                return false;
            }
            int since = Find.TickManager.TicksAbs - withinTicks;
            return Find.BattleLog.Battles
                .Where(battle => battle.Concerns(pawn))
                .SelectMany(battle => battle.Entries)
                .OfType<BattleLogEntry_StateTransition>()
                .Any(entry => entry.Tick >= since && Subject.GetValue(entry) == pawn && Transition.GetValue(entry) == RulePackDefOf.Transition_Downed);
        }
    }

    // A hostile pawn carrying off one of the colony's people or animals.
    internal sealed class KidnapProbe : DangerProbe
    {
        public readonly List<ThreatReadService.Kidnap> Found = new List<ThreatReadService.Kidnap>();

        public override void Read(Map map, IList<Pawn> core, FoodSummary food)
        {
            Found.AddRange(ThreatReadService.Kidnaps(map));
        }

        public override void AddRows(List<Dictionary<string, object>> rows)
        {
            if (Found.Count == 0)
            {
                return;
            }
            rows.Add(DangerSnapshot.Row("threat", "kidnapRisk", DangerLevel.Major,
                "A hostile is carrying off one of the colony's own: stop the carrier before it leaves the map.",
                Found.Count, "list_threats", Found.Take(MaxExamples).Select(kidnap => DangerSnapshot.PawnExample(kidnap.Carried,
                    Dto.Field("carrierId", ReadUtil.ThingId(kidnap.Carrier)),
                    Dto.Field("carrier", ReadUtil.PawnName(kidnap.Carrier))))));
        }
    }
}
