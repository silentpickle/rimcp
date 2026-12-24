using System.Collections.Generic;
using System.Linq;
using RiMCP.Read;
using Verse;

namespace RiMCP.Command
{
    // One of the colony's people or animals in a hostile's arms at one frame of a run.
    internal sealed class KidnapSight
    {
        public string Id;
        public string Name;
        public string Carrier;
    }

    internal static class AdvanceKidnaps
    {
        public static void Capture(AdvanceObservation observation)
        {
            foreach (ThreatReadService.Kidnap kidnap in Find.Maps.SelectMany(ThreatReadService.Kidnaps))
            {
                var sight = new KidnapSight
                {
                    Id = ReadUtil.ThingId(kidnap.Carried),
                    Name = ReadUtil.PawnName(kidnap.Carried),
                    Carrier = ReadUtil.PawnName(kidnap.Carrier) + " (" + ReadUtil.ThingId(kidnap.Carrier) + ")"
                };
                observation.Kidnaps[sight.Id] = sight;
            }
        }

        public static void Detect(AdvanceObservation before, AdvanceObservation now, List<AdvanceEvent> events)
        {
            foreach (KidnapSight kidnap in now.Kidnaps.Values.Where(kidnap => !before.Kidnaps.ContainsKey(kidnap.Id)))
            {
                events.Add(new AdvanceEvent
                {
                    Kind = AdvanceWatchers.Kidnapping, Tick = now.Tick, PawnId = kidnap.Id, PawnName = kidnap.Name,
                    Detail = "carried off by " + kidnap.Carrier
                });
            }
        }
    }
}
