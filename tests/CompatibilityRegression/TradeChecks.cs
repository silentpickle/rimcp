using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RimWorld.Planet;
using Verse;

// preview_trade and commit_trade against a hand-built trader: the rows and silver the game's
// trade deal gives, the session always closed, the negotiator choice, and the refusals made
// before the game's own TryExecute. Finding a real ship, console, beacon or trader pawn, and the
// delivery of goods, can only be checked live (docs/verification.md, Trading).
internal static partial class Program
{
    private const int NotFound = 404;
    private const int Conflict = 409;
    private const int ColonySilver = 100;
    private const int TraderSilver = 500;
    private const int TraderSteel = 40;
    private const int ColonySteel = 30;
    private const int TraderJade = 5;
    private const float SteelBuy = 4f;
    private const float SteelSell = 2f;
    private const float JadeBuy = 10f;
    private const float JadeSell = 6f;
    private const float SilverPrice = 1f;
    private const int SilverIdNumber = 1;
    private const int ColonySilverIdNumber = 2;
    private const int SteelIdNumber = 3;
    private const int ColonySteelIdNumber = 4;
    private const int JadeIdNumber = 5;
    private const int GiftRowIdNumber = 6;
    private const int MaxTradeLines = 50;
    private const int TradeStackLimit = 75000;
    private const float BestImprovement = 0.2f;
    private const float WorseImprovement = 0.1f;

    private static void RegisterTradePreviewChecks()
    {
        Test("TR1_tradeable_rows", CheckTradeRows);
        Test("TR1_session_closed", CheckTradeSessionClosed);
        Test("TR2_negotiator_choice", CheckNegotiatorChoice);
        Test("TR2_unknown_trader", CheckUnknownTrader);
    }

    private static Type CommandType(string name)
    {
        return mod.GetType("RiMCP.Command." + name, true);
    }

    // A deal over a fake trader holding silver, steel and jade, with colony silver and steel.
    private static T WithFakeDeal<T>(Func<TradeDeal, T> use)
    {
        return WithFakeSession("With", use);
    }

    // The same goods in the session that this TradeDeals method opens: With or WithGift.
    private static T WithFakeSession<T>(string opener, Func<TradeDeal, T> use)
    {
        FieldInfo silverField = typeof(ThingDefOf).GetField("Silver");
        object oldSilver = silverField.GetValue(null);
        ThingDef silver = TradeDef("RegressionSilver", "silver");
        ThingDef steel = TradeDef("RegressionSteel", "steel");
        ThingDef jade = TradeDef("RegressionJade", "jade");
        silverField.SetValue(null, silver);
        FieldInfo labelField = CommandType("TradeDeals").GetField("LabelOf", Static);
        object oldLabel = labelField.GetValue(null);
        labelField.SetValue(null, (Func<Tradeable, string>)(each => each.ThingDef.label));
        var trader = new RegressionTrader(new RegressionStock(silver, steel));
        trader.Stock.Add(TradeThing(silver, TraderSilver, SilverIdNumber));
        trader.Stock.Add(TradeThing(steel, TraderSteel, SteelIdNumber));
        trader.Stock.Add(TradeThing(jade, TraderJade, JadeIdNumber));
        try
        {
            return OpenDeal<T>(opener, trader, deal =>
            {
                Tradeable silverRow = RowFor(deal, silver);
                silverRow.AddThing(TradeThing(silver, ColonySilver, ColonySilverIdNumber), Transactor.Colony);
                RowFor(deal, steel).AddThing(TradeThing(steel, ColonySteel, ColonySteelIdNumber), Transactor.Colony);
                SetPrices(silverRow, SilverPrice, SilverPrice);
                SetPrices(RowFor(deal, steel), SteelBuy, SteelSell);
                SetPrices(RowFor(deal, jade), JadeBuy, JadeSell);
                return use(deal);
            });
        }
        finally
        {
            silverField.SetValue(null, oldSilver);
            labelField.SetValue(null, oldLabel);
        }
    }

