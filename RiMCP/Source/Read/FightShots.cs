using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace RiMCP.Read
{
    // Whether a pawn could shoot a target from a cell, measured with the game's own checks
    // (Verb.CanHitTargetFrom, ShootLeanUtility's leaning, cover), and why not when it cannot.
    // FightPlanRules decides from these facts; preview_fight and attack refusals both use it.
    internal static class FightShots
    {
        // What one shot from one cell would be.
        internal sealed class Shot
        {
            public Thing Target;
            public float DistanceSquared;
            public string Reason;
            public string Blocker;
            public IntVec3 BlockerCell = IntVec3.Invalid;
            public float? HitChance;
            public bool Smoke;

            public float Distance
            {
                get { return (float)System.Math.Sqrt(DistanceSquared); }
            }
        }

        // The pawn's ranged verb, or null when it has none and can only fight in melee.
        public static Verb Ranged(Pawn pawn)
        {
            Verb verb = pawn.equipment?.PrimaryEq?.PrimaryVerb;
            return verb == null || verb.verbProps.IsMeleeAttack ? null : verb;
        }

        public static float Range(Pawn pawn)
        {
            Verb verb = Ranged(pawn);
            return verb == null ? FightPlanRules.MeleeReach : verb.EffectiveRange;
        }

        public static object Weapon(Pawn pawn)
        {
            Verb verb = Ranged(pawn);
            Thing primary = pawn.equipment?.Primary;
            return Dto.Obj(
                Dto.Field("label", primary == null ? null : primary.LabelCap.ToString()),
                Dto.Field("melee", verb == null),
                Dto.Field("range", FightPlanRules.Round(Range(pawn), FightPlanRules.DistanceDecimals)),
                Dto.Field("minRange", verb == null ? (double?)null : FightPlanRules.Round(verb.verbProps.minRange, FightPlanRules.DistanceDecimals)),
                Dto.Field("warmupSec", verb == null ? (double?)null : FightPlanRules.Round(verb.verbProps.warmupTime, FightPlanRules.SecondsDecimals)),
                Dto.Field("cooldownSec", verb == null ? (double?)null : FightPlanRules.Round(verb.verbProps.AdjustedCooldown(verb, pawn), FightPlanRules.SecondsDecimals)));
        }

        // The shot from a cell. The pawn's own cell gets ShotReport's exact chance; another cell
        // gets the same factors measured from there.
        public static Shot Assess(Pawn pawn, IntVec3 from, Thing target)
        {
            Verb verb = Ranged(pawn);
            Shot shot = new Shot { Target = target, DistanceSquared = target.OccupiedRect().ClosestDistSquaredTo(from) };
            bool violent = !pawn.WorkTagIsDisabled(WorkTags.Violent);
            float range = verb == null ? FightPlanRules.MeleeReach : verb.EffectiveRange;
            float minRange = verb == null ? 0f : verb.verbProps.EffectiveMinRange(target, pawn);
            Apparel apparel = verb == null ? null : verb.FirstApparelPreventingShooting();
            bool clear = verb == null ? ReachabilityImmediate.CanReachImmediate(from, target, pawn.Map, PathEndMode.Touch, null) : verb.CanHitTargetFrom(from, target);
            shot.Reason = FightPlanRules.Reason(violent, pawn.equipment?.Primary != null, shot.DistanceSquared, range, minRange, apparel != null, clear);
            if (shot.Reason == FightPlanRules.ApparelBlocks)
            {
                shot.Blocker = apparel.LabelCap.ToString();
            }
            if (shot.Reason == FightPlanRules.NoLineOfSight)
            {
                FindBlocker(shot, pawn.Map, from, target.Position);
            }
            if (shot.Reason == null)
            {
                AddChance(shot, pawn, verb, from);
            }
            return shot;
        }

        private static void AddChance(Shot shot, Pawn pawn, Verb verb, IntVec3 from)
        {
            if (verb == null)
            {
                shot.HitChance = FightLight.MeleeChance(pawn, shot.Target);
                return;
            }
            shot.Smoke = FightLight.SmokeOnLine(verb, from, shot.Target, pawn.Map);
            shot.HitChance = from == pawn.Position
                ? ShotReport.HitReportFor(pawn, verb, shot.Target).TotalEstimatedHitChance
                : HitChanceFrom(pawn, verb, from, shot);
        }

        public static object Row(Shot shot)
        {
            return Dto.Obj(
                Dto.Field("id", ReadUtil.ThingId(shot.Target)),
                Dto.Field("distance", FightPlanRules.Round(shot.Distance, FightPlanRules.DistanceDecimals)),
                Dto.Field("hitPercent", FightPlanRules.HitPercent(shot.HitChance)),
                Dto.Field("smoke", shot.Smoke ? true : (bool?)null),
                Dto.Field("reason", shot.Reason),
                Dto.Field("blockedBy", shot.Blocker == null ? null : Dto.Obj(
                    Dto.Field("label", shot.Blocker),
                    Dto.Field("x", shot.BlockerCell.IsValid ? shot.BlockerCell.x : (int?)null),
                    Dto.Field("z", shot.BlockerCell.IsValid ? shot.BlockerCell.z : (int?)null))));
        }

        // The sentence an attack refusal adds, from where the pawn stands, or null when nothing
        // here stops the shot (the refusal then has another cause, such as the target).
        public static string Explain(Pawn pawn, Thing target)
        {
            if (pawn == null || target == null || !pawn.Spawned || !target.Spawned || pawn.Map != target.Map)
            {
                return null;
            }
            Shot shot = Assess(pawn, pawn.Position, target);
            Verb verb = Ranged(pawn);
            float minRange = verb == null ? 0f : verb.verbProps.EffectiveMinRange(target, pawn);
            string blocker = shot.Blocker == null || !shot.BlockerCell.IsValid ? shot.Blocker : shot.Blocker + " at (" + shot.BlockerCell.x + ", " + shot.BlockerCell.z + ")";
            return FightPlanRules.Explain(shot.Reason, shot.Distance, Range(pawn), minRange, blocker);
        }

        // The first cell on the straight line that cannot be seen over, as GenSight.LineOfSight
        // walks it (leaning shots are tried too, so the line was blocked from every lean).
        private static void FindBlocker(Shot shot, Map map, IntVec3 from, IntVec3 to)
        {
            foreach (IntVec3 cell in GenSight.PointsOnLineOfSight(from, to))
            {
                if (cell == from || cell == to || cell.CanBeSeenOverFast(map))
                {
                    continue;
                }
                Building edifice = cell.GetEdifice(map);
                shot.BlockerCell = cell;
                shot.Blocker = cell.Fogged(map) ? "an unexplored cell" : edifice == null ? "something" : edifice.LabelCap.ToString();
                return;
            }
        }

        private static float HitChanceFrom(Pawn pawn, Verb verb, IntVec3 from, Shot shot)
        {
            Map map = pawn.Map;
            Thing target = shot.Target;
            float distance = (target.Position - from).LengthHorizontal;
            Pawn victim = target as Pawn;
            bool lying = victim != null && victim.GetPosture() != PawnPosture.Standing;
            float aim = AimFactors(pawn, verb, distance) * Weather(verb, from, target, map)
                * (shot.Smoke ? GasUtility.BlindingGasAccuracyPenalty : 1f) * FightPlanRules.ExecutionFactor(lying, distance);
            float size = FightPlanRules.SizeFactor(victim != null ? victim.BodySize : TargetSize(target));
            float cover = CoverUtility.CalculateOverallBlockChance(target, from, map);
            return FightPlanRules.HitChance(aim, FightLight.ShootingOffset(pawn, target), size, FightPlanRules.PostureFactor(lying, distance), cover);
        }

        private static float AimFactors(Pawn pawn, Verb verb, float distance)
        {
            float shooter = verb.verbProps.canGoWild ? ShotReport.HitFactorFromShooter(pawn, distance) : 1f;
            return shooter * verb.verbProps.GetHitChanceFactor(verb.EquipmentSource, distance);
        }

        private static float Weather(Verb verb, IntVec3 from, Thing target, Map map)
        {
            bool sheltered = from.Roofed(map) && target.Position.Roofed(map);
            return sheltered || FightLight.IgnoresMaluses(verb) ? 1f : map.weatherManager.CurWeatherAccuracyMultiplier;
        }

        // ShotReport's size for a thing that is not a pawn.
        private const float ThingSizeScale = 2.5f;

        private static float TargetSize(Thing target)
        {
            return target.def.fillPercent * target.def.size.x * target.def.size.z * ThingSizeScale;
        }

        public static IEnumerable<Pawn> Hostiles(Map map)
        {
            return map.mapPawns.AllPawnsSpawned.Where(pawn => ColonyDangers.IsThreatPawn(pawn) && !pawn.Downed && PawnReadService.Visible(map, pawn));
        }
    }
}
