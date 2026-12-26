using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Bridge;
using Verse;

namespace RiMCP.Read
{
    internal static class EnvironmentReadService
    {
        private const string RoomStats = "roomStats";

        public static BridgeResponse GetEnvironment(BridgeRequest request, RouteMatch route)
        {
            ReadContext context = ReadContext.FromMap(request);

            return ReadEnvelope.Ok(context, Dto.Obj(
                Dto.Field("summary", SummarizeEnvironment(context.Map)),
                Dto.Field("weather", SerializeWeather(context.Map)),
                Dto.Field("conditions", SerializeGameConditions(context.Map)),
                Dto.Field("rooms", SerializeRooms(context.Map, context.Request)),
                Dto.Field("hazards", SerializeHazards(context.Map))), pageField: "rooms");
        }

        public static object SummarizeEnvironment(Map map)
        {
            if (map == null)
            {
                return null;
            }
            int fires = ThreatReadService.Fires(map).Count();
            float outdoorTemp = map.mapTemperature == null ? 0f : map.mapTemperature.OutdoorTemp;
            int hotRooms = 0;
            int coldRooms = 0;
            foreach (Room room in Rooms(map))
            {
                float temp = room.Temperature;
                if (temp > 45f)
                {
                    hotRooms++;
                }
                if (temp < 0f)
                {
                    coldRooms++;
                }
            }
            return Dto.Obj(
                Dto.Field("weather", map.weatherManager == null || map.weatherManager.curWeather == null ? null : map.weatherManager.curWeather.defName),
                Dto.Field("outdoorTemperatureC", outdoorTemp),
                Dto.Field("fires", fires),
                Dto.Field("hotRooms", hotRooms),
                Dto.Field("freezingRooms", coldRooms),
                Dto.Field("roomsOpenToOutdoors", OpenRooms(map).Count()));
        }

        private static object SerializeWeather(Map map)
        {
            WeatherDef weather = map.weatherManager == null ? null : map.weatherManager.curWeather;
            return Dto.Obj(
                Dto.Field("current", weather == null ? null : ReadUtil.Def(weather)),
                Dto.Field("outdoorTemperatureC", map.mapTemperature == null ? 0f : map.mapTemperature.OutdoorTemp),
                Dto.Field("season", GameReadService.SerializeTime(Find.TickManager == null ? 0 : Find.TickManager.TicksGame, map)));
        }

        private static object SerializeGameConditions(Map map)
        {
            // The map's manager holds only map conditions; world-wide ones (such as a
            // world-level toxic fallout) live on its Parent.
            List<object> conditions = new List<object>();
            string scope = "map";
            for (GameConditionManager manager = map.gameConditionManager; manager != null; manager = manager.Parent)
            {
                foreach (GameCondition condition in manager.ActiveConditions.OrderBy(condition => condition.def.defName))
                {
                    conditions.Add(SerializeGameCondition(condition, scope));
                }
                scope = "world";
            }
            return conditions;
        }

        private static object SerializeGameCondition(GameCondition condition, string scope)
        {
            // Duration and TicksLeft log an error and return a sentinel for permanent conditions.
            bool permanent = condition.Permanent;
            return Dto.Obj(
                Dto.Field("defName", condition.def.defName),
                Dto.Field("label", ReadUtil.DefLabel(condition.def)),
                Dto.Field("scope", scope),
                Dto.Field("permanent", permanent),
                Dto.Field("durationTicks", permanent ? null : (object)condition.Duration),
                Dto.Field("ticksLeft", permanent ? null : (object)condition.TicksLeft));
        }

        private static object SerializeRooms(Map map, ReadRequest request)
        {
            IEnumerable<Room> source = Rooms(map).Concat(OpenRooms(map))
                .OrderByDescending(room => System.Math.Abs(room.Temperature - 21f));
            Page<Room> page = new Page<Room>(source, request);
            return Dto.Obj(
                Dto.Field("truncated", page.Truncated),
                Dto.Field("nextCursor", page.NextCursor),
                Dto.Field("items", page.Items.Select(room => SerializeRoom(map, room, request.Wants(RoomStats))).ToArray()));
        }

