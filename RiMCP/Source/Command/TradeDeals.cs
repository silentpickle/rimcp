using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using RimWorld;
using RiMCP.Read;
using Verse;

namespace RiMCP.Command
{
    // One line of a deal: a thing by defName or thing id, and a count. Positive buys from the
    // trader; negative sells to the trader.
    [DataContract]
    internal sealed class TradeLine
    {
        [DataMember(Name = "thing")] public string Thing { get; set; }
        [DataMember(Name = "count")] public int? Count { get; set; }
    }

    // The game's trade deal, opened without its window: the same tradeables, prices, and silver
    // accounting as Dialog_Trade. The session closes again before the call returns, or goes back to
    // the trade window that had it.
    internal static class TradeDeals
    {
        public const int MaxLines = 50;
        public const int PriceDigits = 2;

        // The trade window's label for a row. A field so the offline checks, which have no stats
        // for the game's label code, can name rows by def.
        internal static Func<Tradeable, string> LabelOf = tradeable => tradeable.Label;

        // The game colors part of a person's label for the player.
        internal static string PlainLabel(Tradeable tradeable)
        {
            return LabelOf(tradeable).StripTags();
        }

        // Opens a session with the trader, runs use, and ends the session whatever happens.
        public static T With<T>(ITrader trader, Pawn negotiator, Func<TradeDeal, T> use)
        {
            return Open(trader, negotiator, false, use);
        }

        // The same session with the trade window's gift switch on: the deal holds only the
        // colony's goods, and a positive count gives them away.
        public static T WithGift<T>(ITrader trader, Pawn negotiator, Func<TradeDeal, T> use)
        {
            return Open(trader, negotiator, true, use);
        }

        private static T Open<T>(ITrader trader, Pawn negotiator, bool gift, Func<TradeDeal, T> use)
        {
            string blocked = TradeWindow.OtherBlocked(trader);
            if (blocked != null)
            {
                throw new CommandException(HttpStatus.Conflict, blocked);
            }
            HeldSession held = TradeWindow.IsOpen() ? new HeldSession() : null;
            // TradeSession.SetupWith without its warning and on-screen message; cannotSellReasons
            // reach the reply instead.
            TradeSession.trader = trader;
            TradeSession.playerNegotiator = negotiator;
            TradeSession.giftMode = gift;
            try
            {
                TradeSession.deal = new TradeDeal();
                return use(TradeSession.deal);
            }
            finally
            {
                Close();
                held?.Restore();
            }
        }

        public static void Close()
        {
            TradeSession.Close();
            TradeSession.deal = null;
            TradeSession.playerNegotiator = null;
        }

        // The tradeables the trade window lists, in its order: what the trader will trade first.
        public static IEnumerable<Tradeable> Listed(TradeDeal deal)
        {
            bool hide = TradeSession.trader.TraderKind != null && TradeSession.trader.TraderKind.hideThingsNotWillingToTrade;
            return deal.AllTradeables.Where(tradeable => !tradeable.IsCurrency && (tradeable.TraderWillTrade || !hide))
                .OrderByDescending(tradeable => tradeable.TraderWillTrade)
                .ThenBy(tradeable => tradeable.ThingDef?.defName, StringComparer.Ordinal);
        }

        public static Dictionary<string, object> Row(Tradeable tradeable)
        {
            return Dto.Obj(
                Dto.Field("id", ReadUtil.ThingId(tradeable.AnyThing)),
                Dto.Field("def", tradeable.ThingDef?.defName),
                Dto.Field("label", TradeDeals.PlainLabel(tradeable)),
                Dto.Field("colonyCount", tradeable.CountHeldBy(Transactor.Colony)),
                Dto.Field("traderCount", tradeable.CountHeldBy(Transactor.Trader)),
                Dto.Field("buyPrice", TradeFavor.Active ? null : (object)Price(tradeable, TradeAction.PlayerBuys)),
                Dto.Field("sellPrice", Price(tradeable, TradeAction.PlayerSells)),
                Dto.Field("willTrade", tradeable.TraderWillTrade));
        }

        internal static double Price(Tradeable tradeable, TradeAction action)
        {
            return Rounded(tradeable.GetPriceFor(action));
        }

        private static double Rounded(float price)
        {
            return Math.Round(price, TradeFavor.Active ? TradeFavor.PriceDigits : PriceDigits);
        }

        // What pays for the deal, under the name of what it is.
        public static Dto.JsonField Payment(TradeDeal deal)
        {
            return TradeFavor.Active ? Dto.Field("royalFavor", TradeFavor.Funds(deal)) : Dto.Field("silver", Funds(deal));
        }

        // Silver on each side now, and after the deal as it stands.
        public static Dictionary<string, object> Funds(TradeDeal deal)
        {
            Tradeable silver = deal.CurrencyTradeable;
            if (silver == null)
            {
                return Dto.Obj(Dto.Field("colonySilver", 0), Dto.Field("traderSilver", 0));
            }
            return Dto.Obj(
                Dto.Field("colonySilver", silver.CountHeldBy(Transactor.Colony)),
                Dto.Field("traderSilver", silver.CountHeldBy(Transactor.Trader)),
                Dto.Field("colonySilverAfter", silver.CountPostDealFor(Transactor.Colony)),
                Dto.Field("traderSilverAfter", silver.CountPostDealFor(Transactor.Trader)));
        }

