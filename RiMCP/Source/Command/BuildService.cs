using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Read;
using Verse;

namespace RiMCP.Command
{
    // Buildings: checking where one fits, which changes nothing, and placing blueprints for
    // colonists to build. Both use the game's build tool through BuildPlacement, which works on the
    // map shown in game.
    internal static partial class BuildService
    {
        private const int MaxPlacements = 50;
        private const int MaxListedFits = 50;
        private const int MaxListedPerReason = 10;

        public static BridgeResponse CheckPlacement(BridgeRequest request, RouteMatch route)
        {
            ReadContext context = ReadContext.FromMap(request);
            ReadRequest query = context.Request;
            Map map = context.Map;
            if (map != Find.CurrentMap)
            {
                throw new BridgeException(HttpStatus.Conflict, "check_placement uses the game's build tool, which works on the map shown in game (map " + Find.CurrentMap.uniqueID + "). Switch to map " + map.uniqueID + " in game first.");
            }
            BuildPlacement building = Resolved(map, query.Get("thingId"), query.Get("def"), query.Get("stuff"), query.Get("rotation"), null, "");
            CellRect rect = ReadArea.Parse(context, LegacyArea.Placement).Rectangle.Value;

            // Positions nearest the middle of the area come first, so the first fit is the most central.
            IntVec3 centre = new IntVec3(rect.minX + rect.Width / 2, 0, rect.minZ + rect.Height / 2);
            List<IntVec3> positions = new List<IntVec3>();
            int outside = 0;
            for (int dx = 0; dx < rect.Width; dx++)
            {
                for (int dz = 0; dz < rect.Height; dz++)
                {
                    IntVec3 cell = new IntVec3(rect.minX + dx, 0, rect.minZ + dz);
                    if (cell.InBounds(map))
                    {
                        positions.Add(cell);
                    }
                    else
                    {
                        outside++;
                    }
                }
            }
            positions = positions.OrderBy(cell => cell.DistanceToSquared(centre)).ThenBy(cell => cell.x).ThenBy(cell => cell.z).ToList();

            string unavailable = building.Unavailable(map);
            List<IntVec3> fits = new List<IntVec3>();
            Dictionary<string, List<IntVec3>> rejected = new Dictionary<string, List<IntVec3>>();
            if (unavailable == null)
            {
                foreach (IntVec3 cell in positions)
                {
                    string reason = building.CannotPlaceAt(cell);
                    if (reason == null)
                    {
                        fits.Add(cell);
                        continue;
                    }
                    List<IntVec3> cells;
                    if (!rejected.TryGetValue(reason, out cells))
                    {
                        rejected[reason] = cells = new List<IntVec3>();
                    }
                    cells.Add(cell);
                }
            }

            object effects = null;
            if (query.OptionalBool("effects") == true)
            {
                if (rect.Area != 1 || positions.Count != 1 || positions[0].Fogged(map))
                {
                    throw new BridgeException(HttpStatus.BadRequest, "Request placement effects at one explored cell.");
                }
                effects = EffectCapture.Describe(EffectCapture.Placement(map, building.Def, positions[0], building.Rotation));
            }
            return ReadEnvelope.Ok(context, Dto.Obj(
                Dto.Field("effects", effects),
                Dto.Field("building", building.Describe()),
                Dto.Field("available", unavailable == null),
                Dto.Field("reason", unavailable),
                Dto.Field("note", building.Note),
                Dto.Field("fitsCount", fits.Count),
                Dto.Field("fits", fits.Take(MaxListedFits).Select(Position).ToArray()),
                Dto.Field("rejected", rejected
                    .OrderByDescending(pair => pair.Value.Count)
                    .Select(pair => (object)Dto.Obj(
                        Dto.Field("reason", pair.Key),
                        Dto.Field("count", pair.Value.Count),
                        Dto.Field("positions", pair.Value.Take(MaxListedPerReason).Select(Position).ToArray())))
                    .ToArray()),
                Dto.Field("outsideMap", outside > 0 ? (object)outside : null),
                Dto.Field("blockers", unavailable == null ? Blockers.ToArray(BuildPlacement.BuildBlockers(map, new[] { building })) : null)));
        }

