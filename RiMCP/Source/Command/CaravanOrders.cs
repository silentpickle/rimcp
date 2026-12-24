using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using RimWorld.Planet;
using RiMCP.Bridge;
using RiMCP.Read;
using RiMCP.Util;
using Verse;

namespace RiMCP.Command
{
    // order_caravan: the buttons a caravan shows on the world map besides its route.
    // Why: docs/DESIGN.md#caravan-orders
    internal static class CaravanOrders
    {
        internal const string Tool = "order_caravan";
        private const int MaxListed = 100;
        private const int TravelDigits = 2;
        private const string MergeSubject = "Merge caravans";

        private static readonly Dictionary<string, Func<Caravan, OrderBody, CommandResult>> Actions =
            new Dictionary<string, Func<Caravan, OrderBody, CommandResult>>(StringComparer.Ordinal)
            {
                { "pause", (caravan, body) => SetPaused(caravan, true) },
                { "resume", (caravan, body) => SetPaused(caravan, false) },
                { "stop", (caravan, body) => Stop(caravan) },
                { "merge", Merge },
                { "split", CaravanSplit.Run },
                { "press", CaravanButtons.Press },
                { "equip", CaravanGear.Equip },
                { "unequip", CaravanGear.Unequip }
            };

        public static BridgeResponse Order(BridgeRequest request, RouteMatch route)
        {
            OrderBody body = CommandUtil.ReadBody<OrderBody>(request);
            string invalid = Validate(body);
            if (invalid != null)
            {
                throw new CommandException(HttpStatus.BadRequest, invalid);
            }
            string requestId = CommandUtil.ValidateRequestId(body.RequestId);
            RequestKey key = RequestKey.For(Tool, requestId, null, route["id"], body.Action, body.Button, body.PawnId, body.Thing, body.Accept,
                string.Join(",", (body.CaravanIds ?? Array.Empty<int>()).Select(id => id.ToString(CultureInfo.InvariantCulture)).ToArray()),
                string.Join(",", body.PawnIds ?? Array.Empty<string>()),
                Json.Serialize((body.Lines ?? Array.Empty<TradeLine>()).Select(line => Dto.Obj(Dto.Field("thing", line?.Thing), Dto.Field("count", line?.Count))).ToArray()), body.AimKey());
            return CommandReceipts.Once(CommandUtil.ContextFor(null), key, () => Actions[body.Action](CaravanService.RequireCaravan(route["id"]), body));
        }

        // Why the order makes no sense, or null. Checked before the game is touched.
        internal static string Validate(OrderBody body)
        {
            if (body.Action == null || !Actions.ContainsKey(body.Action))
            {
                return "Field 'action' must be " + string.Join(", ", Actions.Keys.ToArray()) + ".";
            }
            if (string.IsNullOrWhiteSpace(body.ExpectedLoadId))
            {
                return "Pass expectedLoadId from list_caravans.";
            }
            if ((body.Action == "merge") != Named(body.CaravanIds))
            {
                return "merge takes caravanIds, 1 to " + MaxListed + " other caravans, and nothing else does.";
            }
            if ((body.Action == "split") != Named(body.PawnIds))
            {
                return "split takes pawnIds, 1 to " + MaxListed + " members who leave, and nothing else does.";
            }
            if ((body.Action == "press") != !string.IsNullOrWhiteSpace(body.Button))
            {
                return "press takes button, a label from list_caravans with include buttons, and nothing else does.";
            }
            string gear = GearRefusal(body);
            if (body.Action != "press" && (body.GivesAim || body.Irreversible.HasValue))
            {
                return "Only press takes a target.";
            }
            if (gear != null || body.Lines == null)
            {
                return gear;
            }
            return body.Action == "split" ? CaravanCargo.Validate(body.Lines) : "Only split takes lines.";
        }

        private static string GearRefusal(OrderBody body)
        {
            if ((body.Action == "equip") != !string.IsNullOrWhiteSpace(body.PawnId))
            {
                return "equip takes pawnId, the member who gets the item, and nothing else does.";
            }
            return (body.Action == "equip" || body.Action == "unequip") != !string.IsNullOrWhiteSpace(body.Thing)
                ? "equip and unequip take thing, the id of a weapon or apparel from list_caravans, and nothing else does."
                : null;
        }

        // What the caravan's own gizmo shows about travel, besides load and food.
        internal static Dictionary<string, object> Travel(Caravan caravan)
        {
            var foraged = caravan.forage.ForagedFoodPerDay;
            return Dto.Obj(
                Dto.Field("tilesPerDay", Round(TilesPerDayCalculator.ApproxTilesPerDay(caravan))),
                Dto.Field("visibility", Round(caravan.Visibility)),
                Dto.Field("forages", foraged.perDay > 0f ? foraged.food?.defName : null),
                Dto.Field("foragedPerDay", Round(foraged.perDay)));
        }

