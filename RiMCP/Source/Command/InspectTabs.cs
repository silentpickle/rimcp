using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using RiMCP.Util;
using Verse;

namespace RiMCP.Command
{
    // The inspect tabs the game shows for what is selected, on the map or in the world view, by name.
    internal static class InspectTabs
    {
        public const string None = "none";
        private const string KeyPrefix = "Tab";

        // Whether the world view is on the screen. Replaceable for tests, which draw none.
        internal static Func<bool> WorldShown = () => WorldRendererUtility.WorldSelected;

        // The pane the player sees now: the world's in the world view, else the map's.
        public static IInspectPane Pane()
        {
            return WorldShown()
                ? (IInspectPane)Find.World.UI.inspectPane
                : (IInspectPane)MainButtonDefOf.Inspect.TabWindow;
        }

        public static List<InspectTabBase> Shown(IInspectPane pane)
        {
            IEnumerable<InspectTabBase> tabs = pane.AnythingSelected ? pane.CurTabs : null;
            return tabs == null ? new List<InspectTabBase>() : tabs.Where(tab => tab != null && tab.IsVisible && !tab.Hidden).ToList();
        }

        public static string[] Names(IInspectPane pane)
        {
            return Shown(pane).Select(Name).ToArray();
        }

        // The name of the tab open now, or null.
        public static string Open(IInspectPane pane)
        {
            InspectTabBase open = Shown(pane).FirstOrDefault(tab => tab.GetType() == pane.OpenTabType);
            return open == null ? null : Name(open);
        }

        // The tab open now in a pane that is on the screen, or null: one without a button of its own, such
        // as genes, too.
        public static InspectTabBase OpenNow(IInspectPane pane)
        {
            IEnumerable<InspectTabBase> tabs = pane.AnythingSelected ? pane.CurTabs : null;
            return tabs?.FirstOrDefault(tab => tab != null && tab.GetType() == pane.OpenTabType && tab.IsVisible);
        }

        public static InspectTabBase ByName(IInspectPane pane, string asked)
        {
            return Shown(pane).FirstOrDefault(tab => Matches(asked, tab.labelKey, tab.GetType().Name, Label(tab)));
        }

        // Opens a tab the pane shows, as clicking it does. The game's own opener serves the map's pane only.
        public static void Show(IInspectPane pane, InspectTabBase tab)
        {
            if (!(pane is WorldInspectPane))
            {
                InspectPaneUtility.OpenTab(tab.GetType());
                return;
            }
            if (pane.OpenTabType != tab.GetType())
            {
                tab.OnOpen();
                pane.OpenTabType = tab.GetType();
            }
        }

        public static string Name(InspectTabBase tab)
        {
            return NameOf(tab.labelKey, tab.GetType().Name);
        }

        // The tab's own label key without its Tab prefix: TabHealth is health. A tab with no key goes
        // by its class.
        internal static string NameOf(string labelKey, string typeName)
        {
            string name = string.IsNullOrEmpty(labelKey) ? typeName : labelKey;
            if (name.StartsWith(KeyPrefix, StringComparison.Ordinal) && name.Length > KeyPrefix.Length)
            {
                name = name.Substring(KeyPrefix.Length);
            }
            return char.ToLowerInvariant(name[0]) + name.Substring(1);
        }

        // By name, or by the label on the tab, so bio finds the character tab.
        internal static bool Matches(string asked, string labelKey, string typeName, string label)
        {
            return string.Equals(asked, NameOf(labelKey, typeName), StringComparison.OrdinalIgnoreCase)
                || string.Equals(asked, label, StringComparison.OrdinalIgnoreCase);
        }

        // The words on the tab, or null when it has none.
        public static string Label(InspectTabBase tab)
        {
            return string.IsNullOrEmpty(tab?.labelKey) ? null : GameText.Clean(tab.labelKey.Translate().ToString());
        }
    }
}
