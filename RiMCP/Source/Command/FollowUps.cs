using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Read;
using Verse;

namespace RiMCP.Command
{
    internal static class FollowUps
    {
        public static List<Window> Snapshot()
        {
            WindowStack stack = Find.WindowStack;
            return stack == null ? new List<Window>() : stack.Windows.ToList();
        }

        public static List<Window> OpenedSince(List<Window> before)
        {
            WindowStack stack = Find.WindowStack;
            return stack == null ? new List<Window>() : stack.Windows.Where(window => !before.Contains(window)).ToList();
        }

        public static void Report(Dictionary<string, object> data, string tool, string subject, IEnumerable<Window> opened, Interaction continuing = null, Thing selected = null, ActionOrigin origin = null)
        {
            List<object> dialogs = new List<object>();
            bool held = false;
            if (continuing != null && continuing.State == Interaction.Open)
            {
                dialogs.Add(Interactions.Describe(continuing));
                held = continuing.Dialog.HoldsClock;
            }
            List<string> left = new List<string>();
            List<string> closed = new List<string>();
            foreach (Window window in opened.Where(each => Find.WindowStack.IsOpen(each) && !Interactions.Owns(each)))
            {
                DialogAdapter dialog = CloseBarred(window) || Shut(tool, window, continuing) ? null : DialogAdapter.ForOpened(window);
                if (dialog == null)
                {
                    (window.IsOpen ? left : closed).Add(window.GetType().Name);
                    continue;
                }
                dialogs.Add(Start(tool, subject, dialog, selected ?? continuing?.Selected, origin ?? continuing?.Origin, continuing));
                held |= dialog.HoldsClock;
            }
            if (dialogs.Count > 0)
            {
                data["dialogs"] = dialogs.ToArray();
            }
            if (held)
            {
                EndRun(data, tool);
            }
            if (left.Count > 0)
            {
                data["windowsLeftForPlayer"] = left.ToArray();
            }
            if (closed.Count > 0)
            {
                data["windowsClosed"] = closed.ToArray();
                data["windowsClosedNote"] = "Only the player may use these, so they were closed again.";
            }
        }

        // For an inspect tab, whose window the game has yet to make.
        public static void Offer(Dictionary<string, object> data, string tool, string subject, DialogAdapter dialog, Thing selected, ActionOrigin origin)
        {
            data["dialogs"] = new[] { Start(tool, subject, dialog, selected, origin) };
        }

        // A window that would do what a switched-off tool does stays with the player.
        private static bool Shut(string tool, Window window, Interaction from)
        {
            return WindowAccess.Refusal(BridgeRuntime.Access, WindowAccess.ReachesAll(tool, window, from), false, window.GetType().Name) != null;
        }

        private static object Start(string tool, string subject, DialogAdapter dialog, Thing selected, ActionOrigin origin, Interaction from = null)
        {
            Interaction interaction = Interactions.Start(tool, subject, dialog, selected, origin);
            interaction.ReachesAll |= from != null && from.ReachesAll;
            AgentLog.WaitFor(interaction.Id);
            return Interactions.Describe(interaction);
        }

        private static void EndRun(Dictionary<string, object> data, string tool)
        {
            AdvanceRun ended = AdvanceRunner.EndForDialog("A dialog opened by " + tool + " is waiting for an answer.");
            if (ended != null)
            {
                data["endedAdvance"] = TimeCommandService.SerializeRun(ended);
            }
        }

        // A settings or development window that an agent's press opened, which would only be in the
        // player's way.
        private static bool CloseBarred(Window window)
        {
            if (window is FloatMenu || window is ImmediateWindow || window.GetType().Assembly == typeof(FollowUps).Assembly || WindowDialog.Bar(window) == null)
            {
                return false;
            }
            window.Close(false);
            return true;
        }
    }
}
