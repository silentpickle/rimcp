using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Read;
using Verse;
using Verse.AI.Group;

namespace RiMCP.Command
{
    // One hostile pawn at one frame of a run. One that died or left stays for the frame after it was last in sight.
    internal sealed class HostileSight
    {
        public Pawn Pawn;
        public string Id;
        public string Name;
        public int Map;
        public bool Downed;
        public bool Fleeing;
        public bool Dead;
        public bool Left;
    }

    // What becomes of the hostiles a run saw: down, dead, or running.
    // Why: docs/DESIGN.md#what-stops-a-run
    internal static class AdvanceHostiles
    {
        // Others named in one event, after the first.
        private const int MaxNames = 4;

        private static readonly Type[] Leaving =
        {
            typeof(LordToil_PanicFlee), typeof(LordToil_ExitMap), typeof(LordToil_ExitMapNear),
            typeof(LordToil_ExitMapRandom), typeof(LordToil_ExitMapAndDefendSelf)
        };

        public static void Capture(AdvanceObservation now, AdvanceObservation before)
        {
            foreach (Map map in Find.Maps)
            {
                IEnumerable<Pawn> hostiles = map.attackTargetsCache.TargetsHostileToColony.OfType<Pawn>();
                foreach (Pawn pawn in hostiles.Where(pawn => PawnReadService.Visible(map, pawn)))
                {
                    HostileSight earlier = null;
                    before?.Hostiles.TryGetValue(pawn.thingIDNumber, out earlier);
                    now.Hostiles[pawn.thingIDNumber] = See(map, pawn, earlier);
                }
            }
            if (before == null)
            {
                return;
            }
            foreach (var lost in before.Hostiles.Where(pair => InSight(pair.Value) && !now.Hostiles.ContainsKey(pair.Key)))
            {
                HostileSight gone = Gone(lost.Value);
                if (gone != null)
                {
                    now.Hostiles[lost.Key] = gone;
                }
            }
        }

        public static void Died(AdvanceObservation before, AdvanceObservation now, List<AdvanceEvent> events)
        {
            Record(AdvanceWatchers.HostileDied, Changed(before, now, (was, pawn) => pawn.Dead), pawn => "died", now.Tick, events);
        }

        public static void Downed(AdvanceObservation before, AdvanceObservation now, List<AdvanceEvent> events)
        {
            Record(AdvanceWatchers.HostileDown, Changed(before, now, (was, pawn) => InSight(pawn) && pawn.Downed && !was.Downed), pawn => "downed", now.Tick, events);
        }

        public static void Fled(AdvanceObservation before, AdvanceObservation now, List<AdvanceEvent> events)
        {
            Record(AdvanceWatchers.HostileFled, Changed(before, now, (was, pawn) => !pawn.Dead && !was.Fleeing && (pawn.Fleeing || pawn.Left)),
                pawn => pawn.Left ? "left the map" : "fleeing", now.Tick, events);
        }

        // The threat of the last frame, kept while a hostile is in the air: the game counts no threat
        // until it lands. Why: docs/DESIGN.md#what-stops-a-run
        internal static string InFlight(string earlier, Func<bool> anyInFlight)
        {
            return earlier != null && anyInFlight() ? earlier : null;
        }

        internal static bool AnyInFlight()
        {
            return Find.Maps.SelectMany(map => map.listerThings.ThingsInGroup(ThingRequestGroup.ThingHolder)).OfType<PawnFlyer>()
                .Select(flyer => flyer.FlyingPawn)
                .Any(pawn => pawn != null && !pawn.Dead && !pawn.Downed && pawn.HostileTo(Faction.OfPlayer));
        }

        // The last active threat on every map is gone: dead, down, fled or calmed.
        public static void Cleared(AdvanceObservation before, AdvanceObservation now, List<AdvanceEvent> events)
        {
            if (before.Threat != null && now.Threat == null)
            {
                events.Add(new AdvanceEvent { Kind = AdvanceWatchers.HostilesCleared, Tick = now.Tick, Detail = "no active hostile in sight on any map" });
            }
        }

        private static bool InSight(HostileSight pawn)
        {
            return !pawn.Dead && !pawn.Left;
        }

        private static List<HostileSight> Changed(AdvanceObservation before, AdvanceObservation now, Func<HostileSight, HostileSight, bool> changed)
        {
            return now.Hostiles.OrderBy(pair => pair.Key)
                .Where(pair => before.Hostiles.TryGetValue(pair.Key, out HostileSight was) && InSight(was) && changed(was, pair.Value))
                .Select(pair => pair.Value).ToList();
        }

        // One event for everyone it happened to in the frame, so a raid breaking doesn't fill the run's events.
        private static void Record(string kind, List<HostileSight> pawns, Func<HostileSight, string> detail, int tick, List<AdvanceEvent> events)
        {
            if (pawns.Count == 0)
            {
                return;
            }
            HostileSight first = pawns[0];
            events.Add(new AdvanceEvent
            {
                Kind = kind, Tick = tick, PawnId = first.Id, PawnName = first.Name, Count = pawns.Count, Background = true,
                Detail = detail(first) + Others(pawns)
            });
        }

        private static string Others(List<HostileSight> pawns)
        {
            if (pawns.Count == 1)
            {
                return "";
            }
            int unnamed = pawns.Count - 1 - MaxNames;
            string names = string.Join(", ", pawns.Skip(1).Take(MaxNames).Select(pawn => pawn.Name));
            return ", with " + names + (unnamed > 0 ? " and " + unnamed + " more" : "");
        }

        // The name is taken from the last frame, as writing it anew every frame costs the most here.
        private static HostileSight See(Map map, Pawn pawn, HostileSight earlier)
        {
            return new HostileSight
            {
                Pawn = pawn, Id = earlier?.Id ?? pawn.ThingID, Name = earlier?.Name ?? ReadUtil.PawnName(pawn), Map = map.uniqueID,
                Downed = pawn.Downed, Fleeing = IsFleeing(pawn)
            };
        }

        private static bool IsFleeing(Pawn pawn)
        {
            if (pawn.MentalStateDef == MentalStateDefOf.PanicFlee)
            {
                return true;
            }
            LordToil toil = pawn.GetLord()?.CurLordToil;
            return toil != null && Leaving.Any(kind => kind.IsInstanceOfType(toil));
        }

        // Dead, or off a map that is still there. Null for one captured, calmed, or out of sight.
        private static HostileSight Gone(HostileSight earlier)
        {
            Pawn pawn = earlier.Pawn;
            bool left = !pawn.Dead && pawn.MapHeld == null && Find.Maps.Any(map => map.uniqueID == earlier.Map);
            if (!pawn.Dead && !left)
            {
                return null;
            }
            return new HostileSight
            {
                Pawn = pawn, Id = earlier.Id, Name = earlier.Name, Map = earlier.Map,
                Downed = earlier.Downed, Fleeing = earlier.Fleeing, Dead = pawn.Dead, Left = left
            };
        }
    }
}
