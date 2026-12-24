using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RiMCP.Command
{
    // Shows viewers an inspect tab of a thing, zone or world object: selects it and opens the tab, as
    // clicking does.
    internal static class CameraInspect
    {
        public static void Validate(string inspect, bool hasTarget)
        {
            if (inspect != null && inspect != InspectTabs.None && !hasTarget)
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'inspect' needs a targetId or worldObjectId.");
            }
        }

        // Clears the selection, which closes the inspect pane.
        public static string Close()
        {
            if (WorldRendererUtility.WorldSelected)
            {
                Find.WorldSelector.ClearSelection();
                return InspectTabs.None;
            }
            Find.Selector.ClearSelection();
            Find.MainTabsRoot.EscapeCurrentTab(false);
            return InspectTabs.None;
        }

        // Whether the pane is open on just this, as Show left it.
        public static bool Showing(object target)
        {
            if (WorldRendererUtility.WorldSelected)
            {
                WorldObject worldObject = target as WorldObject;
                return worldObject != null && Find.WorldSelector.NumSelectedObjects == 1 && Find.WorldSelector.IsSelected(worldObject);
            }
            return Find.Selector.NumSelected == 1 && Find.Selector.IsSelected(target) && Find.MainTabsRoot.OpenTab == MainButtonDefOf.Inspect;
        }

        // A thing or a zone on the map shown.
        public static void Show(object selectable, string inspect, Dictionary<string, object> reply)
        {
            if (inspect == InspectTabs.None)
            {
                reply["inspect"] = Close();
                return;
            }
            Find.Selector.ClearSelection();
            Thing thing = selectable as Thing;
            if (selectable != null && (thing == null || thing.def.selectable))
            {
                Find.Selector.Select(selectable, false, false);
            }
            Open(inspect, reply);
        }

        public static void Show(WorldObject worldObject, string inspect, Dictionary<string, object> reply)
        {
            if (inspect == InspectTabs.None)
            {
                reply["inspect"] = Close();
                return;
            }
            Find.WorldSelector.ClearSelection();
            Find.WorldSelector.Select(worldObject, false);
            Open(inspect, reply);
        }

        // The reply gives the tab now open, and when the one asked for isn't shown, those that are.
        private static void Open(string inspect, Dictionary<string, object> reply)
        {
            IInspectPane pane = InspectTabs.Pane();
            InspectTabBase tab = InspectTabs.ByName(pane, inspect);
            if (tab == null)
            {
                reply["inspect"] = InspectTabs.Open(pane) ?? InspectTabs.None;
                reply["inspectTabs"] = InspectTabs.Names(pane);
                reply["inspectReason"] = "The game shows no '" + inspect + "' tab here now.";
                return;
            }
            InspectTabs.Show(pane, tab);
            reply["inspect"] = InspectTabs.Name(tab);
        }
    }
}
