using System;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;

namespace RiMCP.Read
{
    // The parts of a hit chance that ShotReport and Verb_MeleeAttack keep to themselves: light, blind
    // smoke, and melee.
    internal static class FightLight
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly MethodInfo NonMissChance = typeof(Verb_MeleeAttack).GetMethod("GetNonMissChance", Hidden);
        private static readonly MethodInfo DodgeChance = typeof(Verb_MeleeAttack).GetMethod("GetDodgeChance", Hidden);

        private struct Light
        {
            public Func<Thing, bool> Holds;
            public Func<StatDef> Shooting;
        }

        // In ShotReport's order. The light is the target's, wherever the shot comes from.
        private static readonly Light[] Lights =
        {
            new Light { Holds = DarknessCombatUtility.IsOutdoorsAndLit, Shooting = () => StatDefOf.ShootingAccuracyOutdoorsLitOffset },
            new Light { Holds = DarknessCombatUtility.IsOutdoorsAndDark, Shooting = () => StatDefOf.ShootingAccuracyOutdoorsDarkOffset },
            new Light { Holds = DarknessCombatUtility.IsIndoorsAndDark, Shooting = () => StatDefOf.ShootingAccuracyIndoorsDarkOffset },
            new Light { Holds = DarknessCombatUtility.IsIndoorsAndLit, Shooting = () => StatDefOf.ShootingAccuracyIndoorsLitOffset }
        };

        public static float ShootingOffset(Pawn pawn, Thing target)
        {
            if (!ModsConfig.IdeologyActive)
            {
                return 0f;
            }
            Light light = Lights.FirstOrDefault(each => each.Holds(target));
            return light.Shooting == null ? 0f : ReadUtil.PersonStat(pawn, light.Shooting());
        }

        // Some unique weapons shoot as well through smoke and bad weather.
        public static bool IgnoresMaluses(Verb verb)
        {
            CompUniqueWeapon unique = verb.EquipmentSource?.TryGetComp<CompUniqueWeapon>();
            return unique != null && unique.IgnoreAccuracyMaluses;
        }

        public static bool SmokeOnLine(Verb verb, IntVec3 from, Thing target, Map map)
        {
            ShootLine line;
            return !IgnoresMaluses(verb) && verb.TryFindShootLineFromTo(from, target, out line) && line.Points().Any(cell => cell.AnyGas(map, GasType.BlindSmoke));
        }

        // The chance that a melee blow lands, which is the same for each of the pawn's attacks and from
        // every side, or null when the pawn has no melee attack.
        public static float? MeleeChance(Pawn pawn, Thing target)
        {
            Verb_MeleeAttack verb = pawn.VerbTracker?.AllVerbs.OfType<Verb_MeleeAttack>().FirstOrDefault();
            if (verb == null || NonMissChance == null || DodgeChance == null || pawn.WorkTagIsDisabled(WorkTags.Violent))
            {
                return null;
            }
            object[] aim = { (LocalTargetInfo)target };
            return FightPlanRules.MeleeChance((float)NonMissChance.Invoke(verb, aim), (float)DodgeChance.Invoke(verb, aim));
        }
    }
}
