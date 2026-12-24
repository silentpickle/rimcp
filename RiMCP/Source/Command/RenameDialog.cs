using System;
using System.Collections.Generic;
using System.Reflection;
using RiMCP.Util;
using Verse;
using static RiMCP.Util.GameText;

namespace RiMCP.Command
{
    // The one-line rename window, whatever it renames: an area, a zone, a storage group, a pen, a bill, a
    // policy or a gravship. All of them share the generic base Dialog_Rename.
    internal static class RenameDialog
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        public static DialogAdapter For(Window window)
        {
            Type rename = RenameBase(window?.GetType());
            if (rename == null)
            {
                return null;
            }
            FieldInfo shown = rename.GetField("curName", Instance);
            PropertyInfo limit = rename.GetProperty("MaxNameLength", Instance);
            MethodInfo isValid = rename.GetMethod("NameIsValid", Instance);
            FieldInfo renaming = rename.GetField("renaming", Instance);
            MethodInfo onRenamed = rename.GetMethod("OnRenamed", Instance);
            if (shown == null || limit == null || isValid == null || renaming == null || onRenamed == null)
            {
                return null;
            }
            return NamingDialog.Adapter(new NamingWindow
            {
                Window = window,
                Question = () => Clean("Rename".Translate().Resolve()),
                Fields = () => new List<NameField>
                {
                    // The text box takes one character less than the limit it is given.
                    new NameField { Role = "name", Value = (string)shown.GetValue(window) ?? "", MaxLength = (int)limit.GetValue(window, null) - 1 }
                },
                Refusal = names => Refusal((AcceptanceReport)Reflect.Call(isValid, window, names[0])),
                Accept = names =>
                {
                    if (renaming.GetValue(window) is IRenameable thing)
                    {
                        thing.RenamableLabel = names[0];
                    }
                    Reflect.Call(onRenamed, window, names[0]);
                    Find.WindowStack.TryRemove(window);
                },
                CanCancel = true
            });
        }

        internal static Type RenameBase(Type window)
        {
            for (Type each = window; each != null; each = each.BaseType)
            {
                if (each.IsGenericType && each.GetGenericTypeDefinition() == typeof(Dialog_Rename<>))
                {
                    return each;
                }
            }
            return null;
        }

        private static string Refusal(AcceptanceReport report)
        {
            if (report.Accepted)
            {
                return null;
            }
            return Clean(string.IsNullOrEmpty(report.Reason) ? "NameIsInvalid".Translate().Resolve() : report.Reason);
        }
    }
}
