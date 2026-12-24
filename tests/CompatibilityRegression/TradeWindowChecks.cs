using System;
using System.Collections;
using System.Reflection;
using RimWorld;
using RimWorld.Planet;
using Verse;

// The game's trade window as preview_trade, commit_trade and answer_dialog see it: whose session it
// is, who may trade while it is open, and which other windows an agent can close. Whether a caravan
// met on the road trades and the question beneath can then be answered needs a world, so it can only
// be checked live (docs/verification.md, Caravans on the road).
internal static partial class Program
{
    private const string TradeWindowType = "RiMCP.Command.TradeWindow";

    private static void RegisterTradeWindowChecks()
    {
        Test("TW1_stale_session", CheckStaleSession);
        Test("TW2_session_kept", CheckWindowSessionKept);
        Test("TW3_other_trader", CheckOtherTraderWaits);
        Test("TW4_trader_kinds", CheckWindowTraderKinds);
        Test("TW5_window_prompt", CheckTradeWindowPrompt);
        Test("TW6_closable_window", CheckClosableWindow);
    }

    // The trade window counts as open while use runs.
    private static void WithTradeWindow(Action use)
    {
        FieldInfo open = CommandType("TradeWindow").GetField("IsOpen", Static);
        object before = open.GetValue(null);
        open.SetValue(null, (Func<bool>)(() => true));
        try { use(); }
        finally { open.SetValue(null, before); }
    }

    // The game leaves its session active after the player closes a trade window.
    private static void CheckStaleSession()
    {
        TradeSession.trader = new RegressionTrader(new RegressionStock());
        Check(WithFakeDeal(deal => true), "a session left behind with no window open stops nothing");
        Check(!TradeSession.Active, "and it is gone afterwards");
    }

    private static void CheckWindowSessionKept()
    {
        WithFakeDeal(shown =>
        {
            ITrader trader = TradeSession.trader;
            WithTradeWindow(() =>
            {
                TradeDeal beside = OpenDeal("WithGift", trader, deal => { Check(TradeSession.giftMode, "the gift switch is on for the deal"); return deal; });
                Check(!ReferenceEquals(beside, shown), "the deal is worked out beside the window's own");
                Check(ReferenceEquals(TradeSession.deal, shown) && ReferenceEquals(TradeSession.trader, trader) && !TradeSession.giftMode, "the window gets its session back");
            });
            return true;
        });
    }

    private static void CheckOtherTraderWaits()
    {
        WithFakeDeal(shown =>
        {
            var other = new RegressionTrader(new RegressionStock());
            WithTradeWindow(() =>
            {
                Check(Invoke(TradeWindowType, "OtherBlocked", TradeSession.trader) == null, "the window's own trader is not blocked");
                string blocked = (string)Invoke(TradeWindowType, "OtherBlocked", other);
                Check(blocked != null && blocked.Contains("answer_dialog") && blocked.Contains("traderId"), "the refusal names both ways out: " + blocked);
                ExpectCommandError(Conflict, () => OpenDeal("With", other, deal => true));
                Check(ReferenceEquals(TradeSession.deal, shown), "the window's session is left alone");
            });
            Check(Invoke(TradeWindowType, "OtherBlocked", other) == null, "with no window open nobody waits");
            return true;
        });
    }

    private static void CheckWindowTraderKinds()
    {
        Func<ITrader, string> kind = trader => (string)Invoke(TradeWindowType, "KindOf", trader);
        Check(kind(Loose<Caravan>()) == "caravan", "a caravan met on the road");
        Check(kind(Loose<Settlement>()) == "settlement", "a settlement");
        Check(kind(Loose<TradeShip>()) == "orbital", "a ship in orbit");
        Check(kind(HealthPawn()) == "pawn", "a trader pawn");
        Check((string)Invoke(TradeWindowType, "IdOf", new RegressionTrader(new RegressionStock())) == "tradeWindow", "a trader without an id still has one to pass");
    }

    private static void CheckTradeWindowPrompt()
    {
        string prompt = (string)Invoke(TradeWindowType, "Prompt", "Outlander caravan", "WorldObject_9");
        foreach (string part in new[] { "Outlander caravan", "WorldObject_9", "preview_trade", "commit_trade" })
        {
            Check(prompt.Contains(part), "the question names " + part + ": " + prompt);
        }
    }

    // Only a window that holds the clock and that Escape closes is offered.
    private static void CheckClosableWindow()
    {
        Func<bool, bool, object> closable = (pauses, escapes) =>
        {
            Window window = Loose<Dialog_SplitCaravan>();
            window.forcePause = pauses;
            window.closeOnCancel = escapes;
            return Invoke("RiMCP.Command.DialogAdapter", "Closable", window);
        };
        Check(closable(false, true) == null, "a window that lets the clock run is left alone");
        Check(closable(true, false) == null, "a window that needs an answer is left to the player");
        object adapter = closable(true, true);
        Check(Field<string>(adapter, "Kind") == "window", "its kind");
        Check(((IList)Field<Delegate>(adapter, "Options").DynamicInvoke()).Count == 1, "closing is its one option");
        Check((bool)Field<Delegate>(adapter, "CanCancel").DynamicInvoke(), "it can be cancelled");
    }
}
