using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Read;
using RiMCP.Util;
using Verse;

namespace RiMCP.Command
{
    // Answers are ordinary play, so they need no approval.
    internal static class DecisionCommandService
    {
        // The harness puts its own in: the game's asks whether a gravship's scene plays, which needs its textures.
        internal static Func<Quest, AcceptanceReport> CanAccept = QuestUtility.CanAcceptQuest;

        public static BridgeResponse AnswerLetter(BridgeRequest request, RouteMatch route)
        {
            AnswerLetterBody body = CommandUtil.ReadBody<AnswerLetterBody>(request);
            string requestId = CommandUtil.ValidateRequestId(body.RequestId);
            RequireGame();
            int letterId = ParseId(route["letterId"], "letterId");
            RequestKey key = RequestKey.For("answer_letter", requestId, null, letterId, body.Option, body.Revision, body.Dismiss, body.Open);
            return CommandReceipts.Once(CommandUtil.ContextFor(null), key, () => body.Open == true ? OpenLetter(letterId, body) : AnswerLetter(letterId, body));
        }

        public static BridgeResponse RespondToQuest(BridgeRequest request, RouteMatch route)
        {
            RespondToQuestBody body = CommandUtil.ReadBody<RespondToQuestBody>(request);
            string requestId = CommandUtil.ValidateRequestId(body.RequestId);
            string action = body.Action == null ? null : body.Action.Trim();
            if (action != "accept" && action != "dismiss" && action != "restore")
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'action' must be accept, dismiss, or restore.");
            }
            RequireGame();
            int questId = ParseId(route["questId"], "questId");
            RequestKey key = RequestKey.For("respond_to_quest", requestId, null, questId, action, body.Reward, body.Accepter);
            return CommandReceipts.Once(CommandUtil.ContextFor(null), key, () => RespondToQuest(questId, action, body));
        }

