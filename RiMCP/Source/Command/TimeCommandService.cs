using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Read;
using Verse;

namespace RiMCP.Command
{
    internal static class TimeCommandService
    {
        private static readonly string[] SpeedNames = Enum.GetNames(typeof(TimeSpeed));

        // 25 ticks: short enough to follow a fight.
        private const float MinHours = 0.01f;
        private const float MaxHours = 24f;
        // Under the proxy's 100-second HTTP timeout.
        private const double MaxWaitSeconds = 90;

        public static BridgeResponse SetGameSpeed(BridgeRequest request, RouteMatch route)
        {
            SetGameSpeedBody body = CommandUtil.ReadBody<SetGameSpeedBody>(request);
            TimeSpeed speed = ParseSpeed(body.Speed, true);
            TickManager ticks = RequireTickManager();

            TimeSpeed previous = ticks.CurTimeSpeed;
            // Pause through the game's toggle so the player's spacebar resumes the previous speed.
            if (speed == TimeSpeed.Paused)
            {
                ticks.Pause();
            }
            else
            {
                ticks.CurTimeSpeed = speed;
            }
            if (ticks.CurTimeSpeed != speed)
            {
                throw new CommandException(HttpStatus.Conflict, "RimWorld is not accepting time control right now.");
            }

            // Changing speed takes manual control, so it ends any running advance.
            AdvanceRun ended = AdvanceRunner.Interrupt("set_game_speed");
            if (previous != speed)
            {
                AgentLog.Done(speed == TimeSpeed.Paused ? "Paused the game" : "Set the speed to " + speed);
            }
            else
            {
                AgentLog.NoChange(speed == TimeSpeed.Paused ? "The game was already paused" : "The speed was already " + speed);
            }
            Dictionary<string, object> data = Dto.Obj(
                Dto.Field("previousSpeed", previous.ToString()),
                Dto.Field("speed", ticks.CurTimeSpeed.ToString()));
            if (ended != null)
            {
                data["endedAdvance"] = SerializeRun(ended);
            }
            return CommandEnvelope.Ok(CommandUtil.ContextFor(null), previous != speed || ended != null, data);
        }

        public static BridgeResponse StartAdvance(BridgeRequest request, RouteMatch route)
        {
            AdvanceBody body = CommandUtil.ReadBody<AdvanceBody>(request);
            if (!body.Hours.HasValue && !body.UntilStopped)
            {
                throw new CommandException(HttpStatus.BadRequest, "Missing required field 'hours'.");
            }
            float? hours = body.Hours;
            if (hours.HasValue && (float.IsNaN(hours.Value) || hours < MinHours || hours > MaxHours))
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'hours' must be from " + MinHours + " to " + MaxHours + ".");
            }
            TimeSpeed speed = string.IsNullOrWhiteSpace(body.Speed) ? TimeSpeed.Superfast : ParseSpeed(body.Speed, false);
            string[] stopOn = body.StopOn == null ? AdvanceRun.DefaultStopOn : body.StopOn.Select(ParseCondition).Distinct().ToArray();
            if (!hours.HasValue && stopOn.Length == 0)
            {
                throw new CommandException(HttpStatus.BadRequest, "Choose a stop condition or set hours as a time limit.");
            }
            CommandUtil.ValidateRequestId(body.RequestId);
            RequireTickManager();
            // A dialog an agent's call opened holds the game paused until it is answered; a retry of
            // an earlier run still returns it.
            Interaction waiting = Interactions.OpenNow.FirstOrDefault(each => each.Dialog.HoldsClock);
            if (waiting != null && AdvanceRunner.Recall(body.RequestId) == null)
            {
                throw new CommandException(HttpStatus.Conflict, "A dialog opened by " + waiting.Tool + " (" + waiting.Id + ") is waiting for an answer; answer or cancel it with answer_dialog first.");
            }

            bool created;
            AdvanceWatch watch = body.Watch == null ? null : new AdvanceWatch(body.Watch);
            AdvanceRun run = AdvanceRunner.Start(hours, speed, stopOn, body.RequestId, out created, watch);
            if (created)
            {
                AgentLog.Done(hours.HasValue
                    ? "Running time for " + AdvanceRun.Duration((int)Math.Ceiling(hours.Value * GenDate.TicksPerHour))
                    : "Running time until a stop condition fires");
                AgentLog.WaitFor(AdvanceRun.LogKey(run.Id));
            }
            else
            {
                AgentLog.Replayed();
            }
            Func<BridgeResponse> reply = () =>
            {
                CommandContext context = CommandUtil.ContextFor(null);
                if (!body.Digest)
                {
                    return CommandEnvelope.Ok(context, created, SerializeRun(run));
                }
                if (!ReferenceEquals(Current.Game, run.Game))
                {
                    return BridgeResponse.Error(HttpStatus.Conflict, "The loaded game changed while waiting for the digest.");
                }
                return CommandEnvelope.Ok(context, created, DigestReadService.Describe(context.Map, run),
                    DigestReadService.Budget(), detailSection: "recentLetters", priorityFields: DigestReadService.PriorityFields);
            };
            return WithWait(request, run, reply);
        }

