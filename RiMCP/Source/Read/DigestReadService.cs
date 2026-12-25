using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Command;
using RiMCP.Shared;
using Verse;

namespace RiMCP.Read
{
    internal static class DigestReadService
    {
        private const int DigestBytes = 2048;
        private const int MaxAlerts = 5;
        private const int MaxStopWindows = 3;
        private const int MaxRecentEvents = 3;
        // Lowest to highest retention priority, after ordinary digest fields.
        internal static readonly string[] PriorityFields = { "risks", "advance", "blockingDetails", "blockedBy", "paused" };

        public static BridgeResponse GetTurnDigest(BridgeRequest request, RouteMatch route)
        {
            ReadContext context = ReadContext.FromMap(request);
            int maxBytes = Math.Min(DigestBytes, ReadReplyBudget.MaxBytes(context.Request));
            context.Request.Query[ReplyLimits.Argument] = maxBytes.ToString(CultureInfo.InvariantCulture);
            return ReadEnvelope.Ok(context, Describe(context.Map, AdvanceRunner.LatestInLoadedGame), detailSection: "recentLetters", priorityFields: PriorityFields);
        }

        internal static ReadRequest Budget()
        {
            return ReadRequest.FromUri(new Uri("http://localhost/?maxBytes=" + DigestBytes.ToString(CultureInfo.InvariantCulture)));
        }

        internal static object Describe(Map map, AdvanceRun run)
        {
            Pawn[] core = map == null ? Array.Empty<Pawn>() : PawnReadService.PawnsForFilter(map, "core").Select(role => role.Pawn).ToArray();
            FoodSummary food = map?.IsPlayerHome == true ? FoodSummary.Of(map) : null;
            IntVec3[] colonists = map == null ? Array.Empty<IntVec3>() : SurveyMovers.VisibleColonists(map);
            IntVec3 origin = colonists.Length == 0 ? map?.Center ?? IntVec3.Invalid : SurveyGeometry.Centre(colonists);
            var movers = map == null ? null : new SurveyMovers(map, origin, colonists);
            TickManager clock = Find.TickManager;
            var windows = BlockingWindows.Now();
            DangerSnapshot dangers = map == null ? null : DangerSnapshot.Of(map, core, food);
            return Dto.Obj(
                Dto.Field("paused", clock.Paused),
                Dto.Field("speed", clock.CurTimeSpeed.ToString()),
                Dto.Field("blockedBy", windows.Take(3).Select(window => Bounded(window.GetType().Name)).ToArray()),
                Dto.Field("blockingDetails", BlockingWindows.Describe(windows)),
                Dto.Field("risks", map == null ? null : Dto.Obj(
                    Dto.Field("downed", dangers.Downed),
                    Dto.Field("bleeding", dangers.BleedingCount()),
                    Dto.Field("urgentlyHungry", dangers.UrgentlyHungry),
                    Dto.Field("breakRisk", dangers.BreakRiskCounts()),
                    Dto.Field("temperature", dangers.TemperatureSummary()),
                    Dto.Field("uncoveredWork", dangers.WorkGapNames()),
                    Dto.Field("more", dangers.ProbeSummary()),
                    Dto.Field("threats", dangers.Threats.ToDto()),
                    Dto.Field("closest", dangers.Closest()))),
                Dto.Field("onScreen", OnScreen(map)),
                Dto.Field("food", food == null ? null : Dto.Obj(
                    Dto.Field("low", dangers.LowFood),
                    Dto.Field("stored", Math.Round(food.Stored.Total, 1)),
                    Dto.Field("meals", Math.Round(food.Stored.Meals, 1)),
                    Dto.Field("raw", Math.Round(food.Stored.Raw, 1)),
                    Dto.Field("looseAllowed", Math.Round(food.LooseAllowed.Total, 1)),
                    Dto.Field("looseForbidden", Math.Round(food.LooseForbidden.Total, 1)),
                    Dto.Field("daysLeft", food.EatenPerDay > 0f ? (double?)Math.Round(food.Stored.Total / food.EatenPerDay, 1) : null),
                    Dto.Field("medicineDays", food.MedicineDays()))),
                Dto.Field("movers", movers?.DescribeDigest(3)),
                Dto.Field("recentLetters", Find.LetterStack?.LettersListForReading.AsEnumerable().Reverse().Take(2).Select(letter => Dto.Obj(
                    Dto.Field("id", letter.GetUniqueLoadID()),
                    Dto.Field("label", Bounded(letter.Label.ToString())),
                    Dto.Field("def", letter.def?.defName))).ToArray()),
                Dto.Field("advance", DescribeAdvance(run)));
        }

