using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RiMCP.Read
{
    // Whom the quests under way name, and in which part. Taken once per call, so everything one reply says of a quest's
    // people agrees, and the quests aren't gone through again for each pawn.
    internal sealed class QuestPeople
    {
        // The parts that say who someone is to a quest.
        private static readonly Func<QuestPart, IEnumerable<Pawn>>[] Lists =
        {
            part => (part as QuestPart_ExtraFaction)?.affectedPawns,
            part => (part as QuestPart_ShuttleDelay)?.lodgers,
            part => (part as QuestPart_Leave)?.pawns,
            part => (part as QuestPart_MakeLord)?.pawns,
            part => (part as QuestPart_MoodBelow)?.pawns,
            part => (part as QuestPart_LendColonistsToFaction)?.LentColonistsListForReading.OfType<Pawn>(),
        };

        private readonly ILookup<Pawn, QuestPart> parts;
        private readonly TransportShip[] ships;

        private QuestPeople(IEnumerable<QuestPart> parts, IEnumerable<TransportShip> ships)
        {
            this.parts = parts.SelectMany(part => Named(part).Select(pawn => new KeyValuePair<Pawn, QuestPart>(pawn, part)))
                .ToLookup(pair => pair.Key, pair => pair.Value);
            this.ships = ships.Where(ship => (IsWaiting(ship) || IsLanding(ship)) && ship.ShuttleComp != null).ToArray();
        }

        public static QuestPeople Now()
        {
            QuestManager quests = Current.Game?.questManager;
            return new QuestPeople(
                quests == null ? Enumerable.Empty<QuestPart>() : Parts(quests),
                Current.Game?.transportShipManager?.AllTransportShips ?? Enumerable.Empty<TransportShip>());
        }

        // The game counts refugees as someone else's until they are off the map, though their quest is over by then.
        private static IEnumerable<QuestPart> Parts(QuestManager quests)
        {
            return quests.QuestsListForReading.Where(quest => quest.State == QuestState.Ongoing).SelectMany(quest => quest.PartsListForReading)
                .Concat(quests.ExtraFactionQuestParts.Where(part => part.quest.Historical && part.quest.root != null && part.quest.root == QuestScriptDefOf.Hospitality_Refugee));
        }

        private static IEnumerable<Pawn> Named(QuestPart part)
        {
            return Lists.Select(list => list(part)).FirstOrDefault(pawns => pawns != null)?.Where(pawn => pawn != null) ?? Enumerable.Empty<Pawn>();
        }

        // The parts that name this pawn; none for almost everyone.
        public QuestPart[] Naming(Pawn pawn)
        {
            return parts[pawn].ToArray();
        }

        // Whether a quest that names this pawn can still fail. A refugee walking out is named by one that is over.
        public bool UnderWay(Pawn pawn)
        {
            return parts[pawn].Any(part => part.quest.State == QuestState.Ongoing);
        }

        // The ship that has come for this pawn: landed and waiting for a set time, or on its way down.
        public TransportShip ShipFor(Pawn pawn)
        {
            return ships.FirstOrDefault(ship => ship.ShuttleComp.requiredPawns.Contains(pawn));
        }

        public static bool IsWaiting(TransportShip ship)
        {
            return ship.ShipExistsAndIsSpawned && ship.curJob is ShipJob_WaitTime;
        }

        public static bool IsLanding(TransportShip ship)
        {
            return ship.shipThing != null && ship.curJob is ShipJob_Arrive;
        }

        public QuestPart_LendColonistsToFaction LoanOf(Pawn pawn)
        {
            return parts[pawn].OfType<QuestPart_LendColonistsToFaction>().FirstOrDefault(OnLoan);
        }

        // Colonists lent to a faction who have not come back yet.
        public IEnumerable<Pawn> Lent()
        {
            return parts.Where(named => named.OfType<QuestPart_LendColonistsToFaction>().Any(OnLoan)).Select(named => named.Key);
        }

        private static bool OnLoan(QuestPart_LendColonistsToFaction loan)
        {
            return loan.State == QuestPartState.Enabled;
        }
    }
}
