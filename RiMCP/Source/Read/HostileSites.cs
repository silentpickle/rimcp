using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace RiMCP.Read
{
    // How close a hostile thing is to attacking, from least to most urgent.
    internal enum HostileState { Disabled, Dormant, Countdown, Active }

    // One hostile building that can attack or wake others, or one sleeping hostile pawn.
    internal sealed class HostileThing
    {
        public string Id;
        public string Def;
        public string Label;
        public string Faction;
        public IntVec3 Cell;
        public HostileState State;
        public int? TicksLeft;
        // How far a turret shoots; null for anything else.
        public float? Range;
        // Whether an awake turret can hit a cell now; null for anything else.
        public System.Func<IntVec3, bool> Covers;
        // How close someone may come before it wakes or wakes others; null when closeness does nothing.
        public float? WakesWithin;
        // Attacks by itself, unlike a climate adjuster or an activator.
        public bool Attacks;
    }

    // Hostile things close together, such as one mechanoid cluster, turret nest or infestation.
    // Why: docs/DESIGN.md#hostile-sites
    internal sealed class HostileSite
    {
        private const int CellsPerKind = 8;

        public readonly List<HostileThing> Things;

        public HostileSite(IEnumerable<HostileThing> things)
        {
            Things = things.ToList();
        }

        public List<IntVec3> Cells
        {
            get { return Things.Select(thing => thing.Cell).Distinct().ToList(); }
        }

        public HostileState State
        {
            get { return HostileSites.StateOf(Things); }
        }

        // The soonest countdown in the site; null when none is running.
        public int? TicksLeft
        {
            get { return Things.Where(thing => thing.State == HostileState.Countdown).Min(thing => thing.TicksLeft); }
        }

        public DangerLevel Level
        {
            get { return HostileSites.LevelOf(State, TicksLeft); }
        }

        public object ToDto(Map map, bool everyThing)
        {
            Dictionary<string, object> dto = Brief(map);
            dto["bounds"] = CellGroups.Bounds(Cells);
            dto["contents"] = everyThing
                ? Things.Select(Describe).ToArray()
                : Things.GroupBy(thing => new { thing.Def, thing.State }).Select(kind => DescribeKind(kind.ToList())).ToArray();
            return dto;
        }

        // Without its contents, for the danger row.
        public Dictionary<string, object> Brief(Map map)
        {
            List<IntVec3> cells = Cells;
            return Dto.Obj(
                Dto.Field("kind", "hostileSite"),
                Dto.Field("state", HostileSites.StateName(State)),
                Dto.Field("ticksLeft", TicksLeft),
                Dto.Field("faction", Things.Select(thing => thing.Faction).FirstOrDefault(faction => faction != null)),
                Dto.Field("things", Things.Count),
                Dto.Field("turrets", Nonzero(Things.Count(thing => thing.Range != null))),
                Dto.Field("turretRange", Things.Max(thing => thing.Range)),
                Dto.Field("wakesWithin", Things.Max(thing => thing.WakesWithin)),
                Dto.Field("inReach", InReach(map)),
                Dto.Field("position", ReadUtil.Cell(cells[0])),
                Dto.Field("nearestColonyBuilding", CellGroups.NearestColonyBuilding(map, cells)?.ToDto()));
        }

        // The colony's people a turret here can hit where they stand, or null when there is none.
        private object[] InReach(Map map)
        {
            List<HostileThing> guns = Things.Where(thing => thing.Covers != null).ToList();
            object[] people = guns.Count == 0 ? System.Array.Empty<object>() : map.mapPawns.FreeColonistsSpawned
                .Where(pawn => guns.Any(gun => gun.Covers(pawn.Position)))
                .Select(pawn => DangerSnapshot.PawnExample(pawn, Dto.Field("position", ReadUtil.Cell(pawn.Position)))).ToArray();
            return people.Length == 0 ? null : people;
        }

        private static object Describe(HostileThing thing)
        {
            return Dto.Obj(
                Dto.Field("id", thing.Id),
                Dto.Field("def", thing.Def),
                Dto.Field("label", thing.Label),
                Dto.Field("state", HostileSites.StateName(thing.State)),
                Dto.Field("ticksLeft", thing.TicksLeft),
                Dto.Field("range", thing.Range),
                Dto.Field("position", ReadUtil.Cell(thing.Cell)));
        }

        private static Dictionary<string, object> DescribeKind(List<HostileThing> kind)
        {
            return Dto.Obj(
                Dto.Field("def", kind[0].Def),
                Dto.Field("label", kind[0].Label),
                Dto.Field("count", kind.Count),
                Dto.Field("state", HostileSites.StateName(kind[0].State)),
                Dto.Field("ticksLeft", kind.Min(thing => thing.TicksLeft)),
                Dto.Field("range", kind.Max(thing => thing.Range)),
                Dto.Field("wakesWithin", kind.Max(thing => thing.WakesWithin)),
                Dto.Field("cells", kind.Take(CellsPerKind).Select(thing => ReadUtil.Cell(thing.Cell)).ToArray()));
        }

        private static int? Nonzero(int count)
        {
            return count == 0 ? (int?)null : count;
        }
    }

    internal static class HostileSites
    {
        // RimMCP's grouping distance, not a game number: things this close along x or z are one site.
        public const int JoinDistance = 12;
        // A countdown shorter than this is as urgent as an attack.
        public const int SoonTicks = GenDate.TicksPerDay;

        // In HostileState's order.
        private static readonly string[] StateNames = { "disabled", "dormant", "countdown", "active" };

        // Every site the player can see, the most urgent first.
        public static List<HostileSite> Of(Map map)
        {
            List<HostileThing> things = HostileBuildings(map).Concat(SleepingPawns(map)).Concat(Cocoons(map).Where(cocoon => PlayerSight.Sees(map, cocoon))).Select(Describe).ToList();
            return Join(things).Where(site => !IsSpent(site.State, site.Things.Any(thing => thing.Attacks))).OrderByDescending(site => site.Level).ThenByDescending(site => site.Things.Count).ToList();
        }

        public static List<HostileSite> Join(List<HostileThing> things)
        {
            ILookup<IntVec3, HostileThing> byCell = things.ToLookup(thing => thing.Cell);
            return CellGroups.Group(things.Select(thing => thing.Cell), JoinDistance)
                .Select(cells => new HostileSite(cells.SelectMany(cell => byCell[cell])))
                .ToList();
        }

        // What attacks by itself decides the state: a cluster's climate adjuster runs while its turrets sleep.
        public static HostileState StateOf(IEnumerable<HostileThing> things)
        {
            List<HostileThing> all = things.ToList();
            if (all.Any(thing => thing.Attacks && thing.State == HostileState.Active))
            {
                return HostileState.Active;
            }
            List<HostileState> waiting = all.Select(thing => thing.State).Where(state => state == HostileState.Dormant || state == HostileState.Countdown).ToList();
            return waiting.Count > 0 ? waiting.Max() : all.Max(thing => thing.State);
        }

        // Nothing left that could do harm, such as the activator of a cluster that has been destroyed.
        public static bool IsSpent(HostileState state, bool anyAttacks)
        {
            return state == HostileState.Disabled && !anyAttacks;
        }

        // An unpowered turret or unmanned mortar is listed, but is no danger as it stands.
        public static DangerLevel LevelOf(HostileState state, int? ticksLeft)
        {
            if (state == HostileState.Disabled)
            {
                return DangerLevel.None;
            }
            bool soon = state == HostileState.Countdown && ticksLeft < SoonTicks;
            return state == HostileState.Active || soon ? DangerLevel.Major : DangerLevel.Minor;
        }

        public static string StateName(HostileState state)
        {
            return StateNames[(int)state];
        }

        private static IEnumerable<Thing> HostileBuildings(Map map)
        {
            return map.listerBuildings.allBuildingsNonColonist
                .Where(building => CanAttackOrWake(building) && building.HostileTo(Faction.OfPlayer) && !building.Position.Fogged(map));
        }

        private static IEnumerable<Thing> SleepingPawns(Map map)
        {
            return map.mapPawns.AllPawnsSpawned.Where(pawn => IsSleeping(pawn) && PawnReadService.Visible(map, pawn));
        }

        // Insect cocoons: the game defines them as buildings but makes them plain things, so no list of buildings has them.
        internal static IEnumerable<ThingWithComps> Cocoons(Map map)
        {
            return map.listerThings.ThingsInGroup(ThingRequestGroup.WakeUpDormant).OfType<ThingWithComps>()
                .Where(thing => !(thing is Building) && !(thing is Pawn) && thing.HostileTo(Faction.OfPlayer));
        }

        // A hostile pawn that is dormant, as a cluster's or an ancient complex's mechanoids are.
        public static bool IsSleeping(Pawn pawn)
        {
            CompCanBeDormant dormant = pawn.TryGetComp<CompCanBeDormant>();
            return dormant != null && !dormant.Awake && pawn.HostileTo(Faction.OfPlayer);
        }

        // Turrets and hives, the game's own mech cluster threats, and anything that sleeps, counts
        // down, watches for movement or changes the weather. Walls and furniture are left out.
        private static bool CanAttackOrWake(Building building)
        {
            return building is IAttackTarget
                || GenHostility.IsDefMechClusterThreat(building.def)
                || (building.AllComps != null && building.AllComps.Any(IsThreatComp));
        }

        private static bool IsThreatComp(ThingComp comp)
        {
            return comp is CompCanBeDormant || comp is CompSendSignalOnCountdown || comp is CompSendSignalOnMotion
                || comp is CompCauseGameCondition || comp is CompSpawnerPawn;
        }

        private static HostileThing Describe(Thing thing)
        {
            int? ticksLeft = TicksLeft(thing);
            HostileState state = ticksLeft != null ? HostileState.Countdown : StateNow(thing);
            Verb gun = (thing as Building_Turret)?.AttackVerb;
            return new HostileThing
            {
                Id = ReadUtil.ThingId(thing),
                Def = thing.def.defName,
                Label = ReadUtil.DefLabel(thing.def),
                Faction = thing.Faction?.Name,
                Cell = thing.Position,
                State = state,
                TicksLeft = ticksLeft,
                Range = gun?.EffectiveRange,
                Covers = gun == null || state != HostileState.Active || gun.ProjectileFliesOverhead() ? null : (System.Func<IntVec3, bool>)(cell => gun.CanHitTargetFrom(thing.Position, cell)),
                WakesWithin = WakeRadius(thing as ThingWithComps, state),
                Attacks = thing is IAttackTarget
            };
        }

        private static float? WakeRadius(ThingWithComps thing, HostileState state)
        {
            if (state != HostileState.Dormant)
            {
                return null;
            }
            CompWakeUpDormant waker = thing?.GetComp<CompWakeUpDormant>();
            float? closest = waker == null || !waker.wakeUpIfTargetClose ? (float?)null : ((CompProperties_WakeUpDormant)waker.props).wakeUpCheckRadius;
            return closest ?? thing?.GetComp<CompSendSignalOnMotion>()?.Props.radius;
        }

        private static HostileState StateNow(Thing thing)
        {
            CompCanBeDormant dormant = thing.TryGetComp<CompCanBeDormant>();
            CompSendSignalOnMotion motion = thing.TryGetComp<CompSendSignalOnMotion>();
            if ((dormant != null && !dormant.Awake) || (motion != null && !motion.Sent))
            {
                return HostileState.Dormant;
            }
            bool spent = motion != null || thing.TryGetComp<CompSendSignalOnCountdown>() != null;
            bool disabled = thing is IAttackTarget target && target.ThreatDisabled(null);
            return spent || disabled ? HostileState.Disabled : HostileState.Active;
        }

        // Ticks until it wakes, starts, or wakes the others, or null when no countdown is running.
        private static int? TicksLeft(Thing thing)
        {
            return WakeTicks(thing.TryGetComp<CompCanBeDormant>())
                ?? SignalTicks(thing.TryGetComp<CompSendSignalOnCountdown>())
                ?? StartTicks(thing, thing.TryGetComp<CompInitiatable>());
        }

        private static int? WakeTicks(CompCanBeDormant dormant)
        {
            return dormant == null || dormant.Awake || dormant.wakeUpOnTick == int.MinValue
                ? (int?)null
                : dormant.wakeUpOnTick - Find.TickManager.TicksGame;
        }

        private static int? SignalTicks(CompSendSignalOnCountdown countdown)
        {
            return countdown == null || countdown.ticksLeft <= 0 ? (int?)null : countdown.ticksLeft;
        }

        private static int? StartTicks(Thing thing, CompInitiatable start)
        {
            if (start == null || start.Initiated)
            {
                return null;
            }
            int delay = start.initiationDelayTicksOverride > 0
                ? start.initiationDelayTicksOverride
                : ((CompProperties_Initiatable)start.props).initiationDelayTicks;
            return thing.spawnedTick + delay - Find.TickManager.TicksGame;
        }
    }
}