        public static BridgeResponse GetAdvance(BridgeRequest request, RouteMatch route)
        {
            ReadRequest query = ReadRequest.FromUri(request.Uri);
            AdvanceRun run = AdvanceRunner.LatestInLoadedGame;
            string runIdText = query.Get("runId");
            if (!string.IsNullOrWhiteSpace(runIdText))
            {
                int runId;
                run = int.TryParse(runIdText, NumberStyles.Integer, CultureInfo.InvariantCulture, out runId) ? AdvanceRunner.RunById(runId) : null;
                if (run == null)
                {
                    return BridgeResponse.Error(HttpStatus.NotFound, "No advance run " + runIdText + " in the loaded game. The last " + AdvanceRunner.MaxHistory + " runs are kept.");
                }
            }
            AdvanceRun bound = run;
            if (query.OptionalBool("digest") == true)
            {
                return WithWait(request, run, () => AdvanceDigest(bound));
            }
            return WithWait(request, run, () => AdvanceStatus(request, bound));
        }

        // The compact turn read for the requested run, rebuilt when a wait ends. The run's end reason,
        // stop tick and blockedAtStop are history; blockedBy and blockingDetails are the reply's tick.
        private static BridgeResponse AdvanceDigest(AdvanceRun run)
        {
            if (run != null && !ReferenceEquals(Current.Game, run.Game))
            {
                return BridgeResponse.Error(HttpStatus.Conflict, "The loaded game changed while waiting for the digest.");
            }
            CommandContext context = CommandUtil.ContextFor(null);
            return CommandEnvelope.Ok(context, false, DigestReadService.Describe(context.Map, run),
                DigestReadService.Budget(), detailSection: "recentLetters", priorityFields: DigestReadService.PriorityFields);
        }

        // A wait changes when the reply arrives, not what it describes: the reply is rebuilt for the
        // same run after the bridge waits for it off the main thread.
        private static BridgeResponse WithWait(BridgeRequest request, AdvanceRun run, Func<BridgeResponse> reply)
        {
            BridgeResponse response = reply();
            double seconds = WaitSeconds(request);
            if (seconds > 0 && run != null && run.Status == AdvanceRun.Running)
            {
                response.Deferred = new DeferredReply(run.Ended, seconds, reply);
            }
            return response;
        }

        private static BridgeResponse AdvanceStatus(BridgeRequest request, AdvanceRun run)
        {
            TickManager ticks = Current.Game == null ? null : Find.TickManager;
            return ReadEnvelope.Ok(ReadContext.From(request), Dto.Obj(
                Dto.Field("time", ticks == null ? null : Dto.Obj(
                    Dto.Field("tick", ticks.TicksGame),
                    Dto.Field("speed", ticks.CurTimeSpeed.ToString()),
                    Dto.Field("paused", ticks.Paused),
                    Dto.Field("forcedNormalSpeed", ticks.slower.ForcedNormalSpeed),
                    Dto.Field("blockedBy", BlockingWindows.Describe()),
                    Dto.Field("waitingWindows", BlockingWindows.Describe(UnattendedPlay.Waiting())))),
                Dto.Field("run", run == null ? null : SerializeRun(run))), detailSection: "run.events");
        }

