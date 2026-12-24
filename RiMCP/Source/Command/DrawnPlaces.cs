using UnityEngine;

namespace RiMCP.Command
{
    // Which drawn things belong together, from where they were drawn.
    internal static class DrawnPlaces
    {
        private const float SameEdge = 1.5f;
        private const float TallestLine = 64f;
        private const float WidestColumn = 240f;
        private const float HeldArea = 1.2f;
        private const float HalfOver = 0.5f;

        public static bool SameSpot(DrawnMark one, DrawnMark other)
        {
            return one.Space == other.Space && Near(one.Rect.x, other.Rect.x) && Near(one.Rect.y, other.Rect.y) &&
                Near(one.Rect.width, other.Rect.width) && Near(one.Rect.height, other.Rect.height);
        }

        // A label drawn on a button, or a tick box inside the area that toggles it.
        public static bool Holds(DrawnMark outer, DrawnMark inner)
        {
            return outer.Space == inner.Space && outer.Rect.Contains(inner.Rect.center) && Area(inner.Rect) <= Area(outer.Rect) * HeldArea;
        }

        public static float Area(Rect rect)
        {
            return rect.width * rect.height;
        }

        // Whether something stands on the line that starts with first. Things in different groups share
        // a line only where one group is a cell of it, so two panels side by side stay apart.
        public static bool SameLine(DrawnMark first, DrawnMark other)
        {
            return first.Space == other.Space && IsLine(first.Rect) && IsLine(other.Rect) && Overlap(first.Rect, other.Rect) &&
                (first.Group == other.Group || Across(first.Rect, other.Group.y) || Across(other.Rect, first.Group.y));
        }

        // Whether heading stands over other as the head of its column. The heading of a list that
        // scrolls is outside it, so those two are compared by where they stood in the window.
        public static bool Heads(DrawnMark heading, DrawnMark other)
        {
            float middle = other.At.x + other.Rect.width * HalfOver;
            bool over = heading.Space == other.Space ? heading.Rect.yMax <= other.Rect.y + SameEdge : heading.At.y + heading.Rect.height <= other.At.y + SameEdge;
            return over && heading.Rect.width <= WidestColumn && middle >= heading.At.x && middle <= heading.At.x + heading.Rect.width;
        }

        // Whether label is the heading that strip, as wide but lower, belongs to.
        public static bool Headline(DrawnMark label, DrawnMark strip)
        {
            return label.Space == strip.Space && SameColumn(label, strip) && label.Rect.height > strip.Rect.height && label.Rect.Contains(strip.Rect.center);
        }

        public static bool SameColumn(DrawnMark one, DrawnMark other)
        {
            return Near(one.Rect.x, other.Rect.x) && Near(one.Rect.width, other.Rect.width);
        }

        public static bool Beside(DrawnMark one, DrawnMark other)
        {
            return one.Space == other.Space && Overlap(one.Rect, other.Rect);
        }

        private static bool IsLine(Rect rect)
        {
            return rect.height <= TallestLine;
        }

        private static bool Overlap(Rect one, Rect other)
        {
            float shared = Mathf.Min(one.yMax, other.yMax) - Mathf.Max(one.y, other.y);
            return shared >= Mathf.Min(one.height, other.height) * HalfOver;
        }

        private static bool Across(Rect rect, float y)
        {
            return y >= rect.y - SameEdge && y < rect.yMax;
        }

        private static bool Near(float one, float other)
        {
            return Mathf.Abs(one - other) <= SameEdge;
        }
    }
}
