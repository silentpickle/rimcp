using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;
using RiMCP.Bridge;
using RiMCP.Read;
using RiMCP.Util;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RiMCP.Command
{
    // preview_launch and commit_launch: transport pods and shuttles standing on a map.
    internal static class LaunchService
    {
        public const string CommitTool = "commit_launch";
        private const int MaxLines = 100;

        private static readonly Dictionary<string, Func<List<CompTransporter>, LaunchBody, Dictionary<string, object>>> Actions =
            new Dictionary<string, Func<List<CompTransporter>, LaunchBody, Dictionary<string, object>>>(StringComparer.Ordinal)
            {
                { "load", Load },
                { "launch", Launch },
                { "cancel", Cancel },
            };

        public static BridgeResponse Preview(BridgeRequest request, RouteMatch route)
        {
            LaunchBody body = CommandUtil.ReadBody<LaunchBody>(request);
            ReadRequest query = ReadRequest.FromUri(request.Uri);
            if (body.CaravanId.HasValue)
            {
                return ReadEnvelope.Ok(new ReadContext(query, null), PreviewCaravan(body));
            }
            var context = new ReadContext(query, RequireMap(body.MapId));
            if (body.PodIds == null || body.PodIds.Length == 0)
            {
                var page = new Page<CompTransporter>(All(context.Map), query);
                return ReadEnvelope.Ok(context, Dto.Obj(Dto.Field("pods", page.Items.Select(Row).ToArray())), page.Truncated, page.NextCursor, "pods");
            }
            List<CompTransporter> pods = Resolve(context.Map, body.PodIds);
            var data = Dto.Obj(Dto.Field("pods", pods.Select(Row).ToArray()));
            if (HasLoad(body))
            {
                RequireLines(body);
                data["load"] = PreviewLoad(pods, body);
            }
            if (body.TargetId.HasValue || body.Tile != null)
            {
                data["flight"] = Flight(LaunchCraft.Require(pods), body).Describe();
            }
            return body.View == null ? ReadEnvelope.Ok(context, data) : Candidates(context, pods, body.View, data);
        }

        private static Dictionary<string, object> PreviewCaravan(LaunchBody body)
        {
            Caravan caravan = RequireCaravan(body);
            LaunchCraft craft = LaunchCraft.Require(caravan);
            return Dto.Obj(
                Dto.Field("caravanId", caravan.ID),
                Dto.Field("fuel", LaunchFlight.Finite(craft.Fuel)),
                Dto.Field("rangeTiles", LaunchFlight.Range(craft.Fuel, craft.RangeNow(caravan.Tile.Layer))),
                Dto.Field("cannotLaunch", craft.NotReady()),
                Dto.Field("flight", body.TargetId.HasValue || body.Tile != null ? Flight(craft, body).Describe() : null));
        }

        private static Caravan RequireCaravan(LaunchBody body)
        {
            if (body.PodIds != null && body.PodIds.Length > 0)
            {
                throw new CommandException(HttpStatus.BadRequest, "Give podIds or caravanId, not both.");
            }
            return CaravanService.RequireCaravan(body.CaravanId.Value.ToString(CultureInfo.InvariantCulture));
        }

        // A load already begun is an answer here, not an error, so the flight can be previewed with it.
        private static Dictionary<string, object> PreviewLoad(List<CompTransporter> pods, LaunchBody body)
        {
            if (pods[0].LoadingInProgressOrReadyToLaunch)
            {
                return Dto.Obj(Dto.Field("accepted", false), Dto.Field("blockedBy", LaunchLoading.Refusal(pods[0])));
            }
            return LaunchLoading.With(pods, loading =>
            {
                loading.Select(body.Pawns, body.Goods);
                return loading.Describe();
            });
        }

        private static BridgeResponse Candidates(ReadContext context, List<CompTransporter> pods, string view, Dictionary<string, object> data)
        {
            if (view != "pawns" && view != "supplies")
            {
                throw new CommandException(HttpStatus.BadRequest, "Use view pawns or supplies.");
            }
            object[] rows = LaunchLoading.With(pods, loading => loading.Groups.Where(group => group.AnyThing is Pawn == (view == "pawns"))
                .OrderBy(group => group.ThingDef.defName, StringComparer.Ordinal).Select(group => (object)LaunchLoading.Row(group)).ToArray());
            var page = new Page<object>(rows, context.Request);
            data["candidates"] = page.Items.ToArray();
            return ReadEnvelope.Ok(context, data, page.Truncated, page.NextCursor, "candidates");
        }

        public static BridgeResponse Commit(BridgeRequest request, RouteMatch route)
        {
            LaunchBody body = CommandUtil.ReadBody<LaunchBody>(request);
            Func<List<CompTransporter>, LaunchBody, Dictionary<string, object>> act;
            if (body.Action == null || !Actions.TryGetValue(body.Action, out act))
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'action' must be load, launch, or cancel.");
            }
            if (!Names(body) || string.IsNullOrWhiteSpace(body.ExpectedLoadId))
            {
                throw new CommandException(HttpStatus.BadRequest, "Pass podIds, or caravanId, and expectedLoadId from preview_launch.");
            }
            RequireLines(body);
            string requestId = CommandUtil.ValidateRequestId(body.RequestId);
            CommandContext context = CommandUtil.ContextFor(body.MapId);
            RequestKey key = RequestKey.For(CommitTool, requestId, context.Map, body.Action, body.CaravanId, string.Join(",", body.PodIds ?? Array.Empty<string>()),
                string.Join(",", body.Pawns), string.Join(",", body.Goods.Select(line => line.Id + "=" + line.Count).ToArray()),
                body.TargetId, body.Tile, body.Arrival, body.X, body.Z, body.LeaveBehind, body.LoseContents, body.DeclareWar);
            return CommandReceipts.Once(context, key, () => new CommandResult(true, body.CaravanId.HasValue ? LaunchCaravan(body) : act(Resolve(RequireMap(body.MapId), body.PodIds), body)));
        }

        private static bool Names(LaunchBody body)
        {
            return body.CaravanId.HasValue || body.PodIds != null && body.PodIds.Length > 0;
        }

        // A caravan's goods are aboard its shuttle already, so there is nothing to load or cancel.
        private static Dictionary<string, object> LaunchCaravan(LaunchBody body)
        {
            Caravan caravan = RequireCaravan(body);
            if (body.Action != "launch")
            {
                throw new CommandException(HttpStatus.BadRequest, "A caravan's shuttle only takes action launch: everything the caravan has goes with it.");
            }
            string name = GameText.Clean(caravan.LabelCap);
            return Launch(LaunchCraft.Require(caravan), name, body);
        }

        private static Dictionary<string, object> Load(List<CompTransporter> pods, LaunchBody body)
        {
            if (!HasLoad(body))
            {
                throw new CommandException(HttpStatus.BadRequest, "Name what to load: pawnIds, supplies, or both.");
            }
            LaunchLoading.RequireLoadable(pods);
            Dictionary<string, object> load = LaunchLoading.With(pods, loading =>
            {
                loading.Select(body.Pawns, body.Goods);
                Dictionary<string, object> accepted = loading.Describe();
                loading.Accept();
                return accepted;
            });
            AgentLog.Done("Started loading " + Named(pods), pods[0].parent);
            return Dto.Obj(
                Dto.Field("load", load),
                Dto.Field("pods", pods.Select(Row).ToArray()),
                Dto.Field("next", "Colonists carry the goods and walk in as time passes. Launch when stillToLoad is gone."));
        }

        private static Dictionary<string, object> Launch(List<CompTransporter> pods, LaunchBody body)
        {
            return Launch(LaunchCraft.Require(pods), Named(pods), body);
        }

        private static Dictionary<string, object> Launch(LaunchCraft craft, string name, LaunchBody body)
        {
            Dictionary<string, object> data = Flight(craft, body).Launch(body.Arrival, AimList.Cell(body.X, body.Z), new LaunchConsent
            {
                DeclareWar = body.DeclareWar == true,
                LeaveBehind = body.LeaveBehind == true,
                LoseContents = body.LoseContents == true
            });
            AgentLog.Done(((bool)data["launched"] ? "Launched " : "Asked to launch ") + name, craft.Thing);
            return data;
        }

        private static Dictionary<string, object> Cancel(List<CompTransporter> pods, LaunchBody body)
        {
            if (!pods[0].CancelLoad())
            {
                throw new CommandException(HttpStatus.Conflict, "These pods are not loading or loaded.");
            }
            AgentLog.Done("Unloaded " + Named(pods), pods[0].parent);
            return Dto.Obj(Dto.Field("pods", pods.Select(Row).ToArray()));
        }

        private static string Named(List<CompTransporter> pods)
        {
            string label = GameText.Clean(pods[0].parent.LabelCap);
            return pods.Count == 1 ? label : pods.Count + " x " + label;
        }

        private static LaunchFlight Flight(LaunchCraft craft, LaunchBody body)
        {
            if (!body.TargetId.HasValue)
            {
                PlanetTile tile = CaravanTiles.RequireTile(body.Tile);
                return new LaunchFlight(craft, tile, Find.WorldObjects.MapParentAt(tile));
            }
            WorldObject target = Find.WorldObjects.AllWorldObjects.FirstOrDefault(each => each.ID == body.TargetId && each.Spawned);
            return target != null ? new LaunchFlight(craft, target.Tile, target)
                : throw new CommandException(HttpStatus.NotFound, "No world object with that id. Use list_world, or give a tile.");
        }

        // Pods and shuttles the colony can load: a quest's shuttle only while it is taking passengers.
        private static IEnumerable<CompTransporter> All(Map map)
        {
            return map.listerThings.ThingsInGroup(ThingRequestGroup.Transporter).Select(thing => thing.TryGetComp<CompTransporter>())
                .Where(pod => pod != null && (pod.parent.Faction == Faction.OfPlayer || pod.Shuttle?.ShowLoadingGizmos == true));
        }

        // The pods named. Pods already loading go with their whole group, as they do in the game.
        private static List<CompTransporter> Resolve(Map map, string[] ids)
        {
            List<CompTransporter> all = All(map).ToList();
            List<CompTransporter> named = ids.Distinct(StringComparer.Ordinal).Select(id => all.FirstOrDefault(pod => pod.parent.HasId(id))
                ?? throw new CommandException(HttpStatus.NotFound, "No transport pod or shuttle '" + id + "' to load on this map. Read preview_launch without podIds.")).ToList();
            int[] groups = named.Select(pod => pod.LoadingInProgressOrReadyToLaunch ? pod.groupID : -1).Distinct().ToArray();
            if (groups.Length > 1)
            {
                throw new CommandException(HttpStatus.Conflict, "These pods are not in one group: some are loading or loaded and others are not, or they were loaded apart.");
            }
            return groups[0] < 0 ? named : all.Where(pod => pod.groupID == groups[0]).ToList();
        }

        private static Dictionary<string, object> Row(CompTransporter pod)
        {
            bool loading = pod.LoadingInProgressOrReadyToLaunch;
            string[] left = LaunchCraft.LeftToLoad(new[] { pod });
            float fuel = PodCraft.FuelOf(pod.Launchable);
            return Dto.Obj(
                Dto.Field("id", ReadUtil.ThingId(pod.parent)),
                Dto.Field("def", pod.parent.def.defName),
                Dto.Field("cell", ReadUtil.Cell(pod.parent.Position)),
                Dto.Field("state", State(loading, left.Length)),
                Dto.Field("group", loading ? pod.groupID : (int?)null),
                Dto.Field("massUsed", pod.MassUsage),
                Dto.Field("massCapacity", pod.MassCapacity),
                Dto.Field("aboard", pod.innerContainer.Select(thing => GameText.Clean(thing.LabelCap)).ToArray()),
                Dto.Field("stillToLoad", left),
                Dto.Field("fuel", LaunchFlight.Finite(fuel)),
                Dto.Field("rangeTiles", pod.Launchable == null ? null : LaunchFlight.Range(fuel, pod.Launchable.MaxLaunchDistanceAtFuelLevel(fuel, pod.parent.Tile.Layer))),
                Dto.Field("cannotLoad", LaunchLoading.Refusal(pod)),
                Dto.Field("cannotLaunch", loading ? LaunchCraft.Refusal(pod) : null));
        }

        internal static string State(bool loading, int left)
        {
            if (!loading)
            {
                return "empty";
            }
            return left > 0 ? "loading" : "loaded";
        }

        private static Map RequireMap(string id)
        {
            return GameContext.ResolveMap(id) ?? throw new CommandException(HttpStatus.Conflict, "No map is loaded.");
        }

        private static bool HasLoad(LaunchBody body)
        {
            return body.Pawns.Length > 0 || body.Goods.Length > 0;
        }

        private static void RequireLines(LaunchBody body)
        {
            string invalid = Invalid(body.Pawns, body.Goods);
            if (invalid != null)
            {
                throw new CommandException(HttpStatus.BadRequest, invalid);
            }
        }

        internal static string Invalid(string[] pawns, LaunchSupply[] goods)
        {
            if (pawns.Length > MaxLines || pawns.Any(string.IsNullOrWhiteSpace) || pawns.Distinct(StringComparer.Ordinal).Count() != pawns.Length)
            {
                return "Pass up to " + MaxLines + " distinct pawnIds from preview_launch.";
            }
            bool wrong = goods.Any(line => line == null || string.IsNullOrWhiteSpace(line.Id) || !line.Count.HasValue || line.Count < 1);
            if (goods.Length > MaxLines || wrong || goods.Select(line => line.Id).Distinct(StringComparer.Ordinal).Count() != goods.Length)
            {
                return "Pass up to " + MaxLines + " supplies, each with a distinct id from preview_launch and a count of 1 or more.";
            }
            return null;
        }

        [DataContract]
        private sealed class LaunchBody
        {
            [DataMember(Name = "mapId")] public string MapId { get; set; }
            [DataMember(Name = "podIds")] public string[] PodIds { get; set; }
            [DataMember(Name = "caravanId")] public int? CaravanId { get; set; }
            [DataMember(Name = "action")] public string Action { get; set; }
            [DataMember(Name = "view")] public string View { get; set; }
            [DataMember(Name = "pawnIds")] public string[] PawnIds { get; set; }
            [DataMember(Name = "supplies")] public LaunchSupply[] Supplies { get; set; }
            [DataMember(Name = "targetId")] public int? TargetId { get; set; }
            [DataMember(Name = "tile")] public string Tile { get; set; }
            [DataMember(Name = "arrival")] public string Arrival { get; set; }
            [DataMember(Name = "x")] public int? X { get; set; }
            [DataMember(Name = "z")] public int? Z { get; set; }
            [DataMember(Name = "leaveBehind")] public bool? LeaveBehind { get; set; }
            [DataMember(Name = "loseContents")] public bool? LoseContents { get; set; }
            [DataMember(Name = "declareWar")] public bool? DeclareWar { get; set; }
            [DataMember(Name = "expectedLoadId")] public string ExpectedLoadId { get; set; }
            [DataMember(Name = "requestId")] public string RequestId { get; set; }

            public string[] Pawns
            {
                get { return PawnIds ?? Array.Empty<string>(); }
            }

            public LaunchSupply[] Goods
            {
                get { return Supplies ?? Array.Empty<LaunchSupply>(); }
            }
        }
    }

    [DataContract]
    internal sealed class LaunchSupply
    {
        [DataMember(Name = "id")] public string Id { get; set; }
        [DataMember(Name = "count")] public int? Count { get; set; }
        public bool Pawn { get; set; }
    }
}
