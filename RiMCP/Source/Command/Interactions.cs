using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RiMCP.Read;
using UnityEngine;
using Verse;
using RiMCP.Util;
using static RiMCP.Util.GameText;

namespace RiMCP.Command
{
    internal sealed class DialogOption
    {
        public readonly string Id;
        public readonly int Index;
        public readonly string Text;
        public readonly string DisabledReason;

        public DialogOption(string id, int index, string text, string disabledReason)
        {
            Id = id;
            Index = index;
            Text = text;
            DisabledReason = disabledReason;
        }

        public bool SameAs(DialogOption other)
        {
            return other != null && other.Index == Index && other.Text == Text && other.DisabledReason == DisabledReason;
        }

        public object ToDto()
        {
            return Dto.Obj(Dto.Field("id", Id), Dto.Field("text", Text), Dto.Field("disabledReason", DisabledReason));
        }
    }

    internal sealed class DialogAdapter
    {
        public const string MenuKind = "menu";
        private static readonly FieldInfo CurNode = typeof(Dialog_NodeTree).GetField("curNode", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo NodeTitle = typeof(Dialog_NodeTree).GetField("title", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo InteractiveAt = typeof(Dialog_NodeTree).GetField("makeInteractiveAtTime", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly MethodInfo Activate = typeof(DiaOption).GetMethod("Activate", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly PropertyInfo DelayExpired = typeof(Dialog_MessageBox).GetProperty("InteractionDelayExpired", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo MenuOptions = typeof(FloatMenu).GetField("options", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo MenuTitle = typeof(FloatMenu).GetField("title", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo SliderValue = typeof(Dialog_Slider).GetField("curValue", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo SliderConfirm = typeof(Dialog_Slider).GetField("confirmAction", BindingFlags.Instance | BindingFlags.NonPublic);

        // Windows with an adapter in a file of its own; each gives null for any other window.
        private static readonly Func<Window, DialogAdapter>[] OwnFiles =
        {
            window => NamingDialog.Supports(window) ? NamingDialog.For((RimWorld.Dialog_GiveName)window) : null,
            window => RitualDialog.For(window as RimWorld.Dialog_BeginLordJob),
            window => PawnNameDialog.For(window as Dialog_NamePawn),
            window => RenameDialog.For(window),
            window => GrowthDialog.For(window as RimWorld.Dialog_GrowthMomentChoices),
            window => DryadCasteDialog.For(window as RimWorld.Dialog_ChangeDryadCaste),
            window => WanderersDialog.For(window as RimWorld.Dialog_ChooseNewWanderers)
        };

        public string Kind;
        // Null for an inspect tab, whose window comes and goes with the drawing.
        public Window Window;
        public Func<bool> IsOpen;
        public Func<object> PageKey;
        public Func<string> Title;
        public Func<string> Question;
        public Func<List<DialogOption>> Options;
        public Func<DialogOption, string> NotReady;
        public Func<bool> CanCancel;
        public Action<DialogOption> Choose;
        public Action Cancel;
        public Func<bool> Covered;
        public int? Min;
        public int? Max;
        public Action<int> SetValue;
        public Func<DialogOption, Delegate> Callback;
        // Answers that ran, whoever chose them, so a player's answer that leaves the dialog where it
        // was still shows. Null where every answer closes the dialog or moves it on.
        public Func<int> Activations;
        public Action Arm;
        // Inputs the window shows besides its options, such as the names a naming window offers.
        public Func<object> Fields;
        // The answer inputs the window takes, by their names in answer_dialog; null when none.
        // InputRefusal and Fill run on every answer to such a window, whether it gives any or not.
        public string[] Takes;
        public Func<DialogOption, DialogInput, string> InputRefusal;
        public Action<DialogInput> Fill;
        // For a window known only by what it draws; null for every other kind.
        public WindowView View;
        // Run around each press an agent makes in the window; null for most.
        public Action Pressing;
        public Action Pressed;

        // A window of any other kind stops the clock, or is a menu that waits for its answer.
        public bool HoldsClock
        {
            get { return View == null || Window != null && Window.forcePause; }
        }

        public static DialogAdapter For(Window window)
        {
            Dialog_NodeTree tree = window as Dialog_NodeTree;
            if (tree != null && CurNode != null && Activate != null)
            {
                return NodeTree(tree);
            }
            Dialog_MessageBox box = window as Dialog_MessageBox;
            if (box != null)
            {
                return MessageBox(box);
            }
            FloatMenu menu = window as FloatMenu;
            if (menu != null && MenuOptions != null)
            {
                return Menu(menu);
            }
            Dialog_Slider slider = window as Dialog_Slider;
            if (slider != null && SliderValue != null && SliderConfirm != null)
            {
                return Slider(slider);
            }
            return GameWindow(window);
        }

        private static DialogAdapter GameWindow(Window window)
        {
            RimWorld.Dialog_Trade trade = window as RimWorld.Dialog_Trade;
            if (trade != null)
            {
                return TradeWindow.For(trade);
            }
            return OwnFiles.Select(adapt => adapt(window)).FirstOrDefault(dialog => dialog != null);
        }

        // For a window an agent's call opened: read by what it draws when no adapter knows it, and at
        // least closed when it can't be read.
        public static DialogAdapter ForOpened(Window window)
        {
            return For(window) ?? WindowDialog.For(window) ?? (WindowDialog.Bar(window) == null ? Closable(window) : null);
        }

        // A window that stops the clock and can't be read, as without Harmony: it can at least be
        // closed, as Escape would. Why: docs/DESIGN.md#trade-windows
        public static DialogAdapter Closable(Window window)
        {
            if (!window.forcePause || !window.closeOnCancel)
            {
                return null;
            }
            string name = window.GetType().Name;
            return new DialogAdapter
            {
                Kind = "window",
                Window = window,
                IsOpen = () => Find.WindowStack.IsOpen(window),
                PageKey = () => window,
                Title = () => Clean(window.optionalTitle),
                Question = () => "Agents cannot fill in this window (" + name + "). Close it, or leave it to the player.",
                Options = () => new List<DialogOption> { new DialogOption("close", 0, "Close", null) },
                NotReady = option => null,
                CanCancel = () => true,
                Choose = option => window.Close(),
                Cancel = () => window.Close(),
                Covered = () => Covers(window)
            };
        }

        private static DialogAdapter Slider(Dialog_Slider slider)
        {
            return new DialogAdapter
            {
                Kind = "count",
                Window = slider,
                IsOpen = () => Find.WindowStack.IsOpen(slider),
                PageKey = () => slider,
                Title = () => null,
                Question = () => Clean(slider.textGetter((int)SliderValue.GetValue(slider))),
                Options = () => new List<DialogOption> { new DialogOption("ok", 0, Clean("OK".Translate().ToString()), null) },
                NotReady = option => null,
                CanCancel = () => true,
                Min = slider.from,
                Max = slider.to,
                SetValue = value => SliderValue.SetValue(slider, value),
                Choose = option =>
                {
                    int value = (int)SliderValue.GetValue(slider);
                    slider.Close();
                    ((Action<int>)SliderConfirm.GetValue(slider))(value);
                },
                Cancel = () => slider.Close(),
                Covered = () => Covers(slider),
                Callback = option => SliderConfirm.GetValue(slider) as Delegate
            };
        }

        private static DialogAdapter NodeTree(Dialog_NodeTree dialog)
        {
            Func<DiaNode> node = () => (DiaNode)CurNode.GetValue(dialog);
            Dictionary<DiaOption, Action> originals = new Dictionary<DiaOption, Action>();
            int activations = 0;
            return new DialogAdapter
            {
                Kind = "dialog",
                Window = dialog,
                IsOpen = () => Find.WindowStack.IsOpen(dialog),
                PageKey = () => node(),
                Title = () => Clean(NodeTitle == null ? null : NodeTitle.GetValue(dialog) as string) ?? CommsCalls.Title(dialog),
                Question = () => Clean(node().text.Resolve()),
                // Info card links only look at something.
                Options = () => node().options
                    .Select((option, index) => new { option, index })
                    .Where(each => each.option != null && each.option.hyperlink.def == null)
                    .Select(each => new DialogOption((each.index + 1).ToString(), each.index, LetterChoices.Text(each.option),
                        CommsCalls.DisabledReason(LetterChoices.Text(each.option), each.option.disabled, each.option.disabledReason)))
                    .ToList(),
                NotReady = option => InteractiveAt != null && Time.realtimeSinceStartup < (float)InteractiveAt.GetValue(dialog) ? "The dialog is not taking answers yet; try again in a moment." : null,
                CanCancel = () => dialog.closeOnCancel,
                Choose = option => Reflect.Call(Activate, node().options[option.Index]),
                Cancel = () => dialog.Close(),
                Covered = () => Covers(dialog),
                Callback = option =>
                {
                    DiaOption chosen = node().options[option.Index];
                    Action original;
                    return originals.TryGetValue(chosen, out original) ? original : chosen.action;
                },
                Activations = () => activations,
                Arm = () =>
                {
                    foreach (DiaOption option in node().options.Where(each => each != null && each.action != null && !originals.ContainsKey(each)).ToList())
                    {
                        Action original = option.action;
                        originals[option] = original;
                        option.action = () =>
                        {
                            activations++;
                            original();
                        };
                    }
                }
            };
        }

        private static DialogAdapter MessageBox(Dialog_MessageBox box)
        {
            int activations = 0;
            Dictionary<string, Action> originals = new Dictionary<string, Action>
            {
                { "a", box.buttonAAction },
                { "b", box.buttonBAction },
                { "c", box.buttonCAction }
            };
            Func<Action, Action> counted = original => original == null ? null : (Action)(() =>
            {
                activations++;
                original();
            });
            box.buttonAAction = counted(box.buttonAAction);
            box.buttonBAction = counted(box.buttonBAction);
            box.buttonCAction = counted(box.buttonCAction);
            box.acceptAction = counted(box.acceptAction);
            box.cancelAction = counted(box.cancelAction);
            return new DialogAdapter
            {
                Kind = "confirmation",
                Window = box,
                IsOpen = () => Find.WindowStack.IsOpen(box),
                PageKey = () => box,
                Title = () => Clean(box.title),
                Question = () => Clean(box.text.Resolve()),
                Options = () =>
                {
                    List<DialogOption> buttons = new List<DialogOption> { new DialogOption("a", 0, Clean(box.buttonAText), null) };
                    if (box.buttonBText != null)
                    {
                        buttons.Add(new DialogOption("b", 1, Clean(box.buttonBText), null));
                    }
                    if (box.buttonCText != null)
                    {
                        buttons.Add(new DialogOption("c", 2, Clean(box.buttonCText), null));
                    }
                    return buttons;
                },
                NotReady = option => option.Id == "a" && DelayExpired != null && !(bool)DelayExpired.GetValue(box, null) ? "That button is still counting down; try again in a moment." : null,
                CanCancel = () => box.cancelAction != null || box.closeOnCancel,
                Choose = option =>
                {
                    Action action = option.Id == "a" ? box.buttonAAction : option.Id == "b" ? box.buttonBAction : box.buttonCAction;
                    if (action != null)
                    {
                        action();
                    }
                    if (option.Id != "c" || box.buttonCClose)
                    {
                        box.Close();
                    }
                },
                Cancel = () =>
                {
                    if (box.cancelAction != null)
                    {
                        box.cancelAction();
                    }
                    box.Close();
                },
                Covered = () => Covers(box),
                Callback = option => originals[option.Id],
                Activations = () => activations
            };
        }

        private static DialogAdapter Menu(FloatMenu menu)
        {
            // Otherwise the menu vanishes as soon as the mouse is away from it.
            menu.vanishIfMouseDistant = false;
            Func<List<FloatMenuOption>> options = () => (List<FloatMenuOption>)MenuOptions.GetValue(menu);
            return new DialogAdapter
            {
                Kind = MenuKind,
                Window = menu,
                IsOpen = () => Find.WindowStack.IsOpen(menu),
                PageKey = () => menu,
                Title = () => Clean(MenuTitle == null ? null : MenuTitle.GetValue(menu) as string),
                Question = () => null,
                Options = () => options().Select((option, index) => new DialogOption((index + 1).ToString(), index, Clean(option.Label), option.Disabled ? "Unavailable." : null)).ToList(),
                NotReady = option => null,
                CanCancel = () => true,
                Choose = option =>
                {
                    options()[option.Index].Chosen(menu.givesColonistOrders, menu);
                    Find.WindowStack.TryRemove(menu);
                },
                Cancel = () => menu.Cancel(),
                Covered = () => Covers(menu),
                Callback = option => options()[option.Index].action
            };
        }

        internal static bool Covers(Window window)
        {
            List<Window> windows = Find.WindowStack.Windows.ToList();
            int index = windows.IndexOf(window);
            return index >= 0 && windows.Skip(index + 1).Any(above => above.absorbInputAroundWindow);
        }
    }

    internal sealed class Interaction
    {
        public const string Open = "open";
        public const string Answered = "answered";
        public const string AnsweredByPlayer = "answeredByPlayer";
        public const string Closed = "closed";
        public const string Cancelled = "cancelled";
        public const string Revoked = "revoked";
        public const string Ended = "ended";

        public string Id;
        public string Tool;
        public string Subject;
        public ActionOrigin Origin;
        public Thing Selected;
        // Leads to nearly every other window, so that it takes every tool to be on.
        public bool ReachesAll;
        public object Game;
        public DialogAdapter Dialog;
        public int Page;
        public object PageKey;
        public List<DialogOption> Options;
        public int Seen;
        public string State = Open;
        public string Reason;
    }

    // Dialogs agents' calls opened. Every question shown, or shown again with changed options, is a
    // new page whose number is never reused, so an answer naming the page it read can never answer a
    // later question with the same buttons.
    internal static class Interactions
    {
        public const int MaxKept = 32;
        private static readonly List<Interaction> kept = new List<Interaction>();
        private static int lastId;
        private static int lastPage;

        public static List<Interaction> OpenNow
        {
            get
            {
                Update();
                return kept.Where(interaction => interaction.State == Interaction.Open).ToList();
            }
        }

        public static Interaction Start(string tool, string subject, DialogAdapter dialog, Thing selected = null, ActionOrigin origin = null)
        {
            Interaction interaction = new Interaction { ReachesAll = WindowAccess.ReachesAll(tool, dialog.Window, null), Id = "dialog-" + (++lastId), Tool = tool, Subject = subject, Origin = origin, Game = Current.Game, Dialog = dialog, Selected = selected };
            NewPage(interaction);
            kept.Add(interaction);
            while (kept.Count > MaxKept)
            {
                Interaction finished = kept.FirstOrDefault(each => each.State != Interaction.Open);
                if (finished == null)
                {
                    break;
                }
                kept.Remove(finished);
            }
            return interaction;
        }

        public static Interaction Find(string id)
        {
            return kept.FirstOrDefault(interaction => interaction.Id == id);
        }

        public static bool Owns(Window window)
        {
            return OwnerOf(window) != null;
        }

        public static Interaction OwnerOf(Window window)
        {
            return kept.FirstOrDefault(interaction => interaction.State == Interaction.Open && interaction.Dialog.Window == window);
        }

        public static void Update()
        {
            // A load empties the old world while this still runs. What was open is settled once it is done.
            if (LongEventHandler.AnyEventNowOrWaiting)
            {
                return;
            }
            foreach (Interaction interaction in kept.Where(each => each.State == Interaction.Open).ToList())
            {
                Observe(interaction);
            }
        }

        public static void Observe(Interaction interaction)
        {
            if (interaction.State != Interaction.Open)
            {
                return;
            }
            DialogAdapter dialog = interaction.Dialog;
            if (!ReferenceEquals(Current.Game, interaction.Game))
            {
                End(interaction, Interaction.Ended, "Another game was loaded, so the dialog no longer applies.");
            }
            else if (!dialog.IsOpen())
            {
                End(interaction, Interaction.Closed, "The dialog was closed before the agent answered it.");
            }
            else if (!ReferenceEquals(dialog.PageKey(), interaction.PageKey) || dialog.Activations != null && dialog.Activations() != interaction.Seen)
            {
                End(interaction, Interaction.AnsweredByPlayer, "The player answered the dialog.");
            }
            else if (!Same(interaction.Options, dialog.Options()))
            {
                NewPage(interaction);
            }
        }

        public static void Revoke(Func<Interaction, bool> which, string reason)
        {
            foreach (Interaction interaction in kept.Where(each => each.State == Interaction.Open && which(each)).ToList())
            {
                End(interaction, Interaction.Revoked, reason + " The dialog is left to the player.");
            }
        }

        // A mod's press stays a mod's through every answer; otherwise the answer's own code decides.
        public static ActionOrigin OriginOf(Interaction interaction, DialogOption option)
        {
            if (interaction.Origin != null && interaction.Origin.IsMod)
            {
                return interaction.Origin;
            }
            Delegate code = interaction.Dialog.Callback == null ? null : interaction.Dialog.Callback(option);
            ActionOrigin origin = GameActions.Of(new[] { GameActions.OriginType(code) });
            if (origin.Type == null)
            {
                return interaction.Origin ?? new ActionOrigin();
            }
            // A launch asks where to land in a menu. commit_launch has asked for its own agreement already.
            origin.Irreversible = interaction.Dialog.Kind == DialogAdapter.MenuKind && interaction.Tool != LaunchService.CommitTool ? Irreversible.Arrival(LaunchFlight.ArrivalType(code)) : null;
            return origin;
        }

        // The option returned is the one showing now, checked against the page it was read from.
        public static DialogOption Prepare(Interaction interaction, int page, string optionId, int? value, DialogInput input, out Action choose)
        {
            Require(interaction, page);
            DialogAdapter dialog = interaction.Dialog;
            RequireInputs(dialog, value, input);
            DialogOption read = interaction.Options.FirstOrDefault(option => option.Id == optionId);
            if (read == null)
            {
                throw new CommandException(HttpStatus.BadRequest, "Page " + page + " has no option '" + optionId + "'; its options are " + string.Join(", ", interaction.Options.Select(option => option.Id).ToArray()) + ".");
            }
            DialogOption now = dialog.Options().FirstOrDefault(option => option.Id == optionId);
            if (!read.SameAs(now))
            {
                NewPage(interaction);
                throw new CommandException(HttpStatus.Conflict, "The options on page " + page + " changed since they were read; the dialog is now on page " + interaction.Page + ". Read it again with get_events.");
            }
            if (now.DisabledReason != null)
            {
                throw new CommandException(HttpStatus.Conflict, "'" + now.Text + "' is unavailable: " + now.DisabledReason);
            }
            string notReady = dialog.NotReady(now) ?? dialog.InputRefusal?.Invoke(now, input);
            if (notReady != null)
            {
                throw new CommandException(HttpStatus.Conflict, notReady);
            }
            if (interaction.Selected != null && !interaction.Selected.Spawned)
            {
                throw new CommandException(HttpStatus.Conflict, interaction.Selected.LabelShortCap.StripTags() + ", which this dialog belongs to, is gone.");
            }
            choose = () =>
            {
                if (value.HasValue)
                {
                    dialog.SetValue(value.Value);
                }
                dialog.Fill?.Invoke(input);
                dialog.Choose(now);
            };
            return now;
        }

        // Only what this dialog takes, and a count dialog's value always.
        internal static void RequireInputs(DialogAdapter dialog, int? value, DialogInput input)
        {
            if (dialog.SetValue == null && value.HasValue)
            {
                throw new CommandException(HttpStatus.BadRequest, "This dialog takes no value.");
            }
            if (dialog.SetValue != null && (!value.HasValue || value < dialog.Min || value > dialog.Max))
            {
                throw new CommandException(HttpStatus.BadRequest, "Give value, a count from " + dialog.Min + " to " + dialog.Max + ".");
            }
            string unwanted = input.Unwanted(dialog.Takes);
            if (unwanted != null)
            {
                throw new CommandException(HttpStatus.BadRequest, "This dialog takes no " + unwanted + ".");
            }
        }

        // After an answer ran, or failed partway: it was the agent's, not the player's.
        public static void Settle(Interaction interaction)
        {
            DialogAdapter dialog = interaction.Dialog;
            if (dialog.Activations != null)
            {
                interaction.Seen = dialog.Activations();
            }
            dialog.Pressed?.Invoke();
            if (dialog.IsOpen())
            {
                NewPage(interaction);
            }
            else
            {
                End(interaction, Interaction.Answered, null);
            }
        }

        public static void Cancel(Interaction interaction, int page)
        {
            Require(interaction, page);
            if (!interaction.Dialog.CanCancel())
            {
                throw new CommandException(HttpStatus.Conflict, "This dialog cannot be closed without an answer; choose one of its options.");
            }
            interaction.Dialog.Cancel();
            End(interaction, Interaction.Cancelled, null);
        }

        // For a reply about something else, such as the time: a window known by what it draws is only named.
        public static object Mention(Interaction interaction)
        {
            Dictionary<string, object> dialog = DescribeNow(interaction);
            if (interaction.State == Interaction.Open)
            {
                interaction.Dialog.View?.Mention(dialog);
            }
            return dialog;
        }

        // A window known by what it draws is read again for the reply, which then fills this in.
        public static object Describe(Interaction interaction)
        {
            Dictionary<string, object> dialog = Shown(interaction);
            if (interaction.State == Interaction.Open && interaction.Dialog.View != null)
            {
                interaction.Dialog.View.Refresh(() =>
                {
                    Observe(interaction);
                    dialog.Clear();
                    foreach (KeyValuePair<string, object> field in Shown(interaction))
                    {
                        dialog[field.Key] = field.Value;
                    }
                });
            }
            return dialog;
        }

        private static Dictionary<string, object> Shown(Interaction interaction)
        {
            Dictionary<string, object> dialog = DescribeNow(interaction);
            if (interaction.State == Interaction.Open)
            {
                interaction.Dialog.View?.Describe(dialog);
            }
            return dialog;
        }

        private static Dictionary<string, object> DescribeNow(Interaction interaction)
        {
            bool open = interaction.State == Interaction.Open;
            return Dto.Obj(
                Dto.Field("interactionId", interaction.Id),
                Dto.Field("tool", interaction.Tool),
                Dto.Field("subject", interaction.Subject),
                Dto.Field("kind", interaction.Dialog.Kind),
                Dto.Field("origin", interaction.Origin != null ? interaction.Origin.Mod : null),
                Dto.Field("state", interaction.State),
                Dto.Field("reason", interaction.Reason),
                Dto.Field("page", open ? (object)interaction.Page : null),
                Dto.Field("title", open ? interaction.Dialog.Title() : null),
                Dto.Field("question", open ? interaction.Dialog.Question() : null),
                Dto.Field("options", open ? interaction.Options.Select(option => option.ToDto()).ToArray() : null),
                Dto.Field("fields", open && interaction.Dialog.Fields != null ? interaction.Dialog.Fields() : null),
                Dto.Field("valueRange", open && interaction.Dialog.SetValue != null ? new[] { interaction.Dialog.Min, interaction.Dialog.Max } : null),
                Dto.Field("canCancel", open ? (object)interaction.Dialog.CanCancel() : null));
        }

        // Update ends the open ones of another game first.
        public static void ForgetOtherGames()
        {
            kept.RemoveAll(interaction => !ReferenceEquals(interaction.Game, Current.Game) && interaction.State != Interaction.Open);
        }

        internal static void Reset()
        {
            kept.Clear();
        }

        internal static void Require(Interaction interaction, int page)
        {
            Observe(interaction);
            if (interaction.State != Interaction.Open)
            {
                throw new CommandException(HttpStatus.Conflict, interaction.Reason ?? "The dialog is " + interaction.State + ".");
            }
            if (page != interaction.Page)
            {
                throw new CommandException(HttpStatus.Conflict, "Page " + page + " is no longer showing; the dialog is on page " + interaction.Page + ".");
            }
            if (interaction.Dialog.Covered != null && interaction.Dialog.Covered())
            {
                throw new CommandException(HttpStatus.Conflict, "Another window is open above this dialog; answer or close that first.");
            }
        }

        private static void NewPage(Interaction interaction)
        {
            DialogAdapter dialog = interaction.Dialog;
            if (dialog.Arm != null)
            {
                dialog.Arm();
            }
            interaction.Page = ++lastPage;
            interaction.PageKey = dialog.PageKey();
            interaction.Options = dialog.Options();
            if (dialog.Activations != null)
            {
                interaction.Seen = dialog.Activations();
            }
        }

        private static bool Same(List<DialogOption> read, List<DialogOption> now)
        {
            return read.Count == now.Count && read.Zip(now, (a, b) => a.Id == b.Id && a.SameAs(b)).All(same => same);
        }

        private static void End(Interaction interaction, string state, string reason)
        {
            interaction.State = state;
            interaction.Reason = reason;
            AgentLog.Finish(interaction.Id,
                state == Interaction.Answered || state == Interaction.AnsweredByPlayer ? Outcomes.Done : Outcomes.Cancelled,
                null,
                state == Interaction.Answered ? "Answered." : state == Interaction.Cancelled ? "Cancelled." : reason);
        }
    }
}
