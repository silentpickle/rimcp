using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RiMCP.Bridge;
using RiMCP.Read;
using UnityEngine;
using Verse;
using static RiMCP.Util.GameText;

namespace RiMCP.Command
{
    // One answer to a window known by what it draws: checked now, given at the window's next turn to
    // draw, and read back at the one after. Why: docs/DESIGN.md#any-window
    internal sealed class WindowAnswer
    {
        public static readonly string[] Takes = { DialogInput.LabelField, DrawnValue.Field };

        private const string StateField = "state";
        private const string Unfinished = "The answer failed partway; the game's log says why. It may have partly run.";
        private static readonly FieldInfo LiveMessages = typeof(Messages).GetField("liveMessages", BindingFlags.Static | BindingFlags.NonPublic);
        private static int lastId;

        private readonly Interaction interaction;
        private readonly int page;
        private readonly string id;
        private readonly string label;
        private readonly string set;
        private readonly AimList aims;
        private readonly RequestKey key;
        private readonly string logKey = "windowAnswer-" + (++lastId);
        private DrawnPage read;
        private string refusal;
        private int refusalStatus;

        public readonly Dictionary<string, object> Data;

        public WindowAnswer(Interaction interaction, int page, string id, DialogInput input, AimList aims, RequestKey key)
        {
            this.interaction = interaction;
            this.page = page;
            this.id = id;
            label = input.Label?[0];
            set = input.Set?[0];
            this.aims = aims;
            this.key = key;
            Data = Dto.Obj(Dto.Field("interactionId", interaction.Id));
        }

        private WindowView View
        {
            get { return interaction.Dialog.View; }
        }

        // Refuses what can be refused from the page the agent read, and asks for the window's turn.
        public void Ask()
        {
            Interactions.Require(interaction, page);
            read = View.Page;
            if (read == null)
            {
                throw new CommandException(HttpStatus.Conflict, "This window has not been read yet; read it with get_dialog.");
            }
            DrawnControl control = Check(read);
            string origin = Origin().Mod;
            Data["answered"] = control.Text;
            Data["set"] = set;
            Data["origin"] = origin;
            Data[StateField] = "waiting: RimWorld has not drawn the window since. Read it with get_dialog before answering again.";
            foreach (string field in Data.Where(each => each.Value == null).Select(each => each.Key).ToList())
            {
                Data.Remove(field);
            }
            string failure = DrawPatches.Install();
            if (failure != null)
            {
                throw new CommandException(HttpStatus.Conflict, failure);
            }
            AgentLog.WaitFor(logKey, "Answered \"" + control.Text + "\"" + (set == null ? "" : " with " + set) + " (" + interaction.Subject + ")");
            WindowTurns.Ask(View.Handle, Give, reason => Refuse(HttpStatus.Conflict, reason + " Nothing was pressed."));
        }

        // The reply, once the window has had its turn or time ran out.
        public BridgeResponse Reply(Func<BridgeResponse> answered)
        {
            return refusal == null ? answered() : BridgeResponse.Error(refusalStatus, refusal);
        }

        private void Give(Window window, GUI.WindowFunction draw)
        {
            refusal = Unfinished;
            refusalStatus = HttpStatus.InternalServerError;
            try
            {
                GiveNow(window, draw);
            }
            catch (BridgeException no)
            {
                Refuse(no.StatusCode, no.Message);
                return;
            }
            refusal = null;
            Data.Remove(StateField);
            AgentLog.Finish(logKey, Outcomes.Done);
        }

        private void GiveNow(Window window, GUI.WindowFunction draw)
        {
            Interactions.Require(interaction, page);
            DrawnPage now = WindowPasses.Read(window, draw, read.PagesRead);
            View.Took(now);
            Interactions.Observe(interaction);
            if (now == null)
            {
                throw new CommandException(HttpStatus.Forbidden, WindowDialog.HoldsSettings);
            }
            if (!now.Matches(read))
            {
                throw new CommandException(HttpStatus.Conflict, "The window changed since page " + page + " was read; it is now on page " + interaction.Page + ". Read it again with get_dialog.");
            }
            DrawnControl control = Check(now);
            string swapped = DrawnPage.Swapped(read.Find(id), control);
            if (swapped != null)
            {
                throw new CommandException(HttpStatus.Conflict, swapped);
            }
            Data["line"] = control.HasTwin ? control.Line : null;
            if (control.Kind == DrawnControl.Tick && control.Value == set)
            {
                Data["alreadySatisfied"] = true;
                return;
            }
            List<Message> before = Shown();
            interaction.Dialog.Pressing?.Invoke();
            Press.Execute(Data, Origin(), interaction.Tool, interaction.Subject, interaction.Selected, aims, () =>
            {
                if (!WindowPasses.Answer(window, draw, control.Mark, set))
                {
                    throw new CommandException(HttpStatus.Conflict, "The window did not draw '" + control.Text + "' again, so nothing was pressed. Read it again with get_dialog.");
                }
                PressAgain(window, draw, control);
            });
            string[] said = Shown().Except(before).Select(message => Clean(message.text)).ToArray();
            if (said.Length > 0)
            {
                Data["messages"] = said;
            }
            LookAgain(now);
        }

