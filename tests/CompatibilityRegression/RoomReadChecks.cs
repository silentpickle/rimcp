using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;

// Where a room is, which room a cell is in, and whether a door stands open. The rooms are the game's own, laid out by
// hand from a drawing.
internal static partial class Program
{
    private const string RoomReads = "RiMCP.Read.EnvironmentReadService";
    private const int NoOpenRoof = 0;
    private const int BelowTheRooms = 4;
    // The game's mark for a count it has not made yet.
    private const int Uncounted = -1;

    // An L-shaped room a and a room b, each with a door to the outdoors.
    private static readonly string[] HousePlan =
    {
        "##########",
        "#aaaa#bbb#",
        "#aaaa#bbb#",
        "#aa###bbb#",
        "#aa###bbb#",
        "##D####L##",
        "..........",
        "..........",
        "..........",
        ".........."
    };

    private static void RegisterRoomReadChecks()
    {
        Test("RM1_room_bounds", CheckRoomBounds);
        Test("RM2_door_state", CheckDoorState);
        Test("RM3_cell_room", CheckCellRoom);
    }

    // A map whose regions and rooms follow a drawing, north at the top: # is wall, D and L are doors, a dot is the
    // outdoors, ~ is water nobody can cross at the map's edge, and every other letter is a room.
    private sealed class FloorPlan
    {
        private const char Wall = '#';
        private const char Outdoors = '.';
        private const char Water = '~';
        private const string Doors = "DL";
        private readonly Dictionary<char, List<IntVec3>> cells = new Dictionary<char, List<IntVec3>>();
        private readonly Dictionary<char, Region> regions = new Dictionary<char, Region>();
        public readonly Map Map;

        public FloorPlan(Map map, string[] rows)
        {
            Map = map;
            map.regionGrid = new RegionGrid(map);
            map.regionDirtyer = new RegionDirtyer(map);
            map.regionAndRoomUpdater = new RegionAndRoomUpdater(map) { Enabled = false };
            SetSightField(map.regionAndRoomUpdater, "initialized", true);
            map.reachability = Blank<Reachability>();
            SetSightField(map.reachability, "map", map);
            for (int row = 0; row < rows.Length; row++)
            {
                for (int x = 0; x < rows[row].Length; x++)
                {
                    Note(rows[row][x], new IntVec3(x, 0, rows.Length - 1 - row));
                }
            }
            foreach (char name in cells.Keys)
            {
                regions[name] = Fill(name);
            }
            Link();
        }

        public Region Region(char name)
        {
            return regions[name];
        }

        public IntVec3 CellOf(char name)
        {
            return cells[name][0];
        }

        private void Note(char name, IntVec3 cell)
        {
            if (name == Wall)
            {
                return;
            }
            if (!cells.TryGetValue(name, out List<IntVec3> filled))
            {
                cells[name] = filled = new List<IntVec3>();
            }
            filled.Add(cell);
        }

        private Region Fill(char name)
        {
            List<IntVec3> filled = cells[name];
            Region region = Verse.Region.MakeNewUnfilled(filled[0], Map);
            region.extentsClose = CellRect.FromLimits(filled.Min(cell => cell.x), filled.Min(cell => cell.z), filled.Max(cell => cell.x), filled.Max(cell => cell.z));
            region.touchesMapEdge = name == (cells.ContainsKey(Water) ? Water : Outdoors);
            region.door = Doors.IndexOf(name) >= 0 ? Blank<Building_Door>() : null;
            region.type = region.door != null ? RegionType.Portal : name == Water ? RegionType.ImpassableFreeAirExchange : RegionType.Normal;
            filled.ForEach(cell => Map.regionGrid.SetRegionAt(cell, region));
            region.District = District.MakeNew(Map);
            // The game counts the water as part of the room beside it.
            region.District.Room = name == Water ? regions[Outdoors].District.Room : Roofed(region.id);
            SetSightField(region.District.Room, "cachedOpenRoofCount", NoOpenRoof);
            return region;
        }

        // The game's constructor needs its room stat defs.
        private static Room Roofed(int id)
        {
            var room = Blank<Room>();
            room.ID = id;
            SetSightField(room, "districts", new List<District>());
            SetSightField(room, "cachedCellCount", Uncounted);
            SetSightField(room, "tempTracker", Blank<RoomTempTracker>());
            return room;
        }

