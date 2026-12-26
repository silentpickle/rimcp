using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RiMCP.Util;
using Verse;

namespace RiMCP.Command
{
    // The marks an order leaves, and from them whether it already holds on a cell or a thing.
    // Why: docs/DESIGN.md#any-order-of-the-architect-menu
    internal static class OrderMarks
    {
        private static readonly MethodInfo OwnMark = typeof(Designator).GetProperty("Designation", BindingFlags.Instance | BindingFlags.NonPublic)?.GetGetMethod(true);

        // Orders whose marks neither their class nor its name gives.
        private static readonly Dictionary<Type, Func<DesignationDef[]>> Unnamed = new Dictionary<Type, Func<DesignationDef[]>>
        {
            { typeof(Designator_SmoothSurface), () => new[] { DesignationDefOf.SmoothWall, DesignationDefOf.SmoothFloor } },
            { typeof(Designator_RemoveFloorPaint), () => new[] { DesignationDefOf.RemovePaintFloor } },
            { typeof(Designator_RemovePaint), () => new[] { DesignationDefOf.RemovePaintBuilding, DesignationDefOf.RemovePaintFloor } }
        };

        // Orders that hold by what is there, not only by a mark.
        private static readonly Dictionary<Type, Func<MenuOrder, Map, IntVec3, bool>> HoldsOnCell = new Dictionary<Type, Func<MenuOrder, Map, IntVec3, bool>>
        {
            { typeof(Designator_PaintFloor), FloorPainted }
        };

        private static readonly Dictionary<Type, Func<MenuOrder, Thing, bool>> HoldsOnThing = new Dictionary<Type, Func<MenuOrder, Thing, bool>>
        {
            { typeof(Designator_PaintBuilding), BuildingPainted },
            // Its mark is the one any building gets that is to come down.
            { typeof(Designator_DeconstructConduit), (order, thing) => thing.def.building?.isPowerConduit == true && On(order, thing) != null },
            { typeof(Designator_Claim), (order, thing) => thing.Faction == Faction.OfPlayer },
            { typeof(Designator_Adopt), (order, thing) => thing.Faction == Faction.OfPlayer }
        };

        // Empty for an order that acts at once.
        public static DesignationDef[] Of(Designator tool)
        {
            Func<DesignationDef[]> known;
            if (Unnamed.TryGetValue(tool.GetType(), out known))
            {
                return known();
            }
            DesignationDef mark = OwnMark == null ? null : (DesignationDef)Reflect.Call(OwnMark, tool);
            mark = mark ?? DefDatabase<DesignationDef>.GetNamedSilentFail(OrderNames.Bare(tool.GetType().Name));
            return mark == null ? Array.Empty<DesignationDef>() : new[] { mark };
        }

        public static bool Holds(MenuOrder order, Map map, IntVec3 cell)
        {
            Func<MenuOrder, Map, IntVec3, bool> holds;
            return HoldsOnCell.TryGetValue(order.Tool.GetType(), out holds) ? holds(order, map, cell) : At(order, map, cell) != null;
        }

        public static bool Holds(MenuOrder order, Thing thing)
        {
            Func<MenuOrder, Thing, bool> holds;
            return HoldsOnThing.TryGetValue(order.Tool.GetType(), out holds) ? holds(order, thing) : On(order, thing) != null;
        }

        // The order's mark on something in the cell, or on the cell. Paint comes off a building before the floor under
        // it, so while the tool would still take a thing here, a mark on the floor is not the answer.
        public static Designation At(MenuOrder order, Map map, IntVec3 cell)
        {
            List<Thing> things = cell.GetThingList(map);
            Designation onThing = order.Marks.Where(OnThings).SelectMany(mark => things.Select(thing => map.designationManager.DesignationOn(thing, mark))).FirstOrDefault(found => found != null);
            return onThing != null || order.TakesAny(things) ? onThing : OnCell(order, map, cell);
        }

        private static Designation On(MenuOrder order, Thing thing)
        {
            List<DesignationDef> marks = order.Marks.Where(OnThings).ToList();
            return marks.Count == 0 ? OnCell(order, thing.Map, thing.Position)
                : marks.Select(mark => thing.Map.designationManager.DesignationOn(thing, mark)).FirstOrDefault(found => found != null);
        }

        private static Designation OnCell(MenuOrder order, Map map, IntVec3 cell)
        {
            return order.Marks.Where(mark => !OnThings(mark)).Select(mark => map.designationManager.DesignationAt(cell, mark)).FirstOrDefault(found => found != null);
        }

        private static bool OnThings(DesignationDef mark)
        {
            return mark.targetType == TargetType.Thing;
        }

        // The color it has, or will have once the paint order on it is done.
        private static bool FloorPainted(MenuOrder order, Map map, IntVec3 cell)
        {
            Designation paint = map.designationManager.DesignationAt(cell, DesignationDefOf.PaintFloor);
            return map.designationManager.DesignationAt(cell, DesignationDefOf.RemovePaintFloor) == null
                && (paint == null ? map.terrainGrid.ColorAt(cell) : paint.colorDef) == order.Color;
        }

        private static bool BuildingPainted(MenuOrder order, Thing thing)
        {
            DesignationManager marks = thing.Map.designationManager;
            Designation paint = marks.DesignationOn(thing, DesignationDefOf.PaintBuilding);
            return thing is Building building && marks.DesignationOn(thing, DesignationDefOf.RemovePaintBuilding) == null
                && (paint == null ? building.PaintColorDef : paint.colorDef) == order.Color;
        }
    }
}
