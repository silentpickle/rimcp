using System;
using System.Collections.Generic;
using System.Linq;
using RiMCP.Util;
using UnityEngine;
using static RiMCP.Util.GameText;

namespace RiMCP.Command
{
    // Turns what a window drew into rows of text and controls. A control's name is what is written on
    // it, else its tooltip, else its icon, else the text beside it. Why: docs/DESIGN.md#any-window
    internal sealed class DrawnPageBuilder
    {
        private const int MostNameLabels = 3;
        private const int FewestColumns = 2;
        private const int MostNameLetters = 80;
        private const int MostLineLetters = 400;
        private const int IdLetters = 6;
        private const string Between = " | ";
        // The info card has its own tool, and one beside every row would crowd out the rest.
        private const string InfoIcon = "InfoButton";

        private static readonly Dictionary<string, string> TickIcons = new Dictionary<string, string>
        {
            { "CheckOn", DrawnControl.TickOn },
            { "CheckOff", DrawnControl.TickOff },
            { "CheckPartial", DrawnControl.TickPart }
        };

        private readonly List<DrawnMark> marks;
        private readonly bool partial;
        // States and frames by the control they belong to.
        private readonly Dictionary<DrawnMark, DrawnMark> faces = new Dictionary<DrawnMark, DrawnMark>();
        private readonly HashSet<DrawnMark> placed = new HashSet<DrawnMark>();
        private readonly HashSet<DrawnMark> named = new HashSet<DrawnMark>();
        private readonly List<Line> lines = new List<Line>();
        private readonly HashSet<string> ids = new HashSet<string>();
        private readonly Dictionary<string, List<DrawnControl>> twins = new Dictionary<string, List<DrawnControl>>();

        private sealed class Line
        {
            public DrawnMark First;
            public readonly List<DrawnMark> Labels = new List<DrawnMark>();
            public readonly List<Item> Items = new List<Item>();
        }

        private sealed class Item
        {
            public DrawnMark Mark;
            public DrawnControl Control;
            public string Written;
            // A drawn button's or tab's words belong to it alone; other names, such as a pawn's that can
            // be clicked, also name their line.
            public bool NamesLine;
        }

        private DrawnPageBuilder(List<DrawnMark> marks, bool partial)
        {
            this.marks = marks;
            this.partial = partial;
        }

        public static DrawnPage Build(List<DrawnMark> marks, bool partial = false)
        {
            return new DrawnPageBuilder(marks, partial).Run();
        }

        private DrawnPage Run()
        {
            foreach (DrawnMark face in marks.Where(IsFace))
            {
                Claim(face);
            }
            List<Item> items = marks.Where(IsControl).Select(Describe).Where(item => item != null).ToList();
            Dictionary<DrawnMark, Item> byMark = items.ToDictionary(item => item.Mark);
            foreach (DrawnMark mark in marks.Where(each => byMark.ContainsKey(each) || IsLooseText(each)))
            {
                Item item;
                Place(mark, byMark.TryGetValue(mark, out item) ? item : null);
            }
            NameColumns();
            List<DrawnRow> rows = new List<DrawnRow>();
            for (int i = 0; i < lines.Count; i++)
            {
                rows.Add(Finish(lines[i], i));
            }
            return new DrawnPage(rows.Where(row => row.Text != null || row.Controls.Count > 0).ToList(), partial);
        }

        private static bool IsFace(DrawnMark mark)
        {
            return mark.Kind == DrawnKind.Frame || mark.Kind == DrawnKind.Tab || mark.Kind == DrawnKind.Tick || mark.Kind == DrawnKind.Dot;
        }

        // A face goes with the smallest area that takes a click there; one left over is a control that
        // is switched off.
        private void Claim(DrawnMark face)
        {
            bool state = face.Kind == DrawnKind.Tick || face.Kind == DrawnKind.Dot;
            DrawnMark click = marks.Where(each => each.Kind == DrawnKind.Click && !faces.ContainsKey(each) &&
                    (state ? each.Space == face.Space && each.Rect.Contains(face.Rect.center) : DrawnPlaces.SameSpot(each, face)))
                .OrderBy(each => DrawnPlaces.Area(each.Rect)).FirstOrDefault();
            if (click != null)
            {
                faces[click] = face;
                placed.Add(face);
            }
        }

