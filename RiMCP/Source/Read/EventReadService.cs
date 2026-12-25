using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RimWorld.Planet;
using RiMCP.Bridge;
using RiMCP.Command;
using Verse;
using static RiMCP.Util.GameText;

namespace RiMCP.Read
{
    internal static class EventReadService
    {
        private const int DefaultHistory = 20;
        private const int MaxHistory = 100;
        private const int MaxTargets = 5;
        private const int MaxRepeated = 20;
        private const string CutHint = "Shortened to fit maxBytes. For more letters pass lettersAfter: lettersNext. While history.more is true, pass since: history.cursor. A larger maxBytes shows more at once.";
        internal const string AllLetters = "all";
        internal const string WaitingLetters = "waiting";
        internal const string NoLetters = "none";

        private static readonly FieldInfo ActiveAlerts = typeof(AlertsReadout).GetField("activeAlerts", BindingFlags.Instance | BindingFlags.NonPublic);

        public static BridgeResponse GetEvents(BridgeRequest request, RouteMatch route)
        {
            ReadContext context = ReadContext.From(request);
            if (Current.ProgramState != ProgramState.Playing || Current.Game == null)
            {
                throw new BridgeException(HttpStatus.Conflict, "No game is loaded.");
            }
            var reply = new EventsReply(context, HistoryEntries(), HistoryWatch.Loss, RealTime.frameCount);
            int maxBytes = ReadReplyBudget.MaxBytes(context.Request);
            EventShare shown = EventBudget.Fit(reply.LetterCount, reply.HistoryCount, share => EventBudget.Fits(reply.Data(share), maxBytes));
            return ReadEnvelope.Ok(context, reply.Data(shown), truncated: reply.Cuts(shown));
        }

        // One get_events reply, written for any number of its letters and History entries.
        private sealed class EventsReply
        {
            private readonly ReadContext context;
            private readonly bool full;
            private readonly object[] dialogs;
            private readonly List<Dictionary<string, object>> alerts;
            private readonly List<Dictionary<string, object>> letters;
            private readonly List<HistoryEntry> entries;
            private readonly HistoryLoss loss;
            private readonly int frame;

            public readonly int HistoryCount;

            public int LetterCount
            {
                get { return letters.Count; }
            }

            public EventsReply(ReadContext context, List<HistoryEntry> entries, HistoryLoss loss, int frame)
            {
                this.context = context;
                this.entries = entries;
                this.loss = loss;
                this.frame = frame;
                full = context.Request.Detail != ReadDetail.Summary;
                dialogs = Interactions.OpenNow.Select(Interactions.Mention).ToArray();
                alerts = Alerts(full);
                letters = Letters(context);
                HistoryCount = Page(Math.Max(1, Math.Min(MaxHistory, context.Request.OptionalInt("limit") ?? DefaultHistory))).Entries.Count;
            }

            public bool Cuts(EventShare share)
            {
                return share.Culprits < EventBudget.MaxCulprits || share.Letters < LetterCount || share.History < HistoryCount;
            }

            public Dictionary<string, object> Data(EventShare share)
            {
                int omitted = LetterCount - share.Letters;
                bool noAlerts = share.Culprits == EventBudget.NoAlerts;
                return Dto.Obj(
                    Dto.Field("dialogs", dialogs.Length == 0 ? null : dialogs),
                    Dto.Field("alerts", noAlerts ? null : alerts.Select(alert => ShortenAlert(alert, share.Culprits)).ToArray()),
                    Dto.Field("alertsOmitted", noAlerts ? (object)alerts.Count : null),
                    Dto.Field("letters", letters.Take(share.Letters).ToArray()),
                    Dto.Field("lettersOmitted", omitted == 0 ? null : (object)omitted),
                    Dto.Field("lettersNext", omitted == 0 || share.Letters == 0 ? null : letters[share.Letters - 1]["id"]),
                    Dto.Field("history", History(Page(share.History), HistoryCount - share.History)),
                    Dto.Field("hint", Cuts(share) ? CutHint : null));
            }

