using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace RiMCP.Command
{
    // One read of a window, over however many passes it takes: where each scroll view stands, what was
    // drawn, and, in the pass that answers, which control is given its answer.
    internal sealed class DrawRecording
    {
        // Every scroll view stays, or goes back, where the player had it.
        private const int Still = -1;

        public readonly DrawnMarks Marks = new DrawnMarks();
        // Set when the window turned out to hold something agents may not touch.
        public bool Forbidden;

        private readonly List<ScrollView> scrolls = new List<ScrollView>();
        // The scroll views open around what is being drawn.
        private readonly List<ScrollView> around = new List<ScrollView>();
        private Vector2 corner;
        private DrawnMark target;
        private int scroll;
        private int begun;
        private int calls;
        private int depth;
        private bool silent;

        // The pass counts everything as under the mouse, which brings out tooltips and hidden buttons.
        public bool Hover { get; private set; }

        // What to give the control being answered, and whether the window reached it.
        public string Set { get; private set; }

        public bool Answered { get; private set; }

        private sealed class ScrollView
        {
            public int Number;
            public float Before;
            public float Step;
            public float Extent;
            public Vector2 Corner;
        }

        // How many passes show every row of the longest scroll view.
        public int Pages
        {
            get
            {
                int most = 1;
                foreach (ScrollView view in scrolls)
                {
                    most = Math.Max(most, view.Step <= 0f ? 1 : Mathf.CeilToInt(view.Extent / view.Step));
                }
                return most;
            }
        }

        // One page of every scroll view is noted down.
        public void Begin(int page, bool hover)
        {
            scroll = page;
            Hover = hover;
            begun = 0;
            calls = 0;
            depth = Widgets.mouseOverScrollViewStack.Count;
            silent = false;
            around.Clear();
            corner = Verse.UI.GUIToScreenPoint(Vector2.zero);
        }

        // Only moves the lists to a page. Some windows choose the rows to draw from where the list stood
        // before the pass, so what the next pass draws is what belongs there.
        public void BeginMove(int page)
        {
            Begin(page, false);
            silent = true;
        }

        public void BeginStill()
        {
            Begin(Still, false);
        }

        public void BeginAnswer(DrawnMark control, string set)
        {
            Begin(control.Scroll, control.Hover);
            target = control;
            Set = set;
        }

        public void End()
        {
            Marks.EndPass();
            Hover = false;
            target = null;
        }

        // Moves the scroll view to this pass's page, or back where it was on the last one.
        public void Scroll(Rect outer, ref Vector2 position, Rect content)
        {
            if (begun == scrolls.Count)
            {
                scrolls.Add(new ScrollView { Number = scrolls.Count + 1, Before = position.y });
            }
            ScrollView view = scrolls[begun++];
            view.Step = outer.height;
            view.Extent = content.height;
            // The game counts the new one only after this.
            int open = Open();
            while (around.Count > open)
            {
                around.RemoveAt(around.Count - 1);
            }
            around.Add(view);
            if (content.height > outer.height)
            {
                position.y = scroll == Still ? view.Before : Mathf.Min(scroll * outer.height, content.height - outer.height);
            }
        }

        public void Scrolled()
        {
            around[around.Count - 1].Corner = Verse.UI.GUIToScreenPoint(Vector2.zero);
        }

        public void Show(DrawnMark mark)
        {
            // A hovered pass draws the same again, with labels at the mouse.
            if (Noted && (!Hover || mark.Kind == DrawnKind.Tip))
            {
                Marks.Add(Put(mark));
            }
        }

        // Records a control, and says whether it is the one to answer now.
        public bool Offer(DrawnMark mark)
        {
            mark.Call = calls++;
            Put(mark);
            if (Noted)
            {
                Marks.Add(mark);
            }
            if (target == null || Answered || mark.Call != target.Call || mark.Kind != target.Kind || !DrawnPlaces.SameSpot(mark, target))
            {
                return false;
            }
            Answered = true;
            return true;
        }

        private bool Noted
        {
            get { return scroll != Still && !silent; }
        }

        private DrawnMark Put(DrawnMark mark)
        {
            int open = Open();
            ScrollView inside = open > 0 && open <= around.Count ? around[open - 1] : null;
            Vector2 origin = inside == null ? corner : inside.Corner;
            mark.Space = inside == null ? 0 : inside.Number;
            mark.Scroll = scroll;
            mark.Hover = Hover;
            Vector2 place = Verse.UI.GUIToScreenPoint(mark.Rect.position);
            mark.At = place - corner;
            mark.Rect.position = place - origin;
            mark.Group = Verse.UI.GUIToScreenPoint(Vector2.zero) - origin;
            return mark;
        }

        // By the game's own count, so a scroll view's end needs no patch.
        private int Open()
        {
            return Widgets.mouseOverScrollViewStack.Count - depth;
        }
    }
}