        private static double Round(float value)
        {
            return Math.Round(value, TravelDigits);
        }

        private static bool Named<T>(T[] ids)
        {
            return ids != null && ids.Length > 0 && ids.Length <= MaxListed;
        }

        private static CommandResult SetPaused(Caravan caravan, bool paused)
        {
            if (!caravan.pather.Moving)
            {
                throw new CommandException(HttpStatus.Conflict, caravan.LabelCap + " is not traveling. Send it with set_caravan_route.");
            }
            bool changed = caravan.pather.Paused != paused;
            caravan.pather.Paused = paused;
            if (changed)
            {
                AgentLog.Done((paused ? "Paused " : "Resumed ") + caravan.LabelCap);
            }
            return new CommandResult(changed, Dto.Obj(Dto.Field("caravanId", caravan.ID), Dto.Field("paused", caravan.pather.Paused)));
        }

        private static CommandResult Stop(Caravan caravan)
        {
            bool moving = caravan.pather.Moving;
            if (moving)
            {
                caravan.pather.StopDead();
                AgentLog.Done("Stopped " + caravan.LabelCap);
            }
            return new CommandResult(moving, Dto.Obj(
                Dto.Field("caravanId", caravan.ID),
                Dto.Field("hasRoute", caravan.pather.Moving),
                Dto.Field("tile", ReadUtil.TileId(caravan.Tile))));
        }

        // The game merges the caravans selected on the world map.
        private static CommandResult Merge(Caravan caravan, OrderBody body)
        {
            List<Caravan> others = body.CaravanIds.Distinct().Select(id => CaravanService.RequireCaravan(id.ToString(CultureInfo.InvariantCulture))).ToList();
            if (others.Contains(caravan))
            {
                throw new CommandException(HttpStatus.BadRequest, "caravanIds names the caravans that join this one, not itself.");
            }
            Caravan far = others.FirstOrDefault(other => !CaravanSelection.With(new[] { caravan, other }, () => CaravanMergeUtility.CanMergeAnySelectedCaravans));
            if (far != null)
            {
                throw new CommandException(HttpStatus.Conflict, far.LabelCap + " is too far away. Caravans merge on the same tile.");
            }
            string waiting = MergeWaiting(Interactions.OpenNow);
            if (waiting != null)
            {
                throw new CommandException(HttpStatus.Conflict, waiting);
            }
            Pawn member = caravan.PawnsListForReading[0];
            List<Window> before = FollowUps.Snapshot();
            CaravanSelection.With(others.Concat(new[] { caravan }), () => { CaravanMergeUtility.TryMergeSelectedCaravans(); return true; });
            Caravan merged = member.GetCaravan();
            // Merging two shuttles asks first, since one of them is destroyed.
            bool done = others.All(other => other.Destroyed || other == merged);
            Dictionary<string, object> data = Dto.Obj(
                Dto.Field("caravanId", merged.ID),
                Dto.Field("merged", done),
                Dto.Field("load", CaravanCargo.LoadOf(merged)));
            if (done)
            {
                AgentLog.Done("Merged caravans into " + merged.LabelCap);
            }
            FollowUps.Report(data, Tool, MergeSubject, FollowUps.OpenedSince(before));
            return new CommandResult(true, data);
        }

        // Why another merge has to wait, or null. Why: docs/DESIGN.md#caravan-orders
        internal static string MergeWaiting(IEnumerable<Interaction> open)
        {
            Interaction asked = open.FirstOrDefault(each => each.Tool == Tool && each.Subject == MergeSubject);
            return asked == null ? null : "An earlier merge still asks about its shuttles (" + asked.Id + "). Answer or cancel it with answer_dialog first.";
        }

        [DataContract]
        internal sealed class OrderBody : AimedBody
        {
            [DataMember(Name = "action")] public string Action { get; set; }
            [DataMember(Name = "button")] public string Button { get; set; }
            [DataMember(Name = "caravanIds")] public int[] CaravanIds { get; set; }
            [DataMember(Name = "pawnIds")] public string[] PawnIds { get; set; }
            [DataMember(Name = "pawnId")] public string PawnId { get; set; }
            [DataMember(Name = "thing")] public string Thing { get; set; }
            [DataMember(Name = "accept")] public bool? Accept { get; set; }
            [DataMember(Name = "lines")] public TradeLine[] Lines { get; set; }
            [DataMember(Name = "expectedLoadId")] public string ExpectedLoadId { get; set; }
            [DataMember(Name = "requestId")] public string RequestId { get; set; }
        }
    }

