using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RiMCP.Util;
using Verse;
using static RiMCP.Util.GameText;

namespace RiMCP.Command
{
    // The window that names a baby, an animal, a mech or a colonist. Accepting does what its Accept
    // button does, which lives in its drawing code.
    internal static class PawnNameDialog
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly Type Base = typeof(Dialog_NamePawn);
        private static readonly Type Row = Base.GetNestedType("NameContext", BindingFlags.NonPublic);
        private static readonly FieldInfo PawnField = Base.GetField("pawn", Instance);
        private static readonly FieldInfo Rows = Base.GetField("names", Instance);
        private static readonly MethodInfo BuildName = Base.GetMethod("BuildName", Instance);
        private static readonly PropertyInfo BuildTitle = Base.GetProperty("CurPawnTitle", Instance);
        private static readonly FieldInfo Shown = Row?.GetField("current", Instance);
        private static readonly FieldInfo Limit = Row?.GetField("maximumNameLength", Instance);
        private static readonly FieldInfo Editable = Row?.GetField("editable", Instance);
        private static readonly FieldInfo Box = Row?.GetField("textboxName", Instance);
        private static readonly FieldInfo Suggestions = Row?.GetField("suggestedNames", Instance);

        // What each text box is, by the game's name for it.
        private static readonly Dictionary<string, string> Roles = new Dictionary<string, string>
        {
            { "FirstName", "first" },
            { "NickName", "nick" },
            { "LastName", "last" },
            { "BackstoryTitle", "title" }
        };

        public static DialogAdapter For(Dialog_NamePawn dialog)
        {
            if (dialog == null || !Complete())
            {
                return null;
            }
            return NamingDialog.Adapter(new NamingWindow
            {
                Window = dialog,
                Question = () => "Name " + Clean(Named(dialog).LabelShortCap) + " (" + Clean(Named(dialog).KindLabel) + ").",
                Fields = () => Fields(dialog),
                Refusal = names => Refusal(dialog, names),
                Accept = names => Accept(dialog, names),
                CanCancel = true
            });
        }

        private static bool Complete()
        {
            return PawnField != null && Rows != null && BuildName != null && BuildTitle != null && Shown != null && Limit != null &&
                Editable != null && Box != null && Suggestions != null;
        }

        private static Pawn Named(Dialog_NamePawn dialog)
        {
            return (Pawn)PawnField.GetValue(dialog);
        }

        private static List<object> RowsOf(Dialog_NamePawn dialog)
        {
            return ((IEnumerable)Rows.GetValue(dialog)).Cast<object>().ToList();
        }

        private static List<NameField> Fields(Dialog_NamePawn dialog)
        {
            return RowsOf(dialog).Select(row => new NameField
            {
                Role = Role((string)Box.GetValue(row)),
                Value = ((string)Shown.GetValue(row) ?? "").Trim(),
                MaxLength = (int)Limit.GetValue(row),
                Locked = !(bool)Editable.GetValue(row),
                Suggested = (Suggestions.GetValue(row) as List<string>)?.ToArray()
            }).ToList();
        }

        private static string Role(string box)
        {
            string role;
            return Roles.TryGetValue(box, out role) ? role : box;
        }

        private static void Fill(Dialog_NamePawn dialog, string[] names)
        {
            List<object> rows = RowsOf(dialog);
            for (int i = 0; i < rows.Count; i++)
            {
                Shown.SetValue(rows[i], names[i]);
            }
        }

        // The text boxes take no other characters, and the window then asks whether the name built is valid.
        private static string Refusal(Dialog_NamePawn dialog, string[] names)
        {
            string odd = names.Except(Fields(dialog).Select(field => field.Value)).FirstOrDefault(name => !CharacterCardUtility.ValidNameRegex.IsMatch(name));
            if (odd != null)
            {
                return "'" + odd + "' has a character the game doesn't take in a name.";
            }
            string[] before = RowsOf(dialog).Select(row => (string)Shown.GetValue(row)).ToArray();
            Fill(dialog, names);
            bool valid = ((Name)Reflect.Call(BuildName, dialog)).IsValid;
            Fill(dialog, before);
            return valid ? null : Clean("NameInvalid".Translate().Resolve());
        }

        private static void Accept(Dialog_NamePawn dialog, string[] names)
        {
            Fill(dialog, names);
            Pawn pawn = Named(dialog);
            pawn.Name = (Name)Reflect.Call(BuildName, dialog);
            if (pawn.story != null)
            {
                pawn.story.Title = (string)BuildTitle.GetValue(dialog, null);
            }
            Find.WindowStack.TryRemove(dialog);
            Messages.Message(GainsName(pawn), pawn, MessageTypeDefOf.PositiveEvent, historical: false);
            pawn.babyNamingDeadline = -1;
        }

        private static string GainsName(Pawn pawn)
        {
            string nick = pawn.Name.ToStringShort;
            if (pawn.RaceProps.Animal || pawn.RaceProps.IsMechanoid)
            {
                return (pawn.RaceProps.Animal ? "AnimalGainsName" : "MechGainsName").Translate(nick);
            }
            return "PawnGainsName".Translate(nick, pawn.story.Title, pawn.Named("PAWN")).AdjustedFor(pawn);
        }
    }
}
