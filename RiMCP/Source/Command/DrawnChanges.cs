using System.Collections.Generic;
using System.Linq;
using RiMCP.Read;

namespace RiMCP.Command
{
    // What an answer changed in a window, from how it read before and after.
    internal static class DrawnChanges
    {
        private const int MostListed = 12;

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
            int most = new[] { changed.Count, added.Count, gone.Count }.Max();
            return Dto.Obj(
                Dto.Field("controls", List(changed.Select(control => (object)control.ToDto()))),
                Dto.Field("newLines", List(added.Select(row => row.ToDto()))),
                Dto.Field("goneLines", List(gone.Select(row => (object)(row.Text ?? string.Join(", ", row.Controls.Select(control => control.Text).ToArray()))))),
                Dto.Field("more", most > MostListed ? "Each list stops at " + MostListed + "; get_dialog has the whole window." : null));
        }

        private static bool Differs(DrawnControl before, DrawnControl after)
        {
            return before != null && !before.SameState(after);
        }

        private static object[] List(IEnumerable<object> all)
        {
            object[] listed = all.Take(MostListed).ToArray();
            return listed.Length == 0 ? null : listed;
        }
    }
}
