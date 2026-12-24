using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RimWorld.Planet;
using RiMCP.Read;
using RiMCP.Util;
using Verse;

namespace RiMCP.Command
{
    // What a launch sends off. Each kind has its own fuel and range, its own list of arrivals, and its
    // own way of leaving; LaunchFlight does the rest. Why: docs/DESIGN.md#transport-pods-and-shuttles
    internal abstract class LaunchCraft
    {
        private const string Uncontrolled = "The colony does not choose where this shuttle goes. Load it here; list_gizmos has the button that sends it, if there is one.";

        public abstract PlanetTile Tile { get; }
        // What the log and the game's targeting count as selected, or null for a caravan.
        public abstract Thing Thing { get; }
        public abstract float Fuel { get; }
        // Whether it can be flown home again, which takes fuel.
        public abstract bool Returns { get; }
        public abstract bool Loaded { get; }
        public abstract string[] StillToLoad { get; }
        public abstract IEnumerable<Pawn> People { get; }
        public abstract bool Launched { get; }

        // Why it cannot take off now, wherever it is going, or null.
        public abstract string NotReady();
        public abstract float FuelNeeded(int distance, PlanetLayer layer);
        public abstract int RangeNow(PlanetLayer layer);
        public abstract int RangeEver(PlanetLayer layer);
        // The menu the game shows for a tile. Each option launches through launch.
        public abstract List<FloatMenuOption> Options(PlanetTile tile, Action<PlanetTile, TransportersArrivalAction> launch);
        public abstract void Launch(PlanetTile to, TransportersArrivalAction arrival);

        public static LaunchCraft Of(List<CompTransporter> pods)
        {
            if (pods[0].Launchable != null)
            {
                return new PodCraft(pods);
            }
            return WaitingShuttle.Waits(pods[0].Shuttle) ? new WaitingShuttle(pods[0]) : (LaunchCraft)null;
        }

        public static LaunchCraft Require(List<CompTransporter> pods)
        {
            return Of(pods) ?? throw new CommandException(HttpStatus.Conflict, Uncontrolled);
        }

        public static LaunchCraft Require(Caravan caravan)
        {
            return caravan.Shuttle != null ? new CaravanCraft(caravan) : throw new CommandException(HttpStatus.Conflict, "This caravan has no shuttle.");
        }

        // Why these pods cannot launch, for a list of them.
        public static string Refusal(CompTransporter pod)
        {
            LaunchCraft craft = Of(new List<CompTransporter> { pod });
            return craft == null ? Uncontrolled : craft.NotReady();
        }

        public static string[] LeftToLoad(IEnumerable<CompTransporter> pods)
        {
            return pods.Where(pod => pod.leftToLoad != null).SelectMany(pod => pod.leftToLoad)
                .Where(group => group.CountToTransfer != 0 && group.HasAnyThing)
                .Select(group => GameText.Clean(group.AnyThing.LabelCapNoCount) + " x" + group.CountToTransfer).ToArray();
        }

        protected static string Refusal(AcceptanceReport ready)
        {
            if (ready.Accepted)
            {
                return null;
            }
            return string.IsNullOrEmpty(ready.Reason) ? "The game does not allow a launch now." : GameText.Clean(ready.Reason);
        }
    }

    // Transport pods in one group, or the colony's own shuttle standing on a map.
    internal class PodCraft : LaunchCraft
    {
        private static readonly MethodInfo OptionsAt = typeof(CompLaunchable).GetMethod("GetTransportersFloatMenuOptionsAt", BindingFlags.Instance | BindingFlags.NonPublic);

        private readonly List<CompTransporter> pods;
        protected readonly CompLaunchable Launchable;

        public PodCraft(List<CompTransporter> pods)
        {
            this.pods = pods;
            Launchable = pods[0].Launchable;
        }

        public override PlanetTile Tile
        {
            get { return Launchable.parent.Tile; }
        }

        public override Thing Thing
        {
            get { return Launchable.parent; }
        }

        public override float Fuel
        {
            get { return pods.Min(pod => FuelOf(pod.Launchable)); }
        }

        public override bool Returns
        {
            get { return pods[0].Shuttle != null; }
        }

        public override bool Loaded
        {
            get { return pods[0].LoadingInProgressOrReadyToLaunch; }
        }

        public override string[] StillToLoad
        {
            get { return LeftToLoad(pods); }
        }

        public override IEnumerable<Pawn> People
        {
            get { return pods.SelectMany(pod => pod.innerContainer).OfType<Pawn>(); }
        }

        public override bool Launched
        {
            get { return Launchable.lastLaunchTick == Find.TickManager.TicksGame; }
        }

