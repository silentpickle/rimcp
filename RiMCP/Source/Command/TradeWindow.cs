using System;
using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using RimWorld.Planet;
using RiMCP.Read;
using Verse;

namespace RiMCP.Command
{
    // The game's trade window on screen, whatever opened it: a question's Trade answer, a pawn
    // reaching a trader, a caravan arriving, or the player. Why: docs/DESIGN.md#trade-windows
    internal static class TradeWindow
    {
        public const string Kind = "trade";
        public const string CloseId = "close";
        private const string UnnamedTrader = "tradeWindow";
        private static readonly FieldInfo GiftsOnly = typeof(Dialog_Trade).GetField("giftsOnly", BindingFlags.Instance | BindingFlags.NonPublic);

        // Whether one is open. A field so the offline checks, which have no windows, can plant one.
        internal static Func<bool> IsOpen = () => Now() != null;

        // The game never closes a trade session, so an active session does not mean a window is open.
        private static Dialog_Trade Now()
        {
            return Find.WindowStack?.WindowOfType<Dialog_Trade>();
        }

        // Who the open window trades with, or null when none is open.
        public static TradePartner Partner()
        {
            if (!IsOpen())
            {
                return null;
            }
            ITrader trader = TradeSession.trader;
            Pawn negotiator = TradeSession.playerNegotiator;
            return new TradePartner
            {
                Id = IdOf(trader),
                Kind = KindOf(trader),
                Trader = trader,
                Pawn = trader as Pawn,
                Map = negotiator?.MapHeld,
                Caravan = negotiator?.GetCaravan(),
                InWindow = true
            };
        }

        internal static string IdOf(ITrader trader)
        {
            return trader is Pawn pawn ? pawn.ThingID : (trader as ILoadReferenceable)?.GetUniqueLoadID() ?? UnnamedTrader;
        }

        internal static string KindOf(ITrader trader)
        {
            switch (trader)
            {
                case Pawn _: return TradePartner.TraderPawn;
                case PassingShip _: return TradePartner.Orbital;
                case Settlement _: return TradePartner.Settlement;
                default: return TradePartner.MetCaravan;
            }
        }

        // The game checked everything else before it opened the window.
        public static string TradeBlocked()
        {
            Dialog_Trade window = Now();
            bool giftsOnly = window != null && GiftsOnly != null && (bool)GiftsOnly.GetValue(window);
            return giftsOnly ? "This trade window takes gifts only. Pass gift true." : null;
        }

        // Why another trader has to wait, or null: the game shows one trade at a time.
        public static string OtherBlocked(ITrader wanted)
        {
            return IsOpen() && !ReferenceEquals(wanted, TradeSession.trader)
                ? "A trade window with " + TradeSession.trader.TraderName + " is open. Trade with traderId " + IdOf(TradeSession.trader) + ", or close the window with answer_dialog, first."
                : null;
        }

        // The game chose the negotiator when it opened the window.
        public static NegotiatorOption Negotiator(string requestedId)
        {
            NegotiatorOption option = TradePartners.Option(TradeSession.playerNegotiator, null);
            option.InWindow = true;
            if (!string.IsNullOrWhiteSpace(requestedId) && requestedId != option.Id && requestedId != option.LoadId)
            {
                throw new CommandException(HttpStatus.Conflict, option.Name + " is the negotiator in the open trade window. Leave out negotiatorId.");
            }
            return option;
        }

        // Closes the window after a deal, as its Accept button does, and says what still holds the clock.
        public static object[] Finish()
        {
            Dialog_Trade window = Now();
            Interaction owner = Interactions.OwnerOf(window);
            window.Close(false);
            if (owner != null)
            {
                Interactions.Settle(owner);
            }
            return BlockingWindows.Describe();
        }

        public static DialogAdapter For(Dialog_Trade window)
        {
            return new DialogAdapter
            {
                Kind = Kind,
                Window = window,
                IsOpen = () => Find.WindowStack.IsOpen(window),
                PageKey = () => window,
                Title = () => TradeSession.trader.TraderName,
                Question = () => Prompt(TradeSession.trader.TraderName, IdOf(TradeSession.trader)),
                Options = () => new List<DialogOption> { new DialogOption(CloseId, 0, "Close without trading", null) },
                NotReady = option => null,
                CanCancel = () => true,
                Choose = option => window.Close(),
                Cancel = () => window.Close(),
                Covered = () => DialogAdapter.Covers(window),
                Fields = () => Dto.Obj(Dto.Field("traderId", IdOf(TradeSession.trader)), Dto.Field("negotiatorId", ReadUtil.ThingId(TradeSession.playerNegotiator)))
            };
        }

        internal static string Prompt(string trader, string traderId)
        {
            return "The trade window with " + trader + " is open. See the goods with preview_trade and trade with commit_trade, traderId " + traderId + "; the deal closes the window. Or close it without trading.";
        }
    }

    // The game's one trade session, kept while a deal is worked out beside an open trade window.
    internal sealed class HeldSession
    {
        private readonly ITrader trader = TradeSession.trader;
        private readonly Pawn negotiator = TradeSession.playerNegotiator;
        private readonly TradeDeal deal = TradeSession.deal;
        private readonly bool gift = TradeSession.giftMode;

        public void Restore()
        {
            TradeSession.trader = trader;
            TradeSession.playerNegotiator = negotiator;
            TradeSession.deal = deal;
            TradeSession.giftMode = gift;
        }
    }
}
