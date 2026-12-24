using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RimWorld.Planet;
using RiMCP.Read;
using Verse;
using RiMCP.Util;

namespace RiMCP.Command
{
    internal static class Targets
    {
        private static readonly FieldInfo LiveMessages = typeof(Messages).GetField("liveMessages", BindingFlags.Static | BindingFlags.NonPublic);
        private static readonly FieldInfo TargeterFinished = typeof(Targeter).GetField("actionWhenFinished", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo ForcedTarget = typeof(Building_TurretGun).GetField("forcedTarget", BindingFlags.Instance | BindingFlags.NonPublic);

        // Replaceable for tests, which have no targeter.
        internal static Func<bool> Active = () =>
        {
            Targeter map = MapTargeting();
            WorldTargeter world = OnWorld();
            return map != null && map.IsTargeting || world != null && world.IsTargeting;
        };

        internal static Action Cancel = () =>
        {
            WorldTargeter world = OnWorld();
            if (world != null && world.IsTargeting)
            {
                world.StopTargeting();
            }
            Targeter map = MapTargeting();
            if (map != null && map.IsTargeting)
            {
                Stop(map, false);
            }
        };

        public static void RequireShape(string thingId, int? x, int? z, string field)
        {
            if (!string.IsNullOrWhiteSpace(thingId) && (x.HasValue || z.HasValue))
            {
                throw new CommandException(HttpStatus.BadRequest, "Give " + field + "Id or a cell, not both.");
            }
            if (x.HasValue != z.HasValue)
            {
                throw new CommandException(HttpStatus.BadRequest, "Give both x and z for a cell.");
            }
        }

        public static LocalTargetInfo Parse(Map map, string thingId, int? x, int? z, string field)
        {
            RequireShape(thingId, x, z, field);
            if (!string.IsNullOrWhiteSpace(thingId))
            {
                Thing thing = FindVisibleThing(map, thingId);
                if (thing == null)
                {
                    throw new CommandException(HttpStatus.NotFound, "No thing '" + thingId + "' on this map.");
                }
                return thing;
            }
            if (!x.HasValue)
            {
                return LocalTargetInfo.Invalid;
            }
            IntVec3 cell = new IntVec3(x.Value, 0, z.Value);
            if (!cell.InBounds(map))
            {
                throw new CommandException(HttpStatus.BadRequest, "That cell is off the map.");
            }
            if (cell.Fogged(map))
            {
                throw new CommandException(HttpStatus.Conflict, "That cell is unexplored.");
            }
            return cell;
        }

        internal static Thing FindVisibleThing(Map map, string thingId)
        {
            return map.listerThings.AllThings.FirstOrDefault(each => each.HasId(thingId) && each.Spawned && !each.Position.Fogged(map));
        }

        public static object Describe(LocalTargetInfo target)
        {
            if (!target.IsValid)
            {
                return null;
            }
            if (target.HasThing)
            {
                return Dto.Obj(Dto.Field("id", ReadUtil.ThingId(target.Thing)), Dto.Field("label", target.Thing.LabelShortCap.StripTags()));
            }
            return ReadUtil.Cell(target.Cell);
        }

        public static string[] Takes(TargetingParameters parameters)
        {
            if (parameters == null)
            {
                return null;
            }
            List<string> takes = new List<string>();
            if (parameters.canTargetPawns || parameters.canTargetHumans || parameters.canTargetAnimals || parameters.canTargetMechs)
            {
                takes.Add("pawns");
            }
            if (parameters.canTargetBuildings)
            {
                takes.Add("buildings");
            }
            if (parameters.canTargetItems)
            {
                takes.Add("items");
            }
            if (parameters.canTargetPlants)
            {
                takes.Add("plants");
            }
            if (parameters.canTargetLocations)
            {
                takes.Add("cells");
            }
            return takes.ToArray();
        }

        public static string Check(TargetingParameters parameters, LocalTargetInfo target, Map map)
        {
            if (!target.IsValid)
            {
                return "It asks for a target (" + string.Join(", ", Takes(parameters) ?? new string[0]) + "); give one.";
            }
            return parameters != null && !parameters.CanTarget(target.ToTargetInfo(map)) ? "That is not something it can target; it takes " + string.Join(", ", Takes(parameters)) + "." : null;
        }

        public static string Check(ITargetingSource source, LocalTargetInfo target, Map map)
        {
            if (!target.IsValid)
            {
                return "It asks for a target (" + string.Join(", ", Takes(source.targetParams) ?? new string[0]) + "); give one.";
            }
            if (source.targetParams != null && !source.targetParams.CanTarget(target.ToTargetInfo(map), source))
            {
                return "That is not something it can target.";
            }
            if (target.HasThing && target.Thing == source.Caster && (source.targetParams == null || !source.targetParams.canTargetSelf))
            {
                return "It cannot target itself.";
            }
            string message;
            if (!Captured(() => source.ValidateTarget(target, true), out message))
            {
                return message ?? "The game refuses that target.";
            }
            // Targeting mode takes a target other than a pawn only if it can be hit now.
            if (!(target.Thing is Pawn) && !source.IsMeleeAttack && !source.CanHitTarget(target))
            {
                return "It cannot hit that from where it is: out of range or out of sight.";
            }
            return null;
        }

        public static void Give(ITargetingSource source, LocalTargetInfo target)
        {
            if (source.CasterIsPawn)
            {
                source.OrderForceTarget(target);
                return;
            }
            Building_Turret turret = source.Caster as Building_Turret;
            if (turret == null)
            {
                throw new CommandException(HttpStatus.Conflict, "RimMCP cannot give this kind of target order.");
            }
            // The turret checks its own range and only says why it refuses.
            string message;
            if (!Captured(() =>
            {
                turret.OrderAttack(target);
                return ForcedTarget == null || !(turret is Building_TurretGun) || (LocalTargetInfo)ForcedTarget.GetValue(turret) == target;
            }, out message))
            {
                throw new CommandException(HttpStatus.Conflict, message ?? "The turret did not take the target.");
            }
        }

        // Ends targeting. When a turret took no aim, what was to follow is dropped first: a rocketswarm
        // launcher would send the pawn to fire at its last target. Why: docs/DESIGN.md#options-that-ask-for-a-target
        internal static void Stop(Targeter targeter, bool given)
        {
            if (!given && targeter.targetingSource?.Caster is Building_Turret)
            {
                DropFollowing(targeter);
            }
            targeter.StopTargeting();
        }

        internal static void DropFollowing(Targeter targeter)
        {
            if (TargeterFinished == null)
            {
                throw new CommandException(HttpStatus.Conflict, "RimMCP cannot cancel this turret's targeting safely in this game version; cancel it in game.");
            }
            TargeterFinished.SetValue(targeter, null);
        }

        // Whether the pawn is already on its way to fire this turret, which now has the aim: the game
        // gives no second job for that.
        public static bool Retargeted(Pawn pawn, Thing clicked)
        {
            return ForcedTarget != null && clicked is Building_TurretGun && ((LocalTargetInfo)ForcedTarget.GetValue(clicked)).IsValid &&
                pawn.CurJobDef == JobDefOf.InteractThing && pawn.CurJob.targetA.Thing == clicked;
        }

        private static Targeter MapTargeting()
        {
            UIRoot_Play root = Find.UIRoot as UIRoot_Play;
            return root == null || root.mapUI == null ? null : root.mapUI.targeter;
        }

        internal static WorldTargeter OnWorld()
        {
            return Current.Game == null || Find.World == null || Find.World.UI == null ? null : Find.WorldTargeter;
        }

        // A refusal the game shows as a message, taken as the reason.
        internal static bool Captured(Func<bool> check, out string message)
        {
            IList<Message> live = LiveMessages == null ? null : LiveMessages.GetValue(null) as IList<Message>;
            int before = live == null ? 0 : live.Count;
            Message last = live == null || before == 0 ? null : live[before - 1];
            bool passed = check();
            message = null;
            if (!passed && live != null && live.Count > 0 && (live.Count > before || live[live.Count - 1] != last))
            {
                message = live[live.Count - 1].text.StripTags();
            }
            return passed;
        }
    }
}
