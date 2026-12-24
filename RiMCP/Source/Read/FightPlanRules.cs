using System;
using System.Globalization;
using RiMCP.Shared;

namespace RiMCP.Read
{
    // preview_fight's decisions that need no map: why a shot cannot be taken, the hit chance from its
    // factors (as ShotReport combines them), rounding, caps, and the sentence an order refusal adds.
    // The game-facing side (FightShots) measures the facts and passes them here.
    internal static class FightPlanRules
    {
        public const int MaxPawns = FightPlanShape.MaxPawns;
        public const int MaxCells = FightPlanShape.MaxCells;
        public const int MaxTargets = FightPlanShape.MaxTargets;
        public const int DefaultTargets = FightPlanShape.DefaultTargets;

        // Verb.TryFindShootLineFromTo treats a range this short as melee: the target must be touching.
        public const float MeleeReach = 1.42f;

        // ShotReport's floor on aim before target size and posture apply.
        public const float AimFloor = 0.0201f;
        public const float MinSizeFactor = 0.5f;
        public const float MaxSizeFactor = 2f;
        // A target lying down is half as easy to hit from this far or more.
        public const float LyingDistance = 4.5f;
        public const float LyingFactor = 0.5f;
        // And far easier up to this close.
        public const float ExecutionDistance = 3.9f;
        public const float ExecutionBonus = 7.5f;

        public const int DistanceDecimals = 1;
        public const int SecondsDecimals = 2;
        private const float Percent = 100f;

        public const string Incapable = "incapable";
        public const string NoWeapon = "noWeapon";
        public const string OutOfRange = "outOfRange";
        public const string TooClose = "tooClose";
        public const string ApparelBlocks = "apparelBlocks";
        public const string NoLineOfSight = "noLineOfSight";

        public const string YouOutrange = "you";
        public const string TheyOutrange = "they";
        public const string EvenRange = "even";

        private const char CellSeparator = ':';
        private const int CellParts = 2;

        // Whether a colonist can join the default fight plan now: standing, in control of
        // themselves, humanlike, and willing to do violence.
        public static bool CanFightNow(bool downed, bool mentalState, bool humanlike, bool violentDisabled)
        {
            return !downed && !mentalState && humanlike && !violentDisabled;
        }

        // Why the shot cannot be taken, or null when it can. Ranges compare squared, as
        // Verb.OutOfRange does: exactly at range is in range, exactly at the minimum is not too close.
        public static string Reason(bool violent, bool hasWeapon, float distanceSquared, float range, float minRange, bool apparelBlocks, bool lineOfSight)
        {
            if (!violent)
            {
                return Incapable;
            }
            if (distanceSquared > range * range)
            {
                return hasWeapon ? OutOfRange : NoWeapon;
            }
            if (distanceSquared < minRange * minRange)
            {
                return TooClose;
            }
            if (apparelBlocks)
            {
                return ApparelBlocks;
            }
            return lineOfSight ? null : NoLineOfSight;
        }

        // ShotReport.TotalEstimatedHitChance from its parts: aim (shooter, weapon, weather, smoke and
        // execution multiplied, plus the light's offset, with the floor), then target size and
        // posture, then the chance cover lets the shot through.
        public static float HitChance(float aimFactors, float lightOffset, float sizeFactor, float postureFactor, float coverBlockChance)
        {
            float aim = Math.Max(aimFactors + lightOffset, AimFloor) * sizeFactor * postureFactor;
            return Clamp01(aim * (1f - coverBlockChance));
        }

        // Verb_MeleeAttack rolls to hit, then the target rolls to dodge.
        public static float MeleeChance(float nonMissChance, float dodgeChance)
        {
            return Clamp01(nonMissChance) * (1f - Clamp01(dodgeChance));
        }

        public static float ExecutionFactor(bool lying, float distance)
        {
            return lying && distance <= ExecutionDistance ? ExecutionBonus : 1f;
        }

        public static float SizeFactor(float bodySize)
        {
            return Math.Max(MinSizeFactor, Math.Min(MaxSizeFactor, bodySize));
        }

        public static float PostureFactor(bool lying, float distance)
        {
            return lying && distance >= LyingDistance ? LyingFactor : 1f;
        }

        public static int? HitPercent(float? chance)
        {
            return chance.HasValue ? (int)Math.Round(Clamp01(chance.Value) * Percent, MidpointRounding.AwayFromZero) : (int?)null;
        }

        public static double Round(float value, int decimals)
        {
            return Math.Round(value, decimals, MidpointRounding.AwayFromZero);
        }

        // Who outranges whom; a pawn with no ranged weapon has melee reach.
        public static string Outranges(float ours, float theirs)
        {
            double mine = Round(ours, DistanceDecimals);
            double other = Round(theirs, DistanceDecimals);
            return mine > other ? YouOutrange : other > mine ? TheyOutrange : EvenRange;
        }

        // The refusal for a list longer than its cap, or null when it fits.
        public static string TooMany(string field, int count, int cap)
        {
            return count > cap ? "Give at most " + cap + " " + field + "; " + count + " were given." : null;
        }

        // A cell given as "x:z", or null when the text is not one.
        public static int[] ParseCell(string text)
        {
            string[] parts = (text ?? "").Split(CellSeparator);
            if (parts.Length != CellParts)
            {
                return null;
            }
            int x;
            int z;
            bool parsed = int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out x)
                & int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out z);
            return parsed ? new[] { x, z } : null;
        }

        // The sentence an attack refusal adds: what stops the shot, with the numbers.
        public static string Explain(string reason, float distance, float range, float minRange, string blocker)
        {
            string away = Round(distance, DistanceDecimals).ToString(CultureInfo.InvariantCulture) + " cells away";
            switch (reason)
            {
                case Incapable:
                    return "The pawn is incapable of violence.";
                case NoWeapon:
                    return "No ranged weapon: the target is " + away + " and fists reach only adjacent cells.";
                case OutOfRange:
                    return "Out of range: the target is " + away + ", the weapon reaches " + Text(range) + ".";
                case TooClose:
                    return "Too close: the target is " + away + ", inside the weapon's minimum range of " + Text(minRange) + ".";
                case ApparelBlocks:
                    return "Worn apparel prevents shooting" + (blocker == null ? "." : ": " + blocker + ".");
                case NoLineOfSight:
                    return "No line of sight" + (blocker == null ? " from here, even leaning around cover." : ": " + blocker + " blocks the line.");
                default:
                    return null;
            }
        }

        private static string Text(float value)
        {
            return Round(value, DistanceDecimals).ToString(CultureInfo.InvariantCulture);
        }

        private static float Clamp01(float value)
        {
            return Math.Max(0f, Math.Min(1f, value));
        }
    }
}
