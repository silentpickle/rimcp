using System.Collections.Generic;
using System.Linq;
using RimWorld.Planet;
using Verse;

namespace RiMCP.Command
{
    // Caravans agents are packing, which are to travel and do nothing else on arrival.
    // Why: docs/DESIGN.md#caravan-orders
    internal static class PlainDepartures
    {
        private static readonly List<List<Pawn>> Packing = new List<List<Pawn>>();
        private static Game game;

        public static void Expect(IEnumerable<Pawn> pawns)
        {
            if (game != Current.Game)
            {
                Packing.Clear();
                game = Current.Game;
            }
            Packing.Add(pawns.ToList());
        }

        public static void Update()
        {
            if (Packing.Count == 0)
            {
                return;
            }
            if (game != Current.Game)
            {
                Packing.Clear();
                return;
            }
            Packing.RemoveAll(Settled);
        }

        // Whether nothing is left to do for this group: it has left, or it stopped packing.
        private static bool Settled(List<Pawn> pawns)
        {
            Caravan caravan = pawns.Select(CaravanUtility.GetCaravan).FirstOrDefault(each => each != null);
            if (caravan != null)
            {
                DropOrder(caravan);
                return true;
            }
            return !pawns.Any(CaravanFormingUtility.IsFormingCaravan);
        }

        private static void DropOrder(Caravan caravan)
        {
            if (caravan.pather.Moving && caravan.pather.ArrivalAction != null)
            {
                caravan.pather.StartPath(caravan.pather.Destination, null, true);
            }
        }
    }
}
