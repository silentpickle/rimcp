using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Shared;
using RiMCP.Util;
using Verse;

namespace RiMCP.Read
{
    // get_history: the History tab. Its statistics page always, and its graphs with the events marked on
    // them when asked for.
    internal static class HistoryTab
    {
        private const int DayDigits = 1;
        private const int ValueDigits = 1;
        private const int MaxMilestones = 40;

        public static BridgeResponse GetHistory(BridgeRequest request, RouteMatch route)
        {
            ReadContext context = ReadContext.FromMap(request);
            float today = context.Tick / (float)GenDate.TicksPerDay;
            float from = Math.Max(0f, today - (context.Request.OptionalInt("days") ?? (int)Math.Ceiling(today)));
            return ReadEnvelope.Ok(context, Dto.Obj(
                Dto.Field("wealth", Wealth(context.Map.wealthWatcher)),
                Dto.Field("statistics", Statistics(context.Map)),
                Dto.Field("day", Math.Round(today, DayDigits)),
                Dto.Field("milestones", context.Request.Wants("milestones") ? Milestones(from) : null),
                Dto.Field("graphs", context.Request.Wants("graphs") ? Graphs(from) : null)));
        }

        // Counted afresh, as opening the tab does: between counts the game keeps a figure up to two hours old.
        private static Dictionary<string, object> Wealth(WealthWatcher wealth)
        {
            wealth.ForceRecount();
            return Dto.Obj(
                Dto.Field("total", Math.Round(wealth.WealthTotal)),
                Dto.Field("items", Math.Round(wealth.WealthItems)),
                Dto.Field("buildings", Math.Round(wealth.WealthBuildings)),
                Dto.Field("colonistsAndAnimals", Math.Round(wealth.WealthPawns)));
        }

        private static Dictionary<string, object> Statistics(Map map)
        {
            StatsRecord record = Find.StoryWatcher.statsRecord;
            return Dto.Obj(
                Dto.Field("majorThreats", record.numThreatBigs),
                Dto.Field("enemyRaids", record.numRaidsEnemy),
                Dto.Field("damageTakenOnThisMap", Math.Round(map.damageWatcher.DamageTakenEver)),
                Dto.Field("colonistsKilled", record.colonistsKilled),
                Dto.Field("colonistsLaunched", record.colonistsLaunched));
        }

        // The marks along the graphs: the colony's lasting events, latest last.
        private static object[] Milestones(float from)
        {
            return Find.TaleManager.AllTalesListForReading.Where(tale => tale.def.type == TaleType.PermanentHistorical && !tale.hidden)
                .Select(tale => new { tale, day = GenDate.TickAbsToGame(tale.date) / (float)GenDate.TicksPerDay })
                .Where(mark => mark.day >= from).OrderByDescending(mark => mark.day).Take(MaxMilestones).Reverse()
                .Select(mark => (object)Dto.Obj(Dto.Field("day", Math.Round(mark.day, DayDigits)), Dto.Field("event", GameText.Clean(mark.tale.ShortSummary)))).ToArray();
        }

        // The graphs the tab's own menu offers.
        private static object[] Graphs(float from)
        {
            return Find.History.Groups().Where(group => !group.def.devModeOnly || Prefs.DevMode)
                .Select(group => (object)Dto.Obj(
                    Dto.Field("graph", GameText.Clean(group.def.LabelCap.Resolve())),
                    Dto.Field("curves", group.recorders.Select(recorder => Curve(recorder, from)).ToArray()))).ToArray();
        }

        private static Dictionary<string, object> Curve(HistoryAutoRecorder recorder, float from)
        {
            float daysApart = recorder.def.recordTicksFrequency / (float)GenDate.TicksPerDay;
            return Dto.Obj(
                Dto.Field("curve", GameText.Clean(recorder.def.LabelCap.Resolve())),
                Dto.Field("points", Points(recorder.records, daysApart, from)));
        }

        // [day, value] pairs, thinned evenly to a few; the first and last recorded in the window are kept.
        internal static double[][] Points(List<float> records, float daysApart, float from)
        {
            int first = (int)Math.Ceiling(from / daysApart);
            int count = records.Count - first;
            if (count <= 0)
            {
                return Array.Empty<double[]>();
            }
            int shown = Math.Min(count, HistoryShape.MaxPoints);
            return Enumerable.Range(0, shown)
                .Select(index => first + (shown == 1 ? count - 1 : (int)Math.Round(index * (count - 1) / (double)(shown - 1))))
                .Select(record => new[] { Math.Round(record * daysApart, DayDigits), Math.Round(records[record], ValueDigits) }).ToArray();
        }
    }
}
