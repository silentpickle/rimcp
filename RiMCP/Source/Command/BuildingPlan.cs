using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Read;
using Verse;

namespace RiMCP.Command
{
    internal static partial class BuildService
    {
        private const int MaxExpandedPlacements = 256;
        private const int MinDoorApproaches = 2;
        // Walls hold the roof up to RoofCollapseUtility's support radius (6.9 cells), so an interior
        // no deeper than this on either axis is fully supported without columns.
        private const int MaxInteriorWithoutColumns = 12;
        // Columns stand one per tile of at most this many cells a side.
        private const int ColumnTile = 9;
        private const int MaxShapeOrigin = 1000;
        private const int MaxShapeSide = 60;
        private const int MinPerimeterSide = 3;

        private static PlacementBody[] Expand(PlacementBody[] entries)
        {
            string repeated = MoveRules.Repeated(entries.Select(entry => entry?.ThingId));
            if (repeated != null)
                throw new CommandException(HttpStatus.BadRequest, "'" + repeated + "' is moved twice in this request. Each building can go to one place.");
            var expanded = new List<List<PlacementBody>>();
            int count = 0;
            for (int index = 0; index < entries.Length; index++)
            {
                expanded.Add(ExpandEntry(entries[index], index));
                count += expanded[index].Count;
                RequireWithinExpansionLimit(count);
            }
            AddColumns(entries, expanded);
            var cells = expanded.SelectMany(list => list).ToList();
            RequireWithinExpansionLimit(cells.Count);
            if (cells.Count == 0)
                throw new CommandException(HttpStatus.BadRequest, "The plan leaves no placements.");
            return cells.ToArray();
        }

        private static void RequireWithinExpansionLimit(int count)
        {
            if (count > MaxExpandedPlacements)
                throw new CommandException(HttpStatus.BadRequest, "Split plans larger than " + MaxExpandedPlacements + " expanded placements.");
        }

        // Columns come last, so walls anywhere in the request (partitions given after the
        // perimeter included) can hold the roof instead. Each perimeter's columns follow its walls.
        private static void AddColumns(PlacementBody[] entries, List<List<PlacementBody>> expanded)
        {
            for (int index = 0; index < entries.Length; index++)
            {
                if (!entries[index].Columns) continue;
                HashSet<IntVec3> supports = PlannedSupports(expanded, index);
                expanded[index].AddRange(Columns(entries[index], ShapeBounds(entries[index]), supports));
            }
        }

        // Cells of roof-holding placements from the request's other entries and, when there are
        // any, the perimeter's own walls: a room a partition closes off is held by both. With no
        // other roof holders the grid stays independent of the perimeter, as before.
        private static HashSet<IntVec3> PlannedSupports(List<List<PlacementBody>> expanded, int except)
        {
            HashSet<IntVec3> supports = RoofHolderCells(expanded.Where((list, index) => index != except).SelectMany(list => list));
            if (supports.Count > 0)
                supports.UnionWith(RoofHolderCells(expanded[except]));
            return supports;
        }

        private static HashSet<IntVec3> RoofHolderCells(IEnumerable<PlacementBody> placements)
        {
            return new HashSet<IntVec3>(placements.Where(p => HoldsRoof(p.Def)).Select(p => new IntVec3(p.X.Value, 0, p.Z.Value)));
        }

        private static readonly HashSet<string> KnownRoofHolders = new HashSet<string> { "Wall", "Column" };

        private static bool HoldsRoof(string defName)
        {
            ThingDef def = string.IsNullOrEmpty(defName) ? null : DefDatabase<ThingDef>.GetNamedSilentFail(defName);
            return def?.holdsRoof ?? KnownRoofHolders.Contains(defName ?? "");
        }

        private static List<PlacementBody> ExpandEntry(PlacementBody entry, int index)
        {
            if (entry == null || !entry.X.HasValue || !entry.Z.HasValue)
                throw new CommandException(HttpStatus.BadRequest, "placements[" + index + "] needs x and z.");
            entry.EntryIndex = index;
            string extra = entry.ThingId == null ? null : MoveRules.ExtraField(entry.Def, entry.Stuff, entry.Shape);
            if (extra != null)
                throw new CommandException(HttpStatus.BadRequest, "placements[" + index + "]: " + extra);
            if (entry.Shape != null)
                return ExpandShapeAt(entry, index);
            if (entry.Width.HasValue || entry.Height.HasValue || entry.Openings != null || entry.Sides != null || entry.Columns)
                throw new CommandException(HttpStatus.BadRequest, "Dimensions, openings and columns require a shape.");
            return new List<PlacementBody> { entry };
        }