        // Why the lines cannot make a deal, or null. Checked before the game is touched.
        public static string Validate(TradeLine[] lines)
        {
            if (lines == null || lines.Length == 0 || lines.Length > MaxLines)
            {
                return "Pass 1 to " + MaxLines + " lines of thing and count.";
            }
            if (lines.Any(line => line == null || string.IsNullOrWhiteSpace(line.Thing) || !line.Count.HasValue || line.Count == 0))
            {
                return "Each line needs a thing (defName or id from preview_trade) and a nonzero count: positive buys, negative sells.";
            }
            if (lines.Select(line => line.Thing.Trim()).Distinct(StringComparer.Ordinal).Count() != lines.Length)
            {
                return "Each thing may appear in one line only.";
            }
            return null;
        }

        // Sets each line's count on its tradeable, as the trade window's arrows would, and
        // answers what each line trades.
        public static List<Dictionary<string, object>> Apply(TradeDeal deal, TradeLine[] lines)
        {
            return lines.Select(line => ApplyLine(deal, line)).ToList();
        }

        private static Dictionary<string, object> ApplyLine(TradeDeal deal, TradeLine line)
        {
            Tradeable tradeable = Find(deal, line.Thing.Trim());
            int count = line.Count.Value;
            string refusal = LineRefusal(tradeable, count);
            if (refusal != null)
            {
                throw new CommandException(HttpStatus.Conflict, refusal);
            }
            AcceptanceReport report = tradeable.CanAdjustTo(count);
            if (!report.Accepted)
            {
                throw new CommandException(HttpStatus.Conflict, TradeDeals.LabelOf(tradeable) + ": " + report.Reason);
            }
            tradeable.AdjustTo(count);
            TradeAction action = count > 0 ? TradeAction.PlayerBuys : TradeAction.PlayerSells;
            return Dto.Obj(
                Dto.Field("def", tradeable.ThingDef?.defName),
                Dto.Field("label", TradeDeals.PlainLabel(tradeable)),
                Dto.Field("action", count > 0 ? "bought" : "sold"),
                Dto.Field("count", Math.Abs(count)),
                Dto.Field("priceEach", Price(tradeable, action)),
                Dto.Field("total", Rounded(Math.Abs(count) * tradeable.GetPriceFor(action))));
        }

        public static string LineRefusal(Tradeable tradeable, int count)
        {
            string favor = TradeFavor.Active ? TradeFavor.LineRefusal(tradeable, count) : null;
            if (favor != null)
            {
                return favor;
            }
            if (tradeable.IsCurrency)
            {
                return "Silver pays for the deal, so it cannot be a line.";
            }
            if (!tradeable.TraderWillTrade)
            {
                return TradeSession.trader.TraderName + " does not trade " + TradeDeals.LabelOf(tradeable) + ".";
            }
            if (count > tradeable.GetMaximumToTransfer())
            {
                return "The trader has " + tradeable.CountHeldBy(Transactor.Trader) + " " + TradeDeals.LabelOf(tradeable) + ", fewer than " + count + ".";
            }
            if (count < tradeable.GetMinimumToTransfer())
            {
                return "The colony can sell " + tradeable.CountHeldBy(Transactor.Colony) + " " + TradeDeals.LabelOf(tradeable) + " here, fewer than " + -count + ".";
            }
            return null;
        }

        // A thing id names one stack; a defName must name one tradeable.
        internal static Tradeable Find(TradeDeal deal, string thing)
        {
            Tradeable byId = deal.AllTradeables.FirstOrDefault(tradeable => HasThing(tradeable, thing));
            if (byId != null)
            {
                return byId;
            }
            List<Tradeable> byDef = deal.AllTradeables.Where(tradeable => tradeable.ThingDef != null && tradeable.ThingDef.defName == thing).ToList();
            if (byDef.Count > 1)
            {
                throw new CommandException(HttpStatus.Conflict, "Several kinds of " + thing + " are for trade (different quality, material or pawns). Use an id from preview_trade.");
            }
            if (byDef.Count == 0)
            {
                throw new CommandException(HttpStatus.NotFound, "No " + thing + " is for trade with this trader. Use a def or id from preview_trade.");
            }
            return byDef[0];
        }

        private static bool HasThing(Tradeable tradeable, string id)
        {
            return tradeable.thingsColony.Concat(tradeable.thingsTrader).Any(each => Named(each, id));
        }

        // A packed building's row gives the id of what is inside, as the game's AnyThing does.
        internal static bool Named(Thing thing, string id)
        {
            return ReadUtil.ThingId(thing) == id || ReadUtil.ThingId(thing.GetInnerIfMinified()) == id;
        }

        // Whether both sides can pay, checked here because the game's own check flashes the trade
        // window's silver, and there is no window.
        public static string AffordRefusal(TradeDeal deal)
        {
            if (TradeFavor.Active)
            {
                return TradeFavor.GainRefusal(deal);
            }
            Tradeable silver = deal.CurrencyTradeable;
            if (silver == null)
            {
                return "Neither side has silver to trade with.";
            }
            if (silver.CountPostDealFor(Transactor.Colony) < 0)
            {
                return "The colony cannot afford this: it has " + silver.CountHeldBy(Transactor.Colony) + " silver in reach of the trader, and the deal costs " + silver.CountToTransferToDestination + " more silver than it earns.";
            }
            if (!deal.DoesTraderHaveEnoughSilver())
            {
                return "The trader cannot afford this: it has " + silver.CountHeldBy(Transactor.Trader) + " silver, and the deal needs " + silver.CountToTransferToSource + ".";
            }
            return null;
        }
    }
}