        private void Link()
        {
            foreach (Region one in regions.Values)
            {
                foreach (Region other in regions.Values.Where(other => other.id > one.id && Touch(one, other)))
                {
                    var link = new RegionLink { RegionA = one, RegionB = other };
                    one.links.Add(link);
                    other.links.Add(link);
                }
            }
        }

        private static bool Touch(Region one, Region other)
        {
            return one.Cells.Any(cell => other.Cells.Any(next => cell.AdjacentToCardinal(next)));
        }
    }

    private static void WithFloorPlan(string[] rows, Action<FloorPlan> action)
    {
        WithSightGame(sight => action(new FloorPlan(sight.Map, rows)));
    }

    private static Dictionary<string, object> RoomRow(FloorPlan plan, char name)
    {
        return (Dictionary<string, object>)Invoke(RoomReads, "SerializeRoom", plan.Map, plan.Region(name).Room, false);
    }

    // The bounds hold the cells inside, and the door in the wall is one cell beyond them.
    private static void CheckRoomBounds()
    {
        WithFloorPlan(HousePlan, plan =>
        {
            Dictionary<string, object> row = RoomRow(plan, 'a');
            CheckGolden(JsonOf(row["bounds"]), "{\"minX\":1,\"minZ\":5,\"maxX\":4,\"maxZ\":8}", "an L-shaped room");
            CheckGolden(JsonOf(RoomRow(plan, 'b')["bounds"]), "{\"minX\":6,\"minZ\":5,\"maxX\":8,\"maxZ\":8}", "the room beside it");
            Check(plan.CellOf('D').z == BelowTheRooms, "the door's row, below the bounds");
        });
    }

    private static string DoorRow(Building building)
    {
        var row = new Dictionary<string, object>();
        Invoke("RiMCP.Read." + BuildingReads, "AddDoor", row, building);
        return JsonOf(row);
    }

    private static void CheckDoorState()
    {
        var door = Blank<Building_Door>();
        CheckGolden(DoorRow(door), "{\"open\":false,\"heldOpen\":false}", "a shut door");
        SetSightField(door, "openInt", true);
        CheckGolden(DoorRow(door), "{\"open\":true,\"heldOpen\":false}", "someone walks through");
        SetSightField(door, "holdOpenInt", true);
        CheckGolden(DoorRow(door), "{\"open\":true,\"heldOpen\":true}", "one set to stay open");
        SetSightField(door, "openInt", false);
        CheckGolden(DoorRow(door), "{\"open\":false,\"heldOpen\":true}", "one set to stay open that nobody has opened yet");
        CheckGolden(DoorRow(new Building()), "{}", "a wall");
        string[] fields = (string[])mod.GetType("RiMCP.Shared.ReadShape", true).GetField("BuildingFields", Static).GetValue(null);
        Check(fields.Contains("open") && fields.Contains("heldOpen"), "both can be asked for by name");
        foreach (string named in new[] { "open", "heldOpen" })
        {
            object request = Invoke("RiMCP.Read.ReadRequest", "FromUri", new Uri("http://localhost/v1/buildings?fields=id," + named));
            Check((bool)Invoke("RiMCP.Read." + BuildingReads, "AsksExtras", Invoke("RiMCP.Read.ReadProjection", "Parse", request, fields), null, null), "a short row tells " + named + " when asked");
        }
    }

    // The room layer's value is the id get_environment gives, and there is none where it lists no room.
    private static void CheckCellRoom()
    {
        WithFloorPlan(HousePlan, plan =>
        {
            object layers = ((Array)mod.GetType("RiMCP.Read.MapLayerRegistry", true).GetField("Layers", Static).GetValue(null)).Cast<object>().Single(layer => Field<string>(layer, "Name") == "room");
            var value = Field<Func<IntVec3, Map, object>>(layers, "Value");
            foreach (char name in "ab")
            {
                string id = (string)RoomRow(plan, name)["id"];
                Check(id != null && (string)value(plan.CellOf(name), plan.Map) == id, "a cell of room " + name + " has its id: " + value(plan.CellOf(name), plan.Map));
            }
            Check((string)value(plan.CellOf('a'), plan.Map) != (string)value(plan.CellOf('b'), plan.Map), "two rooms have two ids");
            Check(value(plan.CellOf('D'), plan.Map) == null, "a doorway is no room");
            Check(value(plan.CellOf('.'), plan.Map) == null, "nor is the outdoors");
            Check(value(IntVec3.Zero + new IntVec3(0, 0, HousePlan.Length - 1), plan.Map) == null, "nor a wall");
        });
    }
}