        private static List<PlacementBody> ExpandShapeAt(PlacementBody entry, int index)
        {
            try
            {
                return ExpandShape(entry);
            }
            catch (CommandException exception)
            {
                throw new CommandException(HttpStatus.BadRequest, "placements[" + index + "]: " + exception.Message);
            }
        }

        private static List<PlacementBody> ExpandShape(PlacementBody entry)
        {
            CellRect bounds = ShapeBounds(entry);
            bool shell = entry.Shape == "perimeter";
            HashSet<IntVec3> holes = ShapeHoles(entry, bounds);
            Dictionary<string, SideBody> sides = ShapeSides(entry);
            var cells = new List<PlacementBody>();
            foreach (var cell in bounds)
            {
                if ((shell && !bounds.IsOnEdge(cell)) || holes.Contains(cell)) continue;
                cells.Add(EdgePlacement(entry, cell, SideFor(cell, bounds, sides)));
            }
            if (entry.Columns && entry.Def != "Wall")
                throw new CommandException(HttpStatus.BadRequest, "Automatic columns require a Wall perimeter.");
            return cells;
        }

        private static CellRect ShapeBounds(PlacementBody entry)
        {
            int x = entry.X.Value, z = entry.Z.Value;
            int width = entry.Width ?? 1, height = entry.Height ?? 1;
            if (x < 0 || x > MaxShapeOrigin || z < 0 || z > MaxShapeOrigin || width < 1 || width > MaxShapeSide || height < 1 || height > MaxShapeSide)
                throw new CommandException(HttpStatus.BadRequest, "Shape origin must be 0–" + MaxShapeOrigin + " and dimensions 1–" + MaxShapeSide + ".");
            bool shell = entry.Shape == "perimeter";
            if (shell ? width < MinPerimeterSide || height < MinPerimeterSide :
                entry.Shape != "line" || (width > 1 && height > 1) || entry.Sides != null || entry.Columns)
                throw new CommandException(HttpStatus.BadRequest, "A perimeter needs at least " + MinPerimeterSide + "x" + MinPerimeterSide + ". A line needs width or height 1 and cannot have sides or columns.");
            return new CellRect(x, z, width, height);
        }

        private static HashSet<IntVec3> ShapeHoles(PlacementBody entry, CellRect bounds)
        {
            var holes = new HashSet<IntVec3>();
            foreach (var opening in entry.Openings ?? new CellRectBody[0])
            {
                if (opening == null || !opening.X.HasValue || !opening.Z.HasValue || opening.Width.HasValue || opening.Height.HasValue)
                    throw new CommandException(HttpStatus.BadRequest, "Each opening needs one absolute x and z.");
                var cell = new IntVec3(opening.X.Value, 0, opening.Z.Value);
                if (!bounds.Contains(cell) || !bounds.IsOnEdge(cell) || !holes.Add(cell))
                    throw new CommandException(HttpStatus.BadRequest, "Openings must be unique cells on the perimeter or line.");
            }
            return holes;
        }

        private static readonly string[] CompassEdges = { "north", "south", "east", "west" };

        private static Dictionary<string, SideBody> ShapeSides(PlacementBody entry)
        {
            var sides = new Dictionary<string, SideBody>();
            foreach (SideBody side in entry.Sides ?? new SideBody[0])
            {
                if (side == null || !CompassEdges.Contains(side.Edge)
                    || sides.ContainsKey(side.Edge) || (string.IsNullOrWhiteSpace(side.Def) && string.IsNullOrWhiteSpace(side.Stuff)))
                    throw new CommandException(HttpStatus.BadRequest, "Each side needs a unique compass edge and a def or stuff override.");
                sides.Add(side.Edge, side);
            }
            return sides;
        }

        // North and south overrides win at shared corners.
        private static SideBody SideFor(IntVec3 cell, CellRect bounds, Dictionary<string, SideBody> sides)
        {
            SideBody side = null;
            if (cell.z == bounds.maxZ) sides.TryGetValue("north", out side);
            if (cell.z == bounds.minZ) sides.TryGetValue("south", out side);
            if (side == null && cell.x == bounds.maxX) sides.TryGetValue("east", out side);
            if (side == null && cell.x == bounds.minX) sides.TryGetValue("west", out side);
            return side;
        }

