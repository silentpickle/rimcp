using System;
using UnityEngine;

namespace RiMCP.Command
{
    internal enum DrawnKind
    {
        Label,
        Tip,
        Frame,
        Tab,
        Image,
        Color,
        Tick,
        Dot,
        Click,
        Text,
        Slider,
        Range
    }

    // One thing a window drew, or one control it offered. Places are in the scroll view's own
    // coordinates, so they stay the same however far it is scrolled.
    internal sealed class DrawnMark
    {
        public const int NoCall = -1;

        public DrawnKind Kind;
        public Rect Rect;
        // Where it stood in the window when it was seen, which lines a list up with the headings over it.
        public Vector2 At;
        // Where the corner of the group it was drawn in lies.
        public Vector2 Group;
        // The scroll view it is in, counted from 1; 0 is the window itself.
        public int Space;
        // The pass it was seen in, and its number among that pass's controls.
        public int Scroll;
        public bool Hover;
        public int Call = NoCall;
        public string Text;
        public Func<string> Tip;
        public string Value;
        public float? Min;
        public float? Max;
        // The least a range's ends stay apart, and the step they are rounded to.
        public float Gap;
        public float RoundTo;
        public bool On;
        public bool Disabled;

        // Takes an answer, as opposed to only showing something.
        public bool Answerable
        {
            get { return Kind == DrawnKind.Click || Kind == DrawnKind.Text || Kind == DrawnKind.Slider || Kind == DrawnKind.Range; }
        }
    }
}
