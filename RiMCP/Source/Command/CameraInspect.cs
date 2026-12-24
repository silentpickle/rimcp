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
            if (InspectTabs.WorldShown())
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
            return OfWorld(target) == InspectTabs.WorldShown() && Selected(target) && (OfWorld(target) || Find.MainTabsRoot.OpenTab == MainButtonDefOf.Inspect);
        }

        // Whether just this is selected, on the map or in the world.
        public static bool Selected(object target)
        {
            WorldSelector world = Find.WorldSelector;
            if (target is PlanetTile)
            {
                return world.NumSelectedObjects == 0 && world.SelectedTile == (PlanetTile)target;
            }
            WorldObject worldObject = target as WorldObject;
            return worldObject != null ? world.NumSelectedObjects == 1 && world.IsSelected(worldObject)
                : Find.Selector.NumSelected == 1 && Find.Selector.IsSelected(target);
        }

        // Whether its tabs are drawn in the world view and not over a map.
        public static bool OfWorld(object target)
        {
            return target is WorldObject || target is PlanetTile;
        }

        // Selects just this, as clicking it does, and returns what came to be selected: a click on some
        // things selects another that stands for them. Null when a click selects nothing.
        public static object Select(object target)
        {
            if (OfWorld(target))
            {
                SelectOnWorld(target);
                return target;
            }
            Find.Selector.ClearSelection();
            Thing thing = target as Thing;
            if (target != null && (thing == null || thing.def.selectable))
            {
                Find.Selector.Select(target, false, false);
            }
            return Find.Selector.SingleSelectedObject;
        }

        private static void SelectOnWorld(object target)
        {
            Find.WorldSelector.ClearSelection();
            WorldObject worldObject = target as WorldObject;
            if (worldObject != null)
            {
                Find.WorldSelector.Select(worldObject, false);
                return;
            }
            Find.WorldSelector.SelectedTile = (PlanetTile)target;
        }

        // A thing or a zone on the map shown, or an object in the world view.
        public static void Show(object target, string inspect, Dictionary<string, object> reply)
        {
            if (inspect == InspectTabs.None)
            {
                reply["inspect"] = Close();
                return;
            }
            Select(target);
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
