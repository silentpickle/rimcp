using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;
using RiMCP.Util;
using static RiMCP.Util.GameText;

namespace RiMCP.Command
{
    // A window that asks for one or more names, whatever they name.
    internal sealed class NamingWindow
    {
        public Window Window;
        public Func<string> Question;
        public Func<List<NameField>> Fields;
        // The window's own reason not to take these names, or null.
        public Func<string[], string> Refusal;
        // Gives the names and closes the window, as its OK button does.
        public Action<string[]> Accept;
        public bool CanCancel;
        // Set only where a test stands in for the window stack.
        public Func<bool> IsOpen;
        public Func<bool> Covered;
    }

    // The game's naming windows (faction, settlement, both, or a gravship), and what every naming window
    // shares as a dialog. Their OK button lives in IMGUI drawing code, so accepting repeats what that
    // button does: trim the names, ask the window's own validators, then call its own Named and
    // NamedSecond and close it.
    internal static class NamingDialog
    {
        public const string Kind = "naming";
        public const string AcceptId = "accept";

        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly Type Base = typeof(Dialog_GiveName);
        private static readonly FieldInfo CurName = Base.GetField("curName", Instance);
        private static readonly FieldInfo CurSecondName = Base.GetField("curSecondName", Instance);
        private static readonly FieldInfo UseSecondName = Base.GetField("useSecondName", Instance);
        private static readonly FieldInfo SuggestingPawn = Base.GetField("suggestingPawn", Instance);
        private static readonly FieldInfo NameMessageKey = Base.GetField("nameMessageKey", Instance);
        private static readonly FieldInfo SecondNameMessageKey = Base.GetField("secondNameMessageKey", Instance);
        private static readonly FieldInfo InvalidNameMessageKey = Base.GetField("invalidNameMessageKey", Instance);
        private static readonly FieldInfo InvalidSecondNameMessageKey = Base.GetField("invalidSecondNameMessageKey", Instance);
        private static readonly FieldInfo GainedNameMessageKey = Base.GetField("gainedNameMessageKey", Instance);
        private static readonly PropertyInfo FirstCharLimit = Base.GetProperty("FirstCharLimit", Instance);
        private static readonly PropertyInfo SecondCharLimit = Base.GetProperty("SecondCharLimit", Instance);
        private static readonly MethodInfo IsValidName = Base.GetMethod("IsValidName", Instance);
        private static readonly MethodInfo IsValidSecondName = Base.GetMethod("IsValidSecondName", Instance);
        private static readonly MethodInfo Named = Base.GetMethod("Named", Instance);
        private static readonly MethodInfo NamedSecond = Base.GetMethod("NamedSecond", Instance);

        // What each window's two names are, by the window's type name.
        private static readonly Dictionary<string, string[]> Roles = new Dictionary<string, string[]>
        {
            { "Dialog_NamePlayerFactionAndSettlement", new[] { "faction", "settlement" } },
            { "Dialog_NamePlayerFaction", new[] { "faction", null } },
            { "Dialog_NamePlayerSettlement", new[] { "settlement", null } },
            { "Dialog_NamePlayerGravship", new[] { "gravship", null } }
        };
        private static readonly string[] GenericRoles = { "name", "secondName" };

        // Everything outside the window itself, so tests can stand in for the window stack.
        internal sealed class Host
        {
            public Func<bool> IsOpen;
            public Func<bool> Covered;
            public Action Close;
            public Action<string> Notify;
            public Func<string, object[], string> Translate;
        }

        public static bool Supports(Window window)
        {
            return window is Dialog_GiveName && ReflectionComplete();
        }

        public static DialogAdapter For(Dialog_GiveName dialog)
        {
            return For(dialog, GameHost(dialog));
        }

        internal static DialogAdapter For(Dialog_GiveName dialog, Host host)
        {
            return Adapter(new NamingWindow
            {
                Window = dialog,
                Question = () => Prompt(dialog, host),
                Fields = () => Fields(dialog),
                Refusal = names => Refusal(dialog, host, names),
                Accept = names => Accept(dialog, host, names),
                IsOpen = host.IsOpen,
                Covered = host.Covered
            });
        }

        // An answer without names takes the ones shown.
        internal static DialogAdapter Adapter(NamingWindow naming)
        {
            string[] chosen = null;
            return new DialogAdapter
            {
                Kind = Kind,
                Window = naming.Window,
                IsOpen = naming.IsOpen ?? (() => Find.WindowStack.IsOpen(naming.Window)),
                PageKey = () => naming.Window,
                Title = () => null,
                Question = naming.Question,
                Options = () => new List<DialogOption> { AcceptOption(naming.Fields()) },
                NotReady = option => null,
                CanCancel = () => naming.CanCancel,
                Choose = option => naming.Accept(chosen),
                Cancel = () => naming.Window.Close(),
                Covered = naming.Covered ?? (() => DialogAdapter.Covers(naming.Window)),
                Fields = () => naming.Fields().Select(field => field.ToDto()).ToArray(),
                Takes = new[] { DialogInput.NamesField },
                InputRefusal = (option, input) => NameRules.Refusal(naming.Fields(), input.Names) ??
                    naming.Refusal(NameRules.Chosen(naming.Fields(), input.Names)),
                Fill = input => chosen = NameRules.Chosen(naming.Fields(), input.Names)
            };
        }

