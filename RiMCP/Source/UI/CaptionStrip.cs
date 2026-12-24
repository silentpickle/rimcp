using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Verse;

namespace RiMCP.UI
{
    // What agents are planning, as subtitles over the game for a stream: one line per agent, newest
    // last, each gone after its time. Drawn from the RimMCP button's pass, so it takes no clicks,
    // holds no clock and enters no save. Main thread only.
    internal static class CaptionStrip
    {
        private const int MaxLines = 3;
        private const float Width = 720f;
        private const float Padding = 8f;
        private const float Gap = 4f;
        // Clear of the main buttons and the row of command buttons above them.
        private const float FromBottom = 170f;
        private const float FadeSeconds = 0.8f;
        private const float BackAlpha = 0.72f;
        private const float Half = 0.5f;

        private static readonly List<Caption> captions = new List<Caption>();

        public static void Set(string who, string text, float seconds, float now)
        {
            Clear(who);
            captions.Add(new Caption(who, text, now + seconds));
            if (captions.Count > MaxLines)
            {
                captions.RemoveAt(0);
            }
        }

        public static bool Clear(string who)
        {
            return captions.RemoveAll(caption => caption.Who == who) > 0;
        }

        // The lines on screen now: who, text and seconds left.
        public static List<Caption> Shown(float now)
        {
            captions.RemoveAll(caption => caption.Until <= now);
            return captions.ToList();
        }

        public static void Draw(float now)
        {
            if (Event.current.type != EventType.Repaint)
            {
                return;
            }
            float bottom = Verse.UI.screenHeight - FromBottom;
            foreach (Caption caption in Enumerable.Reverse(Shown(now)))
            {
                bottom = DrawLine(caption, bottom, now) - Gap;
            }
            GUI.color = Color.white;
            Text.Font = GameFont.Small;
        }

        private static float DrawLine(Caption caption, float bottom, float now)
        {
            string line = caption.Who + ": " + caption.Text;
            Text.Font = GameFont.Small;
            float height = Text.CalcHeight(line, Width - Padding - Padding) + Padding;
            Rect rect = new Rect((Verse.UI.screenWidth - Width) * Half, bottom - height, Width, height);
            float alpha = Math.Min(1f, (caption.Until - now) / FadeSeconds);
            Widgets.DrawBoxSolid(rect, new Color(0f, 0f, 0f, BackAlpha * alpha));
            GUI.color = new Color(1f, 1f, 1f, alpha);
            Widgets.Label(new Rect(rect.x + Padding, rect.y + Padding * Half, rect.width - Padding - Padding, rect.height), line);
            return rect.y;
        }

        internal sealed class Caption
        {
            public readonly string Who;
            public readonly string Text;
            public readonly float Until;

            public Caption(string who, string text, float until)
            {
                Who = who;
                Text = text;
                Until = until;
            }
        }
    }
}
