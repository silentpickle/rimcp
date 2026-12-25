using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;

// commit_trade against the hand-built trader in TradeChecks.cs: line arguments, each line checked
// as the trade window would, and both sides' silver checked before the game's TryExecute, whose own
// check needs an open trade window.
internal static partial class Program
{
    private const int BadRequest400 = 400;
    // Steel bought at 4 each: 25 spends exactly the colony's 100 silver; 26 is 4 short.
    private const int AffordableSteel = 25;
    private const int UnaffordableSteel = 26;
    // Steel sold at 20 each: 25 takes exactly the trader's 500 silver; 26 is 20 more than it has.
    private const float DearSteelSell = 20f;
    private const int SteelSale = 10;
    private const int ColonySilverAfterSale = 120;
    private const int TraderSilverAfterSale = 480;

    private static void RegisterTradeCommitChecks()
    {
        Test("TR3_line_arguments", CheckTradeLineArguments);
        Test("TR3_line_refusals", CheckTradeLineRefusals);
        Test("TR4_colony_silver", CheckColonySilver);
        Test("TR4_trader_silver", CheckTraderSilver);
        Test("TR5_commit_refusals", CheckCommitRefusals);
        Test("TR6_ship_calls", CheckShipCalls);
        Test("TR7_packed_goods", CheckPackedGoods);
    }

    // A sculpture on sale is a crate with the sculpture inside; preview_trade gives the sculpture's id.
    private static void CheckPackedGoods()
    {
        Thing sculpture = TradeThing(TradeDef("RegressionSculpture", "sculpture"), 1, SteelIdNumber);
        var crate = Blank<MinifiedThing>();
        crate.def = TradeDef("RegressionCrate", "crate");
        crate.thingIDNumber = JadeIdNumber;
        var inside = new ThingOwner<Thing>(crate, true);
        SetSightField(crate, "innerContainer", inside);
        ((List<Thing>)typeof(ThingOwner<Thing>).GetField("innerList", SightFields).GetValue(inside)).Add(sculpture);
        Func<Thing, string, bool> named = (thing, id) => (bool)Invoke("RiMCP.Command.TradeDeals", "Named", thing, id);
        Check(named(crate, "RegressionSculpture" + SteelIdNumber), "the id of what is inside names the crate");
        Check(named(crate, "RegressionCrate" + JadeIdNumber), "and so does the crate's own");
        Check(!named(crate, "RegressionSculpture" + JadeIdNumber), "another id does not");
        Check(named(sculpture, "RegressionSculpture" + SteelIdNumber), "a thing that isn't packed goes by its own");
    }

    // Calling a ship opens the trade window, which commit_trade drives, so nothing is refused for it.
    private static void CheckShipCalls()
    {
        Func<string, string> option = type => (string)Invoke("RiMCP.Command.GameActions", "OptionOriginReason", type);
        foreach (string type in new[] { "PassingShip", "TradeShip" })
        {
            Check(option(type) == null, type + " can be called: " + option(type));
        }
        var origins = (Dictionary<string, string>)CommandType("CaravanButtons").GetField("Origins", Static).GetValue(null);
        Check(origins["Settlement"].Contains("set_caravan_route"), "attacking a settlement keeps to the tool that asks before a war");
    }

    private static Array Lines(params object[] thingAndCount)
    {
        Type lineType = CommandType("TradeLine");
        Array lines = Array.CreateInstance(lineType, thingAndCount.Length / 2);
        for (int i = 0; i < lines.Length; i++)
        {
            object line = Activator.CreateInstance(lineType);
            lineType.GetProperty("Thing").SetValue(line, thingAndCount[2 * i], null);
            lineType.GetProperty("Count").SetValue(line, thingAndCount[2 * i + 1], null);
            lines.SetValue(line, i);
        }
        return lines;
    }

    private static string ValidateLines(Array lines)
    {
        return (string)Invoke("RiMCP.Command.TradeDeals", "Validate", lines);
    }

    private static List<Dictionary<string, object>> ApplyLines(TradeDeal deal, params object[] thingAndCount)
    {
        return (List<Dictionary<string, object>>)Invoke("RiMCP.Command.TradeDeals", "Apply", deal, Lines(thingAndCount));
    }

    private static string AffordAfter(TradeDeal deal)
    {
        deal.UpdateCurrencyCount();
        return (string)Invoke("RiMCP.Command.TradeDeals", "AffordRefusal", deal);
    }