        public static BridgeResponse AnswerDialog(BridgeRequest request, RouteMatch route)
        {
            AnswerDialogBody body = CommandUtil.ReadBody<AnswerDialogBody>(request);
            string requestId = CommandUtil.ValidateRequestId(body.RequestId);
            bool cancel = body.Cancel == true;
            if (cancel == !string.IsNullOrEmpty(body.Option))
            {
                throw new CommandException(HttpStatus.BadRequest, "Give option (an id from the dialog's page) or cancel: true.");
            }
            if (!body.Page.HasValue)
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'page' is required: the page the options were read from.");
            }
            int page = body.Page.Value;
            string interactionId = route["interactionId"];
            var input = new DialogInput { Names = body.Names, Picks = body.Picks, RolePawns = body.RolePawns, SpectatorIds = body.SpectatorIds, Label = One(body.Label), Set = One(body.Set) };
            // Receipt first, so a retry is answered even after the dialog is forgotten.
            RequestKey key = RequestKey.For("answer_dialog", requestId, null, interactionId, page, body.Option, body.Value, cancel, body.AimKey(), input.Key());
            WindowAnswer window = null;
            BridgeResponse response = CommandReceipts.Once(CommandUtil.ContextFor(null), key, () =>
            {
                Interaction interaction = Answerable(interactionId);
                AgentLog.About("Answer '" + interaction.Subject + "'", interaction.Selected);
                Dictionary<string, object> data = Dto.Obj(Dto.Field("interactionId", interaction.Id));
                if (cancel)
                {
                    Interactions.Cancel(interaction, page);
                    AgentLog.Done("Closed '" + interaction.Subject + "' without an answer", interaction.Selected);
                    data["cancelled"] = true;
                    return new CommandResult(true, data);
                }
                AimList aims = body.Aims();
                if (interaction.Dialog.View != null)
                {
                    Interactions.RequireInputs(interaction.Dialog, body.Value, input);
                    window = new WindowAnswer(interaction, page, body.Option, input, aims, key);
                    window.Ask();
                    return new CommandResult(true, window.Data);
                }
                Action choose;
                DialogOption chosen = Interactions.Prepare(interaction, page, body.Option, body.Value, input, out choose);
                ActionOrigin origin = Interactions.OriginOf(interaction, chosen);
                if (!origin.IsMod)
                {
                    origin.Irreversible = origin.Irreversible ?? SiteLanding(interaction, chosen);
                }
                string answered = chosen.Text + input.Suffix();
                data["answered"] = answered;
                data["origin"] = origin.Mod;
                Press.Execute(data, origin, interaction.Tool, interaction.Subject, interaction.Selected, aims, choose, () => Interactions.Settle(interaction), interaction);
                Press.Report(data, "Answered \"" + answered + "\" (" + interaction.Subject + ")", interaction.Selected);
                return new CommandResult(true, data);
            });
            if (window != null)
            {
                Func<BridgeResponse> answeredNow = response.Rebuild;
                response.Rebuild = () => window.Reply(answeredNow);
            }
            return response;
        }

        // commit_launch has asked for its own agreement already.
        private static string SiteLanding(Interaction interaction, DialogOption chosen)
        {
            bool menu = interaction.Dialog.Kind == DialogAdapter.MenuKind && interaction.Dialog.Callback != null;
            return menu && interaction.Tool != LaunchService.CommitTool ? Irreversible.SiteLanding(interaction.Dialog.Callback(chosen)) : null;
        }

        private static string[] One(string text)
        {
            return text == null ? null : new[] { text };
        }

        private static Interaction Answerable(string interactionId)
        {
            Interaction interaction = Interactions.Find(interactionId);
            if (interaction == null)
            {
                throw new CommandException(HttpStatus.NotFound, "No dialog '" + interactionId + "'. get_events lists the dialogs agents have open.");
            }
            if (!BridgeRuntime.Access.AllowsTool(interaction.Tool))
            {
                throw new CommandException(HttpStatus.Forbidden, "Answering this dialog needs " + interaction.Tool + " to be on in RimMCP settings.");
            }
            string withheld = OpenWindowService.Withheld(interaction);
            if (withheld != null)
            {
                throw new CommandException(HttpStatus.Forbidden, withheld);
            }
            return interaction;
        }

        private static Letter WaitingLetter(int letterId)
        {
            Letter letter = Find.LetterStack.LettersListForReading.FirstOrDefault(each => each.ID == letterId && each.CanShowInLetterStack);
            if (letter == null)
            {
                throw new CommandException(HttpStatus.NotFound, "Letter " + letterId + " is not waiting: it was answered, dismissed, or expired. get_events lists the letters waiting.");
            }
            return letter;
        }

        // For a letter answered in a window of its own: the window comes back as a dialog.
        private static CommandResult OpenLetter(int letterId, AnswerLetterBody body)
        {
            if (body.Dismiss == true || !string.IsNullOrEmpty(body.Option))
            {
                throw new CommandException(HttpStatus.BadRequest, "Give open on its own, without option or dismiss.");
            }
            Letter letter = WaitingLetter(letterId);
            string label = letter.Label.ToString().StripTags();
            AgentLog.About("Open the letter '" + label + "'", letter.lookTargets);
            if (!EventReadService.OpensForAgents(letter))
            {
                throw new CommandException(HttpStatus.Conflict, "'" + label + "' " + (letter is ChoiceLetter ? "has its options in get_events; give option." : EventReadService.LeftToPlayer(letter)));
            }
            ActionOrigin origin = GameActions.Of(new[] { letter.GetType() });
            Press.Check(origin);
            List<Window> before = FollowUps.Snapshot();
            letter.OpenLetter();
            Dictionary<string, object> data = Dto.Obj(Dto.Field("letterId", letterId), Dto.Field("opened", true));
            AgentLog.Done("Opened the letter '" + label + "'", letter.lookTargets);
            FollowUps.Report(data, "answer_letter", label, FollowUps.OpenedSince(before), origin: origin);
            return new CommandResult(true, data);
        }

        private static CommandResult AnswerLetter(int letterId, AnswerLetterBody body)
        {
            Letter letter = WaitingLetter(letterId);
            string label = letter.Label.ToString().StripTags();
            AgentLog.About((body.Dismiss == true ? "Dismiss" : "Answer") + " the letter '" + label + "'", letter.lookTargets);
            AgentLog.Decision();
            if (body.Dismiss == true)
            {
                if (!string.IsNullOrEmpty(body.Option))
                {
                    throw new CommandException(HttpStatus.BadRequest, "Give option or dismiss, not both.");
                }
                if (!letter.CanDismissWithRightClick)
                {
                    throw new CommandException(HttpStatus.Conflict, "'" + label + "' cannot be dismissed; it needs one of its options.");
                }
                Find.LetterStack.RemoveLetter(letter);
                AgentLog.Done("Dismissed the letter '" + label + "'", letter.lookTargets);
                return new CommandResult(true, Dto.Obj(Dto.Field("letterId", letterId), Dto.Field("dismissed", true)));
            }
            if (string.IsNullOrEmpty(body.Option))
            {
                throw new CommandException(HttpStatus.BadRequest, "Give option (an id from the letter's options in get_events), or dismiss: true.");
            }
            ChoiceLetter choiceLetter = letter as ChoiceLetter;
            if (choiceLetter == null)
            {
                throw new CommandException(HttpStatus.Conflict, "'" + label + "' " + EventReadService.LeftToPlayer(letter));
            }
            List<LetterChoice> choices = LetterChoices.Of(choiceLetter);
            if (!LetterChoices.Answerable(choices))
            {
                throw new CommandException(HttpStatus.Conflict, "'" + label + "' has no choices to answer; dismiss it instead.");
            }
            if (string.IsNullOrEmpty(body.Revision))
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'revision' is required: the letter's revision from get_events.");
            }
            if (body.Revision != LetterChoices.Revision(GameContext.LoadId, letter, choices))
            {
                throw new CommandException(HttpStatus.Conflict, "The options of '" + label + "' changed since they were read; read them again with get_events.");
            }
            LetterChoice chosen = choices.FirstOrDefault(choice => choice.Id == body.Option);
            if (chosen == null)
            {
                throw new CommandException(HttpStatus.BadRequest, "'" + label + "' has no option '" + body.Option + "'; its options are " + string.Join(", ", choices.Select(choice => choice.Id).ToArray()) + ".");
            }
            if (chosen.DisabledReason != null)
            {
                throw new CommandException(HttpStatus.Conflict, "'" + chosen.Text + "' is unavailable: " + chosen.DisabledReason);
            }

            Press.Check(GameActions.Of(new[] { letter.GetType() }));
            List<Window> before = FollowUps.Snapshot();
            letter.OpenLetter();
            List<Window> opened = FollowUps.OpenedSince(before);
            Interaction interaction;
            ActionOrigin origin;
            Action choose;
            try
            {
                DialogAdapter dialog = opened.OfType<Dialog_NodeTree>().Select(DialogAdapter.For).FirstOrDefault(each => each != null);
                if (dialog == null)
                {
                    throw new CommandException(HttpStatus.Conflict, "'" + label + "' opens its own window, which agents cannot answer yet; it is left to the player.");
                }
                DialogOption option = dialog.Options().FirstOrDefault(each => each.Index == chosen.Index);
                if (option == null || option.Text != chosen.Text || option.DisabledReason != chosen.DisabledReason)
                {
                    throw new CommandException(HttpStatus.Conflict, "The options of '" + label + "' changed as it opened; read them again with get_events.");
                }
                origin = GameActions.Of(new[] { letter.GetType(), GameActions.OriginType(dialog.Callback(option)) });
                Press.Check(origin);
                interaction = Interactions.Start("answer_letter", label, dialog, null, origin);
                Interactions.Prepare(interaction, interaction.Page, option.Id, null, DialogInput.None, out choose);
            }
            catch
            {
                foreach (Window window in opened)
                {
                    window.Close(false);
                }
                throw;
            }
            Dictionary<string, object> data = Dto.Obj(
                Dto.Field("letterId", letterId),
                Dto.Field("answered", chosen.Text),
                Dto.Field("origin", origin.Mod));
            Press.Execute(data, origin, "answer_letter", label, null, AimList.None, choose, () => Interactions.Settle(interaction), interaction);
            Press.Report(data, "Chose \"" + chosen.Text + "\" for '" + label + "'", letter.lookTargets);
            data["letterWaiting"] = Find.LetterStack.LettersListForReading.Contains(letter);
            return new CommandResult(true, data);
        }

        private static CommandResult RespondToQuest(int questId, string action, RespondToQuestBody body)
        {
            Quest quest = Find.QuestManager.QuestsListForReading.FirstOrDefault(each => each.id == questId && !each.hidden && !each.hiddenInUI);
            if (quest == null)
            {
                throw new CommandException(HttpStatus.NotFound, "Quest " + questId + " is not in the Quests tab. list_quests lists them.");
            }
            if (action == "accept")
            {
                return AcceptQuest(quest, body);
            }
            if (body.Reward.HasValue || !string.IsNullOrEmpty(body.Accepter))
            {
                throw new CommandException(HttpStatus.BadRequest, "reward and accepter are only for accepting a quest.");
            }
            bool dismiss = action == "dismiss";
            AgentLog.About((dismiss ? "Dismiss" : "Restore") + " the quest '" + quest.name + "'");
            AgentLog.Decision();
            if (quest.Historical)
            {
                throw new CommandException(HttpStatus.Conflict, "'" + quest.name + "' has ended; only quests on offer or active can be dismissed or restored.");
            }
            if (quest.dismissed == dismiss)
            {
                AgentLog.NoChange("The quest '" + quest.name + "' was already " + (dismiss ? "dismissed" : "in the Quests tab"));
                return new CommandResult(false, Dto.Obj(Dto.Field("questId", quest.id), Dto.Field("dismissed", dismiss), Dto.Field("alreadySatisfied", true)));
            }
            // Subquests too, as the Quests tab does.
            quest.dismissed = dismiss;
            foreach (Quest subquest in quest.GetSubquests())
            {
                subquest.dismissed = dismiss;
            }
            AgentLog.Done((dismiss ? "Dismissed" : "Restored") + " the quest '" + quest.name + "'");
            return new CommandResult(true, Dto.Obj(Dto.Field("questId", quest.id), Dto.Field("dismissed", dismiss)));
        }

        // The reward is chosen only once the quest is accepted.
        private static CommandResult AcceptQuest(Quest quest, RespondToQuestBody body)
        {
            AgentLog.About("Accept the quest '" + quest.name + "'");
            AgentLog.Decision();
            RequireOnOffer(quest);
            QuestPart_Choice choice = quest.PartsListForReading.OfType<QuestPart_Choice>().FirstOrDefault();
            QuestPart_Choice.Choice reward = ChosenReward(quest, choice, body.Reward);
            bool needsAccepter = reward == null ? quest.RequiresAccepter : QuestWorldReadService.ChoiceNeedsAccepter(quest, choice, reward);
            Pawn accepter = needsAccepter ? NamedAccepter(quest, body.Accepter) : NoAccepter(quest, body.Accepter);

            Action accept = () => Accept(quest, choice, reward, accepter);
            string warning = needsAccepter ? RoyalFavorWarning(quest, accepter) : null;
            if (warning != null)
            {
                return AskAboutFavor(quest, accepter, warning, accept);
            }
            accept();
            return Accepted(quest, accepter, reward);
        }

        private static void RequireOnOffer(Quest quest)
        {
            if (quest.State != QuestState.NotYetAccepted)
            {
                throw new CommandException(HttpStatus.Conflict, "'" + quest.name + "' is not on offer: it is " + quest.State + ".");
            }
            AcceptanceReport report = CanAccept(quest);
            if (!report.Accepted)
            {
                throw new CommandException(HttpStatus.Conflict, "'" + quest.name + "' cannot be accepted" + (string.IsNullOrEmpty(report.Reason) ? "." : ": " + report.Reason.StripTags()));
            }
        }

        // Null when the quest has no rewards to choose from.
        private static QuestPart_Choice.Choice ChosenReward(Quest quest, QuestPart_Choice choice, int? reward)
        {
            if (choice == null && reward.HasValue)
            {
                throw new CommandException(HttpStatus.BadRequest, "'" + quest.name + "' has no reward choices; leave out reward.");
            }
            if (choice == null)
            {
                return null;
            }
            if (!reward.HasValue)
            {
                throw new CommandException(HttpStatus.BadRequest, "'" + quest.name + "' is accepted for one of its rewardChoices; give reward, its index from list_quests.");
            }
            int index = reward.Value;
            if (index < 0 || index >= choice.choices.Count || choice.choices[index].rewards.Count == 0)
            {
                throw new CommandException(HttpStatus.BadRequest, "'" + quest.name + "' has no reward choice " + index + ". list_quests lists its rewardChoices.");
            }
            return choice.choices[index];
        }

        private static Pawn NamedAccepter(Quest quest, string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                throw new CommandException(HttpStatus.BadRequest, "'" + quest.name + "' needs a colonist to accept it; give accepter, one of its accepters in list_quests.");
            }
            Pawn accepter = PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists_NoSuspended
                .FirstOrDefault(pawn => pawn.HasId(id));
            if (accepter == null)
            {
                throw new CommandException(HttpStatus.NotFound, "No free colonist '" + id + "'.");
            }
            if (!QuestUtility.CanPawnAcceptQuest(accepter, quest))
            {
                throw new CommandException(HttpStatus.Conflict, ReadUtil.PawnName(accepter) + " cannot accept '" + quest.name + "': they do not meet its requirements.");
            }
            return accepter;
        }

        private static Pawn NoAccepter(Quest quest, string id)
        {
            if (!string.IsNullOrEmpty(id))
            {
                throw new CommandException(HttpStatus.BadRequest, "'" + quest.name + "' needs no accepter; leave out accepter.");
            }
            return null;
        }

        private static void Accept(Quest quest, QuestPart_Choice choice, QuestPart_Choice.Choice reward, Pawn by)
        {
            // Checked again when the player confirms the game's question, in case the offer moved on.
            if (quest.State != QuestState.NotYetAccepted || !CanAccept(quest) || by != null && !QuestUtility.CanPawnAcceptQuest(by, quest))
            {
                Messages.Message("MessageCannotAcceptQuest".Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }
            if (reward != null)
            {
                choice.Choose(reward);
            }
            quest.Accept(by);
            if (by != null)
            {
                Messages.Message("MessageQuestAccepted".Translate(by, quest.name), by, MessageTypeDefOf.TaskCompletion, false);
            }
            AgentLog.Done("Accepted the quest '" + quest.name + "'" + (by == null ? "" : " with " + ReadUtil.PawnName(by)), by);
        }

        private static CommandResult AskAboutFavor(Quest quest, Pawn accepter, string warning, Action accept)
        {
            List<Window> before = FollowUps.Snapshot();
            Find.WindowStack.Add(new Dialog_MessageBox(warning, "Confirm".Translate(), accept, "GoBack".Translate()));
            Dictionary<string, object> data = Dto.Obj(
                Dto.Field("questId", quest.id),
                Dto.Field("accepted", false),
                Dto.Field("asking", "The game asks before giving royal favor to " + ReadUtil.PawnName(accepter) + "; answer with answer_dialog."));
            AgentLog.Done("Asked to confirm accepting the quest '" + quest.name + "'", accepter);
            FollowUps.Report(data, "respond_to_quest", quest.name, FollowUps.OpenedSince(before));
            return new CommandResult(false, data);
        }

        private static CommandResult Accepted(Quest quest, Pawn accepter, QuestPart_Choice.Choice reward)
        {
            Dictionary<string, object> data = Dto.Obj(
                Dto.Field("questId", quest.id),
                Dto.Field("accepted", true),
                Dto.Field("state", quest.State.ToString()));
            if (accepter != null)
            {
                data["accepter"] = Dto.Obj(Dto.Field("id", ReadUtil.ThingId(accepter)), Dto.Field("name", ReadUtil.PawnName(accepter)));
            }
            if (reward != null)
            {
                data["reward"] = QuestWorldReadService.Rewards(reward);
            }
            return new CommandResult(true, data);
        }

        private static string RoyalFavorWarning(Quest quest, Pawn pawn)
        {
            QuestPart_GiveRoyalFavor favor = quest.PartsListForReading.OfType<QuestPart_GiveRoyalFavor>().FirstOrDefault();
            if (favor == null || !favor.giveToAccepter || pawn == null || pawn.skills == null)
            {
                return null;
            }
            List<Trait> conceited = RoyalTitleUtility.GetConceitedTraits(pawn).ToList();
            List<Trait> psylink = RoyalTitleUtility.GetTraitsAffectingPsylinkNegatively(pawn).ToList();
            bool noSocial = pawn.skills.GetSkill(SkillDefOf.Social).TotallyDisabled;
            bool noPsylink = !pawn.HasPsylink && psylink.Count > 0;
            if (!noSocial && conceited.Count == 0 && !noPsylink)
            {
                return null;
            }
            NamedArgument who = pawn.Named("PAWN");
            NamedArgument faction = favor.faction.Named("FACTION");
            TaggedString text = "QuestGivesRoyalFavor".Translate(who, faction);
            if (noSocial)
            {
                text += "\n\n" + "RoyalIncapableOfSocial".Translate(who, faction);
            }
            if (conceited.Count > 0)
            {
                text += "\n\n" + "RoyalWithConceitedTrait".Translate(who, faction, conceited.Select(trait => trait.Label).ToCommaList(true));
            }
            if (noPsylink)
            {
                text += "\n\n" + "RoyalWithTraitAffectingPsylinkNegatively".Translate(who, faction, psylink.Select(trait => trait.Label).ToCommaList(true));
            }
            text += "\n\n" + "WantToContinue".Translate();
            return text;
        }

        internal static void RequireGame()
        {
            if (Current.ProgramState != ProgramState.Playing || Current.Game == null)
            {
                throw new CommandException(HttpStatus.Conflict, "No game is loaded.");
            }
        }

        private static int ParseId(string text, string field)
        {
            int id;
            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out id))
            {
                throw new CommandException(HttpStatus.BadRequest, "Field '" + field + "' must be a whole number.");
            }
            return id;
        }

        [DataContract]
        private sealed class AnswerLetterBody
        {
            [DataMember(Name = "option")]
            public string Option { get; set; }

            [DataMember(Name = "revision")]
            public string Revision { get; set; }

            [DataMember(Name = "dismiss")]
            public bool? Dismiss { get; set; }

            [DataMember(Name = "open")]
            public bool? Open { get; set; }

            [DataMember(Name = "requestId")]
            public string RequestId { get; set; }
        }

        [DataContract]
        private sealed class RespondToQuestBody
        {
            [DataMember(Name = "action")]
            public string Action { get; set; }

            [DataMember(Name = "reward")]
            public int? Reward { get; set; }

            [DataMember(Name = "accepter")]
            public string Accepter { get; set; }

            [DataMember(Name = "requestId")]
            public string RequestId { get; set; }
        }

        [DataContract]
        private sealed class AnswerDialogBody : AimedBody
        {
            [DataMember(Name = "page")]
            public int? Page { get; set; }

            [DataMember(Name = "option")]
            public string Option { get; set; }

            [DataMember(Name = "value")]
            public int? Value { get; set; }

            [DataMember(Name = "cancel")]
            public bool? Cancel { get; set; }

            [DataMember(Name = "picks")]
            public string[] Picks { get; set; }

            [DataMember(Name = "names")]
            public string[] Names { get; set; }

            [DataMember(Name = "rolePawns")]
            public string[] RolePawns { get; set; }

            [DataMember(Name = "spectatorIds")]
            public string[] SpectatorIds { get; set; }

            [DataMember(Name = "label")]
            public string Label { get; set; }

            [DataMember(Name = "set")]
            public string Set { get; set; }

            [DataMember(Name = "requestId")]
            public string RequestId { get; set; }
        }
    }
}