        private bool IsControl(DrawnMark mark)
        {
            return mark.Answerable || IsFace(mark) && !placed.Contains(mark);
        }

        private bool IsLooseText(DrawnMark mark)
        {
            return mark.Kind == DrawnKind.Label && !named.Contains(mark) && !string.IsNullOrWhiteSpace(mark.Text);
        }

        private Item Describe(DrawnMark mark)
        {
            DrawnMark face;
            faces.TryGetValue(mark, out face);
            string icon = marks.FirstOrDefault(each => each.Kind == DrawnKind.Image && DrawnPlaces.SameSpot(each, mark))?.Text;
            if (icon == InfoIcon)
            {
                return null;
            }
            DrawnControl control = Typed(mark, face ?? mark, icon);
            string written = Written(mark, face ?? mark, control);
            control.Text = Short(written ?? Headline(mark) ?? Tip(mark) ?? (icon != null && TickIcons.ContainsKey(icon) ? null : icon));
            return new Item { Mark = mark, Control = control, Written = written, NamesLine = written != null && face == null && mark.Kind == DrawnKind.Click && !IsColor(mark) };
        }

        private bool IsColor(DrawnMark mark)
        {
            return marks.Any(each => each.Kind == DrawnKind.Color && DrawnPlaces.SameSpot(each, mark));
        }

        private static DrawnControl Typed(DrawnMark mark, DrawnMark face, string icon)
        {
            DrawnControl control = new DrawnControl { Mark = mark.Answerable ? mark : null, Value = mark.Value, Min = mark.Min, Max = mark.Max, Gap = mark.Gap };
            control.DisabledReason = mark.Answerable && !face.Disabled ? null : "Unavailable.";
            string ticked = null;
            if (face.Kind == DrawnKind.Tick || icon != null && TickIcons.TryGetValue(icon, out ticked))
            {
                control.Kind = DrawnControl.Tick;
                control.Value = ticked ?? (face.On ? DrawnControl.TickOn : DrawnControl.TickOff);
                return control;
            }
            control.Kind = KindOf(face.Kind);
            control.On = face.Kind == DrawnKind.Dot || face.Kind == DrawnKind.Tab ? face.On : (bool?)null;
            return control;
        }

        private static string KindOf(DrawnKind kind)
        {
            switch (kind)
            {
                case DrawnKind.Dot: return DrawnControl.Radio;
                case DrawnKind.Tab: return DrawnControl.Tab;
                case DrawnKind.Text: return DrawnControl.TextBox;
                case DrawnKind.Slider: return DrawnControl.Slider;
                case DrawnKind.Range: return DrawnControl.Range;
                default: return DrawnControl.Button;
            }
        }

        // What is written on the control itself, whose labels are then not repeated as loose text.
        private string Written(DrawnMark mark, DrawnMark face, DrawnControl control)
        {
            if (!string.IsNullOrWhiteSpace(face.Text))
            {
                named.UnionWith(marks.Where(each => each.Kind == DrawnKind.Label && each.Text == face.Text && DrawnPlaces.Holds(mark, each)));
                return Clean(face.Text);
            }
            if (!control.Pressed && control.Kind != DrawnControl.Tick)
            {
                return null;
            }
            List<DrawnMark> labels = marks.Where(each => each.Kind == DrawnKind.Label && !string.IsNullOrWhiteSpace(each.Text) && DrawnPlaces.Holds(mark, each)).ToList();
            if (labels.Count > 0 && labels.Count <= MostNameLabels)
            {
                named.UnionWith(labels);
            }
            string text = string.Join(" ", labels.Take(MostNameLabels).Select(each => Clean(each.Text)).ToArray());
            return text.Length > 0 ? text : marks.FirstOrDefault(each => each.Kind == DrawnKind.Color && DrawnPlaces.SameSpot(each, mark))?.Text;
        }

        // A column's heading is drawn taller than the strip of it that sorts the table.
        private string Headline(DrawnMark mark)
        {
            DrawnMark label = HeadlineLabel(mark);
            if (label == null)
            {
                return null;
            }
            named.Add(label);
            return Clean(label.Text);
        }

