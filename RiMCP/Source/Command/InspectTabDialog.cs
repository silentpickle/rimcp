using System;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;

namespace RiMCP.Command
{
    // An inspect tab that an agent opened, offered as a window until it is closed or the player takes
    // the pane over. Why: docs/DESIGN.md#any-window
    internal sealed class InspectTabDialog
    {
        private readonly object target;
        private readonly PlayerSelection before;
        private readonly IInspectPane pane = InspectTabs.Pane();
        private Type tab;
        private PlayerView view;

        // For a tab that is open now on a target selected by the agent.
        public InspectTabDialog(object target, PlayerSelection before)
        {
            this.target = target;
            this.before = before;
            tab = pane.OpenTabType;
        }

        public DialogAdapter Adapter()
        {
            WindowView shown = new WindowView(new WindowHandle(Window, IsOpen, () => tab));
            return new DialogAdapter
            {
                Kind = WindowDialog.Kind,
                View = shown,
                Takes = WindowAnswer.Takes,
                IsOpen = IsOpen,
                PageKey = () => this,
                Title = () => InspectTabs.Label(InspectTabs.OpenNow(pane)),
                Question = () => null,
                Options = () => shown.Options,
                NotReady = option => null,
                CanCancel = () => true,
                Cancel = GiveBack,
                Covered = () => DialogAdapter.Covers(Window()),
                Pressing = () => view = PlayerView.Now(),
                Pressed = Pressed
            };
        }

        // The game draws an open tab in a window of its own, by code of the tab's base class that holds the
        // tab. Tips, alerts, messages and a tab's second pane are such windows too, drawn by other code.
        internal static bool Draws(Action draw, InspectTabBase tab)
        {
            Type code = draw == null ? null : draw.Method.DeclaringType;
            return code != null && code.DeclaringType == typeof(InspectTabBase) &&
                code.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Any(field => ReferenceEquals(field.GetValue(draw.Target), tab));
        }

        private bool IsOpen()
        {
            return CameraInspect.Showing(target) && pane.OpenTabType == tab;
        }

        private ImmediateWindow Window()
        {
            InspectTabBase open = IsOpen() ? InspectTabs.OpenNow(pane) : null;
            return open == null ? null : Find.WindowStack.Windows.OfType<ImmediateWindow>().FirstOrDefault(window => Draws(window.doWindowFunc, open));
        }

        // An agent's press leaves the player's view as it was. A tab it led to, as the genes on a
        // character's page do, is read next; a tab it closed gives the player's selection back.
        private void Pressed()
        {
            view?.RestoreLook();
            view = null;
            Type open = CameraInspect.Showing(target) ? pane.OpenTabType : null;
            if (open != null && WindowDialog.Bar(open) == null)
            {
                tab = open;
                return;
            }
            GiveBack();
        }

        // Unless the player has selected something else since.
        private void GiveBack()
        {
            if (CameraInspect.Selected(target))
            {
                before.Restore();
            }
        }
    }
}
