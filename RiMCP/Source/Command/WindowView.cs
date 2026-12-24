using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RiMCP.Read;
using RiMCP.Util;
using UnityEngine;

namespace RiMCP.Command
{
    // What an agent last saw of a window that has no adapter of its own, and the way to look again.
    internal sealed class WindowView
    {
        // A reply that only mentions the window shows this much of it, so that it fits the default reply
        // size with room to spare; get_dialog pages through the rest.
        private const int ShownBytes = 2400;
        private const string More = "get_dialog lists the rest; search narrows it.";
        // How long a look is good for: long enough to build one reply from it.
        private const float FreshSeconds = 0.5f;

        public readonly WindowHandle Handle;
        public DrawnPage Page { get; private set; }
        // Every control, so that a page is told from the next by the controls on it.
        public List<DialogOption> Options { get; private set; } = new List<DialogOption>();
        // Why the last look failed, or null.
        private string unread;
        private float lookedAt = float.NegativeInfinity;

        // When something last happened that may have changed what windows show.
        private static float changedAt = float.NegativeInfinity;

        public WindowView(WindowHandle handle)
        {
            Handle = handle;
        }

        public void Took(DrawnPage page)
        {
            Page = page;
            Options = page == null ? new List<DialogOption>()
                : page.Controls.Select((control, index) => new DialogOption(control.Id, index, control.HasTwin ? control.Text + " (" + control.Line + ")" : control.Text, control.DisabledReason)).ToList();
            unread = page == null ? WindowDialog.HoldsSettings : null;
            lookedAt = Time.realtimeSinceStartup;
        }

        public void Missed(string reason)
        {
            unread = reason;
            lookedAt = Time.realtimeSinceStartup;
        }

        // Every window has to be looked at again: something was pressed, or an agent asks to see one now.
        public static void Outdate()
        {
            changedAt = Time.realtimeSinceStartup;
        }

        // Looks again at the window's next turn, unless it was read for this same reply.
        public void Refresh(Action looked)
        {
            if (lookedAt > changedAt && Time.realtimeSinceStartup - lookedAt < FreshSeconds)
            {
                return;
            }
            string failure = DrawPatches.Install();
            if (failure != null)
            {
                Missed(failure);
                looked();
                return;
            }
            WindowTurns.Ask(Handle, (window, draw) =>
            {
                Took(WindowPasses.Read(window, draw));
                looked();
            }, reason =>
            {
                Missed(reason);
                looked();
            });
        }

        // For a reply about something else: which window it is, and how to read it.
        public void Mention(Dictionary<string, object> dialog)
        {
            Put(dialog, "options", null);
            Put(dialog, "window", Handle.Drawer.Name);
            Put(dialog, "hint", "Read it with get_dialog.");
        }

        public void Describe(Dictionary<string, object> dialog)
        {
            Put(dialog, "window", Handle.Drawer.Name);
            Put(dialog, "unread", unread);
            if (Page == null)
            {
                return;
            }
            int left = ShownBytes;
            object[] options = Fit(OptionRows(Page.Rows), ref left);
            object[] fields = Fit(FieldRows(Page.Rows), ref left);
            Put(dialog, "options", options);
            Put(dialog, "fields", fields);
            int omitted = OptionRows(Page.Rows).Count() + FieldRows(Page.Rows).Count() - options.Length - fields.Length;
            Put(dialog, "omitted", omitted == 0 ? null : (object)omitted);
            Put(dialog, "hint", omitted == 0 ? null : More);
            Put(dialog, "partial", Page.Partial ? (object)true : null);
        }

        // Buttons that stand alone are the window's options; the rest of it is its lines, in order.
        public static IEnumerable<object> OptionRows(IEnumerable<DrawnRow> rows)
        {
            return rows.Where(row => row.OnlyButtons).SelectMany(row => row.Controls).Select(control => (object)control.ToDto());
        }

        public static IEnumerable<object> FieldRows(IEnumerable<DrawnRow> rows)
        {
            return rows.Where(row => !row.OnlyButtons).Select(row => row.ToDto());
        }

        public static object[] Fit(IEnumerable<object> rows, ref int left)
        {
            List<object> fit = new List<object>();
            foreach (object row in rows)
            {
                left -= Encoding.UTF8.GetByteCount(Json.Serialize(row));
                if (left < 0)
                {
                    break;
                }
                fit.Add(row);
            }
            return fit.ToArray();
        }

        private static void Put(Dictionary<string, object> dialog, string name, object value)
        {
            dialog.Remove(name);
            if (value != null)
            {
                dialog[name] = value;
            }
        }
    }
}
