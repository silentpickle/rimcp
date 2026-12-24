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

        private readonly LaunchCraft craft;
        private readonly PlanetTile tile;
        private readonly WorldObject target;
        private readonly int distance;

        public LaunchFlight(LaunchCraft craft, PlanetTile tile, WorldObject target)
        {
            this.craft = craft;
            this.tile = tile;
            this.target = target;
            distance = Find.WorldGrid.TraversalDistanceBetween(craft.Tile, tile, passImpassable: true, int.MaxValue, canTraverseLayers: true);
        }

        public Map LandingMap
        {
            get { return Find.WorldObjects.MapParentAt(tile)?.Map; }
        }

        private float FuelNeeded
        {
            get { return craft.FuelNeeded(distance, tile.Layer); }
        }

        // Why these pods cannot fly there now, in the game's words, or null.
        public string Refusal()
        {
            string notReady = craft.NotReady();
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
            string key = RangeRefusal(distance, craft.RangeNow(tile.Layer), craft.RangeEver(tile.Layer));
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
            bool loaded = craft.Loaded;
            float fuel = craft.Fuel;
            object[] arrivals = loaded ? craft.Options(tile, null).Select(DescribeOption).ToArray() : null;
            string refusal = Refusal() ?? (arrivals?.Length == 0 ? NothingThere : null);
            return Dto.Obj(
                Dto.Field("targetTile", ReadUtil.TileId(tile)),
                Dto.Field("target", target?.LabelCap),
                Dto.Field("accepted", refusal == null),
                Dto.Field("blockedBy", refusal),
                Dto.Field("tilesAway", Finite(distance)),
                Dto.Field("rangeNow", Range(fuel, craft.RangeNow(tile.Layer))),
                Dto.Field("fuelNeeded", Finite(FuelNeeded)),
                Dto.Field("fuel", Finite(fuel)),
                Dto.Field("stillToLoad", craft.StillToLoad),
                Dto.Field("warning", NoWayBack() ? GameText.Clean("ConfirmShuttleNotEnoughFuelToReturn".Translate(fuel, FuelNeeded * ThereAndBack).Resolve()) : null),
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
            return craft.Returns && craft.Fuel < FuelNeeded * ThereAndBack && target?.Faction?.IsPlayer != true;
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

        // The tile such an option lands on, kept beside the arrival; null when it keeps none.
        internal static PlanetTile? ArrivalTile(Delegate action)
        {
            object closure = action?.Target;
            FieldInfo tile = closure?.GetType().GetFields().FirstOrDefault(field => field.FieldType == typeof(PlanetTile));
            return tile == null ? (PlanetTile?)null : (PlanetTile)tile.GetValue(closure);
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
            string[] pawns = craft.People.Select(ReadUtil.PawnName).ToArray();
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
        public Dictionary<string, object> Launch(string arrival, AimList cell, LaunchConsent consent)
        {
            string refusal = Refusal() ?? Unloaded(craft.StillToLoad, consent.LeaveBehind);
            if (refusal != null)
            {
                throw new CommandException(HttpStatus.Conflict, refusal);
            }
            List<FloatMenuOption> options = craft.Options(tile, (to, action) =>
            {
                Require(consent, RiskOf(action?.GetType(), action == null));
                craft.Launch(to, action);
            });
            FloatMenuOption option = options[Choose(options.Select(each => GameText.Clean(each.Label)).ToArray(), arrival)];
            Require(consent, RiskOf(ArrivalType(option.action), IsLoss(option)));
            return Fly(option, cell);
        }

        // The game shows the map it launches from or lands on; the player goes back to their own view.
        private Dictionary<string, object> Fly(FloatMenuOption option, AimList cell)
        {
            string label = GameText.Clean(option.Label);
            PlayerView view = PlayerView.Now();
            var data = Dto.Obj(Dto.Field("arrival", label), Dto.Field("targetTile", ReadUtil.TileId(tile)), Dto.Field("tilesAway", Finite(distance)));
            string message;
            bool answered = Targets.Captured(() =>
            {
                Press.Execute(data, GameActions.Of(new[] { typeof(CompLaunchable) }), LaunchService.CommitTool, label, craft.Thing, cell, () => PressUnseen(option.action, view));
                return craft.Launched || data.ContainsKey("dialogs");
            }, out message);
            if (!answered)
            {
                throw new CommandException(HttpStatus.Conflict, message ?? TargetingRefusal(data) ?? "The game did not launch.");
            }
            data["launched"] = craft.Launched;
            return data;
        }

        // Changing maps clears what is selected, so the player's map comes back while the pods still are,
        // before the player's own selection does. When it asks for a cell, Press does the same.
        private static void PressUnseen(Action launch, PlayerView view)
        {
            try
            {
                launch();
            }
            finally
            {
                if (!Targets.Active())
                {
                    view?.Restore();
                }
            }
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
