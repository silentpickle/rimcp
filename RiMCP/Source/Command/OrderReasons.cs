using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace RiMCP.Command
{
    // Why an order is refused, where the game says nothing or too little.
    // Why: docs/DESIGN.md#any-order-of-the-architect-menu
    internal static class OrderReasons
    {
        internal const string Unexplored = "Unexplored cell.";
        internal const string Unsaid = "The game does not allow this order here, and does not say why.";
        private const string Wall = "A wall or rock stands here.";
        private const string PaintWaits = "Marked to be painted: cancel the paint order first.";
        private const string OtherPaintWaits = "It has this color now, but another paint order waits: cancel that first.";

        // Orders that would not get done although the game takes them. Two paint orders on one floor stop both.
        private static readonly Dictionary<Type, Func<Map, IntVec3, string>> Conflicts = new Dictionary<Type, Func<Map, IntVec3, string>>
        {
            { typeof(Designator_RemoveFloorPaint), FloorToBePainted },
            { typeof(Designator_RemovePaint), FloorToBePainted }
        };

        private static readonly Dictionary<Type, Func<Map, IntVec3, string>> OnCells = new Dictionary<Type, Func<Map, IntVec3, string>>
        {
            { typeof(Designator_RemoveFloor), FloorStays },
            { typeof(Designator_RemoveFoundation), FoundationStays },
            { typeof(Designator_PaintFloor), FloorNotPainted }
        };

        private static readonly Dictionary<Type, Func<Thing, string>> OnThings = new Dictionary<Type, Func<Thing, string>>
        {
            { typeof(Designator_PaintBuilding), BuildingNotPainted }
        };

        // What a rectangle speaks for although the game refuses the order on it, so the reply says why it is not done.
        private static readonly Dictionary<Type, Func<Thing, bool>> Meant = new Dictionary<Type, Func<Thing, bool>>
        {
            { typeof(Designator_PaintBuilding), Paintable }
        };

        public static bool Means(MenuOrder order, Thing thing)
        {
            Func<Thing, bool> means;
            return Meant.TryGetValue(order.Tool.GetType(), out means) && means(thing);
        }

        // Asked before the game is; null when nothing stands in the way.
        public static string Conflict(MenuOrder order, Map map, IntVec3 cell)
        {
            Func<Map, IntVec3, string> conflict;
            return Conflicts.TryGetValue(order.Tool.GetType(), out conflict) && !order.TakesAny(cell.GetThingList(map)) ? conflict(map, cell) : null;
        }

        // For an order the game has refused; null when the game's own words will do.
        public static string Of(MenuOrder order, Map map, IntVec3 cell)
        {
            Func<Map, IntVec3, string> reason;
            return OnCells.TryGetValue(order.Tool.GetType(), out reason) ? reason(map, cell) : null;
        }

        public static string Of(MenuOrder order, Thing thing)
        {
            Func<Thing, string> reason;
            return OnThings.TryGetValue(order.Tool.GetType(), out reason) ? reason(thing) : null;
        }

        private static bool Marked(Map map, IntVec3 cell, DesignationDef mark)
        {
            return map.designationManager.DesignationAt(cell, mark) != null;
        }

        // The game's own test for a floor nobody can get at.
        private static bool Walled(Map map, IntVec3 cell)
        {
            Building stands = cell.GetEdifice(map);
            return stands != null && stands.def.Fillage == FillCategory.Full && stands.def.passability == Traversability.Impassable;
        }

        private static string FloorToBePainted(Map map, IntVec3 cell)
        {
            return Marked(map, cell, DesignationDefOf.PaintFloor) ? PaintWaits : null;
        }

        private static string FloorStays(Map map, IntVec3 cell)
        {
            if (Walled(map, cell))
            {
                return Wall;
            }
            if (map.terrainGrid.CanRemoveTopLayerAt(cell))
            {
                return WorkGiver_ConstructRemoveFloor.AnyBuildingBlockingFloorRemoval(cell, map) ? "A building here needs this floor." : null;
            }
            return map.terrainGrid.CanRemoveFoundationAt(cell) ? "A bridge or foundation, not a floor: use RemoveFoundation." : "Natural ground: there is no floor to take up.";
        }

        private static string FoundationStays(Map map, IntVec3 cell)
        {
            if (!map.terrainGrid.CanRemoveFoundationAt(cell))
            {
                return "No bridge or foundation here.";
            }
            return Walled(map, cell) ? "A wall stands on it." : null;
        }

        private static string FloorNotPainted(Map map, IntVec3 cell)
        {
            if (Walled(map, cell))
            {
                return Wall;
            }
            if (Marked(map, cell, DesignationDefOf.RemoveFloor))
            {
                return "This floor is marked to be taken up: cancel that first.";
            }
            return Marked(map, cell, DesignationDefOf.PaintFloor) || Marked(map, cell, DesignationDefOf.RemovePaintFloor) ? OtherPaintWaits : null;
        }

        private static bool Paintable(Thing thing)
        {
            return thing.def.building?.paintable == true && thing.Faction == Faction.OfPlayer;
        }

        private static string BuildingNotPainted(Thing thing)
        {
            if (!Paintable(thing))
            {
                return "Only the colony's own buildings that take paint can be painted.";
            }
            DesignationManager marks = thing.Map.designationManager;
            if (marks.DesignationOn(thing, DesignationDefOf.Uninstall) != null)
            {
                return "Marked to be uninstalled: cancel that first.";
            }
            return marks.DesignationOn(thing, DesignationDefOf.PaintBuilding) != null || marks.DesignationOn(thing, DesignationDefOf.RemovePaintBuilding) != null ? OtherPaintWaits : null;
        }
    }
}
