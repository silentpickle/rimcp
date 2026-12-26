using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;

namespace RiMCP.Command
{
    // Some buttons act on whatever is selected, such as a bed's owner type. Selector.Select would switch
    // maps, move the camera, play sounds, and end the player's drag, so the selector's list is swapped.
    internal static class Selection
    {
        private static readonly FieldInfo Selected = typeof(Selector).GetField("selected", BindingFlags.Instance | BindingFlags.NonPublic);

        public static void With(Thing thing, Action act)
        {
            With(thing, () =>
            {
                act();
                return true;
            });
        }

        public static T With<T>(Thing thing, Func<T> act)
        {
            return thing == null ? act() : Holding(new object[] { thing }, act);
        }

        // With nothing selected, for a tool that would add to the zone the player has selected.
        public static void Cleared(Action act)
        {
            Holding(Array.Empty<object>(), () =>
            {
                act();
                return true;
            });
        }

        private static T Holding<T>(object[] things, Func<T> act)
        {
            List<object> selected = Current();
            if (selected == null)
            {
                return act();
            }
            List<object> previous = new List<object>(selected);
            selected.Clear();
            selected.AddRange(things);
            try
            {
                return act();
            }
            finally
            {
                selected.Clear();
                selected.AddRange(previous.Where(each => !(each is Thing thing) || !thing.Destroyed));
            }
        }

        private static List<object> Current()
        {
            UIRoot_Play root = Find.UIRoot as UIRoot_Play;
            Selector selector = root == null || root.mapUI == null ? null : root.mapUI.selector;
            return selector == null || Selected == null ? null : Selected.GetValue(selector) as List<object>;
        }
    }
}