        private DrawnMark HeadlineLabel(DrawnMark strip)
        {
            return marks.FirstOrDefault(each => each.Kind == DrawnKind.Label && !string.IsNullOrWhiteSpace(each.Text) && DrawnPlaces.Headline(each, strip));
        }

        private string Tip(DrawnMark mark)
        {
            DrawnMark tip = marks.FirstOrDefault(each => each.Kind == DrawnKind.Tip && DrawnPlaces.SameSpot(each, mark)) ??
                marks.Where(each => each.Kind == DrawnKind.Tip && DrawnPlaces.Holds(each, mark) && !TellsOfLine(each, mark)).OrderBy(each => DrawnPlaces.Area(each.Rect)).FirstOrDefault();
            string text = Clean(tip?.Tip?.Invoke());
            return string.IsNullOrEmpty(text) ? null : text.Split('\n')[0];
        }

        // A tooltip that also covers the words beside a control tells of their line, which has its name in
        // those words.
        private bool TellsOfLine(DrawnMark tip, DrawnMark mark)
        {
            return marks.Any(each => IsLooseText(each) && !DrawnPlaces.Holds(mark, each) && DrawnPlaces.SameLine(each, mark) && DrawnPlaces.Holds(tip, each));
        }

        private void Place(DrawnMark mark, Item item)
        {
            Line line = lines.LastOrDefault(each => DrawnPlaces.SameLine(each.First, mark));
            if (line == null)
            {
                line = new Line { First = mark };
                lines.Add(line);
            }
            if (item == null)
            {
                line.Labels.Add(mark);
            }
            else
            {
                line.Items.Add(item);
            }
        }

        private DrawnRow Finish(Line line, int index)
        {
            IEnumerable<string> texts = line.Labels.OrderBy(label => label.Rect.x).Select(label => Clean(label.Text));
            string text = string.Join(Between, new[] { NameOnly(line) }.Concat(texts).Where(each => each != null).ToArray());
            DrawnRow row = new DrawnRow { Text = text.Length == 0 ? null : Cut(text, MostLineLetters) };
            foreach (Item item in line.Items.OrderBy(each => each.Mark.Rect.x))
            {
                string heading = Heading(line, item) ?? Above(index);
                DrawnControl control = item.Control;
                control.Text = control.Text ?? Unnamed(control, (control.Column == null ? Beside(line, item) : null) ?? heading);
                control.DisabledReason = GameActions.DevelopmentOnly(control.Text) ? GameActions.DevelopmentButton : control.DisabledReason;
                control.Id = Identify(control, item.Written ?? (control.Pressed ? control.Text : null), heading);
                row.Controls.Add(control);
            }
            return row;
        }

        // For a line that starts with text that can itself be clicked, such as a pawn's name in a table.
        private static string NameOnly(Line line)
        {
            Item name = line.Items.Count > 1 ? line.Items.Where(each => each.NamesLine).OrderBy(each => each.Mark.Rect.x).FirstOrDefault() : null;
            return name == null || line.Labels.Any(label => label.Rect.x < name.Mark.Rect.x) ? null : name.Written;
        }

        // A field goes by the text beside it; a button there would be taken for that text.
        private static string Unnamed(DrawnControl control, string beside)
        {
            string name = Short(beside);
            return name == null || control.Pressed ? ("(" + control.Kind + " with no text) " + name).Trim() : name;
        }

        // Lines with several controls that have no words of their own are a table's. Its cells' words are
        // names of policies and the like, which say nothing without the heading, so all but a line's
        // first cell get theirs.
        private void NameColumns()
        {
            List<Line> plain = lines.Where(line => line.Items.Count(item => item.Control.Text == null) >= FewestColumns).ToList();
            List<Line> table = lines.Where(line => plain.Contains(line) || plain.Any(other => SharesColumns(line, other))).ToList();
            List<DrawnMark> body = table.Select(line => line.First).ToList();
            foreach (Item item in table.SelectMany(line => line.Items.Where(each => each.Control.Text == null || each.Mark != Leftmost(line))).ToList())
            {
                item.Control.Column = Column(item.Mark, body);
            }
        }

        // A row whose cells all have words still belongs to the table its cells line up with.
        private static bool SharesColumns(Line line, Line other)
        {
            return line.First.Space == other.First.Space &&
                line.Items.Count(item => other.Items.Any(each => DrawnPlaces.SameColumn(each.Mark, item.Mark))) >= FewestColumns;
        }