            private HistoryPage Page(int limit)
            {
                return EventHistory.Page(entries, context.Request.Get("since"), limit, GameContext.LoadId, frame, context.Tick, loss);
            }

            private Dictionary<string, object> History(HistoryPage history, int omitted)
            {
                IEnumerable<HistoryEntry> repeated = history.Repeated.Skip(Math.Max(0, history.Repeated.Count - MaxRepeated));
                return Dto.Obj(
                    Dto.Field("entries", history.Entries.Select(entry => Entry(entry, full)).ToArray()),
                    // After a cursor the rest follow on the next page, as more says.
                    Dto.Field("omitted", omitted == 0 || history.More ? null : (object)omitted),
                    Dto.Field("repeated", history.Repeated.Count == 0 ? null : repeated.Select(entry => Entry(entry, false)).ToArray()),
                    Dto.Field("repeatedCount", history.Repeated.Count > MaxRepeated ? (object)history.Repeated.Count : null),
                    Dto.Field("more", history.More),
                    Dto.Field("reset", history.Reset ? (object)true : null),
                    Dto.Field("incomplete", history.Incomplete ? (object)true : null),
                    Dto.Field("cursor", history.Next.Encode()));
            }
        }

        // An alert with only its first few culprits. culpritCount still gives them all.
        internal static Dictionary<string, object> ShortenAlert(Dictionary<string, object> alert, int culprits)
        {
            if (!alert.TryGetValue("culprits", out object value) || !(value is object[] all) || all.Length <= culprits)
            {
                return alert;
            }
            var shorter = new Dictionary<string, object>(alert) { ["truncated"] = true };
            shorter.Remove("culprits");
            if (culprits > 0)
            {
                shorter["culprits"] = all.Take(culprits).ToArray();
            }
            return shorter;
        }

        // The alerts at the right of the screen, worst first, without what they concern.
        internal static string[] AlertLabels()
        {
            return Alerts(false).Select(alert => (string)alert["label"]).ToArray();
        }

        // Those the game ranks high or critical.
        internal static string[] UrgentAlertLabels()
        {
            return Alerts(false).Where(alert => (string)alert["priority"] != AlertPriority.Medium.ToString()).Select(alert => (string)alert["label"]).ToArray();
        }

        private static List<Dictionary<string, object>> Alerts(bool full)
        {
            var alerts = new List<Dictionary<string, object>>();
            UIRoot_Play root = Find.UIRoot as UIRoot_Play;
            List<Alert> active = root == null || root.alerts == null || ActiveAlerts == null ? null : ActiveAlerts.GetValue(root.alerts) as List<Alert>;
            if (active == null)
            {
                return alerts;
            }
            foreach (Alert alert in active.ToList().OrderByDescending(alert => alert.Priority))
            {
                try
                {
                    AlertReport report = alert.GetReport();
                    if (!report.active)
                    {
                        continue;
                    }
                    string label = alert.Label;
                    List<object> culprits = report.AllCulprits.Select(Target).Where(target => target != null).ToList();
                    alerts.Add(Dto.Obj(
                        Dto.Field("type", alert.GetType().Name),
                        Dto.Field("label", Clean(string.IsNullOrEmpty(label) ? alert.GetLabel() : label)),
                        Dto.Field("priority", alert.Priority.ToString()),
                        Dto.Field("explanation", full ? Clean(alert.GetExplanation().ToString()) : null),
                        Dto.Field("culprits", culprits.Count == 0 ? null : culprits.Take(EventBudget.MaxCulprits).ToArray()),
                        Dto.Field("culpritCount", culprits.Count == 0 ? null : (object)culprits.Count),
                        Dto.Field("truncated", culprits.Count > EventBudget.MaxCulprits ? (object)true : null)));
                }
                catch (Exception)
                {
                    // An alert that cannot report itself now is left out, as it would draw nothing.
                }
            }
            return alerts;
        }