        // Each placement is checked and placed in order, so a later one cannot overlap an earlier
        // one. A placement that is already there, as a blueprint, frame or building, is satisfied.
        public static BridgeResponse PlaceBlueprint(BridgeRequest request, RouteMatch route)
        {
            PlaceBlueprintBody body = CommandUtil.ReadBody<PlaceBlueprintBody>(request);
            string requestId = CommandUtil.ValidateRequestId(body.RequestId);
            if (body.Placements == null || body.Placements.Length == 0)
            {
                throw new CommandException(HttpStatus.BadRequest, "Missing required field 'placements'.");
            }
            if (body.Placements.Length > MaxPlacements)
            {
                throw new CommandException(HttpStatus.BadRequest, "At most " + MaxPlacements + " placements per call.");
            }
            CommandContext context = CommandUtil.ContextFor(body.MapId);
            CommandUtil.RequireCurrentMap(context);
            Map map = context.Map;

            bool compact = body.Placements.Any(p => p != null && p.Shape != null);
            var rooms = body.Placements.Where(p => p != null && p.Shape == "perimeter").ToArray();
            body.Placements = Expand(body.Placements);
            // Every placement is read before any is placed, so a malformed one changes nothing.
            BuildPlacement[] buildings = new BuildPlacement[body.Placements.Length];
            foreach (var group in body.Placements.Select((p, index) => new { p, index })
                .GroupBy(item => new { item.p.ThingId, item.p.Def, item.p.Stuff, item.p.Rotation, item.p.Ideoligion }))
            {
                var first = group.First();
                var resolved = Resolved(map, group.Key.ThingId, group.Key.Def, group.Key.Stuff, group.Key.Rotation, group.Key.Ideoligion, "placements[" + first.p.EntryIndex + "].");
                foreach (var item in group) buildings[item.index] = resolved;
            }
            var plan = new BuildingPlan(buildings, body.Placements);
            if (body.Preview)
                return CommandEnvelope.Ok(context, false, WithNotes(body.Stages
                    ? plan.StagedPreview(map, rooms, body.Verdicts, body.Effects)
                    : plan.Preview(map, rooms, body.Verdicts, body.Effects), buildings));
            // The material counts only when given: the game's default depends on what the colony has.
            RequestKey key = RequestKey.For("place_blueprint", requestId, map, (compact ? "shape:" : "") + string.Join(";", buildings.Select((building, i) =>
                (building.MovedId == null ? "" : building.MovedId + "=") + building.Def.defName + "," + (string.IsNullOrWhiteSpace(body.Placements[i].Stuff) || building.Stuff == null ? "" : building.Stuff.defName) + "," + BuildPlacement.RotationName(building.Rotation) + "," + body.Placements[i].X + "," + body.Placements[i].Z + (building.FaithKey.Length == 0 ? "" : "," + building.FaithKey)).ToArray()));
            return CommandReceipts.Once(context, key, () => Place(buildings, body.Placements, map, plan, compact, rooms));
        }

        private static BuildPlacement Resolved(Map map, string thingId, string def, string stuff, string rotation, string ideoligion, string field)
        {
            if (thingId == null)
            {
                return BuildPlacement.Resolve(def, stuff, rotation, ideoligion, field);
            }
            string extra = MoveRules.ExtraField(def, stuff, null, ideoligion);
            if (extra != null)
            {
                throw new CommandException(HttpStatus.BadRequest, field + "thingId: " + extra);
            }
            return MovePlacement.Resolve(map, thingId, rotation, field);
        }

        private static CommandResult Place(BuildPlacement[] buildings, PlacementBody[] placements, Map map, BuildingPlan plan, bool compact, PlacementBody[] rooms)
        {
            List<ThingDef> kinds = buildings.Select(building => building.Def).Distinct().ToList();
            string asked = "Place " + (kinds.Count == 1 ? kinds[0].label : "buildings");
            AgentLog.About(asked);
            PlaceTally tally = new PlaceTally();
            PlannedRoutes routes = plan.RoutesBefore(map);
            for (int i = 0; i < buildings.Length; i++)
            {
                PlaceOne(tally, buildings[i], placements[i], i, map, plan, compact);
            }
            LogPlaced(tally, kinds, asked);
            return new CommandResult(tally.Applied > 0, PlacedReply(tally, buildings, map, plan, rooms, routes));
        }

        // Places one building, counts what happened, and lists it unless a compact reply leaves it out.
        private static void PlaceOne(PlaceTally tally, BuildPlacement building, PlacementBody placement, int index, Map map, BuildingPlan plan, bool compact)
        {
            IntVec3 cell = new IntVec3(placement.X.Value, 0, placement.Z.Value);
            PlaceStep step = PlaceAt(building, cell, index, map, plan, tally.Placed);
            tally.Count(step, building, index);
            if (compact && step.Outcome != "rejected")
            {
                return;
            }
            tally.Results.Add(PlaceRow(building, cell, step));
        }

