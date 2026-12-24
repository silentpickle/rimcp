using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;

// Trading with a trader that pays royal favor, against the hand-built trader in TradeChecks.cs: the
// rows, the lines refused, how favor is rounded, and who gets it. Granting the favor needs a faction
// and a running game, so it can only be checked live (docs/verification.md, Royal favor).
internal static partial class Program
{
    private const float SmallFavor = 0.4f;
    // At 0.4 each: 2 are worth 0.8 and earn nothing; 3 are worth 1.2 and earn 1.
    private const int TooFewForFavor = 2;
    private const int EnoughForFavor = 3;
    private const float TinyFavor = 0.015f;
    private const double TinyFavorShown = 0.015;

    private static void RegisterTradeFavorChecks()
    {
        Test("RF1_favor_rows", CheckFavorRows);
        Test("RF2_favor_lines", CheckFavorLines);
        Test("RF3_favor_gain", CheckFavorGain);
        Test("RF4_favor_receiver", CheckFavorReceiver);
    }

    private static void WithFavorDeal(Action<TradeDeal> use)
    {
        WithFakeSession("With", deal => { use(deal); return true; }, TradeCurrency.Favor);
    }

    private static Tradeable SteelOf(TradeDeal deal)
    {
        return deal.AllTradeables.Single(each => each.ThingDef?.defName == "RegressionSteel");
    }

    private static void CheckFavorRows()
    {
        WithFavorDeal(deal =>
        {
            SetPrices(SteelOf(deal), SteelBuy, TinyFavor);
            Dictionary<string, object> steel = Row(SteelOf(deal));
            Check(!steel.ContainsKey("buyPrice"), "nothing is for sale, so no buying price");
            Check(Math.Abs((double)steel["sellPrice"] - TinyFavorShown) < double.Epsilon, "hundredths of a favor are shown: " + steel["sellPrice"]);
        });
        WithFakeDeal(deal => { Check(Row(SteelOf(deal)).ContainsKey("buyPrice"), "a silver trader still gives one"); return true; });
    }

    private static void CheckFavorLines()
    {
        WithFavorDeal(deal =>
        {
            ExpectCommandError(Conflict, () => ApplyLines(deal, "RegressionSteel", 1));
            ExpectCommandError(Conflict, () => ApplyLines(deal, "RegressionSilver", -1));
            ExpectCommandError(Conflict, () => ApplyLines(deal, "RegressionSteel", -(ColonySteel + 1)));
            Check((string)ApplyLines(deal, "RegressionSteel", -ColonySteel)[0]["action"] == "sold", "selling all the colony has is allowed");
        });
    }

    private static void CheckFavorGain()
    {
        WithFavorDeal(deal =>
        {
            SetPrices(SteelOf(deal), SteelBuy, SmallFavor);
            ApplyLines(deal, "RegressionSteel", -TooFewForFavor);
            string refusal = AffordAfter(deal);
            Check(refusal != null && refusal.Contains("less than 1"), "goods worth less than 1 favor are refused: " + refusal);
            ApplyLines(deal, "RegressionSteel", -EnoughForFavor);
            Check(AffordAfter(deal) == null, "goods worth just over 1 favor are taken");
            var favor = (Dictionary<string, object>)Invoke("RiMCP.Command.TradeFavor", "Funds", deal);
            Check((int)favor["held"] == 0 && (int)favor["gained"] == 1 && (int)favor["heldAfter"] == 1, "favor is rounded down");
        });
    }

    private static void CheckFavorReceiver()
    {
        Action<TradeCurrency, bool, string> require = (currency, inWindow, id) =>
        {
            object partner = Activator.CreateInstance(CommandType("TradePartner"));
            partner.GetType().GetField("Trader").SetValue(partner, new RegressionTrader(new RegressionStock()) { TradeCurrency = currency });
            partner.GetType().GetField("InWindow").SetValue(partner, inWindow);
            Invoke("RiMCP.Command.TradeFavor", "RequireReceiver", partner, id);
        };
        ExpectCommandError(BadRequest400, () => require(TradeCurrency.Favor, false, null));
        ExpectCommandError(BadRequest400, () => require(TradeCurrency.Favor, false, " "));
        require(TradeCurrency.Favor, false, "Human1");
        require(TradeCurrency.Favor, true, null);
        require(TradeCurrency.Silver, false, null);
        var kindless = new RegressionTrader(new RegressionStock()) { TradeCurrency = TradeCurrency.Favor, NoKind = true };
        Check(!(bool)Invoke("RiMCP.Command.TradeFavor", "PaidBy", kindless), "a trader without a kind is not asked for its currency");
    }
}
