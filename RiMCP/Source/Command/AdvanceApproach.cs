using System.Collections.Generic;
using System.Linq;
using RiMCP.Read;
using Verse;

namespace RiMCP.Command
{
    // A threat close to the base at one frame of a run.
    internal sealed class NearSight
    {
        public int Id;
        public string Party;
        public string Label;
        public int Distance;
    }

    // Notices threats already on the map that come close to the base, once for each party.
    // Why: docs/DESIGN.md#what-stops-a-run
    internal static class AdvanceApproach
    {
        public static void Capture(AdvanceObservation observation)
        {
            foreach (Map map in Find.Maps)
            {
                observation.Near.AddRange(ThreatApproach.Awake(map).Select(pawn => new NearSight
                {
                    Id = pawn.thingIDNumber,
                    Party = ThreatApproach.Key(pawn),
                    Label = pawn.RaceProps.Animal ? pawn.KindLabel : pawn.Faction?.Name ?? pawn.KindLabel,
                    Distance = BaseDistance.At(map, pawn.Position)
                }).Where(sight => sight.Distance <= FireStages.NearCells));
            }
        }

        public static void Detect(AdvanceObservation before, AdvanceObservation now, List<AdvanceEvent> events)
        {
            var parties = new HashSet<string>(before.Near.Select(sight => sight.Party));
            var pawns = new HashSet<int>(before.Near.Select(sight => sight.Id));
            foreach (IGrouping<string, NearSight> party in now.Near.GroupBy(sight => sight.Party).Where(party => !parties.Contains(party.Key) && !party.Any(sight => pawns.Contains(sight.Id))))
            {
                NearSight closest = party.OrderBy(sight => sight.Distance).First();
                events.Add(new AdvanceEvent
                {
                    Kind = AdvanceWatchers.HostilesNear,
                    Tick = now.Tick,
                    Detail = closest.Label + " now " + closest.Distance + " cells from the base",
                    Count = party.Count()
                });
            }
        }
    }
}
