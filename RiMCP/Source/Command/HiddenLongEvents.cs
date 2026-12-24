using System;
using System.Reflection;
using Verse;

namespace RiMCP.Command
{
    // Lets an autosave or a map load go on while the game window is covered.
    // Why: docs/DESIGN.md#a-covered-game-window
    internal static class HiddenLongEvents
    {
        // About half a second: far longer than a window that is being drawn takes to show the message.
        public const int PatienceFrames = 30;

        private const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly FieldInfo CurrentEvent = typeof(LongEventHandler).GetField("currentEvent", Any);
        private static readonly FieldInfo Displayed = CurrentEvent?.FieldType.GetField("alreadyDisplayed", Any);

        private static object waiting;
        private static int frames;

        public static void Update()
        {
            if (Displayed == null)
            {
                return;
            }
            object current = CurrentEvent.GetValue(null);
            frames = Waited(ReferenceEquals(current, waiting), current != null && !(bool)Displayed.GetValue(current), frames);
            waiting = current;
            if (frames >= PatienceFrames)
            {
                Displayed.SetValue(current, true);
            }
        }

        // How many frames in a row the same event has waited to be drawn.
        internal static int Waited(bool same, bool undrawn, int before)
        {
            return same && undrawn ? before + 1 : 0;
        }
    }
}