    private static void CheckTradeLineArguments()
    {
        Check(ValidateLines(Lines("RegressionSteel", 5)) == null, "one line is valid");
        Check(ValidateLines(Lines("RegressionSteel", 5, "RegressionJade", -1)) == null, "a buy and a sell are valid");
        Check(ValidateLines(Lines()) != null, "no lines is refused");
        Check(ValidateLines(Lines("RegressionSteel", 0)) != null, "a zero count is refused");
        Check(ValidateLines(Lines("RegressionSteel", null)) != null, "a missing count is refused");
        Check(ValidateLines(Lines(" ", 1)) != null, "a blank thing is refused");
        Check(ValidateLines(Lines("RegressionSteel", 1, "RegressionSteel", 2)) != null, "a thing twice is refused");
        object[] most = Enumerable.Range(0, MaxTradeLines).SelectMany(i => new object[] { "Thing" + i, 1 }).ToArray();
        Check(ValidateLines(Lines(most)) == null, "the most lines is valid");
        object[] tooMany = most.Concat(new object[] { "Extra", 1 }).ToArray();
        Check(ValidateLines(Lines(tooMany)) != null, "one line more is refused");
    }

    private static void CheckTradeLineRefusals()
    {
        WithFakeDeal(deal =>
        {
            ExpectCommandError(Conflict, () => ApplyLines(deal, "RegressionSteel", TraderSteel + 1));
            ExpectCommandError(Conflict, () => ApplyLines(deal, "RegressionSteel", -(ColonySteel + 1)));
            ExpectCommandError(Conflict, () => ApplyLines(deal, "RegressionJade", 1));
            ExpectCommandError(Conflict, () => ApplyLines(deal, "RegressionSilver", 1));
            ExpectCommandError(NotFound, () => ApplyLines(deal, "RegressionGold", 1));
            List<Dictionary<string, object>> all = ApplyLines(deal, "RegressionSteel", TraderSteel);
            Check((string)all[0]["action"] == "bought" && (int)all[0]["count"] == TraderSteel, "buying the trader's whole stock is allowed");
            List<Dictionary<string, object>> byId = ApplyLines(deal, "RegressionSteel" + ColonySteelIdNumber, -ColonySteel);
            Check((string)byId[0]["action"] == "sold" && (int)byId[0]["count"] == ColonySteel, "a stack's id names its row, and selling all the colony has is allowed");
            Check((double)byId[0]["priceEach"] == SteelSell && (double)byId[0]["total"] == SteelSell * ColonySteel, "a line gives its price each and total");
            return true;
        });
    }

    private static void CheckColonySilver()
    {
        WithFakeDeal(deal =>
        {
            ApplyLines(deal, "RegressionSteel", AffordableSteel);
            Check(AffordAfter(deal) == null, "spending exactly the colony's silver is allowed");
            Check((int)Funds(deal)["colonySilverAfter"] == 0 && (int)Funds(deal)["traderSilverAfter"] == TraderSilver + ColonySilver, "silver after moves to the trader");
            ApplyLines(deal, "RegressionSteel", UnaffordableSteel);
            string refusal = AffordAfter(deal);
            Check(refusal != null && refusal.Contains("colony cannot afford"), "one more is refused by our own check: " + refusal);
            ApplyLines(deal, "RegressionSteel", -SteelSale);
            Check(AffordAfter(deal) == null, "a sale needs no colony silver");
            Check((int)Funds(deal)["colonySilverAfter"] == ColonySilverAfterSale && (int)Funds(deal)["traderSilverAfter"] == TraderSilverAfterSale, "a sale moves silver to the colony");
            return true;
        });
    }

    private static void CheckTraderSilver()
    {
        WithFakeDeal(deal =>
        {
            SetPrices(deal.AllTradeables.Single(each => each.ThingDef.defName == "RegressionSteel"), SteelBuy, DearSteelSell);
            ApplyLines(deal, "RegressionSteel", -AffordableSteel);
            Check(AffordAfter(deal) == null, "a sale taking exactly the trader's silver is allowed");
            ApplyLines(deal, "RegressionSteel", -UnaffordableSteel);
            string refusal = AffordAfter(deal);
            Check(refusal != null && refusal.Contains("trader cannot afford"), "one more is refused by our own check: " + refusal);
            return true;
        });
    }

    private static void CheckCommitRefusals()
    {
        Func<string, object> commit = json => Invoke("RiMCP.Command.TradeService", "Commit", Request("/v1/trade", "POST", json), Route());
        ExpectCommandError(BadRequest400, () => commit("{\"lines\":[{\"thing\":\"Steel\",\"count\":1}]}"));
        ExpectCommandError(BadRequest400, () => commit("{\"traderId\":\"PassingShip_1\",\"lines\":[]}"));
        ExpectCommandError(BadRequest400, () => commit("{\"traderId\":\"PassingShip_1\",\"lines\":[{\"thing\":\"Steel\",\"count\":0}]}"));
        ExpectCommandError(Conflict, () => commit("{\"traderId\":\"PassingShip_1\",\"lines\":[{\"thing\":\"Steel\",\"count\":1}],\"requestId\":\"trade-1\"}"));
    }
}