        private static object SerializeRoom(Map map, Room room, bool rated)
        {
            RoomRoleDef role = room.Role;
            bool open = room.TouchesMapEdge;
            Dictionary<string, object> dto = Dto.Obj(
                Dto.Field("id", open ? null : RoomId(map, room, role)),
                Dto.Field("role", role == null ? null : role.defName),
                Dto.Field("cellCount", room.CellCount),
                Dto.Field("bounds", open ? null : CellGroups.Bounds(room.Cells.ToList())),
                Dto.Field("openRoofCells", room.OpenRoofCount),
                Dto.Field("temperatureC", room.Temperature),
                Dto.Field("usesOutdoorTemperature", room.UsesOutdoorTemperature),
                Dto.Field("beds", open ? (object)ColonyBeds(room) : null));
            foreach (KeyValuePair<string, object> field in Openness(open, room.CellCount, room.OpenRoofCount))
            {
                dto[field.Key] = field.Value;
            }
            if (rated && !room.PsychologicallyOutdoors)
            {
                RoomRatings.AddTo(dto, room);
            }
            return dto;
        }

        // Whether a room is open to the outdoors and how much of it has a roof. An open room has no
        // id: it is part of the map's outdoors, so it cannot serve as an area.
        private static Dictionary<string, object> Openness(bool openToOutdoors, int cellCount, int openRoofCells)
        {
            return Dto.Obj(
                Dto.Field("openToOutdoors", openToOutdoors),
                Dto.Field("roofed", openRoofCells == 0),
                Dto.Field("roofedCells", openToOutdoors ? (object)(cellCount - openRoofCells) : null));
        }

        // A room reaching the map edge is listed only when colony beds are in it: a bedroom or
        // barracks whose wall came down merges into the outdoors, and its sleepers get outdoor air.
        private static bool ListedWhenOpen(bool doorway, bool fogged, bool touchesMapEdge, int colonyBeds)
        {
            return !doorway && !fogged && touchesMapEdge && colonyBeds > 0;
        }

        private static IEnumerable<Room> OpenRooms(Map map)
        {
            if (map == null || map.regionGrid == null)
            {
                return Enumerable.Empty<Room>();
            }
            return map.regionGrid.AllRooms.Where(room => room != null && ListedWhenOpen(room.IsDoorway, room.Fogged, room.TouchesMapEdge, ColonyBeds(room)));
        }

        private static int ColonyBeds(Room room)
        {
            return room.TouchesMapEdge ? room.ContainedBeds.Count(bed => bed.Faction == Faction.OfPlayer) : 0;
        }

        internal static string RoomId(Map map, Room room, RoomRoleDef role)
        {
            Region region = room.FirstRegion;
            return region == null ? null : ReadUtil.StableSessionId("room", map.uniqueID, region.AnyCell, role?.defName);
        }

        // The id of the room a cell is in, or null outdoors and in a doorway, which aren't listed.
        internal static string RoomIdAt(IntVec3 cell, Map map)
        {
            Room room = cell.GetRoom(map);
            return Listed(room) ? RoomId(map, room, room.Role) : null;
        }

        internal static Room FindRoom(Map map, string id)
        {
            return Rooms(map).FirstOrDefault(room => RoomId(map, room, room.Role) == id);
        }

        private static object SerializeHazards(Map map)
        {
            List<object> hazards = FireBlazes.Describe(map);
            if (map.pollutionGrid != null)
            {
                hazards.Add(Dto.Obj(
                    Dto.Field("kind", "pollution"),
                    Dto.Field("percent", map.pollutionGrid.TotalPollutionPercent)));
            }
            return hazards;
        }

        // Rooms closed off from the map edge. The game also counts each doorway, and the outdoors,
        // as a room; leaving them out keeps the list to real rooms. OpenRooms adds back the outdoors
        // where colony beds stand, so a room opened to the outdoors is reported, not dropped. A room still under fog, such as an unopened ancient shrine, is
        // left out too, as the player cannot see it.
        internal static IEnumerable<Room> Rooms(Map map)
        {
            return map?.regionGrid == null ? Enumerable.Empty<Room>() : map.regionGrid.AllRooms.Where(Listed);
        }

        private static bool Listed(Room room)
        {
            return room != null && !room.IsDoorway && !room.TouchesMapEdge && !room.Fogged;
        }
    }
}