        // The checks in order: on the map, already there (only where the player can see), allowed
        // here, then the game's own placing.
        private static PlaceStep PlaceAt(BuildPlacement building, IntVec3 cell, int index, Map map, BuildingPlan plan, List<BuildPlacement> placed)
        {
            if (!cell.InBounds(map))
            {
                return new PlaceStep("rejected", "Outside the map.", null);
            }
            Thing existing = cell.Fogged(map) ? null : building.Existing(cell, map);
            if (existing != null)
            {
                return new PlaceStep("alreadySatisfied", null, existing);
            }
            string reason = building.Unavailable(map) ?? building.CannotPlaceAt(cell) ?? plan.DoorBlocker(index, map);
            if (reason != null)
            {
                return new PlaceStep("rejected", reason, null);
            }
            Thing thing = building.Place(cell, map);
            if (thing == null)
            {
                return new PlaceStep("rejected", "The game did not place it.", null);
            }
            // In god mode the build tool builds at once, and nothing blocks a finished building.
            if (BuildPlacement.StateOf(thing) != "built")
            {
                placed.Add(building);
            }
            return new PlaceStep("applied", null, thing);
        }

        private static Dictionary<string, object> PlaceRow(BuildPlacement building, IntVec3 cell, PlaceStep step)
        {
            Thing thing = step.Thing;
            return Dto.Obj(
                Dto.Field("thingId", building.MovedId),
                Dto.Field("def", building.Def.defName),
                Dto.Field("stuff", building.Stuff == null ? null : building.Stuff.defName),
                Dto.Field("x", cell.x),
                Dto.Field("z", cell.z),
                Dto.Field("rotation", BuildPlacement.RotationName(building.Rotation)),
                Dto.Field("outcome", step.Outcome),
                Dto.Field("reason", step.Reason),
                Dto.Field("id", thing == null ? null : ReadUtil.ThingId(thing)),
                Dto.Field("state", thing == null ? null : BuildPlacement.StateOf(thing)),
                Dto.Field("occupies", step.Outcome == "rejected" ? null : building.Occupies(cell)));
        }

        // The agent log line: built when everything placed was finished at once, else blueprints.
        private static void LogPlaced(PlaceTally tally, List<ThingDef> kinds, string asked)
        {
            bool built = tally.PlacedThings.Count > 0 && tally.PlacedThings.All(thing => BuildPlacement.StateOf(thing) == "built");
            AgentLog.Counted((built ? "Built " : "Placed ") + PlacedLine(tally, kinds, built), asked, tally.Applied, tally.Satisfied, tally.Rejected,
                string.Join("; ", tally.Refusals.ToArray()), tally.PlacedThings);
        }

        // "2 wall blueprints", or "3 blueprints (2 walls, 1 bed)" for several kinds.
        private static string PlacedLine(PlaceTally tally, List<ThingDef> kinds, bool built)
        {
            if (kinds.Count == 1)
            {
                return AgentLog.Count(tally.Applied, kinds[0].label + (built ? "" : " blueprint"));
            }
            return AgentLog.Count(tally.Applied, built ? "building" : "blueprint") + (tally.Applied > 0 ? " (" + Kinds(tally.PlacedKinds) + ")" : "");
        }

        private static Dictionary<string, object> PlacedReply(PlaceTally tally, BuildPlacement[] buildings, Map map, BuildingPlan plan, PlacementBody[] rooms, PlannedRoutes routes)
        {
            Dictionary<string, object> data = Dto.Obj(
                Dto.Field("applied", tally.Applied),
                Dto.Field("alreadySatisfied", tally.Satisfied),
                Dto.Field("rejectedCount", tally.Rejected),
                Dto.Field("results", tally.Results.ToArray()),
                Dto.Field("blockers", Blockers.ToArray(BuildPlacement.BuildBlockers(map, tally.Placed))));
            if (rooms.Length > 0)
                data["roofSupport"] = plan.SubmittedRoofCoverage(map, rooms);
            WithNotes(data, buildings);
            List<object> warnings = plan.PlacementWarnings(map);
            warnings.AddRange(plan.RouteWarnings(routes, tally.Standing));
            if (warnings.Count > 0)
                data["warnings"] = warnings.ToArray();
            return data;
        }

