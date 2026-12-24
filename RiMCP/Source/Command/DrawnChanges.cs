using System.Collections.Generic;
using System.Linq;
using RiMCP.Read;

namespace RiMCP.Command
{
    // What an answer changed in a window, from how it read before and after.
    internal static class DrawnChanges
    {
        private const int MostListed = 12;
        // Leaves room in a reply of the default size for a dialog that the answer opened.
        private const int MostBytes = 1200;

        // Null when nothing the window shows is different.
        public static object Of(DrawnPage before, DrawnPage after)
        {
            List<DrawnControl> changed = after.Controls.Where(control => Differs(before.Find(control.Id), control)).ToList();
            HashSet<string> had = new HashSet<string>(before.Rows.Select(row => row.Key));
            HashSet<string> has = new HashSet<string>(after.Rows.Select(row => row.Key));
            List<DrawnRow> added = after.Rows.Where(row => !had.Contains(row.Key)).ToList();
            List<DrawnRow> gone = before.Rows.Where(row => !has.Contains(row.Key)).ToList();
            if (changed.Count + added.Count + gone.Count == 0)
            {
                return null;
            }
            int left = MostBytes;
            object[] controls = List(changed.Select(control => (object)control.ToDto()), ref left);
            object[] newLines = List(added.Select(row => row.ToDto()), ref left);
            object[] goneLines = List(gone.Select(row => (object)(row.Text ?? string.Join(", ", row.Controls.Select(control => control.Text).ToArray()))), ref left);
            int more = changed.Count + added.Count + gone.Count - controls.Length - newLines.Length - goneLines.Length;
            return Dto.Obj(
                Dto.Field("controls", controls.Length == 0 ? null : controls),
                Dto.Field("newLines", newLines.Length == 0 ? null : newLines),
                Dto.Field("goneLines", goneLines.Length == 0 ? null : goneLines),
                Dto.Field("more", more == 0 ? null : more + " more; get_dialog has the whole window."));
        }

        private static bool Differs(DrawnControl before, DrawnControl after)
        {
            return before != null && !before.SameState(after);
        }

        private static object[] List(IEnumerable<object> all, ref int left)
        {
            return WindowView.Fit(all.Take(MostListed), ref left);
        }
    }
}
