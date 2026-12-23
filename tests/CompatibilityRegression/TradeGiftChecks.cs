using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;

// preview_trade and commit_trade with gift true, against the hand-built trader in TradeChecks.cs:
// line arguments, the rows a gift lists, each line checked as the gift window would, and the
// session. Goodwill needs a faction, so it can only be checked live (docs/verification.md, Trading).
internal static partial class Program
{
    private static readonly int[] NotGiven = { 0, -1 };
    private static readonly int[] ColonyHeld = { ColonySilver, ColonySteel, ColonyJade };
    private static readonly bool[] GiftTaken = { true, true, false };
    private static readonly string[] GiftOrder = { "RegressionSilver", "RegressionSteel", "RegressionJade" };
    private static readonly string[] GiftRowKeys = { "id", "def", "label", "colonyCount", "valueEach", "willTake" };

    private const int ColonyJade = 3;
    private const int ColonyJadeIdNumber = 7;

    private static void RegisterTradeGiftChecks()
    {
        Test("TR7_gift_arguments", CheckGiftArguments);
        Test("TR7_gift_rows", CheckGiftRows);
        Test("TR8_gift_lines", CheckGiftLines);
        Test("TR8_gift_session", CheckGiftSession);
        Test("TR9_gift_refusals", CheckGiftRefusals);
    }

    private static string ValidateGift(Array lines)
    {
        return (string)Invoke("RiMCP.Command.TradeGifts", "Validate", lines);
    }

    // The fake deal as a gift, with colony jade that the trader does not take.
    private static void WithFakeGift(Action<TradeDeal> use)
    {
        WithFakeSession("WithGift", deal =>
        {
            Tradeable jade = deal.AllTradeables.Single(each => each.ThingDef.defName == "RegressionJade");
            jade.AddThing(TradeThing(jade.ThingDef, ColonyJade, ColonyJadeIdNumber), Transactor.Colony);
            use(deal);
            return true;
        });
    }

    private static List<Dictionary<string, object>> ApplyGift(TradeDeal deal, params object[] thingAndCount)
    {
        return (List<Dictionary<string, object>>)Invoke("RiMCP.Command.TradeGifts", "Apply", deal, Lines(thingAndCount));
    }

    private static void CheckGiftArguments()
    {
        Check(ValidateGift(Lines("RegressionSteel", 1)) == null, "one is the least that can be given");
        foreach (int count in NotGiven)
        {
            string refusal = ValidateGift(Lines("RegressionJade", 1, "RegressionSteel", count));
            Check(refusal != null && refusal.Contains("positive"), "a count of " + count + " is refused: " + refusal);
        }
        Check(ValidateGift(Lines("RegressionSteel", null)) != null, "a missing count is refused");
        Check(ValidateGift(Lines()) != null && ValidateGift(null) != null, "no lines is refused");
        Check(ValidateGift(Lines("RegressionSteel", 1, "RegressionSteel", 1)) != null, "a thing twice is refused");
    }

    private static void CheckGiftRows()
    {
        WithFakeGift(deal =>
        {
            var listed = ((IEnumerable<Tradeable>)Invoke("RiMCP.Command.TradeGifts", "Listed", deal)).ToList();
            Check(listed.Select(each => each.ThingDef.defName).SequenceEqual(GiftOrder), "silver first, then what is taken, then the rest");
            var rows = listed.Select(each => (Dictionary<string, object>)Invoke("RiMCP.Command.TradeGifts", "Row", each)).ToList();
            Check(rows.All(row => GiftRowKeys.All(row.ContainsKey) && row.Count == GiftRowKeys.Length), "a row has exactly its fields");
            Check(rows.Select(row => (int)row["colonyCount"]).SequenceEqual(ColonyHeld), "what the colony holds");
            Check(rows.Select(row => (double)row["valueEach"]).SequenceEqual(new double[] { SilverPrice, SteelSell, JadeSell }), "the value is the selling price");
            Check(rows.Select(row => (bool)row["willTake"]).SequenceEqual(GiftTaken), "silver is taken, and what the trader trades");
        });
    }

    private static void CheckGiftLines()
    {
        WithFakeGift(deal =>
        {
            ExpectCommandError(Conflict, () => ApplyGift(deal, "RegressionJade", 1));
            ExpectCommandError(Conflict, () => ApplyGift(deal, "RegressionSteel", ColonySteel + 1));
            ExpectCommandError(Conflict, () => ApplyGift(deal, "RegressionSilver", ColonySilver + 1));
            ExpectCommandError(NotFound, () => ApplyGift(deal, "RegressionGold", 1));
            List<Dictionary<string, object>> all = ApplyGift(deal, "RegressionSilver", ColonySilver, "RegressionSteel", ColonySteel);
            Check((int)all[0]["count"] == ColonySilver && (int)all[1]["count"] == ColonySteel, "all the colony has can be given, silver too");
            Check((double)all[1]["valueEach"] == SteelSell, "a line gives its value each");
            Tradeable steel = deal.AllTradeables.Single(each => each.ThingDef.defName == "RegressionSteel");
            Check(steel.CountToTransferToDestination == ColonySteel, "the goods go to the trader");
        });
    }

    private static void CheckGiftSession()
    {
        WithFakeGift(deal => Check(TradeSession.Active && TradeSession.giftMode, "the gift switch is on while the deal is used"));
        Check(!TradeSession.Active && TradeSession.deal == null, "the session closes after a gift");
        WithFakeDeal(deal => { Check(!TradeSession.giftMode, "a trade after a gift is not a gift"); return true; });
    }

    // A count that sells in a trade is refused in a gift, before the game is touched.
    private static void CheckGiftRefusals()
    {
        Func<int, object> give = count => Invoke("RiMCP.Command.TradeService", "Commit",
            Request("/v1/trade", "POST", "{\"traderId\":\"PassingShip_1\",\"gift\":true,\"lines\":[{\"thing\":\"Steel\",\"count\":" + count + "}]}"), Route());
        foreach (int count in NotGiven)
        {
            ExpectCommandError(BadRequest400, () => give(count));
        }
        ExpectCommandError(Conflict, () => give(1));
    }
}
