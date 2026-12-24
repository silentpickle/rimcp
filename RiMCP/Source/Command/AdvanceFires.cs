using System.Collections.Generic;
using System.Linq;
using RiMCP.Read;
using Verse;

namespace RiMCP.Command
{
    // One visible fire at one frame of a run.
    internal sealed class FireSight
    {
        public int Id;
        public int Map;
        public IntVec3 Cell;
        public bool Home;
    }

    // Groups fires into blazes, so a run stops once for each and not for each burning cell.
    // Why: docs/DESIGN.md#what-stops-a-run
    internal static class AdvanceFires
    {
        // Cells between two fires of one blaze: just over the furthest a spark lands.
        private const int Reach = 4;

        public static void Capture(AdvanceObservation observation)
        {
            foreach (Map map in Find.Maps)
            {
                var home = new HashSet<Thing>(ThreatReadService.HomeFires(map));
                if (home.Count == 0)
                {
                    continue;
                }
                observation.Fires.AddRange(ThreatReadService.Fires(map).Select(fire => new FireSight
                {
                    Id = fire.thingIDNumber,
                    Map = map.uniqueID,
                    Cell = fire.Position,
                    Home = home.Contains(fire)
                }));
            }
        }

        public static void Detect(AdvanceObservation before, AdvanceObservation now, List<AdvanceEvent> events)
        {
            foreach (List<FireSight> blaze in NewBlazes(before.Fires, now.Fires))
            {
                FireSight first = blaze.First(fire => fire.Home);
                string size = blaze.Count == 1 ? "" : " (" + blaze.Count + " burning cells)";
                events.Add(new AdvanceEvent
                {
                    Kind = AdvanceWatchers.HomeFire,
                    Tick = now.Tick,
                    Detail = "fire in the home area at " + first.Cell.x + "," + first.Cell.z + " on map " + first.Map + size
                });
            }
        }

        // Blazes that reach the home area now and did not before. One that shares a fire with an
        // earlier blaze, or burns within reach of it, is that blaze still spreading.
        internal static List<List<FireSight>> NewBlazes(List<FireSight> before, List<FireSight> now)
        {
            var known = new HashSet<int>(before.Where(fire => fire.Home).Select(fire => fire.Id));
            if (now.All(fire => !fire.Home || known.Contains(fire.Id)))
            {
                return new List<List<FireSight>>();
            }
            List<FireSight> earlier = HomeBlazes(before).SelectMany(blaze => blaze).ToList();
            return HomeBlazes(now).Where(blaze => !blaze.Any(fire => earlier.Any(old => Joins(old, fire)))).ToList();
        }

        private static IEnumerable<List<FireSight>> HomeBlazes(List<FireSight> fires)
        {
            return fires.GroupBy(fire => fire.Map)
                .SelectMany(map => SurveyGeometry.Cluster(map, fire => fire.Cell, Reach))
                .Where(blaze => blaze.Any(fire => fire.Home));
        }

        private static bool Joins(FireSight old, FireSight fire)
        {
            return old.Map == fire.Map && (old.Id == fire.Id || old.Cell.DistanceToSquared(fire.Cell) <= Reach * Reach);
        }
    }
}
