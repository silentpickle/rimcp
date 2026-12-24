using System;
using System.Collections.Generic;
using System.Linq;
using Verse;

namespace RiMCP.Command
{
    // A window where the player ticks choices and accepts them.
    internal sealed class PickWindow
    {
        public string Kind;
        public Window Window;
        public Func<string> Question;
        public Func<List<PickGroup>> Groups;
        public Func<bool> CanCancel;
        // Ticks the picks and does what the window's own button does.
        public Action<string[]> Accept;
    }

    // What every such window shares as a dialog. Nothing is ever picked for the agent.
    internal static class PickDialog
    {
        public const string AcceptId = "accept";

        public static DialogAdapter For(PickWindow pick)
        {
            string[] chosen = null;
            return new DialogAdapter
            {
                Kind = pick.Kind,
                Window = pick.Window,
                IsOpen = () => Find.WindowStack.IsOpen(pick.Window),
                PageKey = () => pick.Window,
                Title = () => null,
                Question = pick.Question,
                Options = () => new List<DialogOption> { new DialogOption(AcceptId, 0, "Accept the picks given (" + PickRules.Wanted(pick.Groups()) + ")", null) },
                NotReady = option => null,
                CanCancel = pick.CanCancel,
                Choose = option => pick.Accept(chosen),
                Cancel = () => pick.Window.Close(),
                Covered = () => DialogAdapter.Covers(pick.Window),
                Fields = () => pick.Groups().Select(group => group.ToDto()).ToArray(),
                Takes = new[] { DialogInput.PicksField },
                InputRefusal = (option, input) => PickRules.Refusal(pick.Groups(), input.Picks),
                Fill = input => chosen = input.Picks ?? Array.Empty<string>()
            };
        }
    }
}
