using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Read;
using Verse;
using Verse.AI;

namespace RiMCP.Command
{
    // Warns when an order just given takes its pawn within reach of a hostile's gun, awake or asleep,
    // or close enough to wake one. Why: docs/DESIGN.md#order-warnings
    internal static class OrderDangers
    {
        // Jobs that act on their target from where the pawn stands.
        private static readonly HashSet<JobDef> StandingJobs = new HashSet<JobDef>
        {
            JobDefOf.AttackStatic, JobDefOf.UseVerbOnThingStatic, JobDefOf.Wait_Combat
        };

        private const string Shells = "fires shells over walls";
        private const string Moves = "awake and may move";

        private sealed class Watcher
        {
            public Thing Thing;
            public float Reach;
            public bool Asleep;
            public bool Wakes;
            // Whether it only counts once the order leads into its reach from outside.
            public bool OnlyEntered;
            public string Note;
            public Func<IntVec3, bool> Covers;
        }

        public static void AddWarnings(Dictionary<string, object> data, Pawn pawn, Job job)
        {
            object[] warnings = !pawn.Spawned || StandingJobs.Contains(job.def) ? null : Warnings(pawn, job);
            if (warnings != null)
            {
                data["warnings"] = warnings;
            }
        }

        private static object[] Warnings(Pawn pawn, Job job)
        {
            List<LocalTargetInfo> stops = new[] { job.targetA, job.targetB, job.targetC }.Where(target => OnMap(target, pawn.Map)).ToList();
            List<Watcher> watchers = Watchers(pawn).Where(watcher => stops.All(stop => stop.Thing != watcher.Thing)).ToList();
            if (stops.Count == 0 || watchers.Count == 0)
            {
                return null;
            }
            List<List<IntVec3>> ways = stops.Select(stop => Way(pawn, stop)).ToList();
            List<IntVec3> ends = stops.Select(stop => stop.Cell).Concat(ways.SelectMany(cells => cells.Take(1))).Distinct().ToList();
            List<IntVec3> way = ways.SelectMany(cells => cells).Distinct().ToList();
            return OrderDangerRules.Warnings(watchers.Select(watcher => Measure(watcher, pawn.Position, way, ends)).Where(danger => danger != null));
        }

        private static bool OnMap(LocalTargetInfo target, Map map)
        {
            return target.IsValid && (target.HasThing ? target.Thing.Spawned && target.Thing.Map == map : target.Cell.InBounds(map));
        }

        // The cells walked, last first.
        private static List<IntVec3> Way(Pawn pawn, LocalTargetInfo stop)
        {
            PathEndMode mode = stop.HasThing ? PathEndMode.Touch : PathEndMode.OnCell;
            using (PawnPath path = pawn.Map.pathFinder.FindPathNow(pawn.Position, stop, TraverseParms.For(pawn), null, mode))
            {
                return path.Found ? path.NodesReversed.ToList() : new List<IntVec3>();
            }
        }

        private static OrderDangerRules.Danger Measure(Watcher watcher, IntVec3 start, List<IntVec3> way, List<IntVec3> ends)
        {
            bool atStart = watcher.Covers(start);
            if (atStart && watcher.OnlyEntered)
            {
                return null;
            }
            List<IntVec3> covered = ends.Where(watcher.Covers).ToList();
            bool atEnd = covered.Count > 0;
            if (!atEnd)
            {
                covered = way.Where(watcher.Covers).ToList();
            }
            if (!OrderDangerRules.Enters(atStart, covered.Count > 0, atEnd))
            {
                return null;
            }
            return new OrderDangerRules.Danger
            {
                Id = ReadUtil.ThingId(watcher.Thing),
                Label = AgentLog.Name(watcher.Thing),
                Distance = covered.Min(cell => cell.DistanceTo(watcher.Thing.Position)),
                Reach = watcher.Reach,
                Asleep = watcher.Asleep,
                Wakes = watcher.Wakes,
                Note = watcher.Note,
                AtEnd = atEnd
            };
        }