        private static PlacementBody EdgePlacement(PlacementBody entry, IntVec3 cell, SideBody side)
        {
            bool changedDef = side?.Def != null && side.Def != entry.Def;
            return new PlacementBody { EntryIndex = entry.EntryIndex, Def = side?.Def ?? entry.Def,
                Stuff = side?.Stuff ?? (changedDef ? null : entry.Stuff), Rotation = changedDef ? null : entry.Rotation, X = cell.x, Z = cell.z };
        }

        // A tile whose every cell is already within the support radius of planned walls needs no column.
        private static List<PlacementBody> Columns(PlacementBody entry, CellRect bounds, HashSet<IntVec3> supports)
        {
            var columns = new List<PlacementBody>();
            int width = bounds.Width - 2, height = bounds.Height - 2;
            if (width <= MaxInteriorWithoutColumns || height <= MaxInteriorWithoutColumns)
                return columns;
            // Cover the entire interior independently of missing perimeter segments. Each
            // tile is at most 9x9, with its furthest corner inside the game's support radius.
            int nx = (width + ColumnTile - 1) / ColumnTile, nz = (height + ColumnTile - 1) / ColumnTile;
            for (int ix = 0; ix < nx; ix++)
            {
                for (int iz = 0; iz < nz; iz++)
                    columns.AddRange(TileColumn(entry, bounds, new IntVec3(ix, 0, iz), new IntVec3(nx, 0, nz), supports));
            }
            return columns;
        }

        // The column at the middle of tile (ix, iz) of an nx by nz grid over the interior, or none
        // when planned walls already hold the roof over the whole tile.
        private static IEnumerable<PlacementBody> TileColumn(PlacementBody entry, CellRect bounds, IntVec3 tile, IntVec3 grid, HashSet<IntVec3> supports)
        {
            int width = bounds.Width - 2, height = bounds.Height - 2;
            var area = CellRect.FromLimits(bounds.minX + 1 + tile.x * width / grid.x, bounds.minZ + 1 + tile.z * height / grid.z,
                bounds.minX + (tile.x + 1) * width / grid.x, bounds.minZ + (tile.z + 1) * height / grid.z);
            if (supports.Count > 0 && area.Cells.All(cell => WithinSupportRadius(cell, supports)))
                yield break;
            yield return new PlacementBody { EntryIndex = entry.EntryIndex, Def = "Column", Stuff = entry.Stuff,
                X = bounds.minX + 1 + (2 * tile.x + 1) * width / (2 * grid.x),
                Z = bounds.minZ + 1 + (2 * tile.z + 1) * height / (2 * grid.z) };
        }

        private static bool WithinSupportRadius(IntVec3 cell, HashSet<IntVec3> supports)
        {
            for (int i = 0; i < RoofCollapseUtility.RoofSupportRadialCellsCount; i++)
            {
                if (supports.Contains(cell + GenRadial.RadialPattern[i])) return true;
            }
            return false;
        }

        // A cooler does nothing while its cooled or exhaust cell is impassable (Building_Cooler.TickRare).
        // The placement stays allowed, since a plug wall on the exhaust is a deliberate retrofit step.
        private static List<string> BlockedCoolerSides(IntVec3 cooled, IntVec3 exhaust, Func<IntVec3, bool> blocked)
        {
            var sides = new List<string>();
            if (blocked(cooled)) sides.Add(CoolerSideText("cooled", cooled));
            if (blocked(exhaust)) sides.Add(CoolerSideText("exhaust", exhaust));
            return sides;
        }

        private static string CoolerSideText(string side, IntVec3 cell)
        {
            return "The cooler's " + side + " side " + cell.x + "," + cell.z
                + " is or will be impassable (wall, rock or unexplored), so the cooler will not run until it is clear.";
        }

        // Why a planned powered building will have no power once built, or null. A conduit planned in
        // the same request within reach decides the connection when it is built, so it is not judged.
        private static string PowerReachWarning(bool transmitterFound, IntVec3 transmitter, bool gridHasSource, bool plannedInRange)
        {
            if (plannedInRange)
                return null;
            if (!transmitterFound)
                return "No conduit or powered building within " + PowerGrids.ConnectRange + " cells, so it will not connect to power. Plan a conduit from the grid to it.";
            if (gridHasSource)
                return null;
            return "Its nearest conduit, at " + transmitter.x + "," + transmitter.z + ", is on a grid with no generator or battery, so it will have no power.";
        }

