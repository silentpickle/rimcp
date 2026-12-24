using System.Linq;
using RimWorld;
using RiMCP.Util;
using Verse;

namespace RiMCP.Read
{
    // What the player can see on a map. A read that could name a creature, a lookup by id and the target of
    // an order or a camera move all ask here. Why: docs/DESIGN.md#what-the-screen-shows
    internal static class PlayerSight
    {
        // Standing in an explored cell, and not a creature that has made itself invisible.
        public static bool Sees(Map map, Thing thing)
        {
            return thing.Spawned && !thing.Position.Fogged(map) && !((thing as Pawn)?.IsHiddenFromPlayer() ?? false);
        }

        // Null for an id the player can't see now, as for one that was never there.
        public static Thing Find(Map map, string id)
        {
            return map.listerThings.AllThings.FirstOrDefault(thing => thing.HasId(id) && Sees(map, thing));
        }
    }
}
