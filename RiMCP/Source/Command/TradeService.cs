using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Read;
using RiMCP.Util;
using Verse;

namespace RiMCP.Command
{
    // preview_trade and commit_trade: trade with a ship in orbit, a trader pawn, a settlement a caravan
    // visits, or whoever an open trade window is with, through the game's own trade deal; or, with gift,
    // give goods to them. The
    // negotiator does not walk to the console or trader; they must be able to, as the game's menus require.
    internal static class TradeService
    {
        private const string CommitTool = "commit_trade";

        public static BridgeResponse Preview(BridgeRequest request, RouteMatch route)
        {
            ReadContext context = ReadContext.From(request);
            RequireGame();
            bool gift = context.Request.OptionalBool("gift") == true;
            string traderId = context.Request.Get("traderId");
            if (string.IsNullOrWhiteSpace(traderId))
            {
                return ListTraders(context, gift);
            }
            TradePartner partner = Ready(context.Map, traderId, gift);
            string negotiatorId = context.Request.Get("negotiatorId");
            NegotiatorOption negotiator = TradePartners.Negotiator(partner, negotiatorId);
            object chosen = negotiator.Describe(!string.IsNullOrWhiteSpace(negotiatorId));
            return gift
                ? TradeDeals.WithGift(partner.Trader, negotiator.Pawn, deal => PreviewGift(context, partner, chosen, deal))
                : TradeDeals.With(partner.Trader, negotiator.Pawn, deal => PreviewDeal(context, partner, chosen, deal));
        }

        private static BridgeResponse PreviewDeal(ReadContext context, TradePartner partner, object negotiator, TradeDeal deal)
        {
            Page<Tradeable> page = PageOf(context, TradeDeals.Listed(deal));
            Dictionary<string, object> data = Dto.Obj(
                Dto.Field("trader", partner.Describe()),
                Dto.Field("negotiator", negotiator),
                TradeDeals.Payment(deal),
                Dto.Field("cannotSellReasons", deal.cannotSellReasons.ToArray()),
                Dto.Field("delivery", partner.Delivery),
                Dto.Field("tradeables", page.Items.Select(TradeDeals.Row).ToArray()));
            return ReadEnvelope.Ok(context, data, page.Truncated, page.NextCursor, "tradeables");
        }

        private static BridgeResponse PreviewGift(ReadContext context, TradePartner partner, object negotiator, TradeDeal deal)
        {
            Page<Tradeable> page = PageOf(context, TradeGifts.Listed(deal));
            Dictionary<string, object> data = Dto.Obj(
                Dto.Field("trader", partner.Describe()),
                Dto.Field("negotiator", negotiator),
                Dto.Field("standing", TradeGifts.Standing(partner.Trader.Faction)),
                Dto.Field("cannotGiveReasons", deal.cannotSellReasons.ToArray()),
                Dto.Field("delivery", partner.Delivery),
                Dto.Field("giveable", page.Items.Select(TradeGifts.Row).ToArray()));
            return ReadEnvelope.Ok(context, data, page.Truncated, page.NextCursor, "giveable");
        }

        private static Page<Tradeable> PageOf(ReadContext context, IEnumerable<Tradeable> listed)
        {
            string query = context.Request.Get("query");
            return new Page<Tradeable>(listed.Where(tradeable => Matches(tradeable, query)), context.Request);
        }

        private static bool Matches(Tradeable tradeable, string query)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                return true;
            }
            string def = tradeable.ThingDef?.defName ?? "";
            return def.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 || TradeDeals.LabelOf(tradeable).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static BridgeResponse ListTraders(ReadContext context, bool gift)
        {
            IEnumerable<TradePartner> partners = gift ? TradePartners.AllForGifts(context.Map) : TradePartners.All(context.Map);
            var page = new Page<TradePartner>(partners, context.Request);
            return ReadEnvelope.Ok(context, Dto.Obj(Dto.Field("traders", page.Items.Select(partner => partner.Describe()).ToArray())),
                page.Truncated, page.NextCursor, "traders");
        }

        private static void RequireGame()
        {
            if (Current.Game == null || Current.ProgramState != ProgramState.Playing)
            {
                throw new CommandException(HttpStatus.Conflict, "Trading needs a loaded colony.");
            }
        }

        // The partner, refused with the reason when the colony cannot trade with it, or give to it, now.
        private static TradePartner Ready(Map map, string traderId, bool gift)
        {
            TradePartner partner = gift ? TradePartners.ResolveForGift(map, traderId) : TradePartners.Resolve(map, traderId);
            string blocked = TradePartners.Blocked(partner);
            if (blocked != null)
            {
                throw new CommandException(HttpStatus.Conflict, blocked);
            }
            return partner;
        }