        private static bool WithinPowerReach(IntVec3 a, IntVec3 b)
        {
            return Math.Abs(a.x - b.x) <= PowerGrids.ConnectRange && Math.Abs(a.z - b.z) <= PowerGrids.ConnectRange;
        }

        private static bool NeedsPower(ThingDef def)
        {
            CompProperties_Power power = def.GetCompProperties<CompProperties_Power>();
            return power != null && !power.transmitsPower && power.PowerConsumption > 0f
                && typeof(CompPowerTrader).IsAssignableFrom(power.compClass);
        }

        private static bool TransmitsPower(ThingDef def)
        {
            return def.GetCompProperties<CompProperties_Power>()?.transmitsPower == true;
        }

        private sealed class BuildingPlan
        {
            private readonly BuildPlacement[] buildings;
            private readonly PlacementBody[] entries;
            private readonly IntVec3[] anchors;
            private readonly CellRect[] footprints;
            private readonly HashSet<IntVec3> impassable = new HashSet<IntVec3>();

            public BuildingPlan(BuildPlacement[] buildings, PlacementBody[] entries)
            {
                this.buildings = buildings;
                this.entries = entries;
                anchors = entries.Select(p => new IntVec3(p.X.Value, 0, p.Z.Value)).ToArray();
                footprints = buildings.Select((b, i) => GenAdj.OccupiedRect(anchors[i], b.Rotation, b.Def.Size)).ToArray();
                for (int i = 0; i < buildings.Length; i++)
                    if (PlannedRoutes.Blocks(buildings[i].Def))
                        impassable.UnionWith(footprints[i]);
            }

            public string DoorBlocker(int index, Map map)
            {
                if (!buildings[index].Def.IsDoor || buildings[index].Def.Size != IntVec2.One)
                    return null;
                var blocked = new HashSet<IntVec3>();
                foreach (var direction in GenAdj.CardinalDirections)
                {
                    var cell = anchors[index] + direction;
                    if (cell.InBounds(map) && !cell.Fogged(map) && cell.Walkable(map) && !impassable.Contains(cell)
                        && !cell.GetThingList(map).Any(t => PlannedRoutes.Blocks(t.def.entityDefToBuild as ThingDef)))
                        continue;
                    blocked.Add(cell);
                }
                // The game accepts doors at bends, tunnel mouths and fog edges, so only a door this
                // request itself leaves without a way in and a way out is refused.
                bool planBlocks = blocked.Any(impassable.Contains);
                bool twoApproaches = GenAdj.CardinalDirections.Length - blocked.Count >= MinDoorApproaches;
                return twoApproaches || !planBlocks ? null : "This plan leaves the door fewer than two walkable approaches. Blocked or unavailable: " + string.Join(" / ", blocked.Select(CellLabel).ToArray()) + ".";
            }

            private static string CellLabel(IntVec3 cell) => cell.x + "," + cell.z;

            // Which side each planned cooler will cool, so a backwards cooler is caught before it
            // is built. Null when the plan has no cooler.
            private object[] CoolerSides()
            {
                var coolers = new List<object>();
                for (int i = 0; i < buildings.Length; i++)
                {
                    if (!typeof(Building_Cooler).IsAssignableFrom(buildings[i].Def.thingClass))
                    {
                        continue;
                    }
                    coolers.Add(Dto.Obj(
                        Dto.Field("x", anchors[i].x),
                        Dto.Field("z", anchors[i].z),
                        Dto.Field("rotation", BuildPlacement.RotationName(buildings[i].Rotation)),
                        Dto.Field("cooledCell", Position(TemperatureControlRead.CooledCell(anchors[i], buildings[i].Rotation))),
                        Dto.Field("exhaustCell", Position(TemperatureControlRead.ExhaustCell(anchors[i], buildings[i].Rotation)))));
                }
                return coolers.Count == 0 ? null : coolers.ToArray();
            }