    private static T OpenDeal<T>(string opener, ITrader trader, Func<TradeDeal, T> use)
    {
        MethodInfo with = CommandType("TradeDeals").GetMethod(opener, Static).MakeGenericMethod(typeof(T));
        try { return (T)with.Invoke(null, new object[] { trader, null, use }); }
        catch (TargetInvocationException e) { throw e.InnerException ?? e; }
    }

    // A gift deal leaves out the trader's own goods, so its rows are added here.
    private static Tradeable RowFor(TradeDeal deal, ThingDef def)
    {
        Tradeable row = deal.AllTradeables.SingleOrDefault(each => each.ThingDef == def);
        if (row == null)
        {
            row = new Tradeable();
            row.AddThing(TradeThing(def, 0, GiftRowIdNumber), Transactor.Colony);
            deal.AllTradeables.Add(row);
        }
        return row;
    }

    private static ThingDef TradeDef(string defName, string label)
    {
        // Without the constructor, which loads Unity content.
        ThingDef def = (ThingDef)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(ThingDef));
        def.defName = defName;
        def.label = label;
        def.category = ThingCategory.Item;
        def.stackLimit = TradeStackLimit;
        def.virtualDefs = new List<ThingDef>();
        return def;
    }

    private static Thing TradeThing(ThingDef def, int count, int idNumber)
    {
        return new Thing { def = def, stackCount = count, thingIDNumber = idNumber };
    }

    private static void SetPrices(Tradeable tradeable, float buy, float sell)
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(Tradeable).GetField("pricePlayerBuy", Private).SetValue(tradeable, buy);
        typeof(Tradeable).GetField("pricePlayerSell", Private).SetValue(tradeable, sell);
    }

    private static Dictionary<string, object> Row(Tradeable tradeable)
    {
        return (Dictionary<string, object>)CommandType("TradeDeals").GetMethod("Row", Static).Invoke(null, new object[] { tradeable });
    }

    private static Dictionary<string, object> Funds(TradeDeal deal)
    {
        return (Dictionary<string, object>)CommandType("TradeDeals").GetMethod("Funds", Static).Invoke(null, new object[] { deal });
    }

    private static void CheckTradeRows()
    {
        WithFakeDeal(deal =>
        {
            var listed = ((IEnumerable<Tradeable>)CommandType("TradeDeals").GetMethod("Listed", Static).Invoke(null, new object[] { deal })).ToList();
            Check(listed.Count == 2 && listed.All(each => !each.IsCurrency), "silver is not listed; steel and jade are");
            Check(listed[0].ThingDef.defName == "RegressionSteel", "what the trader will trade comes first");
            Dictionary<string, object> steel = Row(listed[0]);
            string[] keys = { "id", "def", "label", "colonyCount", "traderCount", "buyPrice", "sellPrice", "willTrade" };
            Check(keys.All(steel.ContainsKey) && steel.Count == keys.Length, "a row has exactly its fields: " + string.Join(",", steel.Keys.ToArray()));
            Check((int)steel["colonyCount"] == ColonySteel && (int)steel["traderCount"] == TraderSteel, "counts on each side");
            Check((double)steel["buyPrice"] == SteelBuy && (double)steel["sellPrice"] == SteelSell, "prices each, from the deal");
            Check((bool)steel["willTrade"] && !(bool)Row(listed[1])["willTrade"], "the trader's stock decides what it trades");
            Dictionary<string, object> funds = Funds(deal);
            Check((int)funds["colonySilver"] == ColonySilver && (int)funds["traderSilver"] == TraderSilver, "silver on each side");
            Check((int)funds["colonySilverAfter"] == ColonySilver, "no lines, no change");
            return true;
        });
    }

    private static void CheckTradeSessionClosed()
    {
        WithFakeDeal(deal => { Check(TradeSession.Active, "the session is open while the deal is used"); return true; });
        Check(!TradeSession.Active && TradeSession.deal == null, "the session closes after a deal");
        bool thrown = false;
        try
        {
            WithFakeDeal<bool>(deal => { throw new InvalidOperationException("planted"); });
        }
        catch (InvalidOperationException)
        {
            thrown = true;
        }
        Check(thrown && !TradeSession.Active, "the failure reaches the caller and the session closes");
        TradeSession.trader = new RegressionTrader(new RegressionStock());
        try
        {
            ExpectCommandError(Conflict, () => WithFakeDeal(deal => true));
            Check(TradeSession.Active, "a session the player opened is left alone");
        }
        finally
        {
            TradeSession.Close();
        }
    }

    private static object NegotiatorOption(string id, string problem, float improvement)
    {
        object option = Activator.CreateInstance(CommandType("NegotiatorOption"));
        option.GetType().GetField("Id").SetValue(option, id);
        option.GetType().GetField("LoadId").SetValue(option, "Thing_" + id);
        option.GetType().GetField("Name").SetValue(option, id);
        option.GetType().GetField("Problem").SetValue(option, problem);
        option.GetType().GetField("PriceImprovement").SetValue(option, improvement);
        return option;
    }

    private static void CheckNegotiatorChoice()
    {
        Type optionType = CommandType("NegotiatorOption");
        Func<object[], string, object> pick = (options, id) =>
        {
            IList list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(optionType));
            foreach (object option in options) list.Add(option);
            return Invoke("RiMCP.Command.NegotiatorChoice", "Pick", list, id);
        };
        object able = NegotiatorOption("Able", null, WorseImprovement);
        object best = NegotiatorOption("Best", null, BestImprovement);
        object mute = NegotiatorOption("Mute", "Mute cannot talk.", BestImprovement + BestImprovement);
        Check(pick(new[] { able, mute, best }, null) == best, "the best able negotiator by trade price improvement");
        Check(pick(new[] { able, best }, "Able") == able, "the requested negotiator when able");
        Check(pick(new[] { able, best }, "Thing_Able") == able, "a load id names the negotiator too");
        ExpectCommandError(NotFound, () => pick(new[] { able }, "Nobody"));
        ExpectCommandError(Conflict, () => pick(new[] { mute }, "Mute"));
        ExpectCommandError(Conflict, () => pick(new[] { mute }, null));
        ExpectCommandError(Conflict, () => pick(new object[0], null));
    }

    private static void CheckUnknownTrader()
    {
        ExpectCommandError(NotFound, () => Invoke("RiMCP.Command.TradePartners", "Resolve", null, "PassingShip_9"));
        ExpectCommandError(NotFound, () => Invoke("RiMCP.Command.TradePartners", "ResolveForGift", null, "PassingShip_9"));
        ExpectCommandError(Conflict, () => Invoke("RiMCP.Command.TradeService", "Preview", Request("/v1/trade?traderId=PassingShip_9"), Route()));
    }
}