        // The names shown now, with their roles and the window's length limits.
        private static List<NameField> Fields(Dialog_GiveName dialog)
        {
            string[] roles = RolesOf(dialog);
            var fields = new List<NameField> { new NameField { Role = roles[0], Value = Current(dialog), MaxLength = (int)FirstCharLimit.GetValue(dialog, null) } };
            if (UsesSecond(dialog))
            {
                fields.Add(new NameField { Role = roles[1], Value = CurrentSecond(dialog), MaxLength = (int)SecondCharLimit.GetValue(dialog, null) });
            }
            return fields;
        }

        // The names are part of the option's text, so a name the player edits makes a new page and an
        // answer read from the old one is refused.
        private static DialogOption AcceptOption(List<NameField> fields)
        {
            string shown = string.Join(" and ", fields.Select(field => "\"" + field.Value + "\""));
            return new DialogOption(AcceptId, 0, "OK: accept " + shown + ", or the names given", null);
        }

        // Null when the game would take the names; otherwise its own refusal message.
        private static string Refusal(Dialog_GiveName dialog, Host host, string[] names)
        {
            if (!Valid(IsValidName, dialog, names[0]))
            {
                return Message(host, InvalidNameMessageKey, dialog, "The game refuses this name.");
            }
            if (names.Length > 1 && !Valid(IsValidSecondName, dialog, names[1]))
            {
                return Message(host, InvalidSecondNameMessageKey, dialog, "The game refuses the second name.");
            }
            return null;
        }

        private static void Accept(Dialog_GiveName dialog, Host host, string[] names)
        {
            Reflect.Call(Named, dialog, names[0]);
            if (names.Length > 1)
            {
                Reflect.Call(NamedSecond, dialog, names[1]);
            }
            host.Notify(Translated(host, GainedNameMessageKey, dialog, names.Cast<object>().ToArray()));
            host.Close();
        }

        private static string Prompt(Dialog_GiveName dialog, Host host)
        {
            Pawn pawn = SuggestingPawn.GetValue(dialog) as Pawn;
            if (pawn == null)
            {
                return null;
            }
            string first = Translated(host, NameMessageKey, dialog, pawn.LabelShort, pawn);
            if (!UsesSecond(dialog))
            {
                return Clean(first);
            }
            return Clean(first + "\n\n" + Translated(host, SecondNameMessageKey, dialog, pawn.LabelShort, pawn));
        }

        private static string Message(Host host, FieldInfo key, Dialog_GiveName dialog, string fallback)
        {
            string text = Translated(host, key, dialog);
            return string.IsNullOrEmpty(text) ? fallback : Clean(text);
        }

        private static string Translated(Host host, FieldInfo key, Dialog_GiveName dialog, params object[] args)
        {
            string name = key.GetValue(dialog) as string;
            return string.IsNullOrEmpty(name) ? null : host.Translate(name, args);
        }

        private static bool Valid(MethodInfo check, Dialog_GiveName dialog, string name)
        {
            return (bool)Reflect.Call(check, dialog, name);
        }

        // As the OK button does, names are trimmed before they are checked and given.
        private static string Current(Dialog_GiveName dialog)
        {
            return (CurName.GetValue(dialog) as string)?.Trim();
        }

        private static string CurrentSecond(Dialog_GiveName dialog)
        {
            return (CurSecondName.GetValue(dialog) as string)?.Trim();
        }

        private static bool UsesSecond(Dialog_GiveName dialog)
        {
            return (bool)UseSecondName.GetValue(dialog);
        }

        private static string[] RolesOf(Dialog_GiveName dialog)
        {
            string[] roles;
            return Roles.TryGetValue(dialog.GetType().Name, out roles) ? roles : GenericRoles;
        }

        private static Host GameHost(Dialog_GiveName dialog)
        {
            return new Host
            {
                IsOpen = () => Find.WindowStack.IsOpen(dialog),
                Covered = () => DialogAdapter.Covers(dialog),
                Close = () => Find.WindowStack.TryRemove(dialog),
                Notify = text => Messages.Message(text, MessageTypeDefOf.TaskCompletion, historical: false),
                Translate = (key, args) => TranslateKey(key, args)
            };
        }

        private static string TranslateKey(string key, object[] args)
        {
            // Positional, as the window's own implicit conversions pass them.
            NamedArgument[] named = Array.ConvertAll(args, arg => new NamedArgument(arg, null));
            return key.Translate(named).CapitalizeFirst().ToString();
        }

        private static bool ReflectionComplete()
        {
            return CurName != null && CurSecondName != null && UseSecondName != null && SuggestingPawn != null
                && FirstCharLimit != null && SecondCharLimit != null && IsValidName != null && IsValidSecondName != null
                && Named != null && NamedSecond != null && NameMessageKey != null && SecondNameMessageKey != null
                && InvalidNameMessageKey != null && InvalidSecondNameMessageKey != null && GainedNameMessageKey != null;
        }
    }
}
