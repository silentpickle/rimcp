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
    // preview_trade and commit_trade: trade with a ship in orbit, a trader pawn, or a settlement a
    // caravan visits, through the game's own trade deal. The negotiator does not walk to the
    // console or trader; they must be able to, as the game's menus require.
    internal static class TradeService
    {
        public static BridgeResponse Preview(BridgeRequest request, RouteMatch route)
        {
            ReadContext context = ReadContext.From(request);
            RequireGame();
            string traderId = context.Request.Get("traderId");
            if (string.IsNullOrWhiteSpace(traderId))
            {
                return ListTraders(context);
            }
            TradePartner partner = Ready(context.Map, traderId);
            string negotiatorId = context.Request.Get("negotiatorId");
            NegotiatorOption negotiator = TradePartners.Negotiator(partner, negotiatorId);
            string query = context.Request.Get("query");
            return TradeDeals.With(partner.Trader, negotiator.Pawn, deal =>
            {
                var page = new Page<Tradeable>(TradeDeals.Listed(deal).Where(tradeable => Matches(tradeable, query)), context.Request);
                Dictionary<string, object> data = Dto.Obj(
                    Dto.Field("trader", partner.Describe()),
                    Dto.Field("negotiator", negotiator.Describe(!string.IsNullOrWhiteSpace(negotiatorId))),
                    Dto.Field("silver", TradeDeals.Funds(deal)),
                    Dto.Field("cannotSellReasons", deal.cannotSellReasons.ToArray()),
                    Dto.Field("delivery", partner.Delivery),
                    Dto.Field("tradeables", page.Items.Select(TradeDeals.Row).ToArray()));
                return ReadEnvelope.Ok(context, data, page.Truncated, page.NextCursor, "tradeables");
            });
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

        private static BridgeResponse ListTraders(ReadContext context)
        {
            var page = new Page<TradePartner>(TradePartners.All(context.Map), context.Request);
            return ReadEnvelope.Ok(context, Dto.Obj(Dto.Field("traders", page.Items.Select(partner => partner.Describe()).ToArray())),
                page.Truncated, page.NextCursor, "traders");
        }

        private static void RequireGame()
        {
            if (Current.Game == null || Current.ProgramState != ProgramState.Playing)
            {
                throw new CommandException(409, "Trading needs a loaded colony.");
            }
        }

        // The partner, refused with the reason when the colony cannot trade with it now.
        private static TradePartner Ready(Map map, string traderId)
        {
            TradePartner partner = TradePartners.Resolve(map, traderId);
            string blocked = TradePartners.Blocked(partner);
            if (blocked != null)
            {
                throw new CommandException(409, blocked);
            }
            return partner;
        }
    }
}
