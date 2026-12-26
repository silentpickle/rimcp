using System;
using System.Collections.Generic;
using RiMCP.Bridge;
using Verse;

namespace RiMCP.Command
{
    // Every agent press runs through Execute: a right-click option, a button, a letter's option, or a
    // dialog answer.
    internal static class Press
    {
        public static void Check(ActionOrigin origin)
        {
            if (origin.IsMod && !BridgeRuntime.ModActionsAllowed)
            {
                throw new CommandException(HttpStatus.Forbidden, "Mods' menu options and buttons are off in RimMCP settings (Safety). This one is from " + origin.Mod + ".");
            }
            string off = GameActions.SwitchedOff(origin.StandsFor, BridgeRuntime.Access);
            if (off != null)
            {
                throw new CommandException(HttpStatus.Forbidden, off);
            }
            if (Targets.Active())
            {
                throw new CommandException(HttpStatus.Conflict, "The player is choosing a target in game; try again when they finish.");
            }
        }

        // settle runs once the press has run, even when it failed.
        public static void Execute(Dictionary<string, object> data, ActionOrigin origin, string tool, string subject, Thing selected, AimList aims, Action press, Action settle = null, Interaction continuing = null)
        {
            Check(origin);
            RequireAgreement(origin, subject, aims);
            List<Window> before = FollowUps.Snapshot();
            PlayerView view = PlayerView.Now();
            try
            {
                // Targeting callbacks may read the selection, so it stays the agent's until targeting ends.
                Selection.With(selected, () => Aimed(data, aims, press, view));
            }
            finally
            {
                WindowView.Outdate();
                ReturnTool(data, view);
                if (settle != null)
                {
                    settle();
                }
            }
            FollowUps.Report(data, tool, subject, FollowUps.OpenedSince(before), continuing, selected, origin);
        }

        private static void RequireAgreement(ActionOrigin origin, string subject, AimList aims)
        {
            string refusal = Irreversible.Refusal(origin.Irreversible, aims.Irreversible);
            if (refusal != null)
            {
                throw new CommandException(HttpStatus.Conflict, "'" + subject + "': " + refusal);
            }
        }

        // A button that hands over a brush has done nothing else, so the reply says so.
        private static void ReturnTool(Dictionary<string, object> data, PlayerView view)
        {
            string given = view?.GiveBackTool();
            if (given != null)
            {
                data["toolPutAway"] = "This gave the player's mouse the tool '" + given + "', which agents cannot use, so it was put away again. set_area paints areas, set_zone draws zones and plans, place_blueprint and place_floor build, and designate gives any other order of the Architect menu.";
            }
        }

        // Presses, then gives the targets it asks for. The player's view comes back only if it asked:
        // any other press may be meant to change it.
        private static void Aimed(Dictionary<string, object> data, AimList aims, Action press, PlayerView view)
        {
            aims.RequireThings();
            try
            {
                press();
            }
            catch
            {
                if (Targets.Active())
                {
                    Targets.Cancel();
                    view?.Restore();
                }
                throw;
            }
            if (!Targets.Active())
            {
                return;
            }
            try
            {
                data["targeting"] = AimedPress.Resolve(aims);
            }
            finally
            {
                view?.Restore();
            }
        }

        // The press's log entry, partly done when targeting it started was cancelled or refused.
        public static void Report(Dictionary<string, object> data, string line, params object[] targets)
        {
            object value;
            Dictionary<string, object> targeting = data.TryGetValue("targeting", out value) ? value as Dictionary<string, object> : null;
            string state = targeting == null ? AimedOptions.Given : targeting["targeting"] as string;
            if (state != AimedOptions.Given)
            {
                AgentLog.Partly(line + "; its targeting was " + state, targeting["reason"] as string, targets);
            }
            else
            {
                AgentLog.Done(line, targets);
            }
        }
    }
}
