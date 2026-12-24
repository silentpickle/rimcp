using System.Collections.Generic;
using RimWorld;
using RiMCP.Read;
using Verse;

namespace RiMCP.Command
{
    // Traders that pay royal favor (honor), such as the Empire's tribute collector. They sell nothing,
    // and the favor goes to the negotiator. Why: docs/DESIGN.md#royal-favor-traders
    internal static class TradeFavor
    {
        public const string Currency = "royalFavor";
        // Some goods are worth a few hundredths of a favor each.
        public const int PriceDigits = 3;

        // Whether the open session pays favor.
        public static bool Active => PaidBy(TradeSession.trader);

        // A settlement can have no trader kind, and its currency can't be asked for then.
        public static bool PaidBy(ITrader trader)
        {
            return trader.TraderKind != null && trader.TradeCurrency == TradeCurrency.Favor;
        }

        // The negotiator's favor now and after the deal as it stands.
        public static Dictionary<string, object> Funds(TradeDeal deal)
        {
            Pawn negotiator = TradeSession.playerNegotiator;
            int held = negotiator?.royalty?.GetFavor(TradeSession.trader.Faction) ?? 0;
            int gained = Gained(deal);
            return Dto.Obj(
                Dto.Field("goesTo", negotiator == null ? null : ReadUtil.PawnName(negotiator)),
                Dto.Field("held", held),
                Dto.Field("gained", gained),
                Dto.Field("heldAfter", held + gained));
        }

        private static int Gained(TradeDeal deal)
        {
            return deal.CurrencyTradeable.CountToTransferToSource;
        }

        public static string LineRefusal(Tradeable tradeable, int count)
        {
            if (tradeable.IsCurrency)
            {
                return TradeSession.trader.TraderName + " pays royal favor and takes no silver.";
            }
            return count > 0 ? TradeSession.trader.TraderName + " pays royal favor for goods and sells nothing: use a negative count." : null;
        }

        // The game rounds favor down and takes the goods even for none.
        public static string GainRefusal(TradeDeal deal)
        {
            return Gained(deal) > 0 ? null : "These goods are worth less than 1 royal favor, so they would be lost for nothing. Sell more.";
        }

        // The favor is one person's for good, so nobody is picked by default.
        public static void RequireReceiver(TradePartner partner, string negotiatorId)
        {
            if (PaidBy(partner.Trader) && !partner.InWindow && string.IsNullOrWhiteSpace(negotiatorId))
            {
                throw new CommandException(HttpStatus.BadRequest, partner.Trader.TraderName + " pays royal favor to the negotiator. Pass negotiatorId for the colonist who should get it.");
            }
        }
    }
}
