using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using RiMCP.Read;
using Verse;
using Verse.AI;

namespace RiMCP.Command
{
    // Who the colony can trade with: a ship in orbit over the map (through a comms console), a
    // trader pawn on the map, a settlement a colony caravan is visiting, or whoever the trade window on
    // screen is with, such as a caravan met on the road.
    internal sealed class TradePartner
    {
        public const string Orbital = "orbital";
        public const string TraderPawn = "pawn";
        public const string Settlement = "settlement";
        public const string MetCaravan = "caravan";

        public string Id;
        public string Kind;
        public ITrader Trader;
        public Map Map;
        public Pawn Pawn;
        public Caravan Caravan;
        // Asked about for a gift, not a trade: the game's rules for who takes one differ.
        public bool Gift;
        // The game's trade window is open with this trader.
        public bool InWindow;

        public string Delivery
        {
            get
            {
                if (Gift)
                {
                    return TradeGifts.Delivery;
                }
                switch (Kind)
                {
                    case Orbital: return "Bought goods arrive by drop pod at the trade drop spot by the orbital trade beacons; sold goods are taken from beside the beacons.";
                    case TraderPawn: return "Bought goods are placed where the trader carried them, beside the trader; sold goods go to the trader's caravan.";
                    default: return "Bought goods go into the caravan's inventory; sold goods leave it.";
                }
            }
        }

        public object Describe()
        {
            return Dto.Obj(
                Dto.Field("traderId", Id),
                Dto.Field("kind", Kind),
                Dto.Field("name", Trader.TraderName),
                Dto.Field("traderKind", Trader.TraderKind?.defName),
                Dto.Field("faction", Trader.Faction?.Name),
                Dto.Field("caravanId", Caravan?.ID),
                Dto.Field("windowOpen", InWindow ? (bool?)true : null),
                Dto.Field("blockedBy", TradePartners.Blocked(this)));
        }
    }

    internal static class TradePartners
    {
        // Every partner reachable now from the map (or, with no map, from colony caravans).
        public static IEnumerable<TradePartner> All(Map map)
        {
            return WithWindow(Ships(map).Concat(TraderPawns(map)).Concat(Settlements(CaravanVisitUtility.SettlementVisitedNow)));
        }

        // The open trade window's trader comes first, and only once.
        private static IEnumerable<TradePartner> WithWindow(IEnumerable<TradePartner> found)
        {
            TradePartner open = TradeWindow.Partner();
            return open == null ? found : new[] { open }.Concat(found.Where(partner => !ReferenceEquals(partner.Trader, open.Trader)));
        }

        // Every partner a gift could go to: those above, and hostile settlements a caravan waits at.
        public static IEnumerable<TradePartner> AllForGifts(Map map)
        {
            foreach (TradePartner partner in WithWindow(Ships(map).Concat(TraderPawns(map)).Concat(Settlements(TradeGifts.SettlementAt))))
            {
                partner.Gift = true;
                yield return partner;
            }
        }

        public static TradePartner Resolve(Map map, string traderId)
        {
            return Named(All(map), traderId);
        }

        public static TradePartner ResolveForGift(Map map, string traderId)
        {
            return Named(AllForGifts(map), traderId);
        }

        private static TradePartner Named(IEnumerable<TradePartner> partners, string traderId)
        {
            TradePartner found = partners.FirstOrDefault(partner => Matches(partner, traderId));
            if (found == null)
            {
                throw new CommandException(HttpStatus.NotFound, "No trader '" + traderId + "'. Call preview_trade without traderId to list the ships in orbit, trader pawns on the map, settlements a caravan is visiting, and the trader of an open trade window.");
            }
            return found;
        }

        private static bool Matches(TradePartner partner, string traderId)
        {
            if (string.Equals(partner.Id, traderId, StringComparison.Ordinal))
            {
                return true;
            }
            if (partner.Kind == TradePartner.TraderPawn)
            {
                return partner.Pawn.GetUniqueLoadID() == traderId;
            }
            return partner.Kind == TradePartner.Orbital && string.Equals(partner.Trader.TraderName, traderId, StringComparison.OrdinalIgnoreCase);
        }

        private static IEnumerable<TradePartner> Ships(Map map)
        {
            if (map == null)
            {
                return Enumerable.Empty<TradePartner>();
            }
            return map.passingShipManager.passingShips.OfType<TradeShip>().Select(ship =>
                new TradePartner { Id = ship.GetUniqueLoadID(), Kind = TradePartner.Orbital, Trader = ship, Map = map });
        }

