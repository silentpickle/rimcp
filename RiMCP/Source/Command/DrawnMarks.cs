using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace RiMCP.Command
{
    // What several passes over one window drew, each thing once and in reading order: rows found by
    // scrolling follow the last row already known of their scroll view.
    internal sealed class DrawnMarks
    {
        private readonly List<DrawnMark> all = new List<DrawnMark>();
        private readonly HashSet<string> known = new HashSet<string>();
        private readonly Dictionary<string, int> thisPass = new Dictionary<string, int>();
        private bool first = true;

        public List<DrawnMark> All
        {
            get { return all; }
        }

        public void EndPass()
        {
            thisPass.Clear();
            first = false;
        }

        public void Add(DrawnMark mark)
        {
            string key = Key(mark);
            int times;
            thisPass.TryGetValue(key, out times);
            thisPass[key] = times + 1;
            if (!known.Add(key + "#" + times))
            {
                return;
            }
            int last = first ? -1 : all.FindLastIndex(each => each.Space == mark.Space);
            all.Insert(last < 0 ? all.Count : last + 1, mark);
        }

        private static string Key(DrawnMark mark)
        {
            Rect rect = mark.Rect;
            string shown = mark.Kind == DrawnKind.Label ? mark.Text : null;
            return string.Join("|", mark.Kind.ToString(), Whole(mark.Space), Whole(rect.x), Whole(rect.y), Whole(rect.width), Whole(rect.height), shown);
        }

        private static string Whole(float number)
        {
            return Math.Round(number).ToString(CultureInfo.InvariantCulture);
        }
    }
}
