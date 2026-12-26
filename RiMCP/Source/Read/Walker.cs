using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace RiMCP.Read
{
    // Out of where someone is: the map's edge, or its biggest room where no room in sight touches the edge, as
    // underground and in space.
    internal sealed class Exit
    {
        private readonly Map map;
        // Null for the edge.
        private readonly Room biggest;

        public Exit(Map map)
        {
            this.map = map;
            List<Room> seen = map.regionGrid.AllRooms.Where(room => !room.IsDoorway && !room.Fogged).ToList();
            biggest = InPlaceOfEdge(seen, room => room.TouchesMapEdge, room => room.CellCount);
        }

        // Null when one of the rooms touches the edge.
        internal static T InPlaceOfEdge<T>(List<T> rooms, Func<T, bool> touchesEdge, Func<T, int> cells) where T : class
        {
            return rooms.Any(touchesEdge) ? null : rooms.OrderByDescending(cells).FirstOrDefault();
        }

        public bool Reached(IntVec3 from, TraverseParms parms)
        {
            return biggest == null
                ? map.reachability.CanReachMapEdge(from, parms)
                : map.reachability.CanReach(from, biggest.FirstRegion.AnyCell, PathEndMode.OnCell, parms);
        }

        public bool Includes(Region region)
        {
            return biggest == null ? region.District.TouchesMapEdge : region.Room == biggest;
        }
    }

    // One colonist, and what they can get to as the doors, marks and areas stand.
    internal sealed class Walker
    {
        private static readonly TraverseParms ThroughDoors = TraverseParms.For(TraverseMode.PassDoors);

        private readonly Pawn pawn;
        private readonly Map map;
        // Follows areas and forbidden marks, now or once undrafted. Someone in a mental break doesn't.
        private readonly bool obeys;
        // What stands on the way to each region asked about so far.
        private readonly Dictionary<Region, Barrier> stops = new Dictionary<Region, Barrier>();
        private DoorRoute unlocked;

        // Others bring them food and carry them, so only a way that nobody could walk counts against them.
        public readonly bool Helped;

        public Walker(Pawn pawn)
        {
            this.pawn = pawn;
            map = pawn.Map;
            obeys = ForbidUtility.CaresAboutForbidden(pawn, cellTarget: false, bypassDraftedCheck: true);
            Helped = pawn.Downed || pawn.DevelopmentalStage.Baby() || FoodUtility.ShouldBeFedBySomeone(pawn);
        }

        // Open when there is nothing of the kind at all: that is another danger's to tell.
        public Blocked To(List<Place> places)
        {
            if (places.Count == 0 || places.Any(place => ByOrder(place) == Barrier.None && Walks(place)))
            {
                return default(Blocked);
            }
            IEnumerable<Place> nearestFirst = places.OrderBy(place => place.Thing.PositionHeld.DistanceToSquared(pawn.Position));
            Barrier why = Access.Least(nearestFirst, ByOrder, OnTheWay, out Place easiest);
            return new Blocked { Why = why, Thing = ToChange(why, easiest) };
        }

        public Blocked To(Exit exit)
        {
            Barrier why = Access.OnTheWay(
                exit.Reached(pawn.Position, Helped ? ThroughDoors : TraverseParms.For(pawn)),
                () => exit.Reached(pawn.Position, ThroughDoors),
                () => Unlocked.Nearest(exit.Includes) != null);
            return new Blocked { Why = why, Thing = why == Barrier.ForbiddenDoor ? DoorTo(Unlocked.Nearest(exit.Includes)) : null };
        }

        // The game's own IsForbidden(pawn) also says yes for what a ritual or a caravan holds, which is no barrier.
        private Barrier ByOrder(Place place)
        {
            return Helped ? Barrier.None : Access.ByOrder(place.Accepted(pawn),
                obeys && place.Thing.IsForbidden(pawn.Faction), !obeys || place.Thing.PositionHeld.InAllowedArea(pawn));
        }

        private bool Walks(Place place)
        {
            return Helped ? ThroughAnyDoor(place) : pawn.CanReach(place.Goal, place.End, Danger.Deadly);
        }

        private bool ThroughAnyDoor(Place place)
        {
            return map.reachability.CanReach(pawn.Position, place.Goal, place.End, ThroughDoors);
        }

        // Asked once for each region, because food lies in many stacks and few places.
        private Barrier OnTheWay(Place place)
        {
            Region region = place.Goal.Cell.GetRegion(map);
            if (region != null && stops.TryGetValue(region, out Barrier known))
            {
                return known;
            }
            Barrier why = Access.OnTheWay(Walks(place), () => ThroughAnyDoor(place), () => EndAt(place) != null);
            if (region != null)
            {
                stops[region] = why;
            }
            return why;
        }

        private Thing ToChange(Barrier why, Place easiest)
        {
            if (why >= Barrier.LockedDoor)
            {
                return null;
            }
            return why == Barrier.ForbiddenDoor ? DoorTo(EndAt(easiest)) : easiest.Thing;
        }

        // The map as they could walk it if no door were forbidden.
        private DoorRoute Unlocked
        {
            get { return unlocked = unlocked ?? new DoorRoute(pawn.Position.GetRegion(map), door => door.CanPhysicallyPass(pawn)); }
        }

        // Where they would stand to use the place, or null when a locked door is on every way.
        private Region EndAt(Place place)
        {
            var beside = new HashSet<Region>(GenAdj.AdjacentCellsAndInside.Select(offset => place.Goal.Cell + offset)
                .Where(cell => cell.InBounds(map)).Select(cell => cell.GetRegion(map)).Where(region => region != null));
            return Unlocked.Nearest(beside.Contains);
        }

        private Building_Door DoorTo(Region end)
        {
            Building_Door door = Unlocked.FirstShut(end, shut => shut.IsForbiddenToPass(pawn));
            return door != null && PlayerSight.Sees(map, door) ? door : null;
        }
    }
}
