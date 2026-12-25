using System;
using System.Collections.Generic;
using System.Linq;
using RiMCP.Read;
using Verse;

namespace RiMCP.Command
{
    // One visible fire near the base, or closer, at one frame of a run.
    internal sealed class FireSight
    {
        public int Id;
        public int Map;
        public IntVec3 Cell;
        public bool Near;
        public bool Home;
        public bool Inside;
    }

    // Groups fires into blazes, so a run stops once for each and not for each burning cell. One blaze
    // can stop it three times: when it comes near, in the home area, and inside the base.
    // Why: docs/DESIGN.md#what-stops-a-run
    internal static class AdvanceFires
    {
        // Cells between two fires of one blaze: just over the furthest a spark lands.
        private const int Reach = 4;

        public static void Capture(AdvanceObservation observation)
        {
            foreach (Map map in Find.Maps)
            {
                observation.Fires.AddRange(ThreatReadService.Fires(map).Select(fire => Sight(map, fire)).Where(fire => fire.Near));
            }
        }

        private static FireSight Sight(Map map, Thing fire)
        {
            FireStage stage = FireStages.Of(map, fire.Position);
            return new FireSight
            {
                Id = fire.thingIDNumber,
                Map = map.uniqueID,
                Cell = fire.Position,
                Near = stage != FireStage.Far,
                Home = ThreatReadService.InHomeArea(map, fire.Position),
                Inside = stage == FireStage.Inside
            };
        }

        public static void DetectInside(AdvanceObservation before, AdvanceObservation now, List<AdvanceEvent> events)
        {
            Detect(before, now, events, AdvanceWatchers.FireInside, "fire inside the base", fire => fire.Inside);
        }

        public static void DetectHome(AdvanceObservation before, AdvanceObservation now, List<AdvanceEvent> events)
        {
            Detect(before, now, events, AdvanceWatchers.HomeFire, "fire in the home area", fire => fire.Home);
        }

        public static void DetectNear(AdvanceObservation before, AdvanceObservation now, List<AdvanceEvent> events)
        {
            Detect(before, now, events, AdvanceWatchers.FireNear, "wildfire close to the base", fire => fire.Near);
        }

        private static void Detect(AdvanceObservation before, AdvanceObservation now, List<AdvanceEvent> events, string kind, string label, Func<FireSight, bool> there)
        {
            foreach (List<FireSight> blaze in NewBlazes(before.Fires, now.Fires, there))
            {
                FireSight first = blaze.First(there);
                string size = blaze.Count == 1 ? "" : " (" + blaze.Count + " burning cells)";
                events.Add(new AdvanceEvent
                {
                    Kind = kind,
                    Tick = now.Tick,
                    Detail = label + " at " + first.Cell.x + "," + first.Cell.z + " on map " + first.Map + size
                });
            }
        }

        // Blazes that are there now and were not before. One that shares a fire with an earlier blaze, or
        // burns within reach of it, is that blaze still spreading.
        internal static List<List<FireSight>> NewBlazes(List<FireSight> before, List<FireSight> now, Func<FireSight, bool> there)
        {
            var known = new HashSet<int>(before.Where(there).Select(fire => fire.Id));
            if (now.All(fire => !there(fire) || known.Contains(fire.Id)))
            {
                return new List<List<FireSight>>();
            }
            List<FireSight> earlier = Blazes(before, there).SelectMany(blaze => blaze).ToList();
            return Blazes(now, there).Where(blaze => !blaze.Any(fire => earlier.Any(old => Joins(old, fire)))).ToList();
        }

        private static IEnumerable<List<FireSight>> Blazes(List<FireSight> fires, Func<FireSight, bool> there)
        {
            return fires.GroupBy(fire => fire.Map)
                .SelectMany(map => SurveyGeometry.Cluster(map, fire => fire.Cell, Reach))
                .Where(blaze => blaze.Any(there));
        }

        private static bool Joins(FireSight old, FireSight fire)
        {
            return old.Map == fire.Map && (old.Id == fire.Id || old.Cell.DistanceToSquared(fire.Cell) <= Reach * Reach);
        }
    }
}