            private IEnumerable<object> CoolerWarnings(Map map)
            {
                for (int i = 0; i < buildings.Length; i++)
                {
                    if (!typeof(Building_Cooler).IsAssignableFrom(buildings[i].Def.thingClass)) continue;
                    IntVec3 cooled = TemperatureControlRead.CooledCell(anchors[i], buildings[i].Rotation);
                    IntVec3 exhaust = TemperatureControlRead.ExhaustCell(anchors[i], buildings[i].Rotation);
                    foreach (string reason in BlockedCoolerSides(cooled, exhaust, cell => CoolerCellBlocked(cell, map)))
                        yield return PlanEvaluation.Verdict(entries[i].EntryIndex, anchors[i], "coolerSideBlocked", reason);
                }
            }

            public List<object> PlacementWarnings(Map map)
            {
                return CoolerWarnings(map).Concat(PowerWarnings(map)).Concat(MoveWarnings(map)).ToList();
            }

            // What taking a standing building away does where it stands now.
            private IEnumerable<object> MoveWarnings(Map map)
            {
                for (int i = 0; i < buildings.Length; i++)
                {
                    string caution = (buildings[i] as MovePlacement)?.Caution();
                    if (caution != null)
                        yield return PlanEvaluation.Verdict(entries[i].EntryIndex, anchors[i], "occupiedPlatform", caution);
                }
                List<Thing> leaving = buildings.Where((building, i) => LeavesPlace(i, map)).Select(building => (Thing)building.Standing).ToList();
                object cut = leaving.Count == 0 ? null : new PowerRemoval(map).Warning(leaving);
                if (cut != null)
                    yield return cut;
            }

            // Ordered already, or allowed there: a refused move takes nothing away.
            private bool LeavesPlace(int index, Map map)
            {
                BuildPlacement building = buildings[index];
                return building.Standing != null && !NothingToBuild(index, map)
                    && (building.Existing(anchors[index], map) != null || building.CannotPlaceAt(anchors[index]) == null);
            }

            // The placements at these indexes, as the route check takes them.
            private IEnumerable<RouteBuilding> RouteBuildings(IEnumerable<int> indexes)
            {
                return indexes.Select(i => new RouteBuilding
                {
                    Entry = entries[i].EntryIndex, Def = buildings[i].Def, Footprint = footprints[i],
                    Leaves = buildings[i].Standing, Replaces = buildings[i].EarlierOrder
                });
            }

            // The routes people have now, or null when the plan blocks nothing. Read it before placing.
            public PlannedRoutes RoutesBefore(Map map)
            {
                return PlannedRoutes.Before(map, RouteBuildings(Enumerable.Range(0, buildings.Length).Where(i => !NothingToBuild(i, map))));
            }

            // Off the map, unexplored, or built already: this plan changes nothing there.
            private bool NothingToBuild(int index, Map map)
            {
                IntVec3 cell = anchors[index];
                if (!cell.InBounds(map) || cell.Fogged(map))
                    return true;
                Thing existing = buildings[index].Existing(cell, map);
                return existing != null && BuildPlacement.StateOf(existing) == "built";
            }

            public IEnumerable<object> RouteWarnings(PlannedRoutes before, List<int> standing)
            {
                return before == null ? Enumerable.Empty<object>() : before.Warnings(RouteBuildings(standing));
            }

            private IEnumerable<object> PowerWarnings(Map map)
            {
                for (int i = 0; i < buildings.Length; i++)
                {
                    if (!NeedsPower(buildings[i].Def) || !anchors[i].InBounds(map)) continue;
                    string reason = PowerWarningAt(i, map);
                    if (reason != null)
                        yield return PlanEvaluation.Verdict(entries[i].EntryIndex, anchors[i], "noPowerConnection", reason);
                }
            }

            private string PowerWarningAt(int index, Map map)
            {
                bool planned = Enumerable.Range(0, buildings.Length).Any(other => other != index
                    && TransmitsPower(buildings[other].Def) && WithinPowerReach(anchors[other], anchors[index]));
                CompPower best = planned ? null : PowerConnectionMaker.BestTransmitterForConnector(anchors[index], map);
                return PowerReachWarning(best != null, best?.parent.Position ?? IntVec3.Invalid, best?.transNet?.hasPowerSource == true, planned);
            }

            // Impassable now, or once this request or an earlier blueprint is built.
            private bool CoolerCellBlocked(IntVec3 cell, Map map)
            {
                if (impassable.Contains(cell) || !cell.InBounds(map) || cell.Fogged(map) || cell.Impassable(map))
                    return true;
                return cell.GetThingList(map).Any(t => PlannedRoutes.Blocks(t.def.entityDefToBuild as ThingDef));
            }

