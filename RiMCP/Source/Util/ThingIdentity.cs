#nullable enable
using Verse;

namespace RiMCP.Util
{
    internal static class ThingIdentity
    {
        // Agents name a thing by its ThingID or its save load ID; either matches.
        public static bool HasId(this Thing thing, string? id)
        {
            return thing.ThingID == id || thing.GetUniqueLoadID() == id;
        }
    }
}