        private static IEnumerable<TradePartner> TraderPawns(Map map)
        {
            if (map == null)
            {
                return Enumerable.Empty<TradePartner>();
            }
            return map.mapPawns.AllPawnsSpawned.Where(pawn => pawn.trader != null && pawn.Faction != Faction.OfPlayer && PawnReadService.FindPawn(map, pawn.ThingID) != null)
                .Select(pawn => new TradePartner { Id = pawn.ThingID, Kind = TradePartner.TraderPawn, Trader = pawn, Map = map, Pawn = pawn });
        }

        private static IEnumerable<TradePartner> Settlements(Func<Caravan, Settlement> settlementAt)
        {
            if (Find.World == null)
            {
                return Enumerable.Empty<TradePartner>();
            }
            return Find.WorldObjects.Caravans.Where(caravan => caravan.IsPlayerControlled)
                .Select(caravan => new { caravan, settlement = settlementAt(caravan) })
                .Where(pair => pair.settlement != null && pair.settlement.trader != null)
                .Select(pair => new TradePartner { Id = pair.settlement.GetUniqueLoadID(), Kind = TradePartner.Settlement, Trader = pair.settlement, Caravan = pair.caravan });
        }

        // Why the colony cannot trade with this partner now, or give it a gift, or null.
        public static string Blocked(TradePartner partner)
        {
            return TradeWindow.OtherBlocked(partner.Trader) ?? (partner.Gift ? TradeGifts.Blocked(partner) : TradeBlocked(partner));
        }

        public static string TradeBlocked(TradePartner partner)
        {
            if (!partner.Trader.CanTradeNow)
            {
                return partner.Trader.TraderName + " is not trading now.";
            }
            if (partner.Trader.TradeCurrency != TradeCurrency.Silver)
            {
                return partner.Trader.TraderName + " trades for royal favor, which agents cannot trade yet.";
            }
            if (partner.InWindow)
            {
                return partner.Gift ? null : TradeWindow.TradeBlocked();
            }
            switch (partner.Kind)
            {
                case TradePartner.Orbital: return OrbitalBlocked(partner.Map);
                case TradePartner.TraderPawn: return partner.Pawn.mindState.traderDismissed ? partner.Trader.TraderName + " was dismissed." : null;
                default: return SettlementBlocked(partner);
            }
        }

        private static string OrbitalBlocked(Map map)
        {
            if (!UsableConsoles(map).Any())
            {
                return "Trading with a ship needs a comms console with power.";
            }
            return Building_OrbitalTradeBeacon.AllPowered(map).Any() ? null : "Trading with a ship needs a powered orbital trade beacon.";
        }

        private static string SettlementBlocked(TradePartner partner)
        {
            FloatMenuAcceptanceReport report = CaravanArrivalAction_Trade.CanTradeWith(partner.Caravan, (Settlement)partner.Trader);
            return Refusal(report, "The caravan cannot trade with this settlement now.");
        }

        public static string Refusal(FloatMenuAcceptanceReport report, string unexplained)
        {
            return report.Accepted ? null : (report.FailReason ?? report.FailMessage ?? unexplained);
        }

        public static IEnumerable<Building_CommsConsole> UsableConsoles(Map map)
        {
            return map.listerBuildings.allBuildingsColonist.OfType<Building_CommsConsole>().Where(console => console.CanUseCommsNow);
        }

        // The pawns that could negotiate: free colonists on the map, or in the visiting caravan.
        public static IEnumerable<Pawn> Candidates(TradePartner partner)
        {
            if (partner.Caravan != null)
            {
                return partner.Caravan.PawnsListForReading.Where(pawn => pawn.IsFreeColonist);
            }
            return partner.Map.mapPawns.FreeColonistsSpawned;
        }

