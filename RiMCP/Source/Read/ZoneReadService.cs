using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Bridge;
using Verse;

namespace RiMCP.Read
{
    internal static class ZoneReadService
    {
        private const int MaxCells = 200;

        public static BridgeResponse ListZones(BridgeRequest request, RouteMatch route)
        {
            ReadContext context = ReadContext.FromMap(request);

            IEnumerable<ZoneRecord> plans = context.Request.Wants("plans") ? PlanRecords(context.Map) : Enumerable.Empty<ZoneRecord>();
            IEnumerable<ZoneRecord> source = ZoneRecords(context.Map).Concat(plans)
                .OrderBy(record => record.Kind)
                .ThenBy(record => record.Label);
            Page<ZoneRecord> page = new Page<ZoneRecord>(source, context.Request);
            return ReadEnvelope.Ok(context, Dto.Obj(
                Dto.Field("zones", page.Items.Select(record => SerializeZone(record, context.Request.Detail)).ToArray())),
                page.Truncated,
                page.NextCursor, "zones", revisionScope: "zones", rowIds: page.Items.Select(record => record.Id));
        }

        public static BridgeResponse GetZone(BridgeRequest request, RouteMatch route)
        {
            ReadContext context = ReadContext.FromMap(request);
            string id = route["id"];

            Area named = AreaKinds.ByName(context.Map, id);
            ZoneRecord record = ZoneRecords(context.Map).Concat(PlanRecords(context.Map))
                .FirstOrDefault(zone => zone.Id == id || (named != null && zone.Area == named));
            if (record == null)
            {
                return BridgeResponse.Error(HttpStatus.NotFound, AreaKinds.Named(id)?.Missing ?? "Zone not found.");
            }
            return ReadEnvelope.Ok(context, SerializeZone(record, ReadDetail.Full));
        }

        public static Zone_Stockpile FindStockpile(Map map, string id)
        {
            if (map == null || map.zoneManager == null || string.IsNullOrWhiteSpace(id))
            {
                return null;
            }

            foreach (Zone zone in map.zoneManager.AllZones)
            {
                Zone_Stockpile stockpile = zone as Zone_Stockpile;
                if (stockpile != null && ZoneId(map, zone) == id)
                {
                    return stockpile;
                }
            }
            return null;
        }

        private static IEnumerable<ZoneRecord> ZoneRecords(Map map)
        {
            foreach (Zone zone in map.zoneManager.AllZones)
            {
                yield return ZoneRecord.ForZone(map, zone);
            }

            foreach (Area area in map.areaManager.AllAreas)
            {
                ZoneRecord record = ZoneRecord.ForArea(map, area);
                if (record != null)
                {
                    yield return record;
                }
            }
        }

        private static IEnumerable<ZoneRecord> PlanRecords(Map map)
        {
            return map.planManager.AllPlans.Select(ZoneRecord.ForPlan);
        }

        private static object SerializeZone(ZoneRecord record, ReadDetail detail)
        {
            Dictionary<string, object> dto = Dto.Obj(
                Dto.Field("id", record.Id),
                Dto.Field("kind", record.Kind),
                Dto.Field("label", record.Label),
                Dto.Field("cellCount", record.CellCount),
                Dto.Field("representativeCell", record.RepresentativeCell.HasValue ? ReadUtil.Cell(record.RepresentativeCell.Value) : null));

            if (record.Zone is Zone_Stockpile)
            {
                Zone_Stockpile stockpile = (Zone_Stockpile)record.Zone;
                dto["stockpile"] = Dto.Obj(
                    Dto.Field("priority", stockpile.settings == null ? null : stockpile.settings.Priority.ToString()),
                    Dto.Field("accepts", StorageSummary.Accepts(stockpile)));
            }
            if (record.Zone is Zone_Growing)
            {
                dto["growing"] = GrowingSummary.Of((Zone_Growing)record.Zone);
            }
            if (record.Area != null)
            {
                dto["area"] = Dto.Obj(
                    Dto.Field("areaId", AreaKinds.Of(record.Area)?.Name),
                    Dto.Field("cellsLeft", AreaKinds.CellsLeft(record.Area, record.Area.Map)),
                    Dto.Field("assignable", record.Area.AssignableAsAllowed()),
                    Dto.Field("color", ReadUtil.Color(record.Area.Color)));
            }
            if (record.Plan != null)
            {
                dto["plan"] = PlanMarks.Marks(record.Plan);
            }

            if (detail == ReadDetail.Full)
            {
                dto["cells"] = record.Cells.Take(MaxCells).Select(ReadUtil.Cell).ToArray();
                dto["cellsTruncated"] = record.CellCount > MaxCells;
            }
            return dto;
        }

        public static string ZoneId(Map map, Zone zone)
        {
            return "zone:" + map.uniqueID + ":" + zone.ID;
        }

        public static Zone FindZone(Map map, string id)
        {
            if (map == null || string.IsNullOrWhiteSpace(id))
            {
                return null;
            }
            return map.zoneManager.AllZones.FirstOrDefault(zone => ZoneId(map, zone) == id);
        }

        private sealed class ZoneRecord
        {
            public string Id;
            public string Kind;
            public string Label;
            public int CellCount;
            public IntVec3? RepresentativeCell;
            public IEnumerable<IntVec3> Cells;
            public Zone Zone;
            public Area Area;
            public Plan Plan;

            // RimWorld shuffles a zone's cells the first time they are read after a load, so the reply
            // lists them in map order, south to north and then west to east, as an area's active cells
            // come. The representative cell is the first of those, so it is the same after every load.
            private static List<IntVec3> InMapOrder(IEnumerable<IntVec3> cells)
            {
                return cells.OrderBy(cell => cell.z).ThenBy(cell => cell.x).ToList();
            }

            public static ZoneRecord ForPlan(Plan plan)
            {
                List<IntVec3> cells = InMapOrder(plan.Cells);
                return new ZoneRecord
                {
                    Id = PlanMarks.Id(plan),
                    Kind = PlanMarks.Kind,
                    Label = plan.label,
                    CellCount = cells.Count,
                    RepresentativeCell = cells.Count == 0 ? (IntVec3?)null : cells[0],
                    Cells = cells,
                    Plan = plan
                };
            }

            public static ZoneRecord ForZone(Map map, Zone zone)
            {
                List<IntVec3> cells = InMapOrder(zone.Cells);
                string kind = zone is Zone_Stockpile ? "stockpile" : zone is Zone_Growing ? "growing" : "zone";
                return new ZoneRecord
                {
                    Id = ZoneId(map, zone),
                    Kind = kind,
                    Label = zone.label,
                    CellCount = cells.Count,
                    RepresentativeCell = cells.Count == 0 ? (IntVec3?)null : cells[0],
                    Cells = cells,
                    Zone = zone
                };
            }

            public static ZoneRecord ForArea(Map map, Area area)
            {
                if (area == null)
                {
                    return null;
                }
                IntVec3 representative = IntVec3.Invalid;
                foreach (IntVec3 cell in area.ActiveCells)
                {
                    representative = cell;
                    break;
                }
                return new ZoneRecord
                {
                    Id = "area:" + map.uniqueID + ":" + area.ID,
                    Kind = "area",
                    Label = area.Label,
                    CellCount = area.TrueCount,
                    RepresentativeCell = representative.IsValid ? (IntVec3?)representative : null,
                    Cells = area.ActiveCells,
                    Area = area
                };
            }
        }
    }
}
