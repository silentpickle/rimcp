using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Bridge;
using Verse;

namespace RiMCP.Read
{
    // How close a fire is to what the colony could lose. Later is worse.
    internal enum FireStage { Far, Near, AtBase, Inside }

    // Where each stage begins, and how bad it is.
    // Why: docs/DESIGN.md#fire-stages
    internal static class FireStages
    {
        // Close enough to fight now, and for colonists to be sent out to it.
        public const int AtBaseCells = 10;
        // Close enough that a firebreak or a wider home area has to be ready.
        public const int NearCells = 35;

        // Growth the danger row speaks up about: this many more fires, and this many times as many.
        private const int GrowthFires = 25;
        private const float GrowthFactor = 1.25f;

        private static readonly Dictionary<FireStage, string> Names = new Dictionary<FireStage, string>
        {
            { FireStage.Far, "far" },
            { FireStage.Near, "near" },
            { FireStage.AtBase, "atBase" },
            { FireStage.Inside, "inside" }
        };

        public static string Name(FireStage stage)
        {
            return Names[stage];
        }

        public static FireStage Of(Map map, IntVec3 cell)
        {
            int distance = BaseDistance.At(map, cell);
            return Of(distance <= AtBaseCells && Indoors(map, cell), ThreatReadService.InHomeArea(map, cell), distance);
        }

        // A home fire is at the base however far out it burns: the player marked that ground as home.
        internal static FireStage Of(bool indoors, bool home, int distance)
        {
            if (indoors)
            {
                return FireStage.Inside;
            }
            if (home || distance <= AtBaseCells)
            {
                return FireStage.AtBase;
            }
            return distance <= NearCells ? FireStage.Near : FireStage.Far;
        }

        // In a room, or in one of the colony's walls or doors.
        private static bool Indoors(Map map, IntVec3 cell)
        {
            Building edifice = cell.GetEdifice(map);
            if (edifice != null && edifice.Faction == Faction.OfPlayer && edifice.def.Fillage == FillCategory.Full)
            {
                return true;
            }
            return cell.GetRoom(map)?.PsychologicallyOutdoors == false;
        }

        internal static bool Growing(int before, int now)
        {
            return now - before >= GrowthFires && now >= before * GrowthFactor;
        }

        internal static DangerLevel Level(FireStage worst, bool growing)
        {
            switch (worst)
            {
                case FireStage.Inside:
                    return DangerLevel.Extreme;
                case FireStage.AtBase:
                    return DangerLevel.Major;
                case FireStage.Near:
                    return growing ? DangerLevel.Major : DangerLevel.Minor;
                default:
                    return growing ? DangerLevel.Minor : DangerLevel.None;
            }
        }
    }

    // How many fires burned on each map over the last hours, so a read can say whether they are growing.
    internal static class FireHistory
    {
        private const int SampleTicks = GenDate.TicksPerHour / 4;
        private const int Window = 3 * GenDate.TicksPerHour;
        private const int MinSpan = GenDate.TicksPerHour / 2;
        private const int RoundHours = 1;

        internal struct Sample
        {
            public int Tick;
            public int Fires;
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
            foreach (Map map in Find.Maps)
            {
                Add(map.uniqueID, new Sample { Tick = tick, Fires = ThreatReadService.Fires(map).Count() });
            }
        }

        private static void Add(int map, Sample sample)
        {
            if (!samples.TryGetValue(map, out List<Sample> list))
            {
                samples[map] = list = new List<Sample>();
            }
            list.Add(sample);
            list.RemoveAll(old => old.Tick < sample.Tick - Window);
        }

        // The oldest count of the last hours, or null until half an hour has been watched.
        public static Sample? Earlier(Map map)
        {
            return samples.TryGetValue(map.uniqueID, out List<Sample> list) ? Earlier(list, Find.TickManager.TicksGame) : null;
        }

        internal static Sample? Earlier(List<Sample> history, int now)
        {
            List<Sample> usable = history.Where(sample => now - sample.Tick >= MinSpan).ToList();
            return usable.Count == 0 ? (Sample?)null : usable[0];
        }

        internal static Dictionary<string, object> Change(Sample? earlier, int tick, int fires)
        {
            return earlier == null ? null : Dto.Obj(
                Dto.Field("hoursAgo", Math.Round((tick - earlier.Value.Tick) / (double)GenDate.TicksPerHour, RoundHours)),
                Dto.Field("firesThen", earlier.Value.Fires),
                Dto.Field("firesNow", fires));
        }
    }

    // Fires inside the base, at it, on their way to it, or growing far off.
    internal sealed class FireProbe : DangerProbe
    {
        private const int MaxBlazes = 3;

        private static readonly Dictionary<FireStage, string> Labels = new Dictionary<FireStage, string>
        {
            { FireStage.Inside, "Fire is inside the base: get people out of the burning rooms, then send everyone able to put it out." },
            { FireStage.AtBase, "Fire is at the base: colonists fight only what burns in the home area, so take it in and send everyone able." },
            { FireStage.Near, "A wildfire is close to the base: ready a firebreak and the firefighters before it arrives." },
            { FireStage.Far, "Fires far from the base are growing: watch which way they spread." }
        };

        public List<Blaze> Blazes = new List<Blaze>();
        // The fires that count: those near the base or closer or, when none is, all of them.
        public int Count;
        public bool Growing;
        public Dictionary<string, object> Change;

        public override void Read(Map map, IList<Pawn> core, FoodSummary food)
        {
            Blazes = FireBlazes.Of(map);
            if (Blazes.Count == 0)
            {
                return;
            }
            int fires = Blazes.Sum(blaze => blaze.Cells.Count);
            int close = Blazes.SelectMany(blaze => blaze.Cells).Count(cell => FireStages.Of(map, cell) != FireStage.Far);
            Count = close > 0 ? close : fires;
            FireHistory.Sample? earlier = FireHistory.Earlier(map);
            Growing = earlier != null && FireStages.Growing(earlier.Value.Fires, fires);
            Change = FireHistory.Change(earlier, Find.TickManager.TicksGame, fires);
        }

        public override void AddRows(List<Dictionary<string, object>> rows)
        {
            if (Blazes.Count == 0)
            {
                return;
            }
            FireStage worst = Blazes.Max(blaze => blaze.Stage);
            DangerLevel level = FireStages.Level(worst, Growing);
            if (level == DangerLevel.None)
            {
                return;
            }
            Dictionary<string, object> row = DangerSnapshot.Row("fire", "fires", level, Labels[worst], Count, "preview_fire",
                Blazes.Take(MaxBlazes).Select(blaze => blaze.Brief()));
            row["change"] = Change;
            rows.Add(row);
        }
    }
}
