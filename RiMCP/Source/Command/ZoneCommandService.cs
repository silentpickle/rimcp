using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Read;
using RiMCP.Shared;
using Verse;

namespace RiMCP.Command
{
    // Stockpiles, growing zones, storage and crop settings, and areas.
    internal static class ZoneCommandService
    {
        private static readonly string[] ZoneKinds = { "stockpile", "growing" };
        private static readonly string[] StoragePriorities = { "Low", "Normal", "Preferred", "Important", "Critical" };

        public static BridgeResponse SetZone(BridgeRequest request, RouteMatch route)
        {
            SetZoneBody body = CommandUtil.ReadBody<SetZoneBody>(request);
            string requestId = CommandUtil.ValidateRequestId(body.RequestId);
            CommandContext context = CommandUtil.ContextFor(body.MapId);
            CommandUtil.RequireCurrentMap(context);
            if (PlanCommandService.Handles(body))
            {
                return PlanCommandService.Set(context, body);
            }
            ZoneEdit edit = new ZoneEdit { Body = body, Map = context.Map, Kind = ParseZoneKind(body.Kind) };
            // Every rectangle is checked before anything changes, so a malformed request changes nothing.
            edit.AddCells = CommandCells.FromRects(body.Add, edit.Map, "add", out edit.AddOutside);
            edit.RemoveCells = CommandCells.FromRects(body.Remove, edit.Map, "remove", out edit.RemoveOutside);

            // Through a receipt, so a retried delete gets its first result back, not "Zone not found".
            if (body.Delete == true && !string.IsNullOrWhiteSpace(body.ZoneId))
            {
                return DeleteThroughReceipt(context, requestId, edit);
            }
            RequestKey key = string.IsNullOrWhiteSpace(body.ZoneId) ? PrepareCreate(edit, requestId) : PrepareChange(edit);
            return CommandReceipts.Once(context, key, () => ApplyZoneEdit(edit));
        }

        // The zone kind asked for, by its name in any case; null when none is given.
        private static string ParseZoneKind(string requested)
        {
            if (string.IsNullOrWhiteSpace(requested))
            {
                return null;
            }
            string kind = ZoneKinds.FirstOrDefault(candidate => string.Equals(candidate, requested.Trim(), StringComparison.OrdinalIgnoreCase));
            if (kind == null)
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'kind' must be stockpile, growing or plan.");
            }
            return kind;
        }

        private static BridgeResponse DeleteThroughReceipt(CommandContext context, string requestId, ZoneEdit edit)
        {
            SetZoneBody body = edit.Body;
            if (body.Add != null || body.Remove != null)
            {
                throw new CommandException(HttpStatus.BadRequest, "Delete cannot be combined with add or remove.");
            }
            return CommandReceipts.Once(context, RequestKey.For("set_zone", requestId, edit.Map, "delete", body.ZoneId), () => DeleteZone(edit.Map, body.ZoneId, edit.Kind));
        }

        // A change to an existing zone: the zone, checked against the kind asked for. It keeps no receipt.
        private static RequestKey PrepareChange(ZoneEdit edit)
        {
            string zoneId = edit.Body.ZoneId;
            Zone zone = ZoneReadService.FindZone(edit.Map, zoneId);
            if (zone == null)
            {
                throw new CommandException(HttpStatus.NotFound, "Zone not found.");
            }
            if (KindOf(zone) == null)
            {
                throw new CommandException(HttpStatus.Conflict, "Only stockpile and growing zones can be edited.");
            }
            if (edit.Kind != null && edit.Kind != KindOf(zone))
            {
                throw new CommandException(HttpStatus.BadRequest, "Zone " + zoneId + " is a " + KindOf(zone) + " zone, not " + edit.Kind + ".");
            }
            edit.Zone = zone;
            edit.Kind = KindOf(zone);
            AgentLog.About("Change '" + zone.label + "'", AgentLog.Cells(edit.Map, zone.Cells));
            return null;
        }

