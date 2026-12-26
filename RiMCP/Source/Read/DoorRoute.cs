using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RiMCP.Read
{
    // Where someone could walk if some shut doors would let them through, region by region. The game's own search says
    // only whether there is a way, not which door is on it.
    internal sealed class DoorRoute
    {
        private readonly List<Region> nearestFirst = new List<Region>();
        private readonly Dictionary<Region, Region> cameFrom = new Dictionary<Region, Region>();

        public DoorRoute(Region start, Func<Building_Door, bool> opens)
        {
            Add(null, start);
            RegionTraverser.BreadthFirstTraverse(start, (from, to) => Enter(from, to, opens), region => false);
        }

        private bool Enter(Region from, Region to, Func<Building_Door, bool> opens)
        {
            if (to.door != null && !opens(to.door))
            {
                return false;
            }
            Add(from, to);
            return true;
        }

        private void Add(Region from, Region region)
        {
            nearestFirst.Add(region);
            cameFrom[region] = from;
        }

        // The nearest region that fits, or null.
        public Region Nearest(Func<Region, bool> fits)
        {
            return nearestFirst.FirstOrDefault(fits);
        }

        // The first shut door on the way to a region. A door they stand in is behind them.
        public Building_Door FirstShut(Region to, Func<Building_Door, bool> shut)
        {
            Building_Door first = null;
            for (Region region = to; cameFrom[region] != null; region = cameFrom[region])
            {
                first = region.door != null && shut(region.door) ? region.door : first;
            }
            return first;
        }
    }
}