        // No limit for one that burns none. A pod off its launcher reads as empty, as in the game.
        public static float FuelOf(CompLaunchable launchable)
        {
            bool burnsNone = launchable == null || launchable.Refuelable == null && !(launchable is CompLaunchable_TransportPod);
            return burnsNone ? float.PositiveInfinity : launchable.FuelLevel;
        }

        public override string NotReady()
        {
            return Refusal(Launchable.CanLaunch());
        }

        public override float FuelNeeded(int distance, PlanetLayer layer)
        {
            return Launchable.FuelNeededToLaunchAtDist(distance, layer);
        }

        public override int RangeNow(PlanetLayer layer)
        {
            return Launchable.MaxLaunchDistanceAtFuelLevel(Fuel, layer);
        }

        public override int RangeEver(PlanetLayer layer)
        {
            return Launchable.MaxLaunchDistanceEver(layer);
        }

        public override List<FloatMenuOption> Options(PlanetTile tile, Action<PlanetTile, TransportersArrivalAction> launch)
        {
            if (OptionsAt == null)
            {
                throw new CommandException(HttpStatus.Conflict, "Choosing what pods do on arrival is unavailable on this game build.");
            }
            return ((IEnumerable<FloatMenuOption>)OptionsAt.Invoke(Launchable, new object[] { tile, launch, Returns })).ToList();
        }

        public override void Launch(PlanetTile to, TransportersArrivalAction arrival)
        {
            Launchable.TryLaunch(to, arrival);
        }
    }

    // The shuttle a caravan travels with. The caravan itself is the load.
    internal sealed class CaravanCraft : PodCraft
    {
        private readonly Caravan caravan;

        public CaravanCraft(Caravan caravan) : base(new List<CompTransporter> { caravan.Shuttle.TransporterComp })
        {
            this.caravan = caravan;
        }

        public override PlanetTile Tile
        {
            get { return caravan.Tile; }
        }

        public override Thing Thing
        {
            get { return null; }
        }

        public override IEnumerable<Pawn> People
        {
            get { return caravan.PawnsListForReading; }
        }

        public override string NotReady()
        {
            return Refusal(CaravanShuttleUtility.CanLaunchCaravanShuttle(caravan));
        }

        public override void Launch(PlanetTile to, TransportersArrivalAction arrival)
        {
            CaravanShuttleUtility.LaunchShuttle(caravan, to, arrival);
        }
    }

    // A shuttle called with a royal permit, waiting to be told where to go. It burns nothing and flies
    // only so far.
    internal sealed class WaitingShuttle : LaunchCraft
    {
        private static readonly MethodInfo LaunchJob = typeof(ShipJob_Wait).GetMethod("Launch", BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(PlanetTile), typeof(TransportersArrivalAction) }, null);

        private readonly CompTransporter pod;
        private readonly TransportShip ship;
        private readonly ShipJob waiting;

        public WaitingShuttle(CompTransporter pod)
        {
            this.pod = pod;
            ship = pod.Shuttle.shipParent;
            waiting = ship.curJob;
        }

        public static bool Waits(CompShuttle shuttle)
        {
            return LaunchJob != null && shuttle != null && shuttle.permitShuttle && shuttle.shipParent?.curJob is ShipJob_Wait;
        }

        public override PlanetTile Tile
        {
            get { return pod.parent.Tile; }
        }

        public override Thing Thing
        {
            get { return pod.parent; }
        }

        public override float Fuel
        {
            get { return float.PositiveInfinity; }
        }

        public override bool Returns
        {
            get { return false; }
        }

        public override bool Loaded
        {
            get { return pod.LoadingInProgressOrReadyToLaunch; }
        }

        public override string[] StillToLoad
        {
            get { return LeftToLoad(new[] { pod }); }
        }

        public override IEnumerable<Pawn> People
        {
            get { return pod.innerContainer.OfType<Pawn>(); }
        }

        public override bool Launched
        {
            get { return ship.curJob != waiting; }
        }

        public override string NotReady()
        {
            return Loaded && pod.innerContainer.Any ? null : "Nothing is aboard yet. Load it first.";
        }

        public override float FuelNeeded(int distance, PlanetLayer layer)
        {
            return 0f;
        }

        public override int RangeNow(PlanetLayer layer)
        {
            return ship.def.maxLaunchDistance;
        }

        public override int RangeEver(PlanetLayer layer)
        {
            return ship.def.maxLaunchDistance;
        }

        public override List<FloatMenuOption> Options(PlanetTile tile, Action<PlanetTile, TransportersArrivalAction> launch)
        {
            return CompLaunchable.GetOptionsForTile(tile, Gen.YieldSingle((IThingHolder)pod), launch).ToList();
        }

        public override void Launch(PlanetTile to, TransportersArrivalAction arrival)
        {
            LaunchJob.Invoke(waiting, new object[] { to, arrival });
        }
    }
}