        // Every hostile the player can see that would shoot or wake: turrets, sleepers and alarms.
        private static IEnumerable<Watcher> Watchers(Pawn pawn)
        {
            Map map = pawn.Map;
            IEnumerable<ThingWithComps> hostiles = map.listerBuildings.allBuildingsNonColonist.Cast<ThingWithComps>()
                .Concat(map.mapPawns.AllPawnsSpawned)
                .Concat(HostileSites.Cocoons(map))
                .Where(thing => thing.HostileTo(Faction.OfPlayer) && PlayerSight.Sees(map, thing));
            return hostiles.SelectMany(thing => new[] { Shooter(thing), Waker(thing, pawn), Alarm(thing, pawn) }).Where(watcher => watcher != null);
        }

        private static bool IsAsleep(ThingWithComps thing)
        {
            CompCanBeDormant dormant = thing.GetComp<CompCanBeDormant>();
            return dormant != null && !dormant.Awake;
        }

        private static Watcher Shooter(ThingWithComps thing)
        {
            bool asleep = IsAsleep(thing);
            Verb verb = GunOf(thing, asleep);
            if (verb == null)
            {
                return null;
            }
            bool shells = verb.ProjectileFliesOverhead();
            bool moves = !asleep && thing is Pawn;
            return new Watcher
            {
                Thing = thing,
                Reach = verb.EffectiveRange,
                Asleep = asleep,
                OnlyEntered = shells || moves,
                Note = shells ? Shells : moves ? Moves : null,
                Covers = cell => verb.CanHitTargetFrom(thing.Position, cell) && !(shells && UnderRock(cell, thing.Map))
            };
        }

        // Only a mountain's roof stops a shell.
        private static bool UnderRock(IntVec3 cell, Map map)
        {
            RoofDef roof = cell.GetRoof(map);
            return roof != null && roof.isThickRoof;
        }

        // A turret that can fire now or once it wakes, or a pawn's gun, whether it sleeps or is awake
        // and the game counts it as a threat, which one the player can't see is not.
        private static Verb GunOf(ThingWithComps thing, bool asleep)
        {
            Building_Turret turret = thing as Building_Turret;
            if (turret != null)
            {
                return turret.IsEverThreat && (asleep || !turret.ThreatDisabled(null)) ? turret.AttackVerb : null;
            }
            Pawn pawn = thing as Pawn;
            return pawn == null || pawn.Downed || (!asleep && pawn.ThreatDisabled(null)) ? null : FightShots.Ranged(pawn);
        }

        private static Watcher Waker(ThingWithComps thing, Pawn pawn)
        {
            CompWakeUpDormant waker = IsAsleep(thing) ? thing.GetComp<CompWakeUpDormant>() : null;
            CompProperties_WakeUpDormant props = waker == null || !waker.wakeUpIfTargetClose ? null : (CompProperties_WakeUpDormant)waker.props;
            return props == null || !props.wakeUpTargetingParams.CanTarget(pawn) ? null : WakesWithin(thing, props.wakeUpCheckRadius,
                cell => GenSight.LineOfSight(thing.Position, cell, thing.Map));
        }

        private static Watcher Alarm(ThingWithComps thing, Pawn pawn)
        {
            CompSendSignalOnMotion alarm = thing.GetComp<CompSendSignalOnMotion>();
            return alarm == null || alarm.Sent || (alarm.Props.onlyHumanlike && !pawn.RaceProps.Humanlike) ? null
                : WakesWithin(thing, alarm.Props.radius, cell => Senses(thing, cell));
        }

        // As the activator looks for pawns: only where one could walk to it with no closed door between.
        private static bool Senses(Thing alarm, IntVec3 cell)
        {
            return alarm.Map.reachability.CanReach(alarm.Position, cell, PathEndMode.OnCell, TraverseParms.For(TraverseMode.NoPassClosedDoors));
        }

        private static Watcher WakesWithin(Thing thing, float radius, Func<IntVec3, bool> notices)
        {
            return new Watcher
            {
                Thing = thing,
                Reach = radius,
                Asleep = true,
                Wakes = true,
                Covers = cell => cell.InHorDistOf(thing.Position, radius) && notices(cell)
            };
        }
    }
}