        private static List<Dictionary<string, object>> Letters(ReadContext context)
        {
            string filter = LetterFilter(context.Request.Get("letters"));
            if (Find.LetterStack == null || filter == NoLetters)
            {
                return new List<Dictionary<string, object>>();
            }
            IEnumerable<Letter> shown = Find.LetterStack.LettersListForReading.Where(letter => letter.CanShowInLetterStack);
            return EventBudget.After(shown, letter => letter.ID, context.Request.OptionalInt("lettersAfter"))
                .Select(letter => LetterRow(letter, context.Tick))
                .Where(row => filter == AllLetters || Waits(row.ContainsKey("options"), row.ContainsKey("reason"))).ToList();
        }

        internal static string LetterFilter(string value)
        {
            string filter = string.IsNullOrWhiteSpace(value) ? AllLetters : value.Trim();
            if (filter != AllLetters && filter != WaitingLetters && filter != NoLetters)
            {
                throw new BridgeException(HttpStatus.BadRequest, "letters must be one of: " + AllLetters + ", " + WaitingLetters + ", " + NoLetters + ".");
            }
            return filter;
        }

        // A letter waits for an answer when it has options, or a window of its own.
        internal static bool Waits(bool hasOptions, bool ownWindow)
        {
            return hasOptions || ownWindow;
        }

        private static Dictionary<string, object> LetterRow(Letter letter, int tick)
        {
            ChoiceLetter choice = letter as ChoiceLetter;
            Quest quest = choice == null || choice.quest == null || choice.quest.hidden ? null : choice.quest;
            List<LetterChoice> choices = choice == null ? new List<LetterChoice>() : LetterChoices.Of(choice);
            bool answerable = LetterChoices.Answerable(choices);
            // A letter with its own window, which cannot be dismissed, is answered there.
            bool ownWindow = choice == null && !letter.CanDismissWithRightClick;
            return Dto.Obj(
                Dto.Field("id", letter.ID),
                Dto.Field("label", Clean(letter.Label.ToString())),
                Dto.Field("type", letter.def == null ? null : letter.def.defName),
                Dto.Field("tick", letter.arrivalTick),
                Dto.Field("text", Clean(choice != null ? choice.Text.ToString() : ((IArchivable)letter).ArchivedTooltip)),
                Dto.Field("faction", letter.relatedFaction == null ? null : letter.relatedFaction.Name),
                Dto.Field("quest", quest == null ? null : Dto.Obj(Dto.Field("id", quest.id), Dto.Field("name", Clean(quest.name)))),
                Dto.Field("expiresInTicks", ExpiresIn(letter as LetterWithTimeout, tick)),
                Dto.Field("canDismiss", letter.CanDismissWithRightClick),
                Dto.Field("postedBy", AgentLog.PostedBy(letter.GetUniqueLoadID())),
                Dto.Field("targets", Targets(letter.lookTargets)),
                Dto.Field("answeredBy", ownWindow && !OpensForAgents(letter) ? "player" : null),
                Dto.Field("reason", ownWindow ? LeftToPlayer(letter) : null),
                Dto.Field("revision", answerable ? LetterChoices.Revision(GameContext.LoadId, letter, choices) : null),
                Dto.Field("options", answerable ? Options(choices) : null));
        }

        private static int? ExpiresIn(LetterWithTimeout letter, int tick)
        {
            return letter != null && letter.TimeoutActive ? Math.Max(0, letter.disappearAtTick - tick) : (int?)null;
        }

        private static object[] Options(List<LetterChoice> choices)
        {
            return choices.Select(option => (object)Dto.Obj(
                Dto.Field("id", option.Id),
                Dto.Field("text", option.Text),
                Dto.Field("disabledReason", option.DisabledReason))).ToArray();
        }

