using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using RiMCP.Read;
using Verse;

namespace RiMCP.Command
{
    // Gifts: the trade window's gift switch, and its Offer gifts button at a hostile settlement.
    // Given goods leave the colony for goodwill, by the game's own arithmetic.
    // Why: docs/DESIGN.md#gifts
    internal static class TradeGifts
    {
        public const string Delivery = "Given goods leave as sold goods would: from beside the trade beacons, to the trader, or out of the caravan. Nothing comes back but goodwill.";
        public const int GoodwillFull = 100;

        // The settlement a waiting caravan can give to: one it is visiting, or a hostile one it
        // stands at, which the game does not count as a visit.
        public static Settlement SettlementAt(Caravan caravan)
        {
            Settlement visited = CaravanVisitUtility.SettlementVisitedNow(caravan);
            if (visited != null || !caravan.Spawned || caravan.pather.Moving)
            {
                return visited;
            }
            return Find.WorldObjects.SettlementBases.FirstOrDefault(settlement => settlement.Tile == caravan.Tile && Hostile(settlement.Faction));
        }

        // Whether this is a gift to a hostile settlement, which the game allows where a trade is not.
        public static bool ToHostile(TradePartner partner)
        {
            return partner.Gift && partner.Kind == TradePartner.Settlement && Hostile(partner.Trader.Faction);
        }

        private static bool Hostile(Faction faction)
        {
            return faction != null && faction.HostileTo(Faction.OfPlayer);
        }

        // Why this partner cannot take a gift now, or null.
        public static string Blocked(TradePartner partner)
        {
            Faction faction = partner.Trader.Faction;
            string refused = FactionRefusal(faction, partner.Trader.TraderName);
            if (refused != null)
            {
                return refused;
            }
            if (TradeFavor.PaidBy(partner.Trader))
            {
                return partner.Trader.TraderName + " takes tribute for royal favor, not gifts. Trade without gift.";
            }
            if (ToHostile(partner))
            {
                return TradePartners.Refusal(CaravanArrivalAction_OfferGifts.CanOfferGiftsTo(partner.Caravan, (Settlement)partner.Trader), "The settlement does not take gifts now.");
            }
            return TradePartners.TradeBlocked(partner);
        }

        // The game takes the goods even when goodwill cannot rise, so these are refused here.
        private static string FactionRefusal(Faction faction, string trader)
        {
            if (faction == null || faction.IsPlayer)
            {
                return trader + " belongs to no other faction, so a gift would earn no goodwill.";
            }
            if (faction.def.permanentEnemy)
            {
                return faction.Name + " is a permanent enemy and takes no gifts.";
            }
            if (faction.PlayerGoodwill >= GoodwillFull)
            {
                return "Goodwill with " + faction.Name + " is already " + GoodwillFull + ", so a gift would earn nothing.";
            }
            return faction.CanChangeGoodwillFor(Faction.OfPlayer, 1) ? null : "Goodwill with " + faction.Name + " cannot rise now, because of a quest or an attack on one of its settlements.";
        }

        // Why the lines cannot make a gift, or null. Checked before the game is touched.
        public static string Validate(TradeLine[] lines)
        {
            if (lines != null && lines.Any(line => line?.Count <= 0))
            {
                return "A gift only gives: each count must be positive.";
            }
            return TradeDeals.Validate(lines);
        }

        // What the gift window lists, with silver, which can be given: what the faction takes first.
        public static IEnumerable<Tradeable> Listed(TradeDeal deal)
        {
            return deal.AllTradeables.Where(tradeable => tradeable.IsCurrency).Concat(TradeDeals.Listed(deal));
        }

        public static Dictionary<string, object> Row(Tradeable tradeable)
        {
            return Dto.Obj(
                Dto.Field("id", ReadUtil.ThingId(tradeable.AnyThing)),
                Dto.Field("def", tradeable.ThingDef?.defName),
                Dto.Field("label", TradeDeals.PlainLabel(tradeable)),
                Dto.Field("colonyCount", tradeable.CountHeldBy(Transactor.Colony)),
                Dto.Field("valueEach", TradeDeals.Price(tradeable, TradeAction.PlayerSells)),
                Dto.Field("willTake", Takes(tradeable)));
        }

        private static bool Takes(Tradeable tradeable)
        {
            return tradeable.IsCurrency || tradeable.TraderWillTrade;
        }

        // Sets each line's count on its tradeable and answers what each line gives.
        public static List<Dictionary<string, object>> Apply(TradeDeal deal, TradeLine[] lines)
        {
            return lines.Select(line => ApplyLine(deal, line)).ToList();
        }

        private static Dictionary<string, object> ApplyLine(TradeDeal deal, TradeLine line)
        {
            Tradeable tradeable = TradeDeals.Find(deal, line.Thing.Trim());
            int count = line.Count.Value;
            string refusal = LineRefusal(tradeable, count);
            if (refusal != null)
            {
                throw new CommandException(HttpStatus.Conflict, refusal);
            }
            tradeable.AdjustTo(count);
            return Dto.Obj(
                Dto.Field("def", tradeable.ThingDef?.defName),
                Dto.Field("label", TradeDeals.PlainLabel(tradeable)),
                Dto.Field("count", count),
                Dto.Field("valueEach", TradeDeals.Price(tradeable, TradeAction.PlayerSells)));
        }

        public static string LineRefusal(Tradeable tradeable, int count)
        {
            if (!Takes(tradeable))
            {
                return TradeSession.trader.TraderName + " does not take " + TradeDeals.PlainLabel(tradeable) + ".";
            }
            int most = tradeable.GetMaximumToTransfer();
            return count > most ? "The colony can give " + most + " " + TradeDeals.PlainLabel(tradeable) + " here, fewer than " + count + "." : null;
        }

        // Gives the lines. A gift worth less than one goodwill is refused, since the game would
        // still take it.
        public static Dictionary<string, object> Execute(TradeDeal deal, TradeLine[] lines)
        {
            List<Dictionary<string, object>> given = Apply(deal, lines);
            Faction faction = TradeSession.trader.Faction;
            int change = FactionGiftUtility.GetGoodwillChange(deal.AllTradeables, faction);
            if (change <= 0)
            {
                throw new CommandException(HttpStatus.Conflict, "This gift is worth less than 1 goodwill, so the goods would be lost for nothing. Give more.");
            }
            int before = faction.PlayerGoodwill;
            deal.TryExecute(out bool _);
            return Dto.Obj(
                Dto.Field("given", given.ToArray()),
                Dto.Field("goodwillBefore", before),
                Dto.Field("standing", Standing(faction)));
        }

        // Where the faction stands now.
        public static Dictionary<string, object> Standing(Faction faction)
        {
            return Dto.Obj(
                Dto.Field("faction", faction.Name),
                Dto.Field("goodwill", faction.PlayerGoodwill),
                Dto.Field("relation", faction.PlayerRelationKind.ToString()));
        }
    }
}
