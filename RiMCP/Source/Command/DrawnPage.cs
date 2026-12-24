using System.Collections.Generic;
using System.Linq;
using RiMCP.Read;

namespace RiMCP.Command
{
    internal sealed class DrawnControl
    {
        public const string Button = "button";
        public const string Radio = "radio";
        public const string Tab = "tab";
        public const string Tick = "tick";
        public const string TextBox = "text";
        public const string Slider = "slider";
        public const string Range = "range";

        public const string TickOn = "on";
        public const string TickOff = "off";
        public const string TickPart = "partial";

        public string Id;
        public string Kind;
        public string Text;
        // The heading over it, for one with no words of its own in a table.
        public string Column;
        public string Value;
        // Whether a radio button or a tab is the chosen one.
        public bool? On;
        public float? Min;
        public float? Max;
        public float Gap;
        public string DisabledReason;
        // What the line it stands on is called, and whether another control differs from this one by
        // no more than a number in that name.
        public string Line;
        public bool HasTwin;
        // The call that answers it; null for one that takes no answer now.
        public DrawnMark Mark;

        // Pressed, as opposed to given a value.
        public bool Pressed
        {
            get { return Kind == Button || Kind == Radio || Kind == Tab; }
        }

        public bool SameState(DrawnControl other)
        {
            return other.Value == Value && other.On == On && other.DisabledReason == DisabledReason;
        }

        public Dictionary<string, object> ToDto()
        {
            return Dto.Obj(
                Dto.Field("id", Id),
                Dto.Field("kind", Kind == Button ? null : Kind),
                Dto.Field("text", Text),
                Dto.Field("column", Column),
                Dto.Field("value", Value),
                Dto.Field("on", On),
                Dto.Field("min", Min),
                Dto.Field("max", Max),
                Dto.Field("disabledReason", DisabledReason));
        }
    }

    // One line of a window: the text on it, and the controls beside that text.
    internal sealed class DrawnRow
    {
        public string Text;
        public readonly List<DrawnControl> Controls = new List<DrawnControl>();

        // Buttons that stand on their own, such as Accept, are the window's options.
        public bool OnlyButtons
        {
            get { return Text == null && Controls.All(control => control.Pressed); }
        }

        public string Key
        {
            get { return Text + "\n" + string.Join("\n", Controls.Select(control => control.Id).ToArray()); }
        }

        public object ToDto()
        {
            return Dto.Obj(
                Dto.Field("text", Text),
                Dto.Field("controls", Controls.Count == 0 ? null : Controls.Select(control => control.ToDto()).ToArray()));
        }
    }

    // What a window showed at one moment.
    internal sealed class DrawnPage
    {
        public readonly List<DrawnRow> Rows;
        // Some scrolled-out rows were left unread.
        public readonly bool Partial;
        // How far down the longest list was read.
        public int PagesRead;

        public DrawnPage(List<DrawnRow> rows, bool partial)
        {
            Rows = rows;
            Partial = partial;
        }

        public IEnumerable<DrawnControl> Controls
        {
            get { return Rows.SelectMany(row => row.Controls); }
        }

        public DrawnControl Find(string id)
        {
            return Controls.FirstOrDefault(control => control.Id == id);
        }

        // Why this control is not the one of that id on an earlier page, or null. Rows such as Muffalo 1
        // and Muffalo 2 share an id key, so a sorted list can put one in the other's place.
        public static string Swapped(DrawnControl read, DrawnControl now)
        {
            return read == null || read == now || !read.HasTwin && !now.HasTwin || read.Line == now.Line ? null
                : "'" + now.Text + "' now belongs to '" + now.Line + "', not '" + read.Line + "'. Read the window again with get_dialog.";
        }

        // The same controls as another page, whatever their values.
        public bool Matches(DrawnPage other)
        {
            return new HashSet<string>(Controls.Select(control => control.Id)).SetEquals(other.Controls.Select(control => control.Id));
        }
    }
}