        // What happened to one placement: applied, alreadySatisfied or rejected, why, and the thing there.
        private sealed class PlaceStep
        {
            public readonly string Outcome;
            public readonly string Reason;
            public readonly Thing Thing;

            public PlaceStep(string outcome, string reason, Thing thing)
            {
                Outcome = outcome;
                Reason = reason;
                Thing = thing;
            }
        }

        // What a batch of placements has done so far, for the reply and the agent log.
        private sealed class PlaceTally
        {
            public readonly List<object> Results = new List<object>();
            // Placed as blueprints or frames, so something still has to build them.
            public readonly List<BuildPlacement> Placed = new List<BuildPlacement>();
            public readonly List<Thing> PlacedThings = new List<Thing>();
            public readonly List<ThingDef> PlacedKinds = new List<ThingDef>();
            public readonly List<string> Refusals = new List<string>();
            // Placements that were there already or now are, by index.
            public readonly List<int> Standing = new List<int>();
            public int Applied;
            public int Satisfied;
            public int Rejected;

            public void Count(PlaceStep step, BuildPlacement building, int index)
            {
                if (step.Outcome != "rejected")
                {
                    Standing.Add(index);
                }
                if (step.Outcome == "applied")
                {
                    PlacedThings.Add(step.Thing);
                    PlacedKinds.Add(building.Def);
                    Applied++;
                    return;
                }
                if (step.Outcome == "rejected")
                {
                    CellOutcomes.NoteReason(Refusals, step.Reason);
                    Rejected++;
                    return;
                }
                Satisfied++;
            }
        }

        // Adds what the placements left out instead of refusing, such as an ignored material.
        private static object WithNotes(object reply, IEnumerable<BuildPlacement> buildings)
        {
            string[] notes = BuildPlacement.Notes(buildings);
            Dictionary<string, object> data = reply as Dictionary<string, object>;
            if (notes != null && data != null)
            {
                data["notes"] = notes;
            }
            return reply;
        }

        // "3 beds, 1 door"
        private static string Kinds(List<ThingDef> defs)
        {
            return string.Join(", ", defs.GroupBy(def => def).OrderByDescending(group => group.Count())
                .Select(group => AgentLog.Count(group.Count(), group.Key.label, Find.ActiveLanguageWorker.Pluralize(group.Key.label, group.Count()))).ToArray());
        }

        private static object Position(IntVec3 cell)
        {
            return Dto.Obj(Dto.Field("x", cell.x), Dto.Field("z", cell.z));
        }

        [DataContract]
        private sealed class PlaceBlueprintBody
        {
            [DataMember(Name = "preview")] public bool Preview { get; set; }

            [DataMember(Name = "verdicts")] public bool Verdicts { get; set; }

            [DataMember(Name = "effects")] public bool Effects { get; set; }

            [DataMember(Name = "stages")] public bool Stages { get; set; }

            [DataMember(Name = "mapId")]
            public string MapId { get; set; }

            [DataMember(Name = "placements")]
            public PlacementBody[] Placements { get; set; }

            [DataMember(Name = "requestId")]
            public string RequestId { get; set; }
        }

        [DataContract]
        private sealed class SideBody
        {
            [DataMember(Name = "edge")] public string Edge { get; set; }
            [DataMember(Name = "def")] public string Def { get; set; }
            [DataMember(Name = "stuff")] public string Stuff { get; set; }
        }

        [DataContract]
        private sealed class PlacementBody
        {
            public int EntryIndex;
            [DataMember(Name = "shape")] public string Shape { get; set; }
            [DataMember(Name = "width")] public int? Width { get; set; }
            [DataMember(Name = "height")] public int? Height { get; set; }
            [DataMember(Name = "openings")] public CellRectBody[] Openings { get; set; }
            [DataMember(Name = "sides")] public SideBody[] Sides { get; set; }
            [DataMember(Name = "columns")] public bool Columns { get; set; }

            [DataMember(Name = "thingId")]
            public string ThingId { get; set; }

            [DataMember(Name = "def")]
            public string Def { get; set; }

            [DataMember(Name = "stuff")]
            public string Stuff { get; set; }

            [DataMember(Name = "x")]
            public int? X { get; set; }

            [DataMember(Name = "z")]
            public int? Z { get; set; }

            [DataMember(Name = "rotation")]
            public string Rotation { get; set; }

            [DataMember(Name = "ideoligion")]
            public string Ideoligion { get; set; }
        }
    }
}