            // Radial coverage after construction. The game also needs a connected roof and
            // finished supports. Blueprints from unrelated projects are never assumed complete.
            private static object RoofCoverage(PlacementBody room, HashSet<IntVec3> supports, Map map)
            {
                var interior = new CellRect(room.X.Value + 1, room.Z.Value + 1, room.Width.Value - 2, room.Height.Value - 2);
                var missing = new List<IntVec3>();
                foreach (IntVec3 cell in interior)
                {
                    bool covered = false;
                    for (int i = 0; i < RoofCollapseUtility.RoofSupportRadialCellsCount; i++)
                    {
                        var near = cell + GenRadial.RadialPattern[i];
                        if (supports.Contains(near) || (near.InBounds(map) && !near.Fogged(map) && near.GetEdifice(map)?.def.holdsRoof == true))
                        {
                            covered = true;
                            break;
                        }
                    }
                    if (!covered) missing.Add(cell);
                }
                return Dto.Obj(Dto.Field("x", interior.minX), Dto.Field("z", interior.minZ),
                    Dto.Field("interiorWidth", interior.Width), Dto.Field("interiorHeight", interior.Height),
                    Dto.Field("outsideSupportRadius", missing.Count), Dto.Field("examples", missing.Take(8).Select(Position).ToArray()),
                    Dto.Field("note", "Projected after construction. Finish supports before roofing; roof connectivity and build order still matter."));
            }

            public object SubmittedRoofCoverage(Map map, PlacementBody[] rooms)
            {
                var supports = new HashSet<IntVec3>();
                for (int i = 0; i < buildings.Length; i++)
                {
                    if (buildings[i].Def.holdsRoof && anchors[i].InBounds(map) && !anchors[i].Fogged(map)
                        && buildings[i].Existing(anchors[i], map) != null)
                        supports.UnionWith(footprints[i]);
                }
                return rooms.Select(room => RoofCoverage(room, supports, map)).ToArray();
            }

            // A reply lists the first few effect placements and pens, and counts the rest.
            private const int MaxListedEffects = 4;
            private const int MaxListedPens = 4;

            // What the preview has found so far, placement by placement, in request order.
            private sealed class PreviewTally
            {
                public readonly Dictionary<string, int> Costs = new Dictionary<string, int>();
                public readonly List<object> Rejected = new List<object>();
                public readonly List<object> Warnings = new List<object>();
                public readonly List<object> Verdicts;
                public readonly List<IntVec3> PenMarkers = new List<IntVec3>();
                // Placements that are there already or can be placed, by index.
                public readonly List<int> Standing = new List<int>();
                // The ones of those still to be placed.
                public readonly HashSet<int> New = new HashSet<int>();
                public readonly Dictionary<IntVec3, List<BuildPlacement>> Accepted = new Dictionary<IntVec3, List<BuildPlacement>>();
                public readonly HashSet<IntVec3> Supports = new HashSet<IntVec3>();
                public readonly HashSet<Tuple<IntVec3, ThingDef, ThingDef, Rot4>> PlannedAnchors = new HashSet<Tuple<IntVec3, ThingDef, ThingDef, Rot4>>();
                public int Ready;
                public int Satisfied;

                public PreviewTally(bool includeVerdicts)
                {
                    Verdicts = includeVerdicts ? new List<object>() : null;
                }
            }

            public object Preview(Map map, PlacementBody[] rooms, bool includeVerdicts, bool includeEffects)
            {
                return Reply(map, rooms, Judged(map, includeVerdicts), includeEffects);
            }

            // The preview with the plan listed as work to do, room by room.
            public Dictionary<string, object> StagedPreview(Map map, PlacementBody[] rooms, bool includeVerdicts, bool includeEffects)
            {
                PreviewTally tally = Judged(map, includeVerdicts);
                Dictionary<string, object> reply = Reply(map, rooms, tally, includeEffects);
                reply["stages"] = new PlanStages(map, tally.Standing.Select(i => StageBuildingAt(i, tally)).ToList()).Describe();
                return reply;
            }

            private StageBuilding StageBuildingAt(int index, PreviewTally tally)
            {
                return new StageBuilding
                {
                    Def = buildings[index].Def,
                    Footprint = footprints[index],
                    Cost = tally.New.Contains(index) ? buildings[index].Cost() : null
                };
            }