        private static DrawnMark Leftmost(Line line)
        {
            return line.Items.OrderBy(each => each.Mark.Rect.x).First().Mark;
        }

        // The closest heading over a control that is not on a line of the table itself, by its tooltip
        // where it has one.
        private string Column(DrawnMark mark, List<DrawnMark> body)
        {
            DrawnMark heading = marks.Where(each => (each.Kind == DrawnKind.Tip || each.Kind == DrawnKind.Label && !string.IsNullOrWhiteSpace(each.Text)) &&
                    DrawnPlaces.Heads(each, mark) && !body.Any(line => DrawnPlaces.Beside(line, each)))
                .OrderByDescending(each => each.Space == mark.Space).ThenByDescending(each => each.Rect.y).ThenBy(each => each.Kind == DrawnKind.Tip ? 0 : 1).FirstOrDefault();
            string text = heading == null ? null : heading.Tip == null ? Clean(heading.Text) : TipOver(heading);
            return Short(text?.Split('\n')[0]);
        }

        // A tooltip that stands over several columns, such as how to sort by one, names none of them.
        private string TipOver(DrawnMark heading)
        {
            string text = Clean(heading.Tip());
            bool shared = marks.Any(each => each.Kind == DrawnKind.Tip && !DrawnPlaces.SameColumn(each, heading) && Clean(each.Tip?.Invoke()) == text);
            return (shared ? Clean(HeadlineLabel(heading)?.Text) : null) ?? text;
        }

        // The text closest to the left of a control on its line, else the first after it.
        private static string Beside(Line line, Item item)
        {
            float x = item.Mark.Rect.x;
            DrawnMark label = line.Labels.Where(each => each.Rect.x <= x).OrderByDescending(each => each.Rect.x).FirstOrDefault() ??
                line.Labels.OrderBy(each => each.Rect.x).FirstOrDefault();
            return Clean(label?.Text);
        }

        // What its line starts with: a row's name, most often.
        private static string Heading(Line line, Item item)
        {
            return line.Labels.Select(each => new KeyValuePair<float, string>(each.Rect.x, Clean(each.Text)))
                .Concat(line.Items.Where(each => each != item && each.NamesLine).Select(each => new KeyValuePair<float, string>(each.Mark.Rect.x, each.Written)))
                .OrderBy(each => each.Key).Select(each => each.Value).FirstOrDefault();
        }

        private string Above(int index)
        {
            DrawnMark first = lines[index].First;
            Line above = lines.Take(index).LastOrDefault(each => each.First.Space == first.Space && each.Labels.Count > 0);
            return above == null ? null : Clean(above.Labels.OrderBy(each => each.Rect.x).First().Text);
        }

        // Numbers are left out, so an id lasts while a count beside the control changes.
        private string Identify(DrawnControl control, string written, string heading)
        {
            string key = control.Kind + "\n" + WithoutNumbers(control.Mark == null || control.Pressed || control.Kind == DrawnControl.Tick ? written : null) + "\n" + WithoutNumbers(heading);
            control.Line = heading;
            string hash = Fingerprint.Of(key + "\n" + Twins(key, control));
            int letters = IdLetters;
            while (!ids.Add(control.Kind[0] + hash.Substring(0, letters)))
            {
                letters++;
            }
            return control.Kind[0] + hash.Substring(0, letters);
        }

        // How many controls before this one have the same key.
        private int Twins(string key, DrawnControl control)
        {
            List<DrawnControl> same;
            if (!twins.TryGetValue(key, out same))
            {
                same = twins[key] = new List<DrawnControl>();
            }
            same.Add(control);
            same.ForEach(each => each.HasTwin = same.Count > 1);
            return same.Count - 1;
        }

        private static string WithoutNumbers(string text)
        {
            return text == null ? "" : new string(text.Where(letter => !char.IsDigit(letter)).ToArray());
        }

        private static string Short(string text)
        {
            return string.IsNullOrWhiteSpace(text) ? null : Cut(text.Replace('\n', ' '), MostNameLetters);
        }

        private static string Cut(string text, int most)
        {
            return text.Length <= most ? text : text.Substring(0, most - 1) + "…";
        }
    }
}
