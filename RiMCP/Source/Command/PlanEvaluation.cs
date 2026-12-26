using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Read;
using Verse;

namespace RiMCP.Command
{
    internal static class PlanEvaluation
    {
        internal static object Verdict(int entry, IntVec3 cell, string outcome, string reason = null)
        {
            return Dto.Obj(Dto.Field("entryIndex", entry), Dto.Field("cell", ReadUtil.Cell(cell)),
                Dto.Field("outcome", outcome), Dto.Field("reason", reason));
        }

        internal static IEnumerable<Thing> Pending(Map map)
        {
            return map.listerThings.ThingsInGroup(ThingRequestGroup.Blueprint)
                .Concat(map.listerThings.ThingsInGroup(ThingRequestGroup.BuildingFrame))
                .Where(thing => thing.Faction == Faction.OfPlayer && thing.Spawned && !thing.Position.Fogged(map));
        }

        internal static IConstructible[] QueuedPlans(Map map)
        {
            // A building being moved costs nothing, and the game logs an error when asked for its cost.
            return Pending(map).Where(thing => !(thing is Blueprint_Install)).OfType<IConstructible>().ToArray();
        }

        internal static int QueuedNeed(IConstructible[] queued, ThingDef def)
        {
            return queued.Sum(plan => plan.ThingCountNeeded(def));
        }

        // Explored and not forbidden.
        internal static int AllowedStock(Map map, ThingDef def)
        {
            return map.listerThings.ThingsOfDef(def).Where(thing =>
                thing.Spawned && !thing.Position.Fogged(map) && !thing.IsForbidden(Faction.OfPlayer)).Sum(thing => thing.stackCount);
        }

        internal static object MaterialBudget(Map map, Dictionary<string, int> costs)
        {
            IConstructible[] queued = QueuedPlans(map);
            return costs.OrderBy(pair => pair.Key).Select(pair =>
            {
                ThingDef def = DefDatabase<ThingDef>.GetNamed(pair.Key);
                int outstanding = QueuedNeed(queued, def);
                int stock = AllowedStock(map, def);
                return Dto.Obj(Dto.Field("def", pair.Key), Dto.Field("plan", pair.Value), Dto.Field("queued", outstanding),
                    Dto.Field("allowedOnMap", stock), Dto.Field("remaining", stock - outstanding - pair.Value));
            }).ToArray();
        }

        // Why no roof can hang over this cell, or null. waiting says its support is still to be built. closing holds the
        // cells the same request takes out of the no-roof area, which will carry a roof then.
        internal static string RoofSupportBlocker(Map map, IntVec3 cell, out bool waiting, HashSet<IntVec3> closing = null)
        {
            waiting = !RoofCollapseUtility.WithinRangeOfRoofHolder(cell, map, true) && (closing == null || !ReachesRoofHolder(map, cell, closing));
            return waiting && !HasQueuedRoofSupport(map, cell) ? "No finished or queued roof support that a roof here could reach. Cells in noRoof carry none." : null;
        }

        // RoofCollapseUtility.WithinRangeOfRoofHolder, with a roof over the closing cells too.
        private static bool ReachesRoofHolder(Map map, IntVec3 cell, HashSet<IntVec3> closing)
        {
            bool reached = false;
            map.floodFiller.FloodFill(cell,
                next => InSupportRange(next, cell) && (closing.Contains(next) || next.Roofed(map) || !map.areaManager.NoRoof[next]),
                next => reached = GenAdj.CardinalDirectionsAndInside.Select(side => next + side)
                    .Any(beside => beside.InBounds(map) && InSupportRange(beside, cell) && beside.GetEdifice(map)?.def.holdsRoof == true));
            return reached;
        }

        private static bool InSupportRange(IntVec3 cell, IntVec3 from)
        {
            return cell.InHorDistOf(from, RoofCollapseUtility.RoofMaxSupportDistance);
        }

        // Whether any cell near enough to carry a roof over this one passes the test.
        internal static bool AnyInSupportRadius(IntVec3 cell, Func<IntVec3, bool> holds)
        {
            return GenRadial.RadialPattern.Take(RoofCollapseUtility.RoofSupportRadialCellsCount).Any(offset => holds(cell + offset));
        }

        private static bool HasQueuedRoofSupport(Map map, IntVec3 cell)
        {
            return AnyInSupportRadius(cell, near => near.InBounds(map) && !near.Fogged(map) && near.GetThingList(map).Any(thing =>
                thing.Faction == Faction.OfPlayer && thing.def.entityDefToBuild is ThingDef def && def.holdsRoof));
        }

        // A pen preview stops after this many cells, so a marker on open ground answers quickly.
        private const int MaxPenCells = 3600;
        private const int ForageDecimals = 2;
        private const string MapEdgeBoundary = "map edge";

