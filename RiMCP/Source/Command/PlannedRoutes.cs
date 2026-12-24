using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Read;
using Verse;

namespace RiMCP.Command
{
    // One building of a plan as the route check sees it: what it is, where, and its request entry.
    internal sealed class RouteBuilding
    {
        public int Entry;
        public ThingDef Def;
        public CellRect Footprint;
        // For a building that moves: where it stands now, and its earlier order, which this one replaces.
        public Building Leaves;
        public Thing Replaces;
    }

    // Which rooms, beds, people and stockpiles a building plan would leave with no way to walk to
    // the rest of the map. Why it works this way: docs/DESIGN.md#construction-warnings
    internal sealed class PlannedRoutes
    {
        private const int MaxListed = 6;

        private static readonly TargetKind[] Kinds =
        {
            new TargetKind("rooms", "room", Rooms),
            new TargetKind("beds", "bed", Beds),
            new TargetKind("colonists", "colonist", map => map.mapPawns.FreeColonistsSpawned.Select(PawnTarget)),
            new TargetKind("prisoners", "prisoner", map => map.mapPawns.PrisonersOfColonySpawned.Select(PawnTarget)),
            new TargetKind("stockpiles", "stockpile", Stockpiles)
        };

        private readonly Map map;
        private readonly bool[] open;
        private readonly Dictionary<string, List<Target>> targets;

        private PlannedRoutes(Map map, bool[] open)
        {
            this.map = map;
            this.open = open;
            targets = Kinds.ToDictionary(kind => kind.Field, kind => kind.Find(map).ToList());
        }

        // The routes before the plan is placed, counting every earlier blueprint and frame outside
        // the plan as built. Null when the plan blocks nothing.
        public static PlannedRoutes Before(Map map, IEnumerable<RouteBuilding> plan)
        {
            List<RouteBuilding> buildings = plan.ToList();
            if (!buildings.Any(building => Blocks(building.Def)))
            {
                return null;
            }
            bool[] open = map.AllCells.Select(cell => OpenNow(cell, map)).ToArray();
            HashSet<IntVec3> planned = new HashSet<IntVec3>(buildings.SelectMany(building => building.Footprint.Cells));
            HashSet<Thing> replaced = new HashSet<Thing>(buildings.Select(building => building.Replaces).Where(order => order != null));
            foreach (Thing thing in PlanEvaluation.Pending(map).Where(thing => !replaced.Contains(thing)))
            {
                Build(open, map, thing.def.entityDefToBuild as ThingDef, thing.OccupiedRect().Cells.Where(cell => !planned.Contains(cell)));
            }
            return new PlannedRoutes(map, open);
        }

        // One warning for each part of the map that loses its way out once these buildings stand.
        public IEnumerable<object> Warnings(IEnumerable<RouteBuilding> standing)
        {
            List<RouteBuilding> buildings = standing.ToList();
            bool[] planned = (bool[])open.Clone();
            foreach (Building leaving in buildings.Select(building => building.Leaves).Where(leaving => leaving != null))
            {
                OpenLeft(planned, map, leaving);
            }
            foreach (RouteBuilding building in buildings)
            {
                Build(planned, map, building.Def, building.Footprint.Cells);
            }
            int[] before = MapParts.Label(open, map.Size.x);
            int[] after = MapParts.Label(planned, map.Size.x);
            List<ShutPart> parts = ShutParts(before, after, buildings);
            return parts.Select(part => Row(part, after, buildings));
        }

        private List<ShutPart> ShutParts(int[] before, int[] after, List<RouteBuilding> buildings)
        {
            Dictionary<int, int> kept = RouteParts.Kept(before, after);
            Dictionary<int, ShutPart> parts = new Dictionary<int, ShutPart>();
            foreach (TargetKind kind in Kinds)
            {
                foreach (Target target in targets[kind.Field].Concat(PlannedTargets(kind, buildings)))
                {
                    int part = RouteParts.ShutIn(target.Cells.Where(cell => cell.InBounds(map)).Select(map.cellIndices.CellToIndex), before, after, kept);
                    AddTo(parts, part, kind, target);
                }
            }
            return parts.Values.OrderBy(part => part.Id).ToList();
        }

        // A bed in the same plan counts too, so a new bedroom without a door is caught.
        private static IEnumerable<Target> PlannedTargets(TargetKind kind, List<RouteBuilding> buildings)
        {
            return kind.Field != "beds" ? Enumerable.Empty<Target>() : buildings.Where(building => building.Def.IsBed)
                .Select(building => new Target(null, "planned " + building.Def.label, building.Footprint.Cells));
        }

        private static void AddTo(Dictionary<int, ShutPart> parts, int id, TargetKind kind, Target target)
        {
            if (id == MapParts.Closed)
            {
                return;
            }
            if (!parts.TryGetValue(id, out ShutPart part))
            {
                parts[id] = part = new ShutPart(id);
            }
            part.Held[kind.Field].Add(target);
        }