        public static bool OpensForAgents(Letter letter)
        {
            return IsGrowth(letter) || DrawPatches.Obstacle.Value == null;
        }

        private static bool IsGrowth(Letter letter)
        {
            return letter is ChoiceLetter_GrowthMoment && GrowthDialog.Complete;
        }

        public static string LeftToPlayer(Letter letter)
        {
            if (IsGrowth(letter))
            {
                return "is answered in its own window, choosing what a child learns at a growth moment: answer_letter with open true gives it as a dialog.";
            }
            return OpensForAgents(letter)
                ? "is answered in its own window: answer_letter with open true gives it as a dialog."
                : "opens its own window, which agents cannot answer yet; it is left to the player.";
        }

        private static List<HistoryEntry> HistoryEntries()
        {
            Archive archive = Find.Archive;
            return archive == null ? new List<HistoryEntry>() : archive.ArchivablesListForReading.Where(archivable => archivable != null).Select(HistoryEntry.Of).ToList();
        }

        private static object Entry(HistoryEntry entry, bool full)
        {
            IArchivable archivable = (IArchivable)entry.Source;
            Letter letter = archivable as Letter;
            Message message = archivable as Message;
            string label = Clean(archivable.ArchivedLabel);
            string text = full && message == null ? Clean(archivable.ArchivedTooltip) : null;
            return Dto.Obj(
                Dto.Field("id", entry.LoadId),
                Dto.Field("kind", letter != null ? "letter" : message != null ? "message" : archivable is ArchivedDialog ? "dialog" : archivable.GetType().Name),
                Dto.Field("type", letter != null && letter.def != null ? letter.def.defName : message != null && message.def != null ? message.def.defName : null),
                Dto.Field("tick", entry.Tick),
                Dto.Field("label", label),
                Dto.Field("text", text == label ? null : text),
                Dto.Field("waiting", letter != null && Find.LetterStack != null && Find.LetterStack.LettersListForReading.Contains(letter) ? (object)true : null),
                Dto.Field("postedBy", AgentLog.PostedBy(entry.LoadId)),
                Dto.Field("targets", Targets(archivable.LookTargets)));
        }

        private static object Targets(LookTargets lookTargets)
        {
            if (lookTargets == null || lookTargets.targets == null)
            {
                return null;
            }
            object[] targets = lookTargets.targets.Select(Target).Where(target => target != null).Take(MaxTargets).ToArray();
            return targets.Length == 0 ? null : targets;
        }

        public static object Target(GlobalTargetInfo target)
        {
            if (!target.IsValid)
            {
                return null;
            }
            if (target.HasThing)
            {
                Thing thing = target.Thing;
                Pawn pawn = thing as Pawn;
                Map map = thing.Destroyed ? null : thing.MapHeld;
                return Dto.Obj(
                    Dto.Field("id", ReadUtil.ThingId(thing)),
                    Dto.Field("label", Clean(pawn != null ? pawn.LabelShortCap : thing.LabelCap)),
                    Dto.Field("mapId", map == null ? null : map.uniqueID.ToString()),
                    Dto.Field("position", map == null ? null : ReadUtil.Cell(thing.PositionHeld)));
            }
            if (target.HasWorldObject)
            {
                WorldObject worldObject = target.WorldObject;
                return Dto.Obj(
                    Dto.Field("worldObjectId", worldObject.ID),
                    Dto.Field("label", Clean(worldObject.LabelCap)),
                    Dto.Field("tile", ReadUtil.TileId(worldObject.Tile)));
            }
            if (target.Map != null && target.Cell.IsValid)
            {
                return Dto.Obj(
                    Dto.Field("mapId", target.Map.uniqueID.ToString()),
                    Dto.Field("position", ReadUtil.Cell(target.Cell)));
            }
            return Dto.Obj(Dto.Field("tile", ReadUtil.TileId(target.Tile)));
        }
    }
}
