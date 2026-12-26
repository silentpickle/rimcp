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
    // Map orders on things and cells, through the game's own designators so their checks apply. The kinds in the table
    // here have short names, rules and replies of their own; any other order of the game's menu goes by its class.
    // Why: docs/DESIGN.md#any-order-of-the-architect-menu
    internal static class DesignationCommandService
    {
        private const int MaxTargets = 300;
        private const string InCareReason = "The colony's own people and animals, its guests and its prisoners are taken by thingIds only.";

        private static readonly DesignationKind[] Kinds =
        {
            new DesignationKind
            {
                Name = "forbid",
                Targets = ThingRequestGroup.HaulableEver,
                Designator = () => new Designator_Forbid(),
                IsCandidate = (thing, tool) => Forbiddable(thing),
                IsSatisfied = (thing, tool) => Forbidden(thing) == true,
                Refusal = ForbidRefusal
            },
            new DesignationKind
            {
                Name = "unforbid",
                Targets = ThingRequestGroup.HaulableEver,
                Designator = () => new Designator_Unforbid(),
                IsCandidate = (thing, tool) => Forbiddable(thing),
                IsSatisfied = (thing, tool) => Forbidden(thing) == false,
                Refusal = ForbidRefusal
            },
            new DesignationKind
            {
                Name = "haul",
                Targets = ThingRequestGroup.HaulableEver,
                Designator = () => new Designator_Haul(),
                IsCandidate = (thing, tool) => thing.def.designateHaulable,
                IsSatisfied = (thing, tool) => HasDesignation(thing, DesignationDefOf.Haul),
                Refusal = thing => thing.def.designateHaulable
                    ? "Cannot be designated for hauling."
                    : "Hauled automatically once it is unforbidden and a stockpile accepts it."
            },
            // The game's three plant tools: cut clears plants, but leaves grown trees to chopWood,
            // which takes them for wood; harvest gathers crops and other harvestable plants.
            new DesignationKind
            {
                Name = "cut",
                Targets = ThingRequestGroup.Plant,
                Designator = () => new Designator_PlantsCut(),
                IsCandidate = (thing, tool) => thing.def.plant != null && !GrownTree(thing),
                IsSatisfied = (thing, tool) => HasDesignation(thing, DesignationDefOf.CutPlant),
                Refusal = thing => GrownTree(thing) ? "Grown trees are chopped for wood: use chopWood." : "This plant cannot be cut."
            },
            new DesignationKind
            {
                Name = "harvest",
                Targets = ThingRequestGroup.Plant,
                Designator = () => new Designator_PlantsHarvest(),
                IsCandidate = (thing, tool) => Crop(thing.def) && ((Plant)thing).HarvestableNow,
                IsSatisfied = (thing, tool) => Crop(thing.def) && HasDesignation(thing, DesignationDefOf.HarvestPlant),
                Refusal = thing => "This plant cannot be harvested now."
            },
            new DesignationKind
            {
                Name = "chopWood",
                Targets = ThingRequestGroup.Plant,
                Designator = () => new Designator_PlantsHarvestWood(),
                IsCandidate = (thing, tool) => GrownTree(thing),
                IsSatisfied = (thing, tool) => thing.def.plant != null && thing.def.plant.IsTree && HasDesignation(thing, DesignationDefOf.HarvestPlant),
                Refusal = thing => "This tree cannot be chopped now."
            },
            // Mining is marked on the cell of the rock or ore; unexplored cells are left alone.
            new DesignationKind
            {
                Name = "mine",
                Targets = ThingRequestGroup.Everything,
                Designator = () => new Designator_Mine(),
                IsCandidate = (thing, tool) => thing.def.mineable,
                IsSatisfied = (thing, tool) => thing.Map.designationManager.DesignationAt(thing.Position, DesignationDefOf.Mine) != null
                    || thing.Map.designationManager.DesignationAt(thing.Position, DesignationDefOf.MineVein) != null,
                Refusal = thing => thing.def.mineable ? "This cannot be mined now." : "Only rock and ore can be mined."
            },
            new DesignationKind
            {
                Name = "deconstruct",
                Targets = ThingRequestGroup.BuildingArtificial,
                Designator = () => new Designator_Deconstruct(),
                IsCandidate = (thing, tool) => thing.def.category == ThingCategory.Building && !thing.def.mineable,
                IsSatisfied = (thing, tool) => HasDesignation(thing, DesignationDefOf.Deconstruct),
                Refusal = thing => HasDesignation(thing, DesignationDefOf.Uninstall)
                    ? "Already marked to be uninstalled: cancel that first."
                    : "This cannot be deconstructed.",
                TakesDown = true
            },
            // Uninstalling packs a building into an item that keeps its quality and can be moved.
            new DesignationKind
            {
                Name = "uninstall",
                Targets = ThingRequestGroup.BuildingArtificial,
                Designator = () => new Designator_Uninstall(),
                IsCandidate = (thing, tool) => thing.def.category == ThingCategory.Building && thing.def.Minifiable,
                IsSatisfied = (thing, tool) => HasDesignation(thing, DesignationDefOf.Uninstall),
                Refusal = UninstallRefusal,
                TakesDown = true
            },
            // Cancel removes the orders on a thing, or a blueprint or frame itself. It holds once
            // the game's cancel tool finds nothing left to cancel.
            new DesignationKind
            {
                Name = "cancel",
                Targets = ThingRequestGroup.Everything,
                Designator = () => new Designator_Cancel(),
                IsCandidate = (thing, tool) => tool.CanDesignateThing(thing).Accepted,
                IsSatisfied = (thing, tool) => !tool.CanDesignateThing(thing).Accepted,
                Refusal = thing => "Nothing to cancel.",
                TakesCellMarks = true
            }
        };

        public static BridgeResponse Designate(BridgeRequest request, RouteMatch route)
        {
            DesignateBody body = CommandUtil.ReadBody<DesignateBody>(request);
            string name = OrderNames.Require(body.Kind);
            DesignationKind kind = Kinds.FirstOrDefault(candidate => candidate.Name == name);
            bool byIds = RequireOneTargetList(body);
            if (kind != null)
            {
                MenuOrder.RefuseColor(body.Color);
            }

            CommandContext context = CommandUtil.ContextFor(body.MapId);
            CommandUtil.RequireCurrentMap(context);
            return kind == null ? GiveMenuOrder(context, name, body, byIds) : GiveKind(context, kind, body, byIds);
        }

        private static BridgeResponse GiveKind(CommandContext context, DesignationKind kind, DesignateBody body, bool byIds)
        {
            DesignationRun run = new DesignationRun(kind, kind.Designator(), context.Map, DefFilter(body));
            AgentLog.About(kind.Asked(null));
            run.Mark(body, byIds);
            run.Log();
            return run.Reply(context, new Dictionary<string, object>());
        }

        // An order that goes by its class. Over rectangles it marks cells or the things in them, as its tool does.
        private static BridgeResponse GiveMenuOrder(CommandContext context, string name, DesignateBody body, bool byIds)
        {
            MenuOrder order = ArchitectOrders.Require(name);
            AgentLog.About(order.Label);
            order.RequireTargets(byIds, body.DefName);
            order.SetColor(body.Color);
            if (!byIds && order.TakesCells)
            {
                CellOrderRun cells = new CellOrderRun(order, context.Map);
                Dictionary<string, object> besides = order.Give(() => cells.InRects(body.Rects), () => cells.Unfinished);
                cells.Log();
                return cells.Reply(context, besides);
            }
            DesignationRun things = new DesignationRun(KindOf(order), order.Tool, context.Map, DefFilter(body));
            Dictionary<string, object> more = order.Give(() => things.Mark(body, byIds), () => things.Applied > 0);
            things.Log();
            return things.Reply(context, more);
        }

        // Unlike cancel's, its marks can be there already, and the game refuses an order it has.
        private static DesignationKind KindOf(MenuOrder order)
        {
            return new DesignationKind
            {
                Name = order.Name,
                Order = order,
                Targets = ThingRequestGroup.Everything,
                IsCandidate = (thing, tool) => order.Concerns(thing),
                IsSatisfied = (thing, tool) => OrderMarks.Holds(order, thing),
                Refusal = thing => OrderReasons.Of(order, thing) ?? OrderReasons.Unsaid,
                TakesDown = order.TakesDown
            };
        }

        private static ThingDef DefFilter(DesignateBody body)
        {
            return string.IsNullOrWhiteSpace(body.DefName) ? null : CommandUtil.ResolveDef<ThingDef>(body.DefName, "defName", "Thing");
        }

        // True when the request names things by id, false when it gives rectangles; an empty list counts as not given.
        private static bool RequireOneTargetList(DesignateBody body)
        {
            bool byIds = body.ThingIds != null && body.ThingIds.Length > 0;
            bool byRects = body.Rects != null && body.Rects.Length > 0;
            if (byIds == byRects)
            {
                throw new CommandException(HttpStatus.BadRequest, "Give either thingIds or rects.");
            }
            return byIds;
        }

        // What the kind's targets are called: its lookup group decides.
        private static string TargetNoun(DesignationKind kind)
        {
            if (kind.Targets == ThingRequestGroup.Plant)
            {
                return "plant";
            }
            return kind.Targets == ThingRequestGroup.HaulableEver ? "item" : "thing";
        }

        // Why defName leaves this thing out, or null when it doesn't.
        private static string OtherDef(ThingDef def, ThingDef wanted)
        {
            return wanted == null || def == wanted ? null : "Left out: defName limits this order to " + wanted.defName + ".";
        }

        private static string Apply(Designator designator, DesignationKind kind, Thing thing, out string reason)
        {
            reason = null;
            if (kind.IsSatisfied(thing, designator))
            {
                return "alreadySatisfied";
            }
            AcceptanceReport report = designator.CanDesignateThing(thing);
            if (!report.Accepted)
            {
                reason = string.IsNullOrWhiteSpace(report.Reason) ? kind.Refusal(thing) : report.Reason.StripTags();
                return "rejected";
            }
            // The kind's own rule holds however the thing was named, even where the game would allow more.
            if (!kind.IsCandidate(thing, designator))
            {
                reason = kind.Refusal(thing);
                return "rejected";
            }
            designator.DesignateThing(thing);
            return "applied";
        }

        private static bool InColonyCare(Thing thing)
        {
            Pawn pawn = thing as Pawn;
            return pawn != null && !pawn.Dead && (pawn.Faction == Faction.OfPlayer || pawn.HostFaction == Faction.OfPlayer);
        }

        private static bool Forbiddable(Thing thing)
        {
            return thing.def.category == ThingCategory.Item && thing.TryGetComp<CompForbiddable>() != null;
        }

        private static bool? Forbidden(Thing thing)
        {
            CompForbiddable forbiddable = thing.TryGetComp<CompForbiddable>();
            return forbiddable == null ? (bool?)null : forbiddable.Forbidden;
        }

        private static string ForbidRefusal(Thing thing)
        {
            return thing.def.category != ThingCategory.Item ? "Only items can be forbidden." : "This item cannot be forbidden.";
        }

        private static string UninstallRefusal(Thing thing)
        {
            if (!thing.def.Minifiable)
            {
                return "This cannot be uninstalled, only deconstructed.";
            }
            return HasDesignation(thing, DesignationDefOf.Deconstruct) ? "Already marked for deconstruction: cancel that first." : "This does not belong to the colony.";
        }

        private static bool HasDesignation(Thing thing, DesignationDef def)
        {
            return thing.Map.designationManager.DesignationOn(thing, def) != null;
        }

        // A plant harvested for food or goods, fruit trees such as cocoa included; other trees give wood.
        private static bool Crop(ThingDef def)
        {
            return def.plant != null && def.plant.harvestTag == "Standard";
        }

        // A tree with wood to take, which the cut tool leaves alone.
        private static bool GrownTree(Thing thing)
        {
            Plant plant = thing as Plant;
            return plant != null && plant.def.plant.IsTree && plant.HarvestableNow;
        }

        // One kind of order: the designator that checks and applies it, where to look up its targets
        // by id, which things in a rectangle it applies to, when it already holds, and what to say
        // when the designator refuses without a reason. The checks get the request's designator for
        // orders, like cancel, that only the designator can judge.
        // "Forbade the steel", or what was asked, "Mark 3 trees for chopping"; things is null when
        // none were found.
        private static string Designated(string kind, string things, bool done)
        {
            switch (kind)
            {
                case "forbid": return (done ? "Forbade " : "Forbid ") + (things ?? "things");
                case "unforbid": return (done ? "Allowed " : "Allow ") + (things ?? "things");
                case "cancel": return things == null ? "Cancel orders" : (done ? "Cancelled" : "Cancel") + " the orders on " + things;
                default: return (done ? "Marked " : "Mark ") + (things ?? "things") + " for " + Purpose(kind);
            }
        }

        private static string Purpose(string kind)
        {
            switch (kind)
            {
                case "haul": return "hauling";
                case "cut": return "cutting";
                case "harvest": return "harvesting";
                case "chopWood": return "chopping";
                case "mine": return "mining";
                case "deconstruct": return "deconstruction";
                case "uninstall": return "uninstalling";
                default: return kind;
            }
        }

        // One designate call on one map: the targets it looked at, what became of each, and the counts for the
        // reply and the agent log.
        private sealed class DesignationRun
        {
            private readonly DesignationKind kind;
            private readonly Designator designator;
            private readonly Map map;
            // Null when the order takes any def.
            private readonly ThingDef defFilter;
            // Null for an order that takes nothing down.
            private readonly PowerRemoval power;
            private readonly List<object> results = new List<object>();
            private readonly List<Thing> considered = new List<Thing>();
            private readonly List<Thing> designated = new List<Thing>();
            // Things the order holds on, whether given now or before.
            private readonly List<Thing> ordered = new List<Thing>();
            private readonly List<string> refusals = new List<string>();
            // Cells whose own orders, on the floor or on unexplored rock, were taken back.
            private List<IntVec3> cleared = new List<IntVec3>();
            private int applied, satisfied, rejected, outside, skipped, leftOut;

            public DesignationRun(DesignationKind kind, Designator designator, Map map, ThingDef defFilter)
            {
                this.defFilter = defFilter;
                this.kind = kind;
                this.designator = designator;
                this.map = map;
                power = kind.TakesDown ? new PowerRemoval(map) : null;
            }

            public int Applied
            {
                get { return applied; }
            }

            public void Mark(DesignateBody body, bool byIds)
            {
                if (byIds)
                {
                    ByIds(body.ThingIds);
                    return;
                }
                InRects(body.Rects);
            }

            // Each distinct id once, in the order given; ids not found among the kind's visible targets are rejected.
            private void ByIds(string[] thingIds)
            {
                List<string> ids = thingIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();
                if (ids.Count > MaxTargets)
                {
                    throw new CommandException(HttpStatus.BadRequest, "At most " + MaxTargets + " thingIds per call.");
                }
                Dictionary<string, Thing> byId = FindByIds(ids);
                foreach (string id in ids)
                {
                    Thing thing;
                    byId.TryGetValue(id, out thing);
                    Record(id, thing);
                }
            }

            // The kind's spawned, explored targets, keyed by whichever of ThingID or load id was asked for.
            private Dictionary<string, Thing> FindByIds(List<string> ids)
            {
                Dictionary<string, Thing> byId = new Dictionary<string, Thing>();
                HashSet<string> wanted = new HashSet<string>(ids);
                IEnumerable<KeyValuePair<string, Thing>> matches = map.listerThings.ThingsInGroup(kind.Targets)
                    .Where(thing => PlayerSight.Sees(map, thing))
                    .Select(thing => new KeyValuePair<string, Thing>(MatchedId(thing, wanted), thing))
                    .Where(match => match.Key != null);
                foreach (KeyValuePair<string, Thing> match in matches)
                {
                    byId[match.Key] = match.Value;
                }
                return byId;
            }

            // The ThingID if it was asked for, else the load id if that was, else null.
            private static string MatchedId(Thing thing, HashSet<string> wanted)
            {
                if (wanted.Contains(thing.ThingID))
                {
                    return thing.ThingID;
                }
                return wanted.Contains(thing.GetUniqueLoadID()) ? thing.GetUniqueLoadID() : null;
            }

            // The kind's candidates in the explored cells, oldest first, up to the cap; the rest are counted. Those that
            // have a menu order already come last, so the same call again takes the next ones.
            public void InRects(CellRectBody[] rects)
            {
                List<IntVec3> cells = CommandCells.FromRects(rects, map, "rects", out outside);
                // A building covering several cells is listed in each of them, hence Distinct.
                List<Thing> inCells = cells
                    .Where(cell => !cell.Fogged(map))
                    .SelectMany(cell => cell.GetThingList(map))
                    .Distinct()
                    .Where(thing => IsRectTarget(thing))
                    .OrderBy(thing => kind.Order != null && kind.IsSatisfied(thing, designator))
                    .ThenBy(thing => thing.thingIDNumber)
                    .ToList();
                skipped = Math.Max(0, inCells.Count - MaxTargets);
                foreach (Thing thing in inCells.Take(MaxTargets))
                {
                    Record(ReadUtil.ThingId(thing), thing);
                }
                if (kind.TakesCellMarks && defFilter == null)
                {
                    cleared = CellMarks.Cancel(map, cells);
                }
            }

            private bool IsRectTarget(Thing thing)
            {
                return thing.Spawned && kind.IsCandidate(thing, designator) && OtherDef(thing.def, defFilter) == null && (kind.Order == null || Free(thing));
            }

            // Whether a rectangle may take it for an order of the menu. After a fight one to strip the enemy covers the
            // colony's own wounded too, whom the game's tool takes as well.
            private bool Free(Thing thing)
            {
                bool cared = InColonyCare(thing);
                leftOut += cared ? 1 : 0;
                return !cared && PlayerSight.Sees(map, thing);
            }

            private void Record(string id, Thing thing)
            {
                string reason;
                string outcome = Outcome(thing, out reason);
                Tally(thing, outcome, reason);
                results.Add(Dto.Obj(
                    Dto.Field("id", id),
                    Dto.Field("def", thing == null ? null : SummaryDto.Def(thing.def)),
                    Dto.Field("outcome", outcome),
                    Dto.Field("reason", reason)));
            }

            private string Outcome(Thing thing, out string reason)
            {
                if (thing == null)
                {
                    reason = "No such " + TargetNoun(kind) + " on this map.";
                    return "rejected";
                }
                reason = OtherDef(thing.def, defFilter);
                return reason == null ? Apply(designator, kind, thing, out reason) : "rejected";
            }

            private void Tally(Thing thing, string outcome, string reason)
            {
                if (thing != null)
                {
                    considered.Add(thing);
                }
                if (outcome != "rejected")
                {
                    ordered.Add(thing);
                }
                if (outcome == "applied")
                {
                    designated.Add(thing);
                }
                else if (outcome == "rejected")
                {
                    CellOutcomes.NoteReason(refusals, reason);
                }
                applied += outcome == "applied" ? 1 : 0;
                satisfied += outcome == "alreadySatisfied" ? 1 : 0;
                rejected += outcome == "rejected" ? 1 : 0;
            }

            public void Log()
            {
                string asked = considered.Count == 0 ? null : AgentLog.Count(considered, TargetNoun(kind));
                AgentLog.Counted(kind.Did(Ordered()), kind.Asked(asked), applied + cleared.Count, satisfied, rejected,
                    string.Join("; ", refusals.ToArray()), designated, AgentLog.Cells(map, cleared));
            }

            // "3 trees", "12 cells", or both.
            private string Ordered()
            {
                string things = AgentLog.Count(designated, TargetNoun(kind));
                if (cleared.Count == 0)
                {
                    return things;
                }
                string cells = AgentLog.Count(cleared.Count, "cell");
                return designated.Count == 0 ? cells : things + " and " + cells;
            }

            // more is what giving the order added to the reply, such as the game's messages.
            public BridgeResponse Reply(CommandContext context, Dictionary<string, object> more)
            {
                Dictionary<string, object> warning = power?.Warning(ordered);
                Dictionary<string, object> data = Dto.Obj(
                    Dto.Field("kind", kind.Name),
                    Dto.Field("label", kind.Order?.Label),
                    Dto.Field("applied", applied),
                    Dto.Field("alreadySatisfied", satisfied),
                    Dto.Field("rejectedCount", rejected),
                    Dto.Field("results", results.ToArray()),
                    Dto.Field("cells", cleared.Count > 0 ? Dto.Obj(Dto.Field("applied", cleared.Count)) : null),
                    Dto.Field("notProcessed", skipped > 0 ? (object)skipped : null),
                    Dto.Field("leftOut", leftOut > 0 ? Dto.Obj(Dto.Field("count", leftOut), Dto.Field("reason", InCareReason)) : null),
                    Dto.Field("outsideMap", outside > 0 ? (object)outside : null),
                    Dto.Field("warnings", warning == null ? null : new object[] { warning }));
                more.ToList().ForEach(each => data[each.Key] = each.Value);
                return CommandEnvelope.Ok(context, applied + cleared.Count > 0, data);
            }
        }

        private sealed class DesignationKind
        {
            public string Name;
            // For an order that goes by its class; null for the kinds with a short name.
            public MenuOrder Order;
            public ThingRequestGroup Targets;
            public Func<Designator> Designator;
            public Func<Thing, Designator, bool> IsCandidate;
            public Func<Thing, Designator, bool> IsSatisfied;
            public Func<Thing, string> Refusal;
            // The order removes a building, so what that does to the power is checked.
            public bool TakesDown;
            // Over rectangles it also takes back the orders on the cells themselves.
            public bool TakesCellMarks;

            // The agent log's line for what was asked, things being null when none were found.
            public string Asked(string things)
            {
                return Order == null ? Designated(Name, things, false) : things == null ? Order.Label : Order.Label + ": " + things;
            }

            public string Did(string things)
            {
                return Order == null ? Designated(Name, things, true) : Order.Label + ": " + things;
            }
        }

        [DataContract]
        private sealed class DesignateBody
        {
            [DataMember(Name = "mapId")]
            public string MapId { get; set; }

            [DataMember(Name = "kind")]
            public string Kind { get; set; }

            [DataMember(Name = "thingIds")]
            public string[] ThingIds { get; set; }

            [DataMember(Name = "rects")]
            public CellRectBody[] Rects { get; set; }

            [DataMember(Name = "defName")]
            public string DefName { get; set; }

            [DataMember(Name = "color")]
            public string Color { get; set; }
        }
    }
}