        // Why this pawn cannot negotiate with the partner, as the game's menus check, or null.
        public static string NegotiatorProblem(TradePartner partner, Pawn pawn)
        {
            if (pawn.Dead || pawn.Downed || pawn.InMentalState)
            {
                return ReadUtil.PawnName(pawn) + " is dead, downed or in a mental state.";
            }
            AcceptanceReport trade = TradeGifts.ToHostile(partner) ? pawn.CanTradeWith(null) : pawn.CanTradeWith(partner.Trader.Faction, partner.Trader.TraderKind);
            if (!trade.Accepted)
            {
                return ReadUtil.PawnName(pawn) + " cannot trade with them" + (string.IsNullOrEmpty(trade.Reason) ? "." : ": " + trade.Reason);
            }
            switch (partner.Kind)
            {
                case TradePartner.Orbital: return ConsoleProblem(partner.Map, pawn);
                case TradePartner.TraderPawn: return pawn.CanReach(partner.Pawn, PathEndMode.OnCell, Danger.Deadly) ? null : ReadUtil.PawnName(pawn) + " cannot reach the trader.";
                default: return null;
            }
        }

        private static string ConsoleProblem(Map map, Pawn pawn)
        {
            if (!pawn.health.capacities.CapableOf(PawnCapacityDefOf.Talking))
            {
                return ReadUtil.PawnName(pawn) + " cannot talk, so cannot use the comms console.";
            }
            bool reachable = UsableConsoles(map).Any(console => pawn.CanReach(console, PathEndMode.InteractionCell, Danger.Some));
            return reachable ? null : ReadUtil.PawnName(pawn) + " cannot reach a powered comms console.";
        }

        public static NegotiatorOption Option(Pawn pawn, string problem)
        {
            return new NegotiatorOption
            {
                Pawn = pawn,
                Id = pawn.ThingID,
                LoadId = pawn.GetUniqueLoadID(),
                Name = ReadUtil.PawnName(pawn),
                Problem = problem,
                PriceImprovement = pawn.GetStatValue(StatDefOf.TradePriceImprovement),
                Social = pawn.skills?.GetSkill(SkillDefOf.Social)?.Level
            };
        }

        public static NegotiatorOption Negotiator(TradePartner partner, string negotiatorId)
        {
            return partner.InWindow
                ? TradeWindow.Negotiator(negotiatorId)
                : NegotiatorChoice.Pick(Candidates(partner).Select(pawn => Option(pawn, NegotiatorProblem(partner, pawn))).ToList(), negotiatorId);
        }
    }

    internal sealed class NegotiatorOption
    {
        public Pawn Pawn;
        public string Id;
        public string LoadId;
        public string Name;
        public string Problem;
        public float PriceImprovement;
        public int? Social;
        public bool InWindow;

        public object Describe(bool requested)
        {
            return Dto.Obj(
                Dto.Field("pawnId", Id),
                Dto.Field("name", Name),
                Dto.Field("chosen", InWindow ? "tradeWindow" : requested ? "requested" : "best"),
                Dto.Field("tradePriceImprovement", Math.Round(PriceImprovement, NegotiatorChoice.PriceDigits)),
                Dto.Field("socialSkill", Social));
        }
    }

    // The negotiator: the one asked for, if it can negotiate, or the one with the best trade price
    // improvement among those who can, as the game picks a caravan's negotiator.
    internal static class NegotiatorChoice
    {
        public const int PriceDigits = 3;
        // Problems quoted when nobody can negotiate.
        public const int ProblemsShown = 3;

        public static NegotiatorOption Pick(IList<NegotiatorOption> options, string requestedId)
        {
            if (!string.IsNullOrWhiteSpace(requestedId))
            {
                return Requested(options, requestedId);
            }
            NegotiatorOption best = options.Where(option => option.Problem == null).OrderByDescending(option => option.PriceImprovement).FirstOrDefault();
            if (best == null)
            {
                string why = options.Count == 0 ? "There are no free colonists here." : string.Join(" ", options.Select(option => option.Problem).Take(ProblemsShown).ToArray());
                throw new CommandException(HttpStatus.Conflict, "No colonist can negotiate. " + why);
            }
            return best;
        }

        private static NegotiatorOption Requested(IList<NegotiatorOption> options, string requestedId)
        {
            NegotiatorOption chosen = options.FirstOrDefault(option => option.Id == requestedId || option.LoadId == requestedId);
            if (chosen == null)
            {
                throw new CommandException(HttpStatus.NotFound, "Negotiator '" + requestedId + "' is not a free colonist on this map or in the caravan.");
            }
            if (chosen.Problem != null)
            {
                throw new CommandException(HttpStatus.Conflict, chosen.Problem);
            }
            return chosen;
        }
    }
}