        // A press clears a box that is partly ticked, whatever was asked; a second one ticks it.
        private void PressAgain(Window window, GUI.WindowFunction draw, DrawnControl control)
        {
            if (control.Kind != DrawnControl.Tick || control.Value != DrawnControl.TickPart || set != DrawnControl.TickOn || !window.IsOpen)
            {
                return;
            }
            DrawnControl cleared = WindowPasses.Read(window, draw, read.PagesRead)?.Find(id);
            if (cleared?.Mark != null && cleared.Value == DrawnControl.TickOff)
            {
                WindowPasses.Answer(window, draw, cleared.Mark, set);
            }
        }

        private void LookAgain(DrawnPage before)
        {
            // A new page at once, so that another answer to this one is refused.
            Interactions.Settle(interaction);
            if (!View.Handle.IsOpen)
            {
                Data["closed"] = true;
                return;
            }
            Data["page"] = interaction.Page;
            WindowTurns.Ask(View.Handle, (window, draw) => Look(before, WindowPasses.Read(window, draw)), Unseen);
        }

        private void Look(DrawnPage before, DrawnPage after)
        {
            View.Took(after);
            Interactions.Observe(interaction);
            Data["page"] = interaction.Page;
            if (after == null)
            {
                Data["unread"] = WindowDialog.HoldsSettings;
                return;
            }
            object changes = DrawnChanges.Of(before, after);
            Data[changes == null ? "unchanged" : "changes"] = changes ?? "Pressed; nothing the window writes reads differently.";
            string now = after.Find(id)?.Value;
            if (before.Find(id).Kind == DrawnControl.Tick && now != null && now != set)
            {
                Data["notTaken"] = "The box now reads '" + now + "', not '" + set + "'.";
            }
        }

        // Pressed, but the window had no turn to show what came of it.
        private void Unseen(string reason)
        {
            if (!View.Handle.IsOpen)
            {
                Interactions.Settle(interaction);
                Data.Remove("page");
                Data["closed"] = true;
                return;
            }
            View.Missed(reason);
            Data["unread"] = reason;
        }

        // The control asked for, on this page and fit to take the answer.
        private DrawnControl Check(DrawnPage shown)
        {
            DrawnControl control = shown.Find(id);
            if (control == null)
            {
                throw new CommandException(HttpStatus.BadRequest, "Page " + page + " has no control '" + id + "'. Read the window again with get_dialog.");
            }
            if (label == null)
            {
                throw new CommandException(HttpStatus.BadRequest, "Give label, the control's text exactly as it was read, so that nothing else is pressed. This one now reads '" + control.Text + "'.");
            }
            if (label != control.Text)
            {
                throw new CommandException(HttpStatus.Conflict, "'" + id + "' now reads '" + control.Text + "', not '" + label + "'. Read the window again with get_dialog.");
            }
            if (control.DisabledReason != null || GameActions.DevelopmentOnly(control.Text))
            {
                throw new CommandException(HttpStatus.Conflict, "'" + control.Text + "' is unavailable. " + (GameActions.DevelopmentOnly(control.Text) ? GameActions.DevelopmentButton : ""));
            }
            string no = DrawnValue.Refusal(control, set);
            if (no != null)
            {
                throw new CommandException(HttpStatus.BadRequest, no);
            }
            return control;
        }

        private ActionOrigin Origin()
        {
            if (interaction.Origin != null && interaction.Origin.IsMod)
            {
                return interaction.Origin;
            }
            return GameActions.Of(new[] { View.Handle.Drawer });
        }

        private void Refuse(int status, string reason)
        {
            refusal = reason;
            refusalStatus = status;
            CommandReceipts.Forget(key);
            AgentLog.Finish(logKey, Outcomes.Refused, null, reason);
        }

        private static List<Message> Shown()
        {
            return ((IEnumerable<Message>)LiveMessages.GetValue(null)).ToList();
        }
    }
}
