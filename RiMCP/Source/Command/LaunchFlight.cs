using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RiMCP.Read;
using RiMCP.Util;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace RiMCP.Command
{
    // Where loaded pods or a shuttle can fly, and what the game offers to do on arrival.
    // Why: docs/DESIGN.md#transport-pods-and-shuttles
    internal sealed class LaunchFlight
    {
        private const string NothingThere = "The game offers nothing to do there: nobody can land on that tile, or nothing aboard could go on from it.";
        private const string TooFar = "TransportPodDestinationBeyondMaximumRange";
        private const string TooLittleFuel = "TransportPodNotEnoughFuel";
        private const int ThereAndBack = 2;
        private static readonly MethodInfo OptionsAt = typeof(CompLaunchable).GetMethod("GetTransportersFloatMenuOptionsAt", BindingFlags.Instance | BindingFlags.NonPublic);

        private const string Uncontrolled = "The colony does not choose where this shuttle goes. Load it here; list_gizmos has the button that sends it, if there is one.";

        private readonly List<CompTransporter> pods;
        private readonly CompLaunchable launchable;
        private readonly PlanetTile tile;
        private readonly WorldObject target;
        private readonly int distance;

        public LaunchFlight(List<CompTransporter> pods, PlanetTile tile, WorldObject target)
        {
            this.pods = pods;
            this.tile = tile;
            this.target = target;
            launchable = pods[0].Launchable ?? throw new CommandException(HttpStatus.Conflict, Uncontrolled);
            distance = Find.WorldGrid.TraversalDistanceBetween(launchable.parent.Tile, tile, passImpassable: true, int.MaxValue, canTraverseLayers: true);
        }

        public Map LandingMap
        {
            get { return Find.WorldObjects.MapParentAt(tile)?.Map; }
        }

        private bool IsShuttle
        {
            get { return pods[0].Shuttle != null; }
        }

        private float Fuel
        {
            get { return pods.Min(pod => FuelOf(pod.Launchable)); }
        }

        private float FuelNeeded
        {
            get { return launchable.FuelNeededToLaunchAtDist(distance, tile.Layer); }
        }

        // No limit for one that burns none. A pod off its launcher reads as empty, as in the game.
        public static float FuelOf(CompLaunchable launchable)
        {
            bool burnsNone = launchable == null || launchable.Refuelable == null && !(launchable is CompLaunchable_TransportPod);
            return burnsNone ? float.PositiveInfinity : launchable.FuelLevel;
        }

        // Why it cannot take off now, wherever it is going, or null.
        public static string NotReady(CompLaunchable launchable)
        {
            if (launchable == null)
            {
                return Uncontrolled;
            }
            AcceptanceReport ready = launchable.CanLaunch();
            if (ready.Accepted)
            {
                return null;
            }
            return string.IsNullOrEmpty(ready.Reason) ? "The game does not allow a launch now." : GameText.Clean(ready.Reason);
        }

        public string[] StillToLoad
        {
            get { return LeftToLoad(pods); }
        }

        public static string[] LeftToLoad(IEnumerable<CompTransporter> pods)
        {
            return pods.Where(pod => pod.leftToLoad != null).SelectMany(pod => pod.leftToLoad)
                .Where(group => group.CountToTransfer != 0 && group.HasAnyThing)
                .Select(group => GameText.Clean(group.AnyThing.LabelCapNoCount) + " x" + group.CountToTransfer).ToArray();
        }

        // Why these pods cannot fly there now, in the game's words, or null.
        public string Refusal()
        {
            string notReady = NotReady(launchable);
            if (notReady != null)
            {
                return notReady;
            }
            if (target != null && !target.def.validLaunchTarget)
            {
                return GameText.Clean("MessageWorldObjectIsInvalid".Translate(target.Named("OBJECT")).Resolve());
            }
            if (ModsConfig.OdysseyActive && target != null && target.RequiresSignalJammerToReach)
            {
                return "It takes a signal jammer to reach that place.";
            }
            string key = RangeRefusal(distance, launchable.MaxLaunchDistanceAtFuelLevel(Fuel, tile.Layer), launchable.MaxLaunchDistanceEver(tile.Layer));
            return key == null ? null : GameText.Clean(key.Translate().Resolve());
        }

        // The game's text for a distance out of reach, with this fuel or with any, or null.
        internal static string RangeRefusal(int distance, int rangeNow, int rangeEver)
        {
            // The game measures a place with no way to it as int.MaxValue away.
            if (distance == int.MaxValue || distance > rangeEver)
            {
                return TooFar;
            }
            return distance > rangeNow ? TooLittleFuel : null;
        }

        public Dictionary<string, object> Describe()
        {
            bool loaded = pods[0].LoadingInProgressOrReadyToLaunch;
            object[] arrivals = loaded ? Options(null).Select(DescribeOption).ToArray() : null;
            string refusal = Refusal() ?? (arrivals?.Length == 0 ? NothingThere : null);
            return Dto.Obj(
                Dto.Field("targetTile", ReadUtil.TileId(tile)),
                Dto.Field("target", target?.LabelCap),
                Dto.Field("accepted", refusal == null),
                Dto.Field("blockedBy", refusal),
                Dto.Field("tilesAway", Finite(distance)),
                Dto.Field("rangeNow", Range(Fuel, launchable.MaxLaunchDistanceAtFuelLevel(Fuel, tile.Layer))),
                Dto.Field("fuelNeeded", Finite(FuelNeeded)),
                Dto.Field("fuel", Finite(Fuel)),
                Dto.Field("stillToLoad", StillToLoad),
                Dto.Field("warning", NoWayBack() ? GameText.Clean("ConfirmShuttleNotEnoughFuelToReturn".Translate(Fuel, FuelNeeded * ThereAndBack).Resolve()) : null),
                Dto.Field("arrivals", arrivals),
                Dto.Field("arrivalsNote", loaded ? null : "What can be done on arrival depends on the load. Load, then preview again."));
        }

        // Ranges and fuel are unlimited for some pods, which a reply cannot carry as a number.
        internal static object Finite(double value)
        {
            return double.IsInfinity(value) || value >= int.MaxValue ? null : (object)value;
        }

        // The game's range for an empty tank is no limit at all, the same as for a pod that burns nothing.
        internal static object Range(float fuel, int gameRange)
        {
            return fuel > 0 ? Finite(gameRange) : 0;
        }

        private bool NoWayBack()
        {
            return IsShuttle && Fuel < FuelNeeded * ThereAndBack && target?.Faction?.IsPlayer != true;
        }

        // The menu the game shows for this tile. Each option launches through launch.
        public List<FloatMenuOption> Options(Action<PlanetTile, TransportersArrivalAction> launch)
        {
            if (OptionsAt == null)
            {
                throw new CommandException(HttpStatus.Conflict, "Choosing what pods do on arrival is unavailable on this game build.");
            }
            return ((IEnumerable<FloatMenuOption>)OptionsAt.Invoke(launchable, new object[] { tile, launch, IsShuttle })).ToList();
        }

        private object DescribeOption(FloatMenuOption option)
        {
            LaunchRisk risk = RiskOf(ArrivalType(option.action), IsLoss(option));
            return Dto.Obj(
                Dto.Field("arrival", GameText.Clean(option.Label)),
                Dto.Field("unavailable", option.Disabled ? (bool?)true : null),
                Dto.Field("needsCell", IsLanding(option) ? "Give x and z on map " + LandingMap.uniqueID + "." : null),
                Dto.Field("war", risk.War),
                Dto.Field("loses", risk.Loses),
                Dto.Field("toGoAhead", risk.Loses == null ? null : "Pass loseContents true."));
        }

        private static bool IsLoss(FloatMenuOption option)
        {
            return option.Label == "TransportPodsContentsWillBeLost".Translate();
        }

        private bool IsLanding(FloatMenuOption option)
        {
            return LandingMap != null && option.Label == "LandInExistingMap".Translate(LandingMap.Parent.Label);
        }

        // The arrival an option makes: the game builds most options from a method generic in it.
        internal static Type ArrivalType(Delegate action)
        {
            Type closure = action?.Target?.GetType();
            return closure == null || !closure.IsGenericType ? null
                : closure.GetGenericArguments().FirstOrDefault(typeof(TransportersArrivalAction).IsAssignableFrom);
        }

        // What an arrival costs that can't be undone. No arrival means the load is lost where it lands.
        public LaunchRisk RiskOf(Type arrival, bool lost)
        {
            if (lost)
            {
                return new LaunchRisk { Loses = "Everyone and everything aboard is lost." };
            }
            if (arrival == typeof(TransportersArrivalAction_GiveGift))
            {
                return new LaunchRisk { Loses = GivenAway() };
            }
            WorldObject attacked = Attacked(arrival);
            return new LaunchRisk { War = attacked == null ? null : WarDeclaration.Describe(attacked) };
        }

        private string GivenAway()
        {
            string[] pawns = pods.SelectMany(pod => pod.innerContainer).OfType<Pawn>().Select(ReadUtil.PawnName).ToArray();
            return pawns.Length == 0 ? null : "These go to the faction with the gift: " + string.Join(", ", pawns) + ".";
        }

        // What an arrival attacks, or null. The options are the tile's, so what stands there counts,
        // even when the flight was asked for by something else on it, such as a caravan.
        private WorldObject Attacked(Type arrival)
        {
            if (arrival == typeof(TransportersArrivalAction_VisitSite))
            {
                Site site = Find.WorldObjects.SiteAt(tile);
                return WarDeclaration.EnteringIsAttack(site) ? site : null;
            }
            if (arrival != typeof(TransportersArrivalAction_AttackSettlement) && arrival != typeof(TransportersArrivalAction_TransportShip))
            {
                return null;
            }
            Settlement settlement = Find.WorldObjects.SettlementAt(tile);
            return WarDeclaration.CanTarget(settlement) ? settlement : null;
        }

        // Presses the arrival chosen. A question the game asks first comes back in dialogs.
        public Dictionary<string, object> Launch(string arrival, LocalTargetInfo cell, LaunchConsent consent)
        {
            string refusal = Refusal() ?? Unloaded(StillToLoad, consent.LeaveBehind);
            if (refusal != null)
            {
                throw new CommandException(HttpStatus.Conflict, refusal);
            }
            List<FloatMenuOption> options = Options((to, action) =>
            {
                Require(consent, RiskOf(action?.GetType(), action == null));
                launchable.TryLaunch(to, action);
            });
            FloatMenuOption option = options[Choose(options.Select(each => GameText.Clean(each.Label)).ToArray(), arrival)];
            Require(consent, RiskOf(ArrivalType(option.action), IsLoss(option)));
            return Fly(option, cell);
        }

        private Dictionary<string, object> Fly(FloatMenuOption option, LocalTargetInfo cell)
        {
            string label = GameText.Clean(option.Label);
            Map shown = Find.CurrentMap;
            var data = Dto.Obj(Dto.Field("arrival", label), Dto.Field("targetTile", ReadUtil.TileId(tile)), Dto.Field("tilesAway", Finite(distance)));
            string message;
            bool answered = Targets.Captured(() =>
            {
                Press.Execute(data, GameActions.Of(new[] { typeof(CompLaunchable) }), LaunchService.CommitTool, label, launchable.parent, LandingMap, cell, option.action);
                return Launched() || data.ContainsKey("dialogs");
            }, out message);
            if (!answered)
            {
                Current.Game.CurrentMap = shown;
                throw new CommandException(HttpStatus.Conflict, message ?? TargetingRefusal(data) ?? "The game did not launch.");
            }
            data["launched"] = Launched();
            return data;
        }

        private bool Launched()
        {
            return launchable.lastLaunchTick == Find.TickManager.TicksGame;
        }

        private static string TargetingRefusal(Dictionary<string, object> data)
        {
            object targeting;
            return data.TryGetValue("targeting", out targeting) && targeting is Dictionary<string, object> given ? given["reason"] as string : null;
        }

        internal static string Unloaded(string[] left, bool leaveBehind)
        {
            return left.Length == 0 || leaveBehind ? null
                : "Not everything is aboard yet: " + string.Join(", ", left) + ". Advance time, or pass leaveBehind true to launch without it.";
        }

        // The index of the option chosen by its label; the only one there is needs no choosing.
        internal static int Choose(string[] labels, string arrival)
        {
            int index = arrival == null && labels.Length == 1 ? 0 : Array.IndexOf(labels, arrival);
            if (index < 0)
            {
                throw new CommandException(HttpStatus.Conflict, labels.Length == 0 ? NothingThere : "Give arrival, one of: " + string.Join("; ", labels) + ".");
            }
            return index;
        }

        private static void Require(LaunchConsent consent, LaunchRisk risk)
        {
            string refusal = WarDeclaration.Refusal(risk.War, consent.DeclareWar)
                ?? (risk.Loses == null || consent.LoseContents ? null : risk.Loses + " Pass loseContents true to launch anyway.");
            if (refusal != null)
            {
                throw new CommandException(HttpStatus.Conflict, refusal);
            }
        }
    }

    // What an arrival costs that can't be taken back; nulls when it costs nothing.
    internal sealed class LaunchRisk
    {
        public Dictionary<string, object> War;
        public string Loses;
    }

    // What the caller agreed to.
    internal sealed class LaunchConsent
    {
        public bool DeclareWar;
        public bool LeaveBehind;
        public bool LoseContents;
    }
}
