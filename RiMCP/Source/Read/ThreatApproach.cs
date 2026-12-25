using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Bridge;
using Verse;
using Verse.AI.Group;

namespace RiMCP.Read
{
    // Hostiles, manhunters or hunting predators that belong together, and how they move against the base.
    // Why: docs/DESIGN.md#what-a-player-sees-at-a-glance
    internal sealed class ThreatParty
    {
        // Moving less than this either way is holding.
        private const int HoldingCells = 5;
        private const int RoundHours = 1;

        public string Id;
        public string Label;
        public bool Animals;
        public int Count;
        // The game's name for what the group does now, such as Stage or AssaultColony.
        public string Stage;
        public IntVec3 Cell;
        // Cells from its closest member to a colony building.
        public int Distance;
        // Someone of it is in one of the colony's rooms.
        public bool Inside;
        // Where its closest member was some hours ago; null when nobody watched.
        public int? DistanceThen;
        public int TicksAgo;

        public static string Trend(int then, int now)
        {
            if (then - now >= HoldingCells)
            {
                return "closing";
            }
            return now - then >= HoldingCells ? "leaving" : "holding";
        }

        public Dictionary<string, object> ToDto()
        {
            return Dto.Obj(
                Dto.Field("id", Id),
                Dto.Field("label", Label),
                Dto.Field("count", Count),
                Dto.Field("stage", Stage),
                Dto.Field("inside", Inside ? (object)true : null),
                Dto.Field("cellsFromBase", Distance),
                Dto.Field("trend", DistanceThen == null ? null : Trend(DistanceThen.Value, Distance)),
                Dto.Field("cellsThen", DistanceThen),
                Dto.Field("hoursAgo", DistanceThen == null ? (double?)null : Math.Round(TicksAgo / (double)GenDate.TicksPerHour, RoundHours)),
                Dto.Field("position", ReadUtil.Cell(Cell)));
        }

        // The closest party in a few words, for the digest.
        public object Brief()
        {
            return Dto.Obj(
                Dto.Field("label", Label),
                Dto.Field("cellsFromBase", Distance),
                Dto.Field("trend", DistanceThen == null ? null : Trend(DistanceThen.Value, Distance)));
        }
    }

    internal static class ThreatApproach
    {
        // Parties up and about that the player can see, the closest to the base first.
        public static List<ThreatParty> Of(Map map)
        {
            return Awake(map).GroupBy(Key).Select(party => Describe(map, party.ToList()))
                .OrderBy(party => party.Distance).ThenByDescending(party => party.Count).ToList();
        }

        public static IEnumerable<Pawn> Awake(Map map)
        {
            return map.mapPawns.AllPawnsSpawned.Where(pawn => !pawn.Downed && ColonyDangers.IsThreatPawn(pawn)
                && !HostileSites.IsSleeping(pawn) && PawnReadService.Visible(map, pawn));
        }

        // A raid keeps one lord; a manhunter pack has none, so its kind stands for it.
        public static string Key(Pawn pawn)
        {
            Lord lord = pawn.GetLord();
            return pawn.Map.uniqueID + (lord == null ? ":" + pawn.def.defName : "#" + lord.loadID);
        }

        private static ThreatParty Describe(Map map, List<Pawn> members)
        {
            Pawn closest = members.OrderBy(pawn => BaseDistance.At(map, pawn.Position)).First();
            ThreatHistory.Sample? earlier = ThreatHistory.Earlier(map, members);
            return new ThreatParty
            {
                Id = ReadUtil.ThingId(closest),
                Label = closest.RaceProps.Animal ? closest.KindLabel : closest.Faction?.Name ?? closest.KindLabel,
                Animals = closest.RaceProps.Animal,
                Count = members.Count,
                Stage = closest.GetLord()?.CurLordToil?.GetType().Name.Replace("LordToil_", ""),
                Cell = closest.Position,
                Distance = BaseDistance.At(map, closest.Position),
                Inside = members.Any(pawn => FireStages.Indoors(map, pawn.Position)),
                DistanceThen = earlier?.Distance,
                TicksAgo = earlier == null ? 0 : Find.TickManager.TicksGame - earlier.Value.Tick
            };
        }
    }

    // How far each threat was from the base over the last hours, so a read can say which way it goes.
    internal static class ThreatHistory
    {
        private const int SampleTicks = GenDate.TicksPerHour / 4;
        private const int Window = 2 * GenDate.TicksPerHour;

        internal struct Sample
        {
            public int Tick;
            public int Distance;
        }

        private static readonly Dictionary<int, List<Sample>> samples = new Dictionary<int, List<Sample>>();
        private static string loadId;
        private static int nextTick;

        // Called every frame; samples a few times an in-game hour.
        public static void Update()
        {
            if (Current.ProgramState != ProgramState.Playing || Find.TickManager == null)
            {
                return;
            }
            if (GameContext.LoadId != loadId)
            {
                loadId = GameContext.LoadId;
                samples.Clear();
                nextTick = 0;
            }
            int tick = Find.TickManager.TicksGame;
            if (tick < nextTick)
            {
                return;
            }
            nextTick = tick + SampleTicks;
            foreach (Pawn pawn in Find.Maps.SelectMany(ThreatApproach.Awake))
            {
                Add(pawn.thingIDNumber, new Sample { Tick = tick, Distance = BaseDistance.At(pawn.Map, pawn.Position) });
            }
            Forget(samples, tick - Window);
        }

        private static void Add(int pawn, Sample sample)
        {
            if (!samples.TryGetValue(pawn, out List<Sample> list))
            {
                samples[pawn] = list = new List<Sample>();
            }
            list.Add(sample);
        }

        internal static void Forget(Dictionary<int, List<Sample>> history, int before)
        {
            foreach (int pawn in history.Keys.ToList())
            {
                history[pawn].RemoveAll(sample => sample.Tick < before);
                if (history[pawn].Count == 0)
                {
                    history.Remove(pawn);
                }
            }
        }

        // The oldest time any of them was seen, and the closest of them then.
        public static Sample? Earlier(Map map, List<Pawn> members)
        {
            int now = Find.TickManager.TicksGame;
            return Oldest(members.Where(pawn => samples.ContainsKey(pawn.thingIDNumber)).SelectMany(pawn => samples[pawn.thingIDNumber]).Where(sample => now - sample.Tick >= SampleTicks));
        }

        internal static Sample? Oldest(IEnumerable<Sample> seen)
        {
            List<Sample> oldestFirst = seen.OrderBy(sample => sample.Tick).ThenBy(sample => sample.Distance).ToList();
            return oldestFirst.Count == 0 ? (Sample?)null : oldestFirst[0];
        }
    }
}