        private static double WaitSeconds(BridgeRequest request)
        {
            double seconds;
            string text = ReadRequest.FromUri(request.Uri).Get("waitSeconds");
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out seconds) || double.IsNaN(seconds))
            {
                return 0;
            }
            return Math.Max(0, Math.Min(MaxWaitSeconds, seconds));
        }

        public static object SerializeRun(AdvanceRun run)
        {
            bool running = run.Status == AdvanceRun.Running;
            int tick = running && Current.Game != null && ReferenceEquals(Current.Game, run.Game)
                ? Find.TickManager.TicksGame
                : run.EndTick;
            Dictionary<string, object> dto = Dto.Obj(
                Dto.Field("id", run.Id),
                Dto.Field("requestId", run.RequestId),
                Dto.Field("status", run.Status),
                Dto.Field("speed", run.Speed.ToString()),
                Dto.Field("hours", run.Hours),
                Dto.Field("hoursElapsed", Math.Round((double)(tick - run.StartTick) / GenDate.TicksPerHour, 2)),
                Dto.Field("startTick", run.StartTick),
                Dto.Field("targetTick", run.TargetTick),
                Dto.Field("tick", tick),
                Dto.Field("playMetrics", ReferenceEquals(Current.Game, run.Game) ? PlayTime.Describe() : null),
                Dto.Field("stopOn", AdvanceRun.Conditions.Where(run.StopOn.Contains).ToArray()),
                Dto.Field("endReason", running ? null : run.EndReason),
                Dto.Field("stoppedBy", run.StoppedBy == null ? null : SerializeEvent(run.StoppedBy)),
                Dto.Field("summary", run.Summary.ToDto()),
                Dto.Field("events", run.Events.Select(SerializeEvent).ToArray()),
                Dto.Field("blockedBy", !running && run.Previous.Blocking.Count > 0 ? BlockingWindows.Describe() : null));
            if (run.DroppedEvents > 0)
            {
                dto["droppedEvents"] = run.DroppedEvents;
            }
            if (run.Frames > 0)
            {
                // Main-thread cost of checking stop conditions each frame, which request timing misses.
                dto["observerMs"] = Dto.Obj(
                    Dto.Field("average", Math.Round(run.FrameMsTotal / run.Frames, 3)),
                    Dto.Field("max", Math.Round(run.FrameMsMax, 3)));
            }
            return dto;
        }

        private static object SerializeEvent(AdvanceEvent change)
        {
            return Dto.Obj(
                Dto.Field("kind", change.Kind),
                Dto.Field("tick", change.Tick),
                Dto.Field("pawn", change.PawnId == null ? null : Dto.Obj(
                    Dto.Field("id", change.PawnId),
                    Dto.Field("name", change.PawnName))),
                Dto.Field("count", change.Count > 1 ? (object)change.Count : null),
                Dto.Field("detail", change.Detail),
                Dto.Field("letterId", change.LetterId),
                Dto.Field("construction", change.Construction == null ? null : Dto.Obj(
                    Dto.Field("mapId", change.Construction.Map.uniqueID.ToString()),
                    Dto.Field("cell", ReadUtil.Cell(change.Construction.Cell)),
                    Dto.Field("defName", change.Construction.Def.defName),
                    Dto.Field("pendingIds", change.Construction.Ids.ToArray()))));
        }

        private static TickManager RequireTickManager()
        {
            if (Current.Game == null || Current.ProgramState != ProgramState.Playing || Find.TickManager == null)
            {
                throw new CommandException(HttpStatus.Conflict, "No game is loaded.");
            }
            return Find.TickManager;
        }

        private static TimeSpeed ParseSpeed(string value, bool allowPaused)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new CommandException(HttpStatus.BadRequest, "Missing required field 'speed'.");
            }
            string[] names = allowPaused ? SpeedNames : SpeedNames.Where(each => each != nameof(TimeSpeed.Paused)).ToArray();
            string name = names.FirstOrDefault(candidate => string.Equals(candidate, value.Trim(), StringComparison.OrdinalIgnoreCase));
            if (name == null)
            {
                throw new CommandException(HttpStatus.BadRequest, "Speed must be one of: " + string.Join(", ", names) + ".");
            }
            TimeSpeed speed = (TimeSpeed)Enum.Parse(typeof(TimeSpeed), name);
            // TimeControls only offers Ultrafast in development mode.
            if (speed == TimeSpeed.Ultrafast && !Prefs.DevMode)
            {
                throw new CommandException(HttpStatus.Conflict, "Ultrafast is only available in development mode.");
            }
            return speed;
        }

        private static string ParseCondition(string value)
        {
            string condition = AdvanceRun.Conditions.FirstOrDefault(candidate => string.Equals(candidate, value == null ? null : value.Trim(), StringComparison.OrdinalIgnoreCase));
            if (condition == null)
            {
                throw new CommandException(HttpStatus.BadRequest, "Unknown stopOn condition '" + value + "'. Use: " + string.Join(", ", AdvanceRun.Conditions) + ".");
            }
            return condition;
        }

        [DataContract]
        private sealed class SetGameSpeedBody
        {
            [DataMember(Name = "speed")]
            public string Speed { get; set; }
        }

        [DataContract]
        private sealed class AdvanceBody
        {
            [DataMember(Name = "untilStopped")]
            public bool UntilStopped { get; set; }

            [DataMember(Name = "digest")]
            public bool Digest { get; set; }

            [DataMember(Name = "hours")]
            public float? Hours { get; set; }

            [DataMember(Name = "speed")]
            public string Speed { get; set; }

            [DataMember(Name = "watch")]
            public AdvanceWatchBody Watch { get; set; }

            [DataMember(Name = "stopOn")]
            public string[] StopOn { get; set; }

            [DataMember(Name = "requestId")]
            public string RequestId { get; set; }
        }
    }
}
