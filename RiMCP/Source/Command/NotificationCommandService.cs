using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Read;
using Verse;

namespace RiMCP.Command
{
    // clear_notifications: the letters and lessons that pile up on the player's screen, in one call.
    // Why: docs/DESIGN.md#clearing-the-screen
    internal static class NotificationCommandService
    {
        private const string Letters = "letters";
        private const string Lessons = "lessons";
        private const string WaitsForAnswer = "waitsForAnswer";
        private const string Recent = "recent";
        private const int MaxKeptRows = 20;
        private const float Learned = 1f;

        public static BridgeResponse Clear(BridgeRequest request, RouteMatch route)
        {
            ClearBody body = CommandUtil.ReadBody<ClearBody>(request);
            string requestId = CommandUtil.ValidateRequestId(body.RequestId);
            string[] what = Kinds(body.What);
            if (body.KeepHours < 0)
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'keepHours' must be 0 or more.");
            }
            DecisionCommandService.RequireGame();
            RequestKey key = RequestKey.For("clear_notifications", requestId, null, string.Join(",", what), body.KeepHours, body.Preview);
            return CommandReceipts.Once(CommandUtil.ContextFor(null), key, () => Clear(what, (int)((body.KeepHours ?? 0f) * GenDate.TicksPerHour), body.Preview == true));
        }

        internal static string[] Kinds(string[] what)
        {
            if (what == null || what.Length == 0)
            {
                return new[] { Letters, Lessons };
            }
            string wrong = what.FirstOrDefault(each => each != Letters && each != Lessons);
            if (wrong != null)
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'what' takes " + Letters + " and " + Lessons + ", not '" + wrong + "'.");
            }
            return what.Distinct().OrderBy(each => each).ToArray();
        }

        // Null for a letter that can go.
        internal static string KeptBecause(bool canDismiss, bool answerable, int ageTicks, int keepTicks)
        {
            if (!canDismiss || answerable)
            {
                return WaitsForAnswer;
            }
            return ageTicks < keepTicks ? Recent : null;
        }

        private static CommandResult Clear(string[] what, int keepTicks, bool preview)
        {
            AgentLog.About(preview ? "Count the notifications that can go" : "Clear the notifications");
            Dictionary<string, object> data = new Dictionary<string, object>();
            int letters = what.Contains(Letters) ? ClearLetters(data, keepTicks, preview) : 0;
            int lessons = what.Contains(Lessons) ? ClearLessons(data, preview) : 0;
            if (preview)
            {
                data["preview"] = true;
                return new CommandResult(false, data);
            }
            if (letters + lessons == 0)
            {
                AgentLog.NoChange("There were no notifications to clear");
                return new CommandResult(false, data);
            }
            AgentLog.Done("Cleared " + letters + " letters and " + lessons + " lessons");
            return new CommandResult(true, data);
        }

        private static int ClearLetters(Dictionary<string, object> data, int keepTicks, bool preview)
        {
            List<Letter> gone = new List<Letter>();
            List<object> kept = new List<object>();
            foreach (Letter letter in Find.LetterStack.LettersListForReading.Where(each => each.CanShowInLetterStack))
            {
                string reason = KeptBecause(letter.CanDismissWithRightClick, ChoiceLetterCache.Answerable(letter), Find.TickManager.TicksGame - letter.arrivalTick, keepTicks);
                if (reason == null)
                {
                    gone.Add(letter);
                    continue;
                }
                kept.Add(Dto.Obj(Dto.Field("id", letter.ID), Dto.Field("label", letter.Label.ToString().StripTags()), Dto.Field("reason", reason)));
            }
            data["letters"] = Dto.Obj(
                Dto.Field("cleared", gone.Count),
                Dto.Field("types", gone.GroupBy(letter => letter.def.defName).ToDictionary(type => type.Key, type => (object)type.Count())),
                Dto.Field("keptCount", kept.Count),
                Dto.Field("kept", kept.Count == 0 ? null : kept.Take(MaxKeptRows).ToArray()));
            if (!preview)
            {
                gone.ForEach(Find.LetterStack.RemoveLetter);
            }
            return gone.Count;
        }

        // The lessons are the player's, not the save's, so the game's own file is written as its menu does.
        private static int ClearLessons(Dictionary<string, object> data, bool preview)
        {
            LearningReadout readout = Find.Tutor == null ? null : Find.Tutor.learningReadout;
            List<ConceptDef> shown = readout == null ? new List<ConceptDef>() : DefDatabase<ConceptDef>.AllDefsListForReading.Where(readout.IsActive).ToList();
            data["lessons"] = Dto.Obj(
                Dto.Field("cleared", shown.Count),
                Dto.Field("labels", shown.Select(concept => (object)concept.LabelCap.ToString().StripTags()).ToArray()));
            if (preview || shown.Count == 0)
            {
                return shown.Count;
            }
            shown.ForEach(concept => PlayerKnowledgeDatabase.SetKnowledge(concept, Learned));
            PlayerKnowledgeDatabase.Save();
            return shown.Count;
        }

        [DataContract]
        private sealed class ClearBody
        {
            [DataMember(Name = "what")]
            public string[] What { get; set; }

            [DataMember(Name = "keepHours")]
            public float? KeepHours { get; set; }

            [DataMember(Name = "preview")]
            public bool? Preview { get; set; }

            [DataMember(Name = "requestId")]
            public string RequestId { get; set; }
        }
    }
}