// A trader that is an interface over hand-made stock, for checks without a game.
internal sealed class RegressionTrader : ITrader
{
    public readonly List<Thing> Stock = new List<Thing>();
    private readonly TraderKindDef kind;

    public RegressionTrader(StockGenerator stock)
    {
        kind = new TraderKindDef { defName = "RegressionTraderKind", stockGenerators = new List<StockGenerator> { stock } };
    }

    public TraderKindDef TraderKind => kind;
    public IEnumerable<Thing> Goods => Stock;
    public int RandomPriceFactorSeed => 1;
    public string TraderName => "Regression trader";
    public bool CanTradeNow => true;
    public float TradePriceImprovementOffsetForPlayer => 0f;
    public Faction Faction => null;
    public TradeCurrency TradeCurrency => TradeCurrency.Silver;
    public IEnumerable<Thing> ColonyThingsWillingToBuy(Pawn playerNegotiator) => Enumerable.Empty<Thing>();
    public void GiveSoldThingToTrader(Thing toGive, int countToGive, Pawn playerNegotiator) { }
    public void GiveSoldThingToPlayer(Thing toGive, int countToGive, Pawn playerNegotiator) { }
}

// Stock that trades exactly the defs it was given.
internal sealed class RegressionStock : StockGenerator
{
    private readonly HashSet<ThingDef> defs;

    public RegressionStock(params ThingDef[] defs)
    {
        this.defs = new HashSet<ThingDef>(defs);
    }

    public override IEnumerable<Thing> GenerateThings(PlanetTile forTile, Faction faction = null)
    {
        yield break;
    }

    public override bool HandlesThingDef(ThingDef thingDef)
    {
        return defs.Contains(thingDef);
    }
}
