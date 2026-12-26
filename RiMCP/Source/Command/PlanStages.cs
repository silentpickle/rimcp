using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Read;
using Verse;

namespace RiMCP.Command
{
    // One building of a plan: what it is, where, and what it still costs, null when it is there already.
    internal sealed class StageBuilding
    {
        public ThingDef Def;
        public CellRect Footprint;
        public List<ThingDefCountClass> Cost;
    }

    // A building plan as work to do, room by room: walls, doors, roof, floor, then furniture, with the
    // material each stage needs and what the colony will be short of by then.
    internal sealed class PlanStages
    {
        private const int MaxRooms = 12;

        private readonly Map map;
        private readonly int[] parts;
        private readonly HashSet<int> enclosed;
        private readonly Dictionary<int, List<StageBuilding>> byRoom;
        // Material left after the stages listed so far.
        private readonly Dictionary<ThingDef, int> left = new Dictionary<ThingDef, int>();

        public PlanStages(Map map, List<StageBuilding> buildings)
        {
            this.map = map;
            bool[] open = map.AllCells.Select(cell => !cell.Fogged(map) && cell.WalkableByNormal(map) && cell.GetDoor(map) == null).ToArray();
            foreach (Thing thing in PlanEvaluation.Pending(map))
            {
                Close(open, thing.def.entityDefToBuild as ThingDef, thing.OccupiedRect());
            }
            foreach (StageBuilding building in buildings)
            {
                Close(open, building.Def, building.Footprint);
            }
            parts = MapParts.Label(open, map.Size.x);
            enclosed = StageRules.Enclosed(parts, map.Size.x);
            byRoom = buildings.GroupBy(building => StageRules.RoomOf(Cells(building.Footprint), parts, enclosed, map.Size.x))
                .ToDictionary(room => room.Key, room => room.ToList());
        }

        // Doors close a room here as walls do, so that each room is its own part.
        private void Close(bool[] open, ThingDef def, CellRect footprint)
        {
            if (def == null || !(def.IsDoor || PlannedRoutes.Blocks(def)))
            {
                return;
            }
            foreach (int cell in Cells(footprint))
            {
                open[cell] = false;
            }
        }

        private IEnumerable<int> Cells(CellRect footprint)
        {
            return footprint.Cells.Where(cell => cell.InBounds(map)).Select(map.cellIndices.CellToIndex);
        }

        public Dictionary<string, object> Describe()
        {
            int[] rooms = byRoom.Keys.Where(room => room != MapParts.Closed).OrderBy(room => room).ToArray();
            object[] rows = rooms.Take(MaxRooms).Select(Room).ToArray();
            byRoom.TryGetValue(MapParts.Closed, out List<StageBuilding> elsewhere);
            return Dto.Obj(
                Dto.Field("rooms", rows),
                Dto.Field("omittedRooms", rooms.Length > MaxRooms ? (object)(rooms.Length - MaxRooms) : null),
                Dto.Field("outsideRooms", elsewhere == null ? null : BuildingStages(elsewhere, StageRules.Walls, StageRules.Doors, StageRules.Furniture).ToArray()));
        }

        private Dictionary<string, object> Room(int room)
        {
            List<IntVec3> cells = Enumerable.Range(0, parts.Length).Where(cell => parts[cell] == room).Select(map.cellIndices.IndexToCell).ToList();
            List<StageBuilding> buildings = byRoom[room];
            object[] stages = BuildingStages(buildings, StageRules.Walls, StageRules.Doors)
                .Concat(new[]
                {
                    Surface(StageRules.Roof, cells.Count(ToRoof), "build_roof"),
                    Surface(StageRules.Floor, cells.Count(cell => !Floored(cell)), "place_floor")
                })
                .Concat(BuildingStages(buildings, StageRules.Furniture)).ToArray();
            return Dto.Obj(
                Dto.Field("cell", ReadUtil.Cell(cells[0])),
                Dto.Field("cells", cells.Count),
                Dto.Field("stages", stages));
        }

        // A cell in the game's no-roof area is meant to stay open.
        private bool ToRoof(IntVec3 cell)
        {
            return map.roofGrid.RoofAt(cell) == null && !map.areaManager.NoRoof[cell];
        }

        private bool Floored(IntVec3 cell)
        {
            return map.terrainGrid.TerrainAt(cell).designationCategory == DesignationCategoryDefOf.Floors;
        }

        private static Dictionary<string, object> Surface(string stage, int cells, string tool)
        {
            return Dto.Obj(Dto.Field("stage", stage), Dto.Field("left", cells), Dto.Field("tool", cells > 0 ? tool : null));
        }

        private List<object> BuildingStages(List<StageBuilding> buildings, params string[] stages)
        {
            List<object> rows = new List<object>();
            foreach (string stage in stages)
            {
                List<StageBuilding> members = buildings.Where(building => StageRules.StageOf(building.Def.IsDoor, HoldsUp(building.Def)) == stage).ToList();
                if (members.Count > 0)
                {
                    rows.Add(BuildingStage(stage, members));
                }
            }
            return rows;
        }

        private static bool HoldsUp(ThingDef def)
        {
            return def.holdsRoof || def.IsFence || def.building?.isWall == true;
        }

        private Dictionary<string, object> BuildingStage(string stage, List<StageBuilding> members)
        {
            List<StageBuilding> toBuild = members.Where(member => member.Cost != null).ToList();
            Dictionary<string, int> materials = new Dictionary<string, int>();
            Dictionary<string, int> missing = new Dictionary<string, int>();
            foreach (IGrouping<ThingDef, ThingDefCountClass> need in toBuild.SelectMany(member => member.Cost).GroupBy(cost => cost.thingDef))
            {
                int count = need.Sum(cost => cost.count);
                int shortfall = StageRules.Shortfall(LeftOf(need.Key), count);
                materials[need.Key.defName] = count;
                left[need.Key] -= count;
                if (shortfall > 0)
                {
                    missing[need.Key.defName] = shortfall;
                }
            }
            return Dto.Obj(
                Dto.Field("stage", stage),
                Dto.Field("left", toBuild.Count),
                Dto.Field("alreadyThere", members.Count > toBuild.Count ? (object)(members.Count - toBuild.Count) : null),
                Dto.Field("buildings", toBuild.GroupBy(member => member.Def.defName).ToDictionary(kind => kind.Key, kind => kind.Count())),
                Dto.Field("materials", materials),
                Dto.Field("short", missing.Count > 0 ? missing : null));
        }

        // Allowed stock, less what queued blueprints and the stages above already need.
        private int LeftOf(ThingDef def)
        {
            if (!left.TryGetValue(def, out int count))
            {
                left[def] = count = PlanEvaluation.AllowedStock(map, def) - PlanEvaluation.QueuedNeed(PlanEvaluation.QueuedPlans(map), def);
            }
            return count;
        }
    }
}
