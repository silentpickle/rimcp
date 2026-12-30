using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Read;
using Verse;

namespace RiMCP.Command
{
    // An operation waiting while the game asks something, with the dialogs it opened. The operation
    // owns them: if it stops, or the question goes stale (the setup or the file changed), the
    // dialogs close, so an old question can no longer load a save or move a setup on. Where agents
    // may answer (Unattended game setup), answer_confirmation presses the button a click would, and is
    // refused once the question is stale. Main thread only.
    internal static class Confirmations
    {
        private static int asked;

        // kind and message describe the question; stale returns why it no longer applies, or null;
        // hold runs every frame while waiting, such as keeping the game paused.
        public static IEnumerable<string> Await(Operation operation, List<Window> asking, string kind, string message, Func<bool> proceeded, Func<string> stale, Action hold = null, params Dto.JsonField[] details)
        {
            string id = "confirm-" + (++asked);
            Dialog_MessageBox box = asking.OfType<Dialog_MessageBox>().FirstOrDefault();
            Dialog_ModMismatch mods = asking.OfType<Dialog_ModMismatch>().FirstOrDefault();
            bool answerable = BridgeRuntime.UnattendedSetup && (box != null || mods != null);
            Dictionary<string, object> confirmation = Dto.Obj(
                Dto.Field("confirmationId", id),
                Dto.Field("kind", kind),
                Dto.Field("message", message ?? Question(box, mods)),
                Dto.Field("answeredBy", answerable ? "agent" : "player"),
                Dto.Field("dialogs", asking.Select(window => window.GetType().Name).ToArray()));
            foreach (Dto.JsonField field in details.Where(field => field.Value != null))
            {
                confirmation[field.Name] = field.Value;
            }
            Func<string> refusal = () => Ended(operation) ?? stale();
            GuardAccepting(asking, refusal);
            operation.State = Operation.AwaitingConfirmation;
            operation.ConfirmationId = id;
            operation.Confirmation = confirmation;
            operation.Answer = answerable ? accept => Answer(box, mods, accept, refusal) : (Func<bool, string>)null;
            try
            {
                while (asking.Any(Find.WindowStack.IsOpen) && !proceeded())
                {
                    InterruptIfStale(stale);
                    hold?.Invoke();
                    yield return "awaitingConfirmation";
                }
            }
            finally
            {
                Withdraw(operation, asking);
            }
        }

        // What the dialog asks, in its own words when it has any.
        private static string Question(Dialog_MessageBox box, Dialog_ModMismatch mods)
        {
            if (box != null)
            {
                return box.text.ToString().StripTags();
            }
            return mods != null ? "The file was made with a different mod list. Accepting loads it anyway; declining goes back." : "The game is asking before it goes on.";
        }

        // Why the operation can no longer take an answer, or null.
        private static string Ended(Operation operation)
        {
            if (operation.Done)
            {
                return "The operation has ended, so its question no longer applies.";
            }
            bool stopping = operation.CancelRequested != null || operation.RevokeRequested != null;
            return stopping ? "The operation is stopping, so its question no longer applies." : null;
        }

        // Every way of accepting checks first, right before it acts: the dialog's buttons and Enter
        // key, the mod list dialog's Load anyway, and answer_confirmation. A stop asked for, or a
        // stale question, refuses it, even before the operation's next step.
        private static void GuardAccepting(List<Window> asking, Func<string> refusal)
        {
            foreach (Dialog_MessageBox each in asking.OfType<Dialog_MessageBox>())
            {
                each.buttonAAction = Guard(each.buttonAAction, refusal);
                each.acceptAction = Guard(each.acceptAction, refusal);
            }
            foreach (Dialog_ModMismatch each in asking.OfType<Dialog_ModMismatch>())
            {
                SetupController.Set(each, "loadAction", Guard((Action)SetupController.Get(each, "loadAction"), refusal));
            }
        }

        // As the button does: its action, then the dialog closes. Why it was refused, or null.
        private static string Answer(Dialog_MessageBox box, Dialog_ModMismatch mods, bool accept, Func<string> refusal)
        {
            string reason = refusal();
            if (reason != null)
            {
                return reason;
            }
            Action action = box != null ? BoxAction(box, accept) : ModsAction(mods, accept);
            action?.Invoke();
            (box ?? (Window)mods).Close();
            return null;
        }

        private static Action BoxAction(Dialog_MessageBox box, bool accept)
        {
            return accept ? box.buttonAAction : box.buttonBAction;
        }

        // The mod list dialog's accept is Load anyway, and its decline Go back, which only closes it.
        private static Action ModsAction(Dialog_ModMismatch mods, bool accept)
        {
            return accept ? (Action)SetupController.Get(mods, "loadAction") : null;
        }

        private static void InterruptIfStale(Func<string> stale)
        {
            string reason = stale();
            if (reason != null)
            {
                throw new OperationEnded(Operation.Interrupted, reason);
            }
        }

        // Dialogs still open when the operation stops or the question goes stale close with it.
        private static void Withdraw(Operation operation, List<Window> asking)
        {
            foreach (Window window in asking.Where(Find.WindowStack.IsOpen).ToList())
            {
                window.Close(false);
            }
            if (operation.Done)
            {
                return;
            }
            operation.State = Operation.Running;
            operation.Confirmation = null;
            operation.ConfirmationId = null;
            operation.Answer = null;
        }

        private static Action Guard(Action action, Func<string> refusal)
        {
            if (action == null)
            {
                return null;
            }
            return () =>
            {
                string reason = refusal();
                if (reason != null)
                {
                    Messages.Message(reason, MessageTypeDefOf.RejectInput, false);
                    return;
                }
                action();
            };
        }

        // A setup question goes stale once the setup changes from the revision it was asked at.
        public static Func<string> SetupUnchanged(int revision)
        {
            return () =>
            {
                SetupController.Observe();
                return SetupController.Revision != revision ? "The setup changed while the game was asking, so the question was withdrawn." : null;
            };
        }
    }
}
