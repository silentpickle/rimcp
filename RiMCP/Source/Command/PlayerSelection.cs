using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RiMCP.Command
{
    // What the player had selected and the inspect tab they would see for it, put back once a tab that
    // an agent opened is closed.
    internal sealed class PlayerSelection
    {
        private readonly IInspectPane pane = InspectTabs.Pane();
        private readonly bool onWorld = InspectTabs.WorldShown();
        private readonly Type openTab;
        private readonly List<object> selected;
        private readonly PlanetTile tile = PlanetTile.Invalid;

        public PlayerSelection()
        {
            openTab = pane.OpenTabType;
            if (!onWorld)
            {
                selected = Find.Selector.SelectedObjects.ToList();
                return;
            }
            selected = Find.WorldSelector.SelectedObjects.Cast<object>().ToList();
            tile = Find.WorldSelector.SelectedTile;
        }

        public void Restore()
        {
            if (onWorld)
            {
                RestoreWorld();
            }
            else
            {
                RestoreMap();
            }
            pane.OpenTabType = openTab;
        }

        private void RestoreMap()
        {
            Find.Selector.ClearSelection();
            foreach (object each in selected.Where(StillThere))
            {
                Find.Selector.Select(each, false, false);
            }
            if (Find.Selector.NumSelected == 0 && Find.MainTabsRoot.OpenTab == MainButtonDefOf.Inspect)
            {
                Find.MainTabsRoot.EscapeCurrentTab(false);
            }
        }

        private void RestoreWorld()
        {
            Find.WorldSelector.ClearSelection();
            foreach (WorldObject each in selected.Cast<WorldObject>().Where(each => each.Spawned))
            {
                Find.WorldSelector.Select(each, false);
            }
            if (tile.Valid && Find.WorldSelector.NumSelectedObjects == 0)
            {
                Find.WorldSelector.SelectedTile = tile;
            }
        }

        // The selector moves the camera for a thing that has gone to another map.
        private static bool StillThere(object each)
        {
            Map map = Find.CurrentMap;
            Thing thing = each as Thing;
            if (thing != null)
            {
                return !thing.Destroyed && thing.MapHeld == map;
            }
            Zone zone = each as Zone;
            return zone != null ? map.zoneManager.AllZones.Contains(zone) : map.planManager.AllPlans.Contains(each as Plan);
        }
    }
}