        // A new zone needs a kind and cells to add, and has none to remove.
        private static RequestKey PrepareCreate(ZoneEdit edit, string requestId)
        {
            SetZoneBody body = edit.Body;
            if (body.Delete == true)
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'zoneId' is required to delete a zone.");
            }
            if (edit.Kind == null || body.Add == null || body.Add.Length == 0)
            {
                throw new CommandException(HttpStatus.BadRequest, "To create a zone, give kind (stockpile or growing) and add rectangles; to change one, give zoneId.");
            }
            if (body.Remove != null)
            {
                throw new CommandException(HttpStatus.BadRequest, "A new zone has no cells to remove.");
            }
            AgentLog.About("Create a " + edit.Kind + " zone", AgentLog.Cells(edit.Map, edit.AddCells));
            return RequestKey.For("set_zone", requestId, edit.Map, edit.Kind, body.Label, body.Add);
        }

        private static CommandResult ApplyZoneEdit(ZoneEdit edit)
        {
            string label = string.IsNullOrWhiteSpace(edit.Body.Label) ? null : edit.Body.Label.Trim();
            RequireFreeZoneLabel(edit, label);

            List<IntVec3> accepted = new List<IntVec3>();
            CellOutcomes added = SortAddedCells(edit, accepted);
            bool created = CreateZone(edit, accepted, added);
            if (edit.Zone != null)
            {
                GrowConnected(edit.Zone, accepted, edit.Map, added);
            }
            CellOutcomes removed = new CellOutcomes { Outside = edit.RemoveOutside };
            int dropped = RemoveZoneCells(edit, removed);
            bool labelChanged = RenameZone(edit.Zone, label);
            ClearStoredHauling(edit.Zone, added);

            Zone zone = edit.Zone;
            ReportCells(zone == null ? null : "'" + zone.label + "'", edit.Kind + " zone", created, added, removed, dropped, labelChanged,
                zone == null ? AgentLog.Cells(edit.Map, edit.AddCells) : AgentLog.Cells(edit.Map, zone.Cells));
            Dictionary<string, object> data = Dto.Obj(
                Dto.Field("zone", zone == null || zone.Cells.Count == 0 ? null : SerializeZone(edit.Map, zone)),
                Dto.Field("created", created),
                Dto.Field("added", edit.Body.Add == null ? null : added.ToDto()),
                Dto.Field("removed", edit.Body.Remove == null ? null : removed.ToDto()),
                Dto.Field("droppedDisconnected", dropped > 0 ? (object)dropped : null));
            return new CommandResult(created || added.Applied > 0 || removed.Applied > 0 || labelChanged, data);
        }

        // Dialog_RenameZone rejects a name another zone already uses.
        private static void RequireFreeZoneLabel(ZoneEdit edit, string label)
        {
            if (label != null && edit.Map.zoneManager.AllZones.Any(other => other != edit.Zone && other.label == label))
            {
                throw new CommandException(HttpStatus.Conflict, "Another zone is already called '" + label + "'.");
            }
        }

        // Sorts the cells to add: already in the zone, refused, or accepted (into accepted) for the zone to grow into.
        private static CellOutcomes SortAddedCells(ZoneEdit edit, List<IntVec3> accepted)
        {
            Designator_ZoneAdd designator = edit.Kind == "stockpile" ? (Designator_ZoneAdd)new Designator_ZoneAddStockpile_Resources() : new Designator_ZoneAdd_Growing();
            float farmable = edit.Kind == "growing" ? GrowingSummary.ZoneMinFertility() : 0f;
            CellOutcomes added = new CellOutcomes { Outside = edit.AddOutside };
            foreach (IntVec3 cell in edit.AddCells)
            {
                Zone existing = edit.Map.zoneManager.ZoneAt(cell);
                if (edit.Zone != null && existing == edit.Zone)
                {
                    added.AlreadySatisfied++;
                    continue;
                }
                string refusal = AddedCellRefusal(edit, designator, cell, existing, farmable);
                if (refusal != null)
                {
                    added.Reject(cell, refusal);
                    continue;
                }
                accepted.Add(cell);
            }
            return added;
        }

        // Why a cell outside the zone cannot be added to it; null when it can. existing is the zone the cell is in.
        private static string AddedCellRefusal(ZoneEdit edit, Designator_ZoneAdd designator, IntVec3 cell, Zone existing, float farmable)
        {
            if (existing != null)
            {
                return "Part of another zone (" + ZoneReadService.ZoneId(edit.Map, existing) + ").";
            }
            AcceptanceReport report = designator.CanDesignateCell(cell);
            if (!report.Accepted)
            {
                return string.IsNullOrWhiteSpace(report.Reason) ? CellRejection(edit.Kind, cell, edit.Map, farmable) : report.Reason.StripTags();
            }
            return null;
        }

        // A new zone starts from the first accepted cell; nothing is created when no cell was accepted.
        private static bool CreateZone(ZoneEdit edit, List<IntVec3> accepted, CellOutcomes added)
        {
            if (edit.Zone != null || accepted.Count == 0)
            {
                return false;
            }
            Map map = edit.Map;
            edit.Zone = edit.Kind == "stockpile" ? (Zone)new Zone_Stockpile(StorageSettingsPreset.DefaultStockpile, map.zoneManager) : new Zone_Growing(map.zoneManager);
            map.zoneManager.RegisterZone(edit.Zone);
            edit.Zone.AddCell(accepted[0]);
            accepted.RemoveAt(0);
            added.Applied++;
            return true;
        }

        // Removes the cells to remove and returns how many cells were dropped for being cut off from the zone.
        private static int RemoveZoneCells(ZoneEdit edit, CellOutcomes removed)
        {
            Zone zone = edit.Zone;
            if (zone == null || edit.Body.Remove == null)
            {
                return 0;
            }
            foreach (IntVec3 cell in edit.RemoveCells)
            {
                if (edit.Map.zoneManager.ZoneAt(cell) != zone)
                {
                    removed.AlreadySatisfied++;
                    continue;
                }
                zone.RemoveCell(cell);
                removed.Applied++;
            }
            // Like the game's delete tool, a split zone keeps only the part connected to its first cell.
            int before = zone.Cells.Count;
            zone.CheckContiguous();
            return before - zone.Cells.Count;
        }

        // Renames a zone that still has cells; returns whether its name changed.
        private static bool RenameZone(Zone zone, string label)
        {
            if (zone == null || zone.Cells.Count == 0 || label == null || zone.label == label)
            {
                return false;
            }
            zone.label = label;
            return true;
        }

        // As the game's zone tool does when a stockpile grows, things now inside it are no longer hauled away.
        private static void ClearStoredHauling(Zone zone, CellOutcomes added)
        {
            Zone_Stockpile stockpile = zone as Zone_Stockpile;
            if (stockpile != null && added.Applied > 0 && stockpile.slotGroup != null)
            {
                stockpile.slotGroup.RemoveHaulDesignationOnStoredThings();
            }
        }

        public static BridgeResponse SetStorage(BridgeRequest request, RouteMatch route)
        {
            SetStorageBody body = CommandUtil.ReadBody<SetStorageBody>(request);
            CommandContext context = CommandUtil.ContextFor(body.MapId);
            CommandUtil.RequireMap(context);
            StorageTarget target = FindStorage(context.Map, body);
            if (body.AllowAll == true && body.DisallowAll == true)
            {
                throw new CommandException(HttpStatus.BadRequest, "allowAll and disallowAll cannot both be set.");
            }

            StorageSettings settings = target.Parent.GetStoreSettings();
            ThingFilter limit = StorageLimit(target.Parent);
            StoragePriority previous = settings.Priority;
            SetStoragePriority(settings, body.Priority);
            bool bulkChanged = ApplyBulkChange(settings.filter, limit, body);
            List<object> entries = new List<object>();
            bool entryChanged = ApplyEntries(settings.filter, limit, body, entries);

            bool priorityChanged = previous != settings.Priority;
            ReportStorage(priorityChanged ? settings.Priority.ToString() : null, body.AllowAll == true && bulkChanged, body.DisallowAll == true && bulkChanged, entries);
            return CommandEnvelope.Ok(context, priorityChanged || bulkChanged || entryChanged, Dto.Obj(
                Dto.Field("storage", target.Owner),
                Dto.Field("previousPriority", previous.ToString()),
                Dto.Field("priority", settings.Priority.ToString()),
                Dto.Field("entries", entries.ToArray()),
                Dto.Field("accepts", StorageSummary.Accepts(target.Parent))));
        }

        // The stockpile or the storage building named: exactly one of them.
        private static StorageTarget FindStorage(Map map, SetStorageBody body)
        {
            if (!string.IsNullOrWhiteSpace(body.ZoneId) == !string.IsNullOrWhiteSpace(body.BuildingId))
            {
                throw new CommandException(HttpStatus.BadRequest, "Give either zoneId (a stockpile) or buildingId (a storage building such as a shelf).");
            }
            return string.IsNullOrWhiteSpace(body.ZoneId) ? FindStorageBuilding(map, body.BuildingId) : FindStockpileStorage(map, body.ZoneId);
        }

        // What the storage can hold whatever its settings, such as a shelf's fixed filter; null when it can hold anything.
        private static ThingFilter StorageLimit(IStoreSettingsParent parent)
        {
            StorageSettings parentSettings = parent.GetParentStoreSettings();
            return parentSettings == null ? null : parentSettings.filter;
        }

        private static StorageTarget FindStockpileStorage(Map map, string zoneId)
        {
            Zone_Stockpile stockpile = ZoneReadService.FindStockpile(map, zoneId);
            if (stockpile == null)
            {
                throw new CommandException(HttpStatus.NotFound, "Stockpile not found.");
            }
            StorageTarget target = new StorageTarget(stockpile, SerializeZone(map, stockpile));
            AgentLog.About("Change the storage of '" + stockpile.label + "'", AgentLog.Cells(map, stockpile.Cells));
            return target;
        }

        // A colony building with storage settings, such as a shelf, by its ThingID or load id.
        private static StorageTarget FindStorageBuilding(Map map, string buildingId)
        {
            Building building = map.listerBuildings.allBuildingsColonist
                .FirstOrDefault(candidate => candidate is IStoreSettingsParent && (candidate.ThingID == buildingId || candidate.GetUniqueLoadID() == buildingId));
            if (building == null)
            {
                throw new CommandException(HttpStatus.NotFound, "Storage building not found.");
            }
            StorageTarget target = new StorageTarget((IStoreSettingsParent)building, SummaryDto.ThingWithPosition(building));
            AgentLog.About("Change the storage of " + AgentLog.Name(building), building);
            return target;
        }

        // The priority asked for, by its name in any case; none given leaves it as it is.
        private static void SetStoragePriority(StorageSettings settings, string requested)
        {
            if (string.IsNullOrWhiteSpace(requested))
            {
                return;
            }
            string name = StoragePriorities.FirstOrDefault(candidate => string.Equals(candidate, requested.Trim(), StringComparison.OrdinalIgnoreCase));
            if (name == null)
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'priority' must be Low, Normal, Preferred, Important, or Critical.");
            }
            settings.Priority = (StoragePriority)Enum.Parse(typeof(StoragePriority), name);
        }

        // allowAll or disallowAll, applied before the entries. Returns whether the accepted items changed.
        private static bool ApplyBulkChange(ThingFilter filter, ThingFilter limit, SetStorageBody body)
        {
            bool bulkChanged = false;
            if (body.AllowAll == true)
            {
                bulkChanged = ChangeItemsOnly(filter, edited => edited.SetAllowAll(limit));
            }
            if (body.DisallowAll == true)
            {
                bulkChanged = ChangeItemsOnly(filter, edited => edited.SetDisallowAll());
            }
            return bulkChanged;
        }

        // Every allow entry, then every disallow entry, each listed in entries. Returns whether any was applied.
        private static bool ApplyEntries(ThingFilter filter, ThingFilter limit, SetStorageBody body, List<object> entries)
        {
            bool entryChanged = false;
            foreach (string name in body.Allow ?? new string[0])
            {
                entryChanged |= ApplyEntry(filter, limit, name, true, entries);
            }
            foreach (string name in body.Disallow ?? new string[0])
            {
                entryChanged |= ApplyEntry(filter, limit, name, false, entries);
            }
            return entryChanged;
        }

        // Changes which items a storage filter accepts, leaving its special filters (such as rotten
        // food or tainted apparel) as they were: the game's category, allow-all, and disallow-all
        // setters also reset those, which would undo what a player chose. A special filter changes
        // only when an entry names it. Returns whether the accepted items changed.
        internal static bool ChangeItemsOnly(ThingFilter filter, Action<ThingFilter> change)
        {
            HashSet<ThingDef> before = new HashSet<ThingDef>(filter.AllowedThingDefs);
            List<SpecialThingFilterDef> special = DefDatabase<SpecialThingFilterDef>.AllDefsListForReading;
            bool[] allowed = special.Select(filter.Allows).ToArray();
            change(filter);
            for (int i = 0; i < special.Count; i++)
            {
                if (filter.Allows(special[i]) != allowed[i])
                {
                    filter.SetAllow(special[i], allowed[i]);
                }
            }
            return !before.SetEquals(filter.AllowedThingDefs);
        }

        // A name is a thing category (such as FoodMeals), a special filter (such as AllowRotten), or
        // a single thing (such as MealSimple). An allowed category or thing also lists the special
        // filters that are off and still refuse some of it: the storage's own, which can be allowed
        // by name, and the building's, which cannot and so are not listed among the storage's.
        internal static bool ApplyEntry(ThingFilter filter, ThingFilter limit, string name, bool allow, List<object> entries)
        {
            string trimmed = name == null ? "" : name.Trim();
            EntryTarget target = EntryTarget.Named(trimmed);
            EntryOutcome result;
            if (target.Unknown)
            {
                result = EntryOutcome.Rejected("Unknown thing, category, or special filter. Use a ThingDef, ThingCategoryDef, or SpecialThingFilterDef defName from search_defs.");
            }
            else if (target.Special != null)
            {
                result = ApplySpecialEntry(filter, limit, target.Special, trimmed, allow);
            }
            else
            {
                result = ApplyItemEntry(filter, limit, target, trimmed, allow);
            }
            entries.Add(EntryDto(filter, limit, target, trimmed, allow, result));
            return result.Outcome == "applied";
        }

        private static EntryOutcome ApplySpecialEntry(ThingFilter filter, ThingFilter limit, SpecialThingFilterDef special, string trimmed, bool allow)
        {
            if (!special.configurable)
            {
                return EntryOutcome.Rejected("The game sets " + trimmed + " itself; it cannot be changed.");
            }
            if (allow && limit != null && !limit.Allows(special))
            {
                return EntryOutcome.Rejected("This storage refuses what " + trimmed + " covers, whatever its settings.");
            }
            if (filter.Allows(special) == allow)
            {
                return new EntryOutcome("alreadySatisfied", null, null);
            }
            filter.SetAllow(special, allow);
            return new EntryOutcome("applied", null, null);
        }

        // A category or a thing: what the storage can hold of it decides the outcome.
        private static EntryOutcome ApplyItemEntry(ThingFilter filter, ThingFilter limit, EntryTarget target, string trimmed, bool allow)
        {
            List<ThingDef> defs = (target.Category != null ? target.Category.DescendantThingDefs : new[] { target.Thing })
                .Where(def => limit == null || limit.Allows(def))
                .ToList();
            if (defs.Count == 0)
            {
                return new EntryOutcome("rejected", "This storage cannot hold " + trimmed + ".", defs);
            }
            if (defs.All(def => filter.Allows(def) == allow))
            {
                return new EntryOutcome("alreadySatisfied", null, defs);
            }
            ChangeItemsOnly(filter, edited => target.SetAllow(edited, allow));
            return new EntryOutcome("applied", null, defs);
        }

        private static Dictionary<string, object> EntryDto(ThingFilter filter, ThingFilter limit, EntryTarget target, string trimmed, bool allow, EntryOutcome result)
        {
            bool accepted = allow && result.Defs != null && result.Outcome != "rejected";
            string[] fixedOff = accepted && limit != null ? StorageSummary.OffFor(limit, result.Defs) : null;
            string[] ownOff = accepted ? StorageSummary.OffFor(filter, result.Defs) : null;
            ownOff = ownOff == null || fixedOff == null ? ownOff : ownOff.Except(fixedOff).ToArray();
            return Dto.Obj(
                Dto.Field("name", trimmed),
                Dto.Field("kind", target.Kind),
                Dto.Field("allow", allow),
                Dto.Field("outcome", result.Outcome),
                Dto.Field("reason", result.Reason),
                Dto.Field("specialFiltersOff", ownOff == null || ownOff.Length == 0 ? null : ownOff),
                Dto.Field("fixedSpecialFiltersOff", fixedOff));
        }

        // A growing zone's crop and whether to sow and cut. The crop must be one the game's crop
        // menu (Command_SetPlantToGrow) offers for the zone; what then stops it growing comes back
        // as blockers.
        public static BridgeResponse SetGrowingZone(BridgeRequest request, RouteMatch route)
        {
            SetGrowingZoneBody body = CommandUtil.ReadBody<SetGrowingZoneBody>(request);
            CommandContext context = CommandUtil.ContextFor(body.MapId);
            CommandUtil.RequireMap(context);
            Map map = context.Map;
            if (string.IsNullOrWhiteSpace(body.ZoneId))
            {
                throw new CommandException(HttpStatus.BadRequest, "Missing required field 'zoneId'.");
            }
            Zone_Growing zone = ZoneReadService.FindZone(map, body.ZoneId) as Zone_Growing;
            if (zone == null)
            {
                throw new CommandException(HttpStatus.NotFound, "Growing zone not found.");
            }
            AgentLog.About("Change '" + zone.label + "'", AgentLog.Cells(map, zone.Cells));

            ThingDef crop = null;
            if (!string.IsNullOrWhiteSpace(body.Plant))
            {
                crop = CommandUtil.ResolveDef<ThingDef>(body.Plant.Trim(), "plant", "Plant");
                if (crop.plant == null)
                {
                    throw new CommandException(HttpStatus.BadRequest, crop.defName + " is not a plant.");
                }
                string refusal = CropRefusal(crop, zone, map);
                if (refusal != null)
                {
                    throw new CommandException(HttpStatus.Conflict, refusal);
                }
            }

            ThingDef previous = zone.GetPlantDefToGrow();
            bool changed = false;
            if (crop != null && crop != previous)
            {
                zone.SetPlantDefToGrow(crop);
                changed = true;
            }
            if (body.AllowSow.HasValue && body.AllowSow.Value != zone.allowSow)
            {
                zone.allowSow = body.AllowSow.Value;
                changed = true;
            }
            if (body.AllowCut.HasValue && body.AllowCut.Value != zone.allowCut)
            {
                zone.allowCut = body.AllowCut.Value;
                changed = true;
            }

            List<string> growing = new List<string>();
            if (crop != null && crop != previous)
            {
                growing.Add("grow " + crop.label);
            }
            if (body.AllowSow.HasValue)
            {
                growing.Add("sowing " + (zone.allowSow ? "on" : "off"));
            }
            if (body.AllowCut.HasValue)
            {
                growing.Add("cutting " + (zone.allowCut ? "on" : "off"));
            }
            if (changed)
            {
                AgentLog.Done("Set '" + zone.label + "' to " + string.Join(", ", growing.ToArray()), AgentLog.Cells(map, zone.Cells));
            }
            else
            {
                AgentLog.NoChange("'" + zone.label + "' was already set so", AgentLog.Cells(map, zone.Cells));
            }
            return CommandEnvelope.Ok(context, changed, Dto.Obj(
                Dto.Field("zone", SerializeZone(map, zone)),
                Dto.Field("previousPlant", ReadUtil.Def(previous)),
                Dto.Field("growing", GrowingSummary.Of(zone))));
        }

        // Why the crop menu would not offer this crop for the zone; null when it would.
        private static string CropRefusal(ThingDef crop, Zone_Growing zone, Map map)
        {
            if (!PlantUtility.CanSowOnGrower(crop, zone))
            {
                return crop.LabelCap + " cannot be sown in a growing zone.";
            }
            if (Command_SetPlantToGrow.IsPlantAvailable(crop, map))
            {
                return null;
            }
            string[] research = (crop.plant.sowResearchPrerequisites ?? new List<ResearchProjectDef>())
                .Where(project => !project.IsFinished)
                .Select(project => project.LabelCap.ToString())
                .ToArray();
            return research.Length > 0
                ? crop.LabelCap + " needs research first: " + string.Join(", ", research) + "."
                : crop.LabelCap + " cannot be sown on this map.";
        }

        // Any area the game has, each by the rules of its kind (AreaKinds). Only allowed areas are made, renamed or
        // deleted. Why: docs/DESIGN.md#painted-areas
        public static BridgeResponse SetArea(BridgeRequest request, RouteMatch route)
        {
            SetAreaBody body = CommandUtil.ReadBody<SetAreaBody>(request);
            string requestId = CommandUtil.ValidateRequestId(body.RequestId);
            CommandContext context = CommandUtil.ContextFor(body.MapId);
            CommandUtil.RequireMap(context);
            AreaEdit edit = new AreaEdit { Body = body, Map = context.Map, Label = string.IsNullOrWhiteSpace(body.Label) ? null : body.Label.Trim() };

            // Everything is checked before anything changes, so a refused request changes nothing.
            edit.AddCells = CommandCells.FromRects(body.Add, edit.Map, "add", out edit.AddOutside);
            edit.RemoveCells = CommandCells.FromRects(body.Remove, edit.Map, "remove", out edit.RemoveOutside);
            // Through a receipt, so a retried delete gets its first result back, not "Area not found".
            if (body.Delete == true && !string.IsNullOrWhiteSpace(body.AreaId))
            {
                return DeleteAreaThroughReceipt(context, requestId, edit);
            }
            RequestKey key = string.IsNullOrWhiteSpace(body.AreaId) ? PrepareAreaCreate(edit, requestId) : PrepareAreaChange(edit);
            return CommandReceipts.Once(context, key, () => ApplyAreaEdit(edit));
        }

        private static BridgeResponse DeleteAreaThroughReceipt(CommandContext context, string requestId, AreaEdit edit)
        {
            SetAreaBody body = edit.Body;
            if (body.Add != null || body.Remove != null || edit.Label != null)
            {
                throw new CommandException(HttpStatus.BadRequest, "Delete cannot be combined with other changes.");
            }
            string deleteId = body.AreaId.Trim();
            return CommandReceipts.Once(context, RequestKey.For("set_area", requestId, edit.Map, "delete", deleteId), () => DeleteArea(edit.Map, deleteId));
        }

        // A new allowed area has nothing to remove. Its receipt is keyed by its label and rectangles.
        private static RequestKey PrepareAreaCreate(AreaEdit edit, string requestId)
        {
            SetAreaBody body = edit.Body;
            if (body.Delete == true || body.Remove != null)
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'areaId' is required to delete an area or remove cells.");
            }
            RequestKey key = RequestKey.For("set_area", requestId, edit.Map, edit.Label, body.Add);
            AgentLog.About("Create an allowed area", AgentLog.Cells(edit.Map, edit.AddCells));
            return key;
        }

        // A change to an existing area: the area, which only an allowed area may be renamed. It keeps no receipt.
        private static RequestKey PrepareAreaChange(AreaEdit edit)
        {
            Area area = FindArea(edit.Map, edit.Body.AreaId.Trim());
            if (edit.Label != null && !(area is Area_Allowed))
            {
                throw new CommandException(HttpStatus.Conflict, "Only allowed areas can be renamed.");
            }
            edit.Area = area;
            AgentLog.About("Change " + AreaName(area), AgentLog.Cells(edit.Map, area.ActiveCells));
            return null;
        }

        private static CommandResult ApplyAreaEdit(AreaEdit edit)
        {
            RequireAreaRoom(edit);
            bool created = CreateAllowedArea(edit);
            bool labelChanged = RenameArea(edit.Area, edit.Label);

            Area area = edit.Area;
            AreaPaint added = new AreaPaint(edit.Map, area, edit.AddOutside);
            added.Add(edit.AddCells);
            AreaPaint removed = new AreaPaint(edit.Map, area, edit.RemoveOutside);
            removed.Remove(edit.RemoveCells);
            ReportCells(AreaName(area), "allowed area", created, added.Outcomes, removed.Outcomes, 0, labelChanged && !created, AgentLog.Cells(edit.Map, area.ActiveCells));
            Dictionary<string, object> data = Dto.Obj(
                Dto.Field("area", SerializeArea(edit.Map, area)),
                Dto.Field("created", created),
                Dto.Field("added", edit.Body.Add == null ? null : added.ToDto()),
                Dto.Field("removed", edit.Body.Remove == null ? null : removed.ToDto()));
            return new CommandResult(created || labelChanged || added.Outcomes.Applied > 0 || removed.Outcomes.Applied > 0, data);
        }

        // Room for a new allowed area, and a label no other area uses, as Dialog_RenameArea requires.
        private static void RequireAreaRoom(AreaEdit edit)
        {
            AreaManager areas = edit.Map.areaManager;
            if (edit.Area == null && !areas.CanMakeNewAllowed())
            {
                throw new CommandException(HttpStatus.Conflict, "The map already has the maximum number of allowed areas.");
            }
            if (edit.Label != null && areas.AllAreas.Any(other => other != edit.Area && other.Label == edit.Label))
            {
                throw new CommandException(HttpStatus.Conflict, "Another area is already called '" + edit.Label + "'.");
            }
        }

        // Makes the new allowed area when no area was named. Returns whether it made one.
        private static bool CreateAllowedArea(AreaEdit edit)
        {
            if (edit.Area != null)
            {
                return false;
            }
            Area_Allowed allowed;
            edit.Map.areaManager.TryMakeNewAllowed(out allowed);
            edit.Area = allowed;
            return true;
        }

        // Sets the area's label when one is given. Returns whether the label differs from before.
        private static bool RenameArea(Area area, string label)
        {
            if (label == null)
            {
                return false;
            }
            bool changed = area.Label != label;
            area.RenamableLabel = label;
            return changed;
        }

        private static Area FindArea(Map map, string areaId)
        {
            Area area = AreaKinds.Find(map, areaId);
            if (area == null)
            {
                throw AreaNotFound(areaId);
            }
            AreaKind kind = AreaKinds.Of(area);
            if (kind == null)
            {
                throw new CommandException(HttpStatus.Conflict, area.Label + " cannot be edited here: a mod added it, and set_area edits only the game's own areas.");
            }
            string off = GameActions.SwitchedOff(kind.StandsFor, BridgeRuntime.Access);
            if (off != null)
            {
                throw new CommandException(HttpStatus.Forbidden, off);
            }
            return area;
        }

        private static CommandException AreaNotFound(string areaId)
        {
            string missing = AreaKinds.Named(areaId)?.Missing;
            return missing != null
                ? new CommandException(HttpStatus.Conflict, missing)
                : new CommandException(HttpStatus.NotFound, "Area not found. Use " + string.Join(", ", AreaShape.Names) + " or an area id from list_zones.");
        }

        private static CommandResult DeleteArea(Map map, string areaId)
        {
            Area area = FindArea(map, areaId);
            AgentLog.About("Delete " + AreaName(area), AgentLog.Cells(map, area.ActiveCells));
            if (!(area is Area_Allowed))
            {
                throw new CommandException(HttpStatus.Conflict, "Only allowed areas can be deleted.");
            }
            object deleted = SerializeArea(map, area);
            List<AgentTarget> where = AgentLog.Cells(map, area.ActiveCells);
            string name = AreaName(area);
            area.Delete();
            AgentLog.Done("Deleted " + name, where);
            return new CommandResult(true, Dto.Obj(Dto.Field("deleted", true), Dto.Field("area", deleted)));
        }

        private static CommandResult DeleteZone(Map map, string zoneId, string kind)
        {
            Zone zone = ZoneReadService.FindZone(map, zoneId);
            if (zone == null)
            {
                throw new CommandException(HttpStatus.NotFound, "Zone not found.");
            }
            if (KindOf(zone) == null)
            {
                throw new CommandException(HttpStatus.Conflict, "Only stockpile and growing zones can be edited.");
            }
            if (kind != null && kind != KindOf(zone))
            {
                throw new CommandException(HttpStatus.BadRequest, "Zone " + zoneId + " is a " + KindOf(zone) + " zone, not " + kind + ".");
            }
            List<AgentTarget> where = AgentLog.Cells(map, zone.Cells);
            AgentLog.About("Delete '" + zone.label + "'", where);
            object deleted = SerializeZone(map, zone);
            string name = zone.label;
            zone.Delete(false);
            AgentLog.Done("Deleted '" + name + "'", where);
            return new CommandResult(true, Dto.Obj(Dto.Field("deleted", true), Dto.Field("zone", deleted)));
        }

        private static string AreaName(Area area)
        {
            return area is Area_Home ? "the Home area" : "'" + area.Label + "'";
        }

        // name is how the zone or area is called, such as 'Stockpile 1' or the Home area; null when
        // it was not created.
        internal static void ReportCells(string name, string kind, bool created, CellOutcomes added, CellOutcomes removed, int dropped, bool renamed, List<AgentTarget> where)
        {
            List<string> parts = new List<string>();
            if (added.Applied > 0)
            {
                parts.Add("added " + AgentLog.Count(added.Applied, "cell"));
            }
            if (removed.Applied > 0)
            {
                parts.Add("removed " + AgentLog.Count(removed.Applied, "cell"));
            }
            if (dropped > 0)
            {
                parts.Add("dropped " + AgentLog.Count(dropped, "cell") + " cut off from it");
            }
            if (renamed)
            {
                parts.Add("renamed it");
            }
            string done = created
                ? "Created " + kind + " " + name + " with " + AgentLog.Count(added.Applied, "cell")
                : "Changed " + name + ": " + string.Join(", ", parts.ToArray());
            string asked = name == null ? "Create a " + kind : "Change " + name;
            int applied = (created ? 1 : 0) + (renamed ? 1 : 0) + added.Applied + removed.Applied;
            string reasons = string.Join("; ", new[] { added.Reasons, removed.Reasons }.Where(each => !string.IsNullOrEmpty(each)).Distinct().ToArray());
            AgentLog.Counted(done, asked, applied, added.AlreadySatisfied + removed.AlreadySatisfied, added.RejectedCount + removed.RejectedCount, reasons, where);
        }

        private static void ReportStorage(string priority, bool allowedAll, bool disallowedAll, List<object> entries)
        {
            List<Dictionary<string, object>> results = entries.OfType<Dictionary<string, object>>().ToList();
            Func<string, bool, int> count = (outcome, allow) => results.Count(entry => (string)entry["outcome"] == outcome && (bool)entry["allow"] == allow);
            List<string> parts = new List<string>();
            if (priority != null)
            {
                parts.Add("priority " + priority);
            }
            if (allowedAll)
            {
                parts.Add("allowed everything");
            }
            if (disallowedAll)
            {
                parts.Add("disallowed everything");
            }
            if (count("applied", true) > 0)
            {
                parts.Add("allowed " + string.Join(", ", results.Where(entry => (string)entry["outcome"] == "applied" && (bool)entry["allow"]).Select(entry => (string)entry["name"]).ToArray()));
            }
            if (count("applied", false) > 0)
            {
                parts.Add("disallowed " + string.Join(", ", results.Where(entry => (string)entry["outcome"] == "applied" && !(bool)entry["allow"]).Select(entry => (string)entry["name"]).ToArray()));
            }
            int rejected = results.Count(entry => (string)entry["outcome"] == "rejected");
            string reasons = string.Join("; ", results.Where(entry => (string)entry["outcome"] == "rejected" && entry.ContainsKey("reason")).Select(entry => (string)entry["name"] + ": " + (string)entry["reason"]).Take(3).ToArray());
            AgentLog.Counted("Changed the storage: " + string.Join(", ", parts.ToArray()), "Change the storage", parts.Count, results.Count(entry => (string)entry["outcome"] == "alreadySatisfied"), rejected, reasons);
        }

        // Like the game's zone tool, a zone only grows into cells that touch it.
        private static void GrowConnected(Zone zone, List<IntVec3> pending, Map map, CellOutcomes outcomes)
        {
            bool grew = true;
            while (grew && pending.Count > 0)
            {
                grew = false;
                for (int i = pending.Count - 1; i >= 0; i--)
                {
                    IntVec3 cell = pending[i];
                    if (GenAdj.CardinalDirections.Any(direction => (cell + direction).InBounds(map) && map.zoneManager.ZoneAt(cell + direction) == zone))
                    {
                        zone.AddCell(cell);
                        pending.RemoveAt(i);
                        outcomes.Applied++;
                        grew = true;
                    }
                }
            }
            foreach (IntVec3 cell in pending)
            {
                outcomes.Reject(cell, "Not connected to the zone; create a separate zone for it.");
            }
        }

        private static string KindOf(Zone zone)
        {
            return zone is Zone_Stockpile ? "stockpile" : zone is Zone_Growing ? "growing" : null;
        }

        // The zone designators refuse without a reason; the commonest cause for crops is fertility.
        private static string CellRejection(string kind, IntVec3 cell, Map map, float farmable)
        {
            float fertility = cell.GetFertility(map);
            if (kind == "growing" && fertility < farmable)
            {
                return "Not fertile enough for a growing zone: fertility " + fertility.ToStringPercent() + ", needs " + farmable.ToStringPercent() + ".";
            }
            return kind == "stockpile"
                ? "Cannot hold a stockpile here: unexplored, a wall or building, impassable terrain, or too close to the map edge."
                : "Cannot grow here: not fertile enough, unexplored, a building, or too close to the map edge.";
        }

        private static object SerializeZone(Map map, Zone zone)
        {
            return Dto.Obj(
                Dto.Field("id", ZoneReadService.ZoneId(map, zone)),
                Dto.Field("kind", KindOf(zone)),
                Dto.Field("label", zone.label),
                Dto.Field("cellCount", zone.Cells.Count));
        }

        private static object SerializeArea(Map map, Area area)
        {
            return Dto.Obj(
                Dto.Field("id", AreaKinds.Id(area, map)),
                Dto.Field("label", area.Label),
                Dto.Field("cellCount", area.TrueCount),
                Dto.Field("cellsLeft", AreaKinds.CellsLeft(area, map)));
        }

        // One set_zone call as it is worked out: the request, its map and kind, the zone (null until one is found or
        // created), and the cells to add and remove with how many of each fell outside the map.
        private sealed class ZoneEdit
        {
            public SetZoneBody Body;
            public Map Map;
            public string Kind;
            public Zone Zone;
            public List<IntVec3> AddCells;
            public List<IntVec3> RemoveCells;
            public int AddOutside;
            public int RemoveOutside;
        }

        // One set_area call as it is worked out: the request, its map and trimmed label, the area (null until one is
        // found or created), and the cells to add and remove with how many of each fell outside the map.
        private sealed class AreaEdit
        {
            public SetAreaBody Body;
            public Map Map;
            public string Label;
            public Area Area;
            public List<IntVec3> AddCells;
            public List<IntVec3> RemoveCells;
            public int AddOutside;
            public int RemoveOutside;
        }

        // The storage set_storage changes, and how its reply shows it: a stockpile's zone or a building.
        private sealed class StorageTarget
        {
            public readonly IStoreSettingsParent Parent;
            public readonly object Owner;

            public StorageTarget(IStoreSettingsParent parent, object owner)
            {
                Parent = parent;
                Owner = owner;
            }
        }

        // What a storage entry names: a category first, then a special filter, then a thing.
        private sealed class EntryTarget
        {
            public ThingCategoryDef Category;
            public SpecialThingFilterDef Special;
            public ThingDef Thing;

            public bool Unknown
            {
                get { return Category == null && Special == null && Thing == null; }
            }

            public string Kind
            {
                get { return Category != null ? "category" : Special != null ? "specialFilter" : Thing != null ? "thing" : null; }
            }

            public static EntryTarget Named(string name)
            {
                EntryTarget target = new EntryTarget { Category = DefDatabase<ThingCategoryDef>.GetNamedSilentFail(name) };
                if (target.Category != null)
                {
                    return target;
                }
                target.Special = DefDatabase<SpecialThingFilterDef>.GetNamedSilentFail(name);
                if (target.Special == null)
                {
                    target.Thing = DefDatabase<ThingDef>.GetNamedSilentFail(name);
                }
                return target;
            }

            public void SetAllow(ThingFilter filter, bool allow)
            {
                if (Category != null)
                {
                    filter.SetAllow(Category, allow);
                    return;
                }
                filter.SetAllow(Thing, allow);
            }
        }

        // An entry's outcome, why it was rejected, and the things it covers (null for a special filter or an unknown name).
        private sealed class EntryOutcome
        {
            public readonly string Outcome;
            public readonly string Reason;
            public readonly List<ThingDef> Defs;

            public EntryOutcome(string outcome, string reason, List<ThingDef> defs)
            {
                Outcome = outcome;
                Reason = reason;
                Defs = defs;
            }

            public static EntryOutcome Rejected(string reason)
            {
                return new EntryOutcome("rejected", reason, null);
            }
        }

        [DataContract]
        internal sealed class SetZoneBody
        {
            [DataMember(Name = "mapId")]
            public string MapId { get; set; }

            [DataMember(Name = "zoneId")]
            public string ZoneId { get; set; }

            [DataMember(Name = "kind")]
            public string Kind { get; set; }

            [DataMember(Name = "add")]
            public CellRectBody[] Add { get; set; }

            [DataMember(Name = "remove")]
            public CellRectBody[] Remove { get; set; }

            [DataMember(Name = "delete")]
            public bool? Delete { get; set; }

            [DataMember(Name = "label")]
            public string Label { get; set; }

            [DataMember(Name = "color")]
            public string Color { get; set; }

            [DataMember(Name = "requestId")]
            public string RequestId { get; set; }
        }

        [DataContract]
        private sealed class SetGrowingZoneBody
        {
            [DataMember(Name = "mapId")]
            public string MapId { get; set; }

            [DataMember(Name = "zoneId")]
            public string ZoneId { get; set; }

            [DataMember(Name = "plant")]
            public string Plant { get; set; }

            [DataMember(Name = "allowSow")]
            public bool? AllowSow { get; set; }

            [DataMember(Name = "allowCut")]
            public bool? AllowCut { get; set; }
        }

        [DataContract]
        private sealed class SetStorageBody
        {
            [DataMember(Name = "mapId")]
            public string MapId { get; set; }

            [DataMember(Name = "zoneId")]
            public string ZoneId { get; set; }

            [DataMember(Name = "buildingId")]
            public string BuildingId { get; set; }

            [DataMember(Name = "priority")]
            public string Priority { get; set; }

            [DataMember(Name = "allowAll")]
            public bool? AllowAll { get; set; }

            [DataMember(Name = "disallowAll")]
            public bool? DisallowAll { get; set; }

            [DataMember(Name = "allow")]
            public string[] Allow { get; set; }

            [DataMember(Name = "disallow")]
            public string[] Disallow { get; set; }
        }

        [DataContract]
        private sealed class SetAreaBody
        {
            [DataMember(Name = "mapId")]
            public string MapId { get; set; }

            [DataMember(Name = "areaId")]
            public string AreaId { get; set; }

            [DataMember(Name = "label")]
            public string Label { get; set; }

            [DataMember(Name = "add")]
            public CellRectBody[] Add { get; set; }

            [DataMember(Name = "remove")]
            public CellRectBody[] Remove { get; set; }

            [DataMember(Name = "delete")]
            public bool? Delete { get; set; }

            [DataMember(Name = "requestId")]
            public string RequestId { get; set; }
        }
    }
}