    // Splitting a caravan with the game's own split window, filled in without showing it.
    internal static class CaravanSplit
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly Type Dialog = typeof(Dialog_SplitCaravan);
        private static readonly FieldInfo Transferables = Dialog.GetField("transferables", Private);
        private static readonly MethodInfo AddPawns = Dialog.GetMethod("AddPawnsToTransferables", Private);
        private static readonly MethodInfo AddItems = Dialog.GetMethod("AddItemsToTransferables", Private);
        private static readonly MethodInfo TrySplit = Dialog.GetMethod("TrySplitCaravan", Private);

        public static CommandResult Run(Caravan caravan, CaravanOrders.OrderBody body)
        {
            if (Transferables == null || AddPawns == null || AddItems == null || TrySplit == null)
            {
                throw new CommandException(HttpStatus.Conflict, "Caravan split hooks are unavailable on this game build.");
            }
            var leaving = new HashSet<string>(body.PawnIds, StringComparer.Ordinal);
            string unknown = leaving.FirstOrDefault(id => !caravan.PawnsListForReading.Any(pawn => ReadUtil.ThingId(pawn) == id));
            if (unknown != null)
            {
                throw new CommandException(HttpStatus.NotFound, "Pawn " + unknown + " is not in this caravan. Use pawn ids from list_caravans.");
            }
            string alone = AloneRefusal(caravan, leaving);
            if (alone != null)
            {
                throw new CommandException(HttpStatus.Conflict, alone);
            }
            List<CargoDrop> cargo = CaravanCargo.Plan(CaravanCargo.Rows(caravan), body.Lines ?? Array.Empty<TradeLine>());
            return Split(caravan, leaving, cargo);
        }

        // The game says this in a message on screen, so it is checked before the split.
        private static string AloneRefusal(Caravan caravan, HashSet<string> leaving)
        {
            List<bool> standing = caravan.PawnsListForReading.Where(pawn => CaravanUtility.IsOwner(pawn, Faction.OfPlayer) && !pawn.Downed)
                .Select(pawn => leaving.Contains(ReadUtil.ThingId(pawn))).ToList();
            return OwnersRefusal(standing.Count(leaves => leaves), standing.Count(leaves => !leaves));
        }

        internal static string OwnersRefusal(int leaving, int staying)
        {
            if (leaving == 0)
            {
                return "The new caravan needs at least one colonist who is not downed or a slave.";
            }
            return staying == 0 ? "The caravan left behind needs at least one colonist who is not downed or a slave." : null;
        }

        private static CommandResult Split(Caravan caravan, HashSet<string> leaving, List<CargoDrop> cargo)
        {
            var rows = new List<TransferableOneWay>();
            var dialog = new Dialog_SplitCaravan(caravan);
            Transferables.SetValue(dialog, rows);
            AddPawns.Invoke(dialog, null);
            AddItems.Invoke(dialog, null);
            rows.ForEach(row => Choose(row, leaving, cargo));
            Pawn member = caravan.PawnsListForReading.First(pawn => leaving.Contains(ReadUtil.ThingId(pawn)));
            if (!(bool)TrySplit.Invoke(dialog, null))
            {
                throw new CommandException(HttpStatus.Conflict, "RimWorld declined the split. Check recent game messages for the reason.");
            }
            Caravan created = member.GetCaravan();
            AgentLog.Done("Split " + created.LabelCap + " off from " + caravan.LabelCap);
            return new CommandResult(true, Dto.Obj(
                Dto.Field("caravanId", caravan.ID),
                Dto.Field("load", CaravanCargo.LoadOf(caravan)),
                Dto.Field("newCaravanId", created.ID),
                Dto.Field("newLoad", CaravanCargo.LoadOf(created))));
        }

        // Alike animals share a row and the game takes the first ones, so those leaving go first.
        private static void Choose(TransferableOneWay row, HashSet<string> leaving, List<CargoDrop> cargo)
        {
            if (row.AnyThing is Pawn)
            {
                row.things = row.things.OrderByDescending(pawn => leaving.Contains(ReadUtil.ThingId(pawn))).ToList();
                row.AdjustTo(row.things.Count(pawn => leaving.Contains(ReadUtil.ThingId(pawn))));
                return;
            }
            CargoDrop chosen = cargo.FirstOrDefault(each => each.Row.things.Contains(row.AnyThing));
            if (chosen != null)
            {
                row.AdjustTo(chosen.Count);
            }
        }
    }
}
