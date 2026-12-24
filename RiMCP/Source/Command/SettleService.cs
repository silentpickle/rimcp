using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;
using RiMCP.Bridge;
using RiMCP.Read;
using RiMCP.Shared;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RiMCP.Command
{
    // Founds a colony where a caravan stands, as the game's Settle button does. The game builds the
    // map over several frames, so it is an operation. Why: docs/DESIGN.md#settling
    internal static class SettleService
    {
        private const string Tool = "settle_caravan";

        public static BridgeResponse Settle(BridgeRequest request, RouteMatch route)
        {
            SettleBody body = CommandUtil.ReadBody<SettleBody>(request);
            if (string.IsNullOrWhiteSpace(body.ExpectedLoadId))
            {
                throw new CommandException(HttpStatus.BadRequest, "Pass expectedLoadId from preview_caravan_route.");
            }
            string requestId = CommandUtil.ValidateRequestId(body.RequestId);
            AgentLog.Expect("Settle a caravan", "Founded a colony with a caravan");
            return SessionCommandService.Begin(request, Tool, ToolGroups.Orders, requestId, () =>
            {
                Caravan caravan = CaravanService.RequireCaravan(route["id"]);
                string refusal = CaravanTiles.SettleRefusal(caravan.Tile) ?? Unconfirmed(body.Confirm == true, caravan.LabelCap, CaravanTiles.Warnings(caravan.Tile));
                if (refusal != null)
                {
                    throw new CommandException(HttpStatus.Conflict, refusal);
                }
                string loadId = GameContext.LoadId;
                return operation => Run(operation, caravan, loadId);
            }, route["id"], body.Confirm);
        }

        // What settling does and the game's warnings about it, when it was not confirmed; otherwise null.
        internal static string Unconfirmed(bool confirmed, string caravan, string[] warnings)
        {
            if (confirmed)
            {
                return null;
            }
            string said = string.Concat(warnings.Select(warning => " " + warning).ToArray());
            return "Settling ends " + caravan + ": its people and goods become a new colony on this tile, on a new map." + said + " Pass confirm true to settle.";
        }

        private static IEnumerable<string> Run(Operation operation, Caravan caravan, string loadId)
        {
            if (Current.Game == null || GameContext.LoadId != loadId || !caravan.Spawned)
            {
                throw new OperationEnded(Operation.Failed, "The caravan was gone before it could settle, so nothing was done.");
            }
            PlanetTile tile = caravan.Tile;
            string refusal = CaravanTiles.SettleRefusal(tile);
            if (refusal != null)
            {
                throw new OperationEnded(Operation.Failed, refusal);
            }
            string[] pawns = caravan.PawnsListForReading.Select(ReadUtil.ThingId).ToArray();
            SettleInEmptyTileUtility.Settle(caravan);
            foreach (string step in SessionCommandService.AwaitTransition(operation, "settling", () => true))
            {
                yield return step;
            }
            Settlement home = Current.ProgramState == ProgramState.Playing ? Find.WorldObjects.SettlementAt(tile) : null;
            if (home == null || !home.HasMap)
            {
                throw new OperationEnded(Operation.Failed, "The game did not finish the new colony's map. get_game_log may say why.");
            }
            operation.Result = Dto.Obj(
                Dto.Field("settlementId", home.ID),
                Dto.Field("name", home.LabelCap),
                Dto.Field("tile", ReadUtil.TileId(tile)),
                Dto.Field("mapId", home.Map.uniqueID.ToString(CultureInfo.InvariantCulture)),
                Dto.Field("pawnIds", pawns));
        }

        [DataContract]
        private sealed class SettleBody
        {
            [DataMember(Name = "confirm")] public bool? Confirm { get; set; }
            [DataMember(Name = "expectedLoadId")] public string ExpectedLoadId { get; set; }
            [DataMember(Name = "requestId")] public string RequestId { get; set; }
        }
    }
}
