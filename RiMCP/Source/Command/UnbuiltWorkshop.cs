using System;
using System.Linq;
using RimWorld;
using Verse;

namespace RiMCP.Command
{
    // A workshop id that names a blueprint or frame: the bench is not built yet, so it takes no
    // bills. Says so, with how far construction has got, instead of "not found".
    internal static class UnbuiltWorkshop
    {
        private const float Percent = 100f;

        // Null when the id is no blueprint or frame on the map.
        public static string Describe(Map map, string id)
        {
            Thing thing = FindUnbuilt(map, id);
            if (thing == null)
            {
                return null;
            }
            ThingDef building = thing.def.entityDefToBuild as ThingDef;
            string label = building == null ? thing.LabelCap.ToString() : building.LabelCap.ToString();
            Frame frame = thing as Frame;
            return Message(label, id, frame == null ? (float?)null : frame.PercentComplete);
        }

        // percentComplete is null for a blueprint, whose construction has not started.
        internal static string Message(string label, string id, float? percentComplete)
        {
            string state = percentComplete.HasValue
                ? "is still a frame, " + Math.Round(percentComplete.Value * Percent) + "% built"
                : "is still a blueprint; construction has not started";
            return label + " (" + id + ") " + state + ". It takes bills once it is built; get_construction shows what it waits for.";
        }

        private static Thing FindUnbuilt(Map map, string id)
        {
            if (map == null || string.IsNullOrWhiteSpace(id))
            {
                return null;
            }
            return map.listerThings.ThingsInGroup(ThingRequestGroup.Blueprint)
                .Concat(map.listerThings.ThingsInGroup(ThingRequestGroup.BuildingFrame))
                .FirstOrDefault(thing => thing.ThingID == id || thing.GetUniqueLoadID() == id);
        }
    }
}
