using System;
using System.Collections.Generic;
using System.Linq;
using Verse;

namespace RiMCP.Read
{
    // What keeps a colonist from something they need, the smallest change that would open it first.
    // Why: docs/DESIGN.md#cut-off
    internal enum Barrier { None, OutsideAllowedArea, Forbidden, ForbiddenDoor, FoodPolicy, LockedDoor, Unreachable }

    internal struct Blocked
    {
        public Barrier Why;
        // The nearest food, bed or door that an order would open, if one would.
        public Thing Thing;

        // No order opens it: the way there has to be made.
        public bool Shut
        {
            get { return Why >= Barrier.LockedDoor; }
        }

        public string Word
        {
            get { return Why == Barrier.None ? null : char.ToLowerInvariant(Why.ToString()[0]) + Why.ToString().Substring(1); }
        }
    }

    // One colonist's way to food, a bed and out of where they are, and how bad it is that one is closed.
    internal sealed class Access
    {
        private const int WholePercent = 100;

        private sealed class Way
        {
            public string Name;
            public string Words;
            public Func<Access, Blocked> Of;
        }

        private static readonly Way[] Ways =
        {
            new Way { Name = "food", Words = "food", Of = access => access.Food },
            new Way { Name = "bed", Words = "a bed", Of = access => access.Bed },
            new Way { Name = "wayOut", Words = "the way out", Of = access => access.WayOut }
        };

        public Pawn Pawn;
        public Blocked Food;
        public Blocked Bed;
        public Blocked WayOut;
        // How full they are, or null for someone who doesn't eat.
        public float? FoodLevel;
        public bool Hungry;
        // Has food to go to, or needs none.
        public bool Fed;
        // Someone else on the map is not shut in.
        public bool OthersOut;

        public DangerLevel Level
        {
            get { return new[] { FoodDanger(Food, Hungry), BedDanger(Bed), WayOutDanger(WayOut, OthersOut, Fed) }.Max(); }
        }

        // Hunger is the clock: until then there is time to give the order.
        internal static DangerLevel FoodDanger(Blocked food, bool hungry)
        {
            if (food.Why == Barrier.None)
            {
                return DangerLevel.None;
            }
            return food.Shut || hungry ? DangerLevel.Major : DangerLevel.Minor;
        }

        // Without a bed people sleep on the ground.
        internal static DangerLevel BedDanger(Blocked bed)
        {
            return bed.Why == Barrier.None ? DangerLevel.None : DangerLevel.Minor;
        }

        // Everyone shut in together with food is a base sealed on purpose.
        internal static DangerLevel WayOutDanger(Blocked wayOut, bool othersOut, bool fed)
        {
            if (wayOut.Why == Barrier.None)
            {
                return DangerLevel.None;
            }
            return wayOut.Shut && (othersOut || !fed) ? DangerLevel.Major : DangerLevel.Minor;
        }

        // What an order set to keep someone from a place, the hardest to give up first.
        internal static Barrier ByOrder(bool accepted, bool forbidden, bool inArea)
        {
            if (!accepted)
            {
                return Barrier.FoodPolicy;
            }
            if (forbidden)
            {
                return Barrier.Forbidden;
            }
            return inArea ? Barrier.None : Barrier.OutsideAllowedArea;
        }

        // What stands on someone's way, from whether they can walk it, could if every door opened, and could if only the
        // forbidden marks were gone.
        internal static Barrier OnTheWay(bool walks, Func<bool> throughAnyDoor, Func<bool> ifNotForbidden)
        {
            if (walks)
            {
                return Barrier.None;
            }
            if (!throughAnyDoor())
            {
                return Barrier.Unreachable;
            }
            return ifNotForbidden() ? Barrier.ForbiddenDoor : Barrier.LockedDoor;
        }

        // What stops someone from using a place is the hardest of its faults, and what stops them altogether is the
        // easiest place's. order gives what an order set against the place itself, and way what stands on the way there,
        // which is asked last because it costs the most. The first of equal places is the one given.
        internal static Barrier Least<T>(IEnumerable<T> places, Func<T, Barrier> order, Func<T, Barrier> way, out T easiest)
        {
            Barrier? least = null;
            easiest = default(T);
            foreach (T place in places)
            {
                Barrier why = order(place);
                if (why >= least)
                {
                    continue;
                }
                why = (Barrier)Math.Max((int)why, (int)way(place));
                if (why >= least)
                {
                    continue;
                }
                least = why;
                easiest = place;
            }
            return least ?? Barrier.None;
        }

        private IEnumerable<Way> Closed()
        {
            return Ways.Where(way => way.Of(this).Why != Barrier.None);
        }

        public object Describe()
        {
            Thing thing = Closed().Select(way => way.Of(this).Thing).FirstOrDefault(change => change != null);
            return DangerSnapshot.PawnExample(Pawn,
                Dto.Field("position", MentalStateProbe.Where(Pawn)),
                Dto.Field("cannotReach", Closed().ToDictionary(way => way.Name, way => (object)way.Of(this).Word)),
                Dto.Field("foodPercent", Food.Why == Barrier.None || FoodLevel == null ? null : (object)(int)Math.Round(WholePercent * FoodLevel.Value)),
                Dto.Field("thing", thing == null ? null : Dto.Obj(
                    Dto.Field("id", ReadUtil.ThingId(thing)), Dto.Field("position", ReadUtil.Cell(thing.PositionHeld)))));
        }

        // The same in one line, for an event.
        public string Summary()
        {
            return "can't reach " + string.Join(" or ", Closed().Select(way => way.Words + " (" + way.Of(this).Word + ")").ToArray())
                + ", at " + Pawn.Position.x + "," + Pawn.Position.z;
        }
    }
}