        private Dictionary<string, object> Row(ShutPart part, int[] after, List<RouteBuilding> buildings)
        {
            List<int> cells = Enumerable.Range(0, after.Length).Where(cell => after[cell] == part.Id).ToList();
            RouteBuilding closing = ClosingBuilding(new HashSet<int>(cells), buildings);
            IntVec3 sample = map.cellIndices.IndexToCell(cells[0]);
            Dictionary<string, object> row = Dto.Obj(
                Dto.Field("entryIndex", closing == null ? null : (object)closing.Entry),
                Dto.Field("cell", ReadUtil.Cell(sample)),
                Dto.Field("outcome", "closesOnlyWayOut"),
                Dto.Field("reason", RouteParts.Reason(cells.Count, Kinds.Select(kind => new KeyValuePair<string, int>(kind.Noun, part.Held[kind.Field].Count)))),
                Dto.Field("cells", cells.Count));
            foreach (TargetKind kind in Kinds.Where(kind => part.Held[kind.Field].Count > 0))
            {
                row[kind.Field] = part.Held[kind.Field].Take(MaxListed).Select(target => target.Describe()).ToArray();
            }
            return row;
        }

        // A blocking building of the plan that stands against the part, for the entry to change.
        private RouteBuilding ClosingBuilding(HashSet<int> part, List<RouteBuilding> buildings)
        {
            return buildings.FirstOrDefault(building => Blocks(building.Def) && building.Footprint.Cells
                .Where(cell => cell.InBounds(map))
                .Select(map.cellIndices.CellToIndex)
                .Any(cell => open[cell] && MapParts.Neighbours(cell, map.Size.x, open.Length).Any(part.Contains)));
        }

        // A finished building nobody can walk through; a door is a way in.
        public static bool Blocks(ThingDef def)
        {
            return def != null && !def.IsDoor && def.passability == Traversability.Impassable;
        }

        // What building this does to its cells: a door opens a wall, an impassable building closes them.
        private static void Build(bool[] open, Map map, ThingDef def, IEnumerable<IntVec3> cells)
        {
            bool opens = def != null && def.IsDoor;
            if (!opens && !Blocks(def))
            {
                return;
            }
            foreach (IntVec3 cell in cells.Where(cell => cell.InBounds(map) && !cell.Fogged(map)))
            {
                open[map.cellIndices.CellToIndex(cell)] = opens;
            }
        }

        // The cells a building stood on, once it is carried off.
        private static void OpenLeft(bool[] open, Map map, Building leaving)
        {
            if (!leaving.def.IsDoor && !Blocks(leaving.def))
            {
                return;
            }
            foreach (IntVec3 cell in leaving.OccupiedRect().Cells)
            {
                open[map.cellIndices.CellToIndex(cell)] = true;
            }
        }

        // People climb fences, which only stop animals, so a pen is open here. Unexplored cells count as
        // closed, so a warning never gives away what lies there.
        private static bool OpenNow(IntVec3 cell, Map map)
        {
            if (cell.Fogged(map) || !cell.WalkableByNormal(map))
            {
                return false;
            }
            Building_Door door = cell.GetDoor(map);
            return door == null || RouteParts.DoorLetsPass(door.IsForbidden(Faction.OfPlayer), door.Faction != null && door.Faction.HostileTo(Faction.OfPlayer), door.Open);
        }

        private static IEnumerable<Target> Rooms(Map map)
        {
            return EnvironmentReadService.Rooms(map).Select(room =>
                new Target(EnvironmentReadService.RoomId(map, room, room.Role), room.Role == null ? "room" : room.Role.label, room.Cells));
        }

        private static IEnumerable<Target> Beds(Map map)
        {
            return map.listerBuildings.AllBuildingsColonistOfClass<Building_Bed>()
                .Select(bed => new Target(ReadUtil.ThingId(bed), bed.LabelNoCount, bed.OccupiedRect().Cells));
        }

        private static IEnumerable<Target> Stockpiles(Map map)
        {
            return map.zoneManager.AllZones.OfType<Zone_Stockpile>()
                .Select(zone => new Target(ZoneReadService.ZoneId(map, zone), zone.label, zone.Cells));
        }

        private static Target PawnTarget(Pawn pawn)
        {
            return new Target(ReadUtil.ThingId(pawn), pawn.LabelShortCap, new[] { pawn.Position });
        }

        // Something that must stay reachable, and the cells it can be reached at.
        private sealed class Target
        {
            private readonly string id;
            private readonly string label;
            public readonly IEnumerable<IntVec3> Cells;

            public Target(string id, string label, IEnumerable<IntVec3> cells)
            {
                this.id = id;
                this.label = label;
                Cells = cells.ToList();
            }

            public Dictionary<string, object> Describe()
            {
                return Dto.Obj(Dto.Field("id", id), Dto.Field("label", label));
            }
        }

        private sealed class TargetKind
        {
            public readonly string Field;
            public readonly string Noun;
            public readonly Func<Map, IEnumerable<Target>> Find;

            public TargetKind(string field, string noun, Func<Map, IEnumerable<Target>> find)
            {
                Field = field;
                Noun = noun;
                Find = find;
            }
        }

        // A part of the map that loses its way out, and what is in it.
        private sealed class ShutPart
        {
            public readonly int Id;
            public readonly Dictionary<string, List<Target>> Held = Kinds.ToDictionary(kind => kind.Field, kind => new List<Target>());

            public ShutPart(int id)
            {
                Id = id;
            }
        }
    }
}