            private PreviewTally Judged(Map map, bool includeVerdicts)
            {
                var tally = new PreviewTally(includeVerdicts);
                for (int i = 0; i < buildings.Length; i++)
                    JudgePlacement(i, map, tally);
                return tally;
            }

            private Dictionary<string, object> Reply(Map map, PlacementBody[] rooms, PreviewTally tally, bool includeEffects)
            {
                tally.Warnings.AddRange(PlacementWarnings(map));
                tally.Warnings.AddRange(RouteWarnings(RoutesBefore(map), tally.Standing));
                int[] effectIndices = includeEffects ? EffectIndices(map) : null;
                return PreviewReply(map, rooms, tally, effectIndices);
            }

            // One placement: already satisfied, rejected with a reason, or ready and counted.
            private void JudgePlacement(int index, Map map, PreviewTally tally)
            {
                BuildPlacement b = buildings[index];
                var identity = Tuple.Create(anchors[index], b.Def, b.Stuff, b.Rotation);
                WarnDifferentWall(index, map, tally.Warnings);
                if (anchors[index].InBounds(map) && IsSatisfied(index, identity, map, tally.PlannedAnchors))
                {
                    CountSatisfied(index, tally);
                    return;
                }
                string reason = RefusalAt(index, map) ?? OverlapAt(index, tally.Accepted);
                if (reason != null)
                {
                    Reject(index, reason, tally);
                    return;
                }
                Accept(index, identity, tally);
            }

            private void WarnDifferentWall(int index, Map map, List<object> warnings)
            {
                BuildPlacement b = buildings[index];
                IntVec3 cell = anchors[index];
                Building wall = cell.InBounds(map) && !cell.Fogged(map) ? cell.GetEdifice(map) : null;
                if (b.Def.building?.isWall == true && wall?.def.building?.isWall == true && wall.Stuff != b.Stuff)
                {
                    warnings.Add(PlanEvaluation.Verdict(entries[index].EntryIndex, cell, "differentWallMaterial",
                        "Existing " + wall.LabelNoCount + " uses another material."));
                }
            }

            // The same placement earlier in this request, or a blueprint, frame or building already there.
            private bool IsSatisfied(int index, Tuple<IntVec3, ThingDef, ThingDef, Rot4> identity, Map map,
                HashSet<Tuple<IntVec3, ThingDef, ThingDef, Rot4>> plannedAnchors)
            {
                IntVec3 cell = anchors[index];
                return plannedAnchors.Contains(identity) || (!cell.Fogged(map) && buildings[index].Existing(cell, map) != null);
            }

            private void CountSatisfied(int index, PreviewTally tally)
            {
                BuildPlacement b = buildings[index];
                if (b.Def.holdsRoof) tally.Supports.UnionWith(footprints[index]);
                tally.Verdicts?.Add(PlanEvaluation.Verdict(entries[index].EntryIndex, anchors[index], "alreadySatisfied"));
                if (b.Def.HasComp(typeof(CompAnimalPenMarker))) tally.PenMarkers.Add(anchors[index]);
                tally.Standing.Add(index);
                tally.Satisfied++;
            }

            // Why the game would refuse the placement on its own, or null.
            private string RefusalAt(int index, Map map)
            {
                BuildPlacement b = buildings[index];
                IntVec3 cell = anchors[index];
                if (!cell.InBounds(map))
                    return "Outside the map.";
                return b.Unavailable(map) ?? b.CannotPlaceAt(cell) ?? DoorBlocker(index, map);
            }

            private string OverlapAt(int index, Dictionary<IntVec3, List<BuildPlacement>> accepted)
            {
                BuildPlacement b = buildings[index];
                bool overlaps = footprints[index].Any(c => accepted.ContainsKey(c) && accepted[c].Any(
                    other => !GenConstruct.CanPlaceBlueprintOver(b.Def, other.Def.blueprintDef ?? other.Def, b.Stuff, other.Stuff)));
                return overlaps ? "Overlaps an earlier placement in this request." : null;
            }

            private void Reject(int index, string reason, PreviewTally tally)
            {
                IntVec3 cell = anchors[index];
                tally.Rejected.Add(Dto.Obj(Dto.Field("entryIndex", entries[index].EntryIndex), Dto.Field("thingId", buildings[index].MovedId), Dto.Field("def", buildings[index].Def.defName),
                    Dto.Field("x", cell.x), Dto.Field("z", cell.z), Dto.Field("reason", reason)));
                tally.Verdicts?.Add(PlanEvaluation.Verdict(entries[index].EntryIndex, cell, "rejected", reason));
            }