        public static BridgeResponse Commit(BridgeRequest request, RouteMatch route)
        {
            TradeBody body = CommandUtil.ReadBody<TradeBody>(request);
            if (string.IsNullOrWhiteSpace(body.TraderId))
            {
                throw new CommandException(HttpStatus.BadRequest, "Pass traderId from preview_trade.");
            }
            string invalid = body.Gift ? TradeGifts.Validate(body.Lines) : TradeDeals.Validate(body.Lines);
            if (invalid != null)
            {
                throw new CommandException(HttpStatus.BadRequest, invalid);
            }
            string requestId = CommandUtil.ValidateRequestId(body.RequestId);
            CommandContext context = CommandUtil.ContextFor(body.MapId);
            RequestKey key = RequestKey.For(CommitTool, requestId, context.Map, body.TraderId, body.NegotiatorId, body.Gift,
                Json.Serialize(body.Lines.Select(line => Dto.Obj(Dto.Field("thing", line.Thing), Dto.Field("count", line.Count))).ToArray()));
            return CommandReceipts.Once(context, key, () => Trade(context.Map, body));
        }

        private static CommandResult Trade(Map map, TradeBody body)
        {
            RequireGame();
            TradePartner partner = Ready(map, body.TraderId, body.Gift);
            TradeFavor.RequireReceiver(partner, body.NegotiatorId);
            NegotiatorOption negotiator = TradePartners.Negotiator(partner, body.NegotiatorId);
            Dictionary<string, object> result = body.Gift
                ? TradeDeals.WithGift(partner.Trader, negotiator.Pawn, deal => TradeGifts.Execute(deal, body.Lines))
                : TradeDeals.With(partner.Trader, negotiator.Pawn, deal => Execute(deal, body.Lines));
            partner.Caravan?.RecacheInventory();
            result["trader"] = partner.Describe();
            result["negotiator"] = negotiator.Describe(!string.IsNullOrWhiteSpace(body.NegotiatorId));
            result["delivery"] = partner.Delivery;
            if (partner.InWindow)
            {
                CloseWindow(result);
            }
            else if (partner.Pawn?.mindState.hasQuest == true)
            {
                // Closing the trade window does this in the game.
                TradeUtility.ReceiveQuestFromTrader(partner.Pawn, negotiator.Pawn);
                result["questReceived"] = true;
            }
            AgentLog.Done((body.Gift ? "Gave a gift to " : "Traded with ") + partner.Trader.TraderName, negotiator.Pawn);
            return new CommandResult(true, result);
        }

        private static void CloseWindow(Dictionary<string, object> result)
        {
            object[] holding = TradeWindow.Finish();
            result["windowClosed"] = true;
            if (holding != null)
            {
                result["blockingDetails"] = holding;
            }
        }

        private static Dictionary<string, object> Execute(TradeDeal deal, TradeLine[] lines)
        {
            List<Dictionary<string, object>> traded = TradeDeals.Apply(deal, lines);
            deal.UpdateCurrencyCount();
            string refusal = TradeDeals.AffordRefusal(deal);
            if (refusal != null)
            {
                throw new CommandException(HttpStatus.Conflict, refusal);
            }
            Dto.JsonField payment = TradeDeals.Payment(deal);
            bool actuallyTraded;
            if (!deal.TryExecute(out actuallyTraded))
            {
                throw new CommandException(HttpStatus.Conflict, "RimWorld declined the trade; the negotiator's beliefs may forbid it. Check recent game messages.");
            }
            return Dto.Obj(Dto.Field("traded", traded.ToArray()), payment, Dto.Field("actuallyTraded", actuallyTraded));
        }

        [DataContract]
        private sealed class TradeBody
        {
            [DataMember(Name = "mapId")] public string MapId { get; set; }
            [DataMember(Name = "traderId")] public string TraderId { get; set; }
            [DataMember(Name = "negotiatorId")] public string NegotiatorId { get; set; }
            [DataMember(Name = "lines")] public TradeLine[] Lines { get; set; }
            [DataMember(Name = "gift")] public bool Gift { get; set; }
            [DataMember(Name = "requestId")] public string RequestId { get; set; }
            [DataMember(Name = "expectedLoadId")] public string ExpectedLoadId { get; set; }
        }
    }
}
