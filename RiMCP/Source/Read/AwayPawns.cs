using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using RiMCP.Util;
using Verse;

namespace RiMCP.Read
{
    // People and animals the player still knows of while no map has them standing on it: a caravan's, one in
    // another pawn's arms, and a colonist lent to a faction. Someone sealed in a casket is not here; the player can't tell
    // who that is either.
    internal static class AwayPawns
    {
        public static Pawn Find(Map map, string id, QuestPeople quests)
        {
            return InCaravans().Concat(Carried(map)).Concat(quests.Lent()).FirstOrDefault(pawn => pawn.HasId(id));
        }

        private static IEnumerable<Pawn> InCaravans()
        {
            return Verse.Find.WorldObjects == null
                ? Enumerable.Empty<Pawn>()
                : Verse.Find.WorldObjects.Caravans.Where(caravan => caravan.IsPlayerControlled).SelectMany(caravan => caravan.PawnsListForReading);
        }

        private static IEnumerable<Pawn> Carried(Map map)
        {
            return map.mapPawns.AllPawnsSpawned.Where(carrier => PawnReadService.Visible(map, carrier) && carrier.carryTracker != null)
                .Select(carrier => carrier.carryTracker.CarriedThing).OfType<Pawn>();
        }

        // The role list_pawns would give it back on a map, whose own lists only hold those standing on it.
        public static string Role(Pawn pawn)
        {
            if (pawn.HostileTo(Faction.OfPlayer))
            {
                return "hostile";
            }
            if (pawn.IsSlaveOfColony)
            {
                return "slave";
            }
            if (pawn.IsPrisonerOfColony)
            {
                return "prisoner";
            }
            bool ours = pawn.Faction == Faction.OfPlayer;
            if (pawn.RaceProps.Animal)
            {
                return ours ? "colonyAnimal" : "wildAnimal";
            }
            return !pawn.RaceProps.Humanlike ? "other" : ours ? "colonist" : "guest";
        }

        // As the quest's text and the Social tab of anyone related to them say it.
        public static Dictionary<string, object> OnLoan(QuestPart_LendColonistsToFaction loan)
        {
            return Dto.Obj(
                Dto.Field("lentTo", loan.lendColonistsToFaction?.Name),
                Dto.Field("quest", QuestFacts.Row(loan.quest)),
                Dto.Field("returnsInTicks", QuestFacts.Left(loan.ReturnPawnsInDurationTicks)));
        }

        public static Dictionary<string, object> Where(Pawn pawn)
        {
            Caravan caravan = pawn.GetCaravan();
            if (caravan != null)
            {
                return Dto.Obj(
                    Dto.Field("caravanId", caravan.ID),
                    Dto.Field("label", caravan.LabelCap.StripTags()),
                    Dto.Field("tile", ReadUtil.TileId(caravan.Tile)));
            }
            Thing holder = pawn.SpawnedParentOrMe;
            return Dto.Obj(
                Dto.Field("carriedBy", ReadUtil.ThingId(holder)),
                Dto.Field("label", holder == null ? null : holder.LabelShortCap.StripTags()));
        }
    }
}
