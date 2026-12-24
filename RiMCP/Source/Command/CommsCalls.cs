using System.Reflection;
using RiMCP.Util;
using RimWorld;
using Verse;

namespace RiMCP.Command
{
    // A call made at a comms console. The game's own window holds the whole conversation, and
    // answer_dialog drives it like any other. Why: docs/DESIGN.md#windows-that-open-later
    internal static class CommsCalls
    {
        private static readonly FieldInfo Called = typeof(Dialog_Negotiation).GetField("commTarget", BindingFlags.Instance | BindingFlags.NonPublic);

        // Who the call is with and their goodwill, which the window shows beside the talk. Null for
        // any other dialog.
        public static string Title(Dialog_NodeTree dialog)
        {
            ICommunicable called = dialog is Dialog_Negotiation && Called != null ? Called.GetValue(dialog) as ICommunicable : null;
            return called == null ? null : Title(called.GetCallLabel(), called.GetInfoText());
        }

        internal static string Title(string name, string info)
        {
            return GameText.Clean("Call with " + name + " (" + info.Replace("\n", ", ") + ")");
        }

        // Why an option can't be chosen, or null. Development mode adds options that change goodwill.
        public static string DisabledReason(string text, bool disabled, string reason)
        {
            if (GameActions.DevelopmentOnly(text))
            {
                return GameActions.DevelopmentButton;
            }
            if (!disabled)
            {
                return null;
            }
            return string.IsNullOrEmpty(reason) ? "Unavailable." : GameText.Clean(reason);
        }
    }
}