        // The flood fill from a pen marker so far: cells still to look at, what it counted, and the first
        // boundary that let it out (the map edge wins over fog, as it means the pen is certainly open).
        private sealed class PenFill
        {
            public readonly Queue<IntVec3> Pending = new Queue<IntVec3>();
            public readonly HashSet<IntVec3> Seen;
            public readonly MapPastureNutritionCalculator Pasture = new MapPastureNutritionCalculator();
            public int Cells;
            public int Growing;
            public int Soil;
            public float Forage;
            public string Boundary;

            public PenFill(Map map, IntVec3 marker)
            {
                Seen = new HashSet<IntVec3> { marker };
                Pending.Enqueue(marker);
                Pasture.Reset(map);
            }
        }

        internal static object PreviewPen(Map map, IntVec3 marker, Dictionary<IntVec3, List<BuildPlacement>> planned)
        {
            var fill = new PenFill(map, marker);
            while (fill.Pending.Count > 0 && fill.Cells < MaxPenCells)
                VisitPenCell(map, marker, planned, fill, fill.Pending.Dequeue());
            if (fill.Pending.Count > 0) fill.Boundary = fill.Boundary ?? "cell limit";
            return PenReply(marker, fill);
        }

        // One cell of the fill: a boundary, a blocked cell, or a pen cell counted and spread from.
        private static void VisitPenCell(Map map, IntVec3 marker, Dictionary<IntVec3, List<BuildPlacement>> planned,
            PenFill fill, IntVec3 cell)
        {
            if (!cell.InBounds(map) || cell.OnEdge(map))
            {
                fill.Boundary = MapEdgeBoundary;
                return;
            }
            if (cell.Fogged(map))
            {
                fill.Boundary = fill.Boundary ?? "unexplored";
                return;
            }
            // The marker's own cell is always in the pen, whatever stands on it.
            if (cell != marker && PenBlockedAt(map, cell, planned))
                return;
            CountPenCell(map, cell, fill);
            SpreadPenFill(cell, fill);
        }

        private static bool PenBlockedAt(Map map, IntVec3 cell, Dictionary<IntVec3, List<BuildPlacement>> planned)
        {
            return !cell.WalkableByFenceBlocked(map) || cell.GetThingList(map).Any(ThingBlocksPen) ||
                planned.TryGetValue(cell, out List<BuildPlacement> plans) && plans.Any(plan => BlocksPen(plan.Def));
        }

        // A door blocks unless roaming animals can pass it; a blueprint or frame blocks as what it will become.
        private static bool ThingBlocksPen(Thing thing)
        {
            return thing is Building_Door door
                ? !AnimalPenEnclosureCalculator.RoamerCanPass(door)
                : BlocksPen(thing.def.entityDefToBuild as ThingDef ?? thing.def);
        }

        private static void CountPenCell(Map map, IntVec3 cell, PenFill fill)
        {
            fill.Cells++;
            if (map.fertilityGrid.FertilityAt(cell) >= GrowingSummary.ZoneMinFertility()) fill.Soil++;
            if (cell.GetRoof(map) == null) fill.Forage += fill.Pasture.GetAverageNutritionPerDayToday(cell.GetTerrain(map));
            if (map.zoneManager.ZoneAt(cell) is Zone_Growing) fill.Growing++;
        }

        private static void SpreadPenFill(IntVec3 cell, PenFill fill)
        {
            foreach (IntVec3 direction in GenAdj.CardinalDirections)
            {
                IntVec3 next = cell + direction;
                if (fill.Seen.Add(next)) fill.Pending.Enqueue(next);
            }
        }

        // Forage is only given for an enclosed pen: a leaking one would count the open map.
        private static Dictionary<string, object> PenReply(IntVec3 marker, PenFill fill)
        {
            string boundary = fill.Boundary;
            return Dto.Obj(Dto.Field("anchor", ReadUtil.Cell(marker)), Dto.Field("enclosed", PenEnclosed(boundary)),
                Dto.Field("boundary", boundary), Dto.Field("cellsVisited", fill.Cells),
                Dto.Field("forageNutritionPerDayToday", boundary == null ? (double?)System.Math.Round(fill.Forage, ForageDecimals) : null),
                Dto.Field("farmableCells", fill.Soil), Dto.Field("growingZoneCells", fill.Growing));
        }

        // True when nothing let the fill out, false at the map edge, unknown when fog or the cell limit stopped it.
        private static bool? PenEnclosed(string boundary)
        {
            if (boundary == null)
                return true;
            return boundary == MapEdgeBoundary ? false : (bool?)null;
        }

        private static bool BlocksPen(ThingDef def) => def != null &&
            (def.IsFence || def.IsDoor && !AnimalPenEnclosureCalculator.RoamerCanPass(def) || def.passability == Traversability.Impassable);
    }
}
