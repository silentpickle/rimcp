using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Shared;
using Verse;

namespace RiMCP.Read
{
    internal static class ThingReadService
    {
        private static readonly string[] FilterKeys = { "def", "category", "excludeCategory", "query", "forbidden", "inStorage" };

        // Items on a map: anything that can be hauled, such as resources, food, weapons, apparel,
        // chunks, corpses, and minified buildings. Things under fog are never reported. Rows are
        // flat and short because a search can return many; each names its storage by id, and the
        // storages on the page are labelled once.
        public static BridgeResponse FindThings(BridgeRequest request, RouteMatch route)
        {
            ReadContext context = ReadContext.FromMap(request);
            ReadRequest query = context.Request;
            Map map = context.Map;

            ThingSearch search = ThingSearch.Parse(query);
            ReadArea area = ReadArea.Parse(context, LegacyArea.Things);
            IntVec3? near = area.Centre;

            List<Thing> matches = Matching(map, search, area);
            ReadProjection fields = ReadProjection.Parse(query, ReadShape.ThingFields);
            Page<Thing> page = new Page<Thing>(Ordered(matches, near), query);

            Dictionary<string, object> storages = new Dictionary<string, object>();
            object[] rows = page.Items.Select(thing => Row(thing, map, near, query, fields, storages)).ToArray();
            return ReadEnvelope.Ok(context, Dto.Obj(
                Dto.Field("summary", Dto.Obj(
                    Dto.Field("matches", matches.Count),
                    Dto.Field("totalStackCount", matches.Sum(thing => thing.stackCount)))),
                Dto.Field("things", rows),
                Dto.Field("storages", ShownStorages(storages, fields))),
                page.Truncated,
                page.NextCursor, "things", revisionScope: "things", rowIds: page.Items.Select(ReadUtil.ThingId));
        }

        // The haulable items in sight that pass the search, in the area.
        private static List<Thing> Matching(Map map, ThingSearch search, ReadArea area)
        {
            return map.listerThings.ThingsInGroup(ThingRequestGroup.HaulableEver)
                .Where(thing => thing.Spawned && !thing.Position.Fogged(map))
                .Where(search.Matches)
                .Where(thing => area.Contains(thing.Position))
                .ToList();
        }

        // Nearest first around a centre, else by def name; ties by thing id.
        private static IEnumerable<Thing> Ordered(List<Thing> matches, IntVec3? near)
        {
            if (near.HasValue)
            {
                return matches.OrderBy(thing => thing.Position.DistanceToSquared(near.Value)).ThenBy(thing => thing.thingIDNumber);
            }
            return matches.OrderBy(thing => thing.def.defName, StringComparer.Ordinal).ThenBy(thing => thing.thingIDNumber);
        }

        private static object Row(Thing thing, Map map, IntVec3? near, ReadRequest query, ReadProjection fields, Dictionary<string, object> storages)
        {
            if (query.IdsOnly)
            {
                return ReadUtil.ThingId(thing);
            }
            return ReadProjection.Serialize(fields, thing, () => SerializeThing(thing, map, near, query.Detail, storages, query.Wants("inspectText")));
        }

        // The storage labels, left out when there are none or the fields asked for leave storage out.
        private static Dictionary<string, object> ShownStorages(Dictionary<string, object> storages, ReadProjection fields)
        {
            if (storages.Count == 0 || (fields != null && !fields.Includes("storage")))
            {
                return null;
            }
            return storages;
        }

        private static object SerializeThing(Thing thing, Map map, IntVec3? near, ReadDetail detail, Dictionary<string, object> storages, bool inspect)
        {
            Dictionary<string, object> dto = Dto.Obj(
                Dto.Field("id", ReadUtil.ThingId(thing)),
                Dto.Field("def", thing.def.defName),
                Dto.Field("label", thing.LabelCapNoCount),
                Dto.Field("x", thing.Position.x),
                Dto.Field("z", thing.Position.z),
                Dto.Field("count", thing.stackCount),
                Dto.Field("forbidden", thing.IsForbidden(Faction.OfPlayer)),
                // Valid storage accepts the item; an item in storage that no longer accepts it gets hauled away.
                Dto.Field("inStorage", thing.IsInValidStorage()),
                Dto.Field("storage", StorageId(thing, map, storages)));
            if (inspect)
            {
                dto["inspectText"] = ReadProjection.InspectText(thing);
            }
            if (near.HasValue)
            {
                dto["distance"] = Math.Round(thing.Position.DistanceTo(near.Value), 1);
            }
            if (detail != ReadDetail.Summary)
            {
                dto["hitPoints"] = thing.HitPoints;
                dto["maxHitPoints"] = thing.MaxHitPoints;
                dto["quality"] = ReadUtil.QualityLabel(thing);
            }
            return dto;
        }

        // The id of the stockpile or storage building holding the item, recording its label in storages.
        private static string StorageId(Thing thing, Map map, Dictionary<string, object> storages)
        {
            SlotGroup group = thing.GetSlotGroup();
            Zone_Stockpile stockpile = group == null ? null : group.parent as Zone_Stockpile;
            Building building = group == null ? null : group.parent as Building;
            string id = stockpile != null ? ZoneReadService.ZoneId(map, stockpile) : ReadUtil.ThingId(building);
            if (id != null)
            {
                storages[id] = stockpile != null ? stockpile.label : building.LabelCap;
            }
            return id;
        }

        // find_things' filters, read from the filter section or else from the flat arguments.
        private sealed class ThingSearch
        {
            private HashSet<ThingDef> defs;
            private ThingCategoryDef category;
            private List<ThingCategoryDef> excluded;
            private string text;
            private bool? forbidden;
            private bool? inStorage;

            public static ThingSearch Parse(ReadRequest query)
            {
                ReadRequest filter = query.Section("filter", FilterKeys, FilterKeys);
                ReadRequest source = filter ?? query;
                return new ThingSearch
                {
                    defs = source.MatchDefs(filter != null),
                    category = source.OptionalDef<ThingCategoryDef>("category"),
                    excluded = source.DefList<ThingCategoryDef>("excludeCategory"),
                    text = source.Get("query"),
                    forbidden = source.OptionalBool("forbidden"),
                    inStorage = source.OptionalBool("inStorage")
                };
            }

            // Each filter in turn, stopping at the first that fails.
            public bool Matches(Thing thing)
            {
                return MatchesDef(thing) && MatchesCategories(thing) && MatchesText(thing) && MatchesForbidden(thing) && MatchesStorage(thing);
            }

            private bool MatchesDef(Thing thing)
            {
                return defs.Count == 0 || defs.Contains(thing.def);
            }

            private bool MatchesCategories(Thing thing)
            {
                return (category == null || thing.def.IsWithinCategory(category)) && !excluded.Any(thing.def.IsWithinCategory);
            }

            private bool MatchesText(Thing thing)
            {
                return string.IsNullOrWhiteSpace(text)
                    || thing.LabelNoCount.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0
                    || thing.def.defName.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;
            }

            private bool MatchesForbidden(Thing thing)
            {
                return !forbidden.HasValue || thing.IsForbidden(Faction.OfPlayer) == forbidden.Value;
            }

            private bool MatchesStorage(Thing thing)
            {
                return !inStorage.HasValue || thing.IsInValidStorage() == inStorage.Value;
            }
        }
    }
}
