using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using RiMCP.Read;
using UnityEngine;
using Verse;
using RiMCP.Util;

namespace RiMCP.Command
{
    // The buttons a caravan shows on the world map when it alone is selected: its own, those of the
    // place it stands at, such as handing over goods a settlement asked for, its members' royal aid,
    // and mods'. Why: docs/DESIGN.md#caravan-orders
    internal static class CaravanButtons
    {
        private const string Subject = "a caravan's button";
        private const string Unknown = "RimMCP does not know this kind of button yet.";

        // What to use instead for a button whose code is in this type, or null where pressing it is
        // enough. Types not named here follow the rules for every other button.
        private static readonly Dictionary<string, string> Origins = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "CaravanMergeUtility", "Merging is an action of order_caravan." },
            { "Settlement", "Attack with set_caravan_route, which asks before it starts a war." }
        };

        private const string OwnActions = "Pause and split are actions of order_caravan.";
        private const string ShuttleLaunch = "Launch with commit_launch, which takes caravanId.";

        // A caravan's own buttons all run in its type, so the method the game made them in tells them apart.
        internal static string CaravanReason(string method)
        {
            if (method != null && method.Contains("GetRefuelGizmo"))
            {
                return null;
            }
            return method != null && method.Contains("GetLaunchGizmo") ? ShuttleLaunch : OwnActions;
        }

        public static object[] Describe(Caravan caravan)
        {
            return CaravanSelection.With(new[] { caravan }, () => Build(caravan).Select(Row).ToArray());
        }

        private static List<Verse.Command> Build(Caravan caravan)
        {
            return caravan.GetGizmos().OfType<Verse.Command>().Where(command => !GameActions.DevelopmentOnly(command.Label)).ToList();
        }

        private static object Row(Verse.Command command)
        {
            string unsupported = Unsupported(command);
            return Dto.Obj(
                Dto.Field("button", Label(command)),
                Dto.Field("on", On(command)),
                Dto.Field("description", unsupported == null ? GameText.Clean(command.Desc) : null),
                Dto.Field("disabledReason", unsupported == null ? DisabledReason(command) : null),
                Dto.Field("unsupported", unsupported));
        }

        private static object On(Verse.Command command)
        {
            return command is Command_Toggle toggle && toggle.isActive != null ? (object)toggle.isActive() : null;
        }

        private static string Label(Verse.Command command)
        {
            return GameText.Clean(command.Label);
        }

        private static string DisabledReason(Verse.Command command)
        {
            if (!command.Disabled)
            {
                return null;
            }
            return string.IsNullOrEmpty(command.disabledReason) ? "Unavailable." : GameText.Clean(command.disabledReason);
        }

        private static string Unsupported(Verse.Command command)
        {
            ActionOrigin origin = GameActions.ForButton(command);
            string reason;
            if (!origin.IsMod && origin.Type == nameof(Caravan))
            {
                return CaravanReason(GameActions.Callback(command)?.Method.Name);
            }
            if (!origin.IsMod && origin.Type != null && Origins.TryGetValue(origin.Type, out reason))
            {
                return reason;
            }
            return origin.Unsupported ?? (command is Command_Action || command is Command_Toggle || command is Command_Ability ? null : Unknown);
        }

        public static CommandResult Press(Caravan caravan, CaravanOrders.OrderBody body)
        {
            return CaravanSelection.With(new[] { caravan }, () => PressNow(caravan, Find(caravan, body.Button.Trim()), body.Aims()));
        }

        private static Verse.Command Find(Caravan caravan, string label)
        {
            List<Verse.Command> found = Build(caravan).Where(command => Label(command) == label).ToList();
            if (found.Count != 1)
            {
                throw new CommandException(found.Count == 0 ? HttpStatus.NotFound : HttpStatus.Conflict,
                    (found.Count == 0 ? "The caravan has no button '" : "The caravan has several buttons '") + label + "' now. Read them with list_caravans and include buttons.");
            }
            string refused = Unsupported(found[0]) ?? DisabledReason(found[0]);
            if (refused != null)
            {
                throw new CommandException(HttpStatus.Conflict, "'" + label + "': " + refused);
            }
            return found[0];
        }

        private static CommandResult PressNow(Caravan caravan, Verse.Command command, AimList aims)
        {
            string label = Label(command);
            Dictionary<string, object> data = Dto.Obj(Dto.Field("caravanId", caravan.ID), Dto.Field("pressed", label));
            ActionOrigin origin = GameActions.ForButton(command);
            RiMCP.Command.Press.Execute(data, origin, CaravanOrders.Tool, Subject, null, aims, () => command.ProcessInput(new Event()));
            PawnActionService.RequireAimTaken(data, origin, label, aims, true);
            data["on"] = On(command);
            RiMCP.Command.Press.Report(data, "Pressed '" + label + "' of " + caravan.LabelCap);
            return new CommandResult(true, data);
        }
    }

    // The world map's selection, which the game's caravan buttons and merging read.
    internal static class CaravanSelection
    {
        // Runs use with exactly these caravans selected, then puts the player's selection back.
        public static T With<T>(IEnumerable<Caravan> caravans, Func<T> use)
        {
            WorldSelector selector = Verse.Find.WorldSelector;
            List<WorldObject> selected = selector.SelectedObjects.ToList();
            PlanetTile tile = selector.SelectedTile;
            try
            {
                selector.ClearSelection();
                caravans.ToList().ForEach(caravan => selector.Select(caravan, false));
                return use();
            }
            finally
            {
                selector.ClearSelection();
                selected.Where(each => !each.Destroyed).ToList().ForEach(each => selector.Select(each, false));
                if (tile.Valid)
                {
                    selector.SelectedTile = tile;
                }
            }
        }
    }
}