        // The game's own urgent alerts and its conditions, a mod's included, as the player reads them.
        private static Dictionary<string, object> OnScreen(Map map)
        {
            string[] alerts = EventReadService.UrgentAlertLabels().Take(MaxAlerts).Select(Bounded).ToArray();
            string[] conditions = map == null ? Array.Empty<string>() : ScreenReadouts.Conditions(map).Select(Bounded).ToArray();
            return alerts.Length + conditions.Length == 0 ? null : Dto.Obj(
                Dto.Field("alerts", alerts.Length == 0 ? null : alerts),
                Dto.Field("conditions", conditions.Length == 0 ? null : conditions));
        }

        private static object DescribeAdvance(AdvanceRun run)
        {
            if (run == null)
            {
                return null;
            }

            return Dto.Obj(
                Dto.Field("id", run.Id),
                Dto.Field("status", run.Status),
                Dto.Field("endReason", run.EndReason),
                // The event that fired the stop, which recentEvents can push out; a letter's id is
                // what answer_letter takes.
                Dto.Field("stoppedBy", run.StoppedBy == null ? null : Dto.Obj(
                    Dto.Field("kind", run.StoppedBy.Kind),
                    Dto.Field("pawnId", run.StoppedBy.PawnId),
                    Dto.Field("pawn", Bounded(run.StoppedBy.PawnName)),
                    Dto.Field("detail", Bounded(run.StoppedBy.Detail)),
                    Dto.Field("letterId", run.StoppedBy.LetterId))),
                Dto.Field("startTick", run.StartTick),
                Dto.Field("targetTick", run.TargetTick),
                Dto.Field("endTick", run.EndTick < 0 ? (int?)null : run.EndTick),
                // Windows open when the run ended. The top-level blockedBy describes the reply's tick:
                // a prompt can clear, or a new one open, after the run stopped.
                Dto.Field("blockedAtStop", BlockedAtStop(run)),
                Dto.Field("droppedEvents", run.DroppedEvents > 0 ? (int?)run.DroppedEvents : null),
                Dto.Field("summary", run.Summary.Describe(researchLimit: 2)),
                Dto.Field("recentEvents", RecentEvents(run).Select(change => Dto.Obj(
                    Dto.Field("kind", change.Kind),
                    Dto.Field("tick", change.Tick),
                    Dto.Field("pawnId", change.PawnId),
                    Dto.Field("detail", Bounded(change.Detail)))).ToArray()));
        }

        // The colony's own latest events. The summary counts what became of hostiles.
        internal static List<AdvanceEvent> RecentEvents(AdvanceRun run)
        {
            List<AdvanceEvent> events = run.Events.Where(change => !change.Background).ToList();
            return events.Skip(Math.Max(0, events.Count - MaxRecentEvents)).ToList();
        }

        private static string[] BlockedAtStop(AdvanceRun run)
        {
            if (run.Status == AdvanceRun.Running || run.Previous == null || run.Previous.Blocking.Count == 0)
            {
                return null;
            }
            return run.Previous.Blocking.Take(MaxStopWindows).Select(Bounded).ToArray();
        }

        private static string Bounded(string text)
        {
            string plain = text?.StripTags();
            const int limit = 70;
            if (plain == null || plain.Length <= limit)
            {
                return plain;
            }
            int length = char.IsHighSurrogate(plain[limit - 1]) ? limit - 1 : limit;
            return plain.Substring(0, length) + "…";
        }
    }
}