            private void Accept(int index, Tuple<IntVec3, ThingDef, ThingDef, Rot4> identity, PreviewTally tally)
            {
                BuildPlacement b = buildings[index];
                IntVec3 cell = anchors[index];
                tally.Verdicts?.Add(PlanEvaluation.Verdict(entries[index].EntryIndex, cell, "ready"));
                if (b.Def.HasComp(typeof(CompAnimalPenMarker))) tally.PenMarkers.Add(cell);
                foreach (var c in footprints[index])
                {
                    if (!tally.Accepted.ContainsKey(c)) tally.Accepted[c] = new List<BuildPlacement>();
                    tally.Accepted[c].Add(b);
                }
                if (b.Def.holdsRoof) tally.Supports.UnionWith(footprints[index]);
                tally.PlannedAnchors.Add(identity);
                tally.Standing.Add(index);
                tally.New.Add(index);
                tally.Ready++;
                AddCosts(b, tally.Costs);
            }

            private static void AddCosts(BuildPlacement building, Dictionary<string, int> costs)
            {
                foreach (var material in building.Cost())
                {
                    string name = material.thingDef.defName;
                    costs.TryGetValue(name, out int count);
                    costs[name] = count + material.count;
                }
            }

            private int[] EffectIndices(Map map)
            {
                return Enumerable.Range(0, buildings.Length).Where(index =>
                    anchors[index].InBounds(map) && !anchors[index].Fogged(map) && EffectCapture.Supports(buildings[index].Def)).ToArray();
            }

            // The fields are built in this order, so the game is read in the same order as before.
            private Dictionary<string, object> PreviewReply(Map map, PlacementBody[] rooms, PreviewTally tally, int[] effectIndices)
            {
                return Dto.Obj(Dto.Field("ready", tally.Ready), Dto.Field("alreadySatisfied", tally.Satisfied), Dto.Field("rejectedCount", tally.Rejected.Count),
                    Dto.Field("results", tally.Rejected.ToArray()), Dto.Field("materialEstimate", tally.Costs),
                    Dto.Field("materialBudget", PlanEvaluation.MaterialBudget(map, tally.Costs)),
                    Dto.Field("verdicts", tally.Verdicts?.ToArray()),
                    Dto.Field("effects", EffectsReply(map, effectIndices)),
                    Dto.Field("omittedEffectPlacements", effectIndices?.Length > MaxListedEffects ? (int?)(effectIndices.Length - MaxListedEffects) : null),
                    Dto.Field("warnings", tally.Warnings.Count == 0 ? null : tally.Warnings.ToArray()),
                    Dto.Field("pens", PensReply(map, tally)),
                    Dto.Field("roofSupport", rooms.Select(room => RoofCoverage(room, tally.Supports, map)).ToArray()),
                    Dto.Field("columns", anchors.Where((c, i) => buildings[i].Def.defName == "Column").Select(Position).ToArray()),
                    Dto.Field("coolers", CoolerSides()),
                    Dto.Field("footprint", FootprintReply()));
            }

            private object[] EffectsReply(Map map, int[] effectIndices)
            {
                return effectIndices?.Take(MaxListedEffects).Select(index => Dto.Obj(
                    Dto.Field("entryIndex", entries[index].EntryIndex), Dto.Field("anchor", ReadUtil.Cell(anchors[index])),
                    Dto.Field("groups", EffectCapture.Describe(EffectCapture.Placement(map, buildings[index].Def,
                        anchors[index], buildings[index].Rotation))))).ToArray();
            }

            private static object[] PensReply(Map map, PreviewTally tally)
            {
                if (tally.PenMarkers.Count == 0)
                    return null;
                return tally.PenMarkers.Distinct().Take(MaxListedPens)
                    .Select(marker => PlanEvaluation.PreviewPen(map, marker, tally.Accepted)).ToArray();
            }

            private Dictionary<string, object> FootprintReply()
            {
                return Dto.Obj(Dto.Field("minX", footprints.Min(r => r.minX)), Dto.Field("minZ", footprints.Min(r => r.minZ)),
                    Dto.Field("maxX", footprints.Max(r => r.maxX)), Dto.Field("maxZ", footprints.Max(r => r.maxZ)));
            }
        }
    }
}
