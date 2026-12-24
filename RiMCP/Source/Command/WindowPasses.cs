using System.Diagnostics;
using UnityEngine;
using Verse;

namespace RiMCP.Command
{
    // Draws a window again, unseen, right after it drew itself: its own code runs as it does every
    // frame, under an event that puts nothing on the screen. Only while the window is drawing.
    // Why: docs/DESIGN.md#any-window
    internal static class WindowPasses
    {
        // As many pages of the longest scroll view as one read goes through.
        private const int MostPages = 40;
        // A read stops paging after this long, so a slow window costs a stutter and not a freeze.
        private const long MostMilliseconds = 300;
        private const float FarAway = -100000f;

        // Null when the window holds something agents may not touch. asFar is how many pages an earlier
        // read went through, for one that must find the same controls.
        public static DrawnPage Read(Window window, GUI.WindowFunction draw, int? asFar = null)
        {
            DrawRecording recording = new DrawRecording();
            Stopwatch spent = Stopwatch.StartNew();
            int page = 0;
            do
            {
                recording.BeginMove(page);
                Run(window, draw, recording, EventType.Ignore);
                recording.Begin(page, false);
                Run(window, draw, recording, EventType.Ignore);
                recording.Begin(page, true);
                Run(window, draw, recording, EventType.Ignore);
                page++;
            }
            while (!recording.Forbidden && GoesOn(page, recording.Pages, spent.ElapsedMilliseconds, asFar));
            bool partial = page < recording.Pages;
            PutBack(window, draw, recording);
            if (recording.Forbidden)
            {
                return null;
            }
            DrawnPage read = DrawnPageBuilder.Build(recording.Marks.All, partial);
            read.PagesRead = page;
            return read;
        }

        internal static bool GoesOn(int read, int pages, long milliseconds, int? asFar)
        {
            return read < pages && read < MostPages && (asFar == null ? milliseconds < MostMilliseconds : read < asFar);
        }

        // Answers one control as it was read just now. False when the window no longer reached it.
        public static bool Answer(Window window, GUI.WindowFunction draw, DrawnMark target, string set)
        {
            DrawRecording recording = new DrawRecording();
            // Learns where the scroll views stand, which the answer's own pass moves.
            recording.BeginStill();
            Run(window, draw, recording, EventType.Ignore);
            recording.BeginMove(target.Scroll);
            Run(window, draw, recording, EventType.Ignore);
            recording.BeginAnswer(target, set);
            Run(window, draw, recording, EventType.MouseUp);
            if (window.IsOpen)
            {
                PutBack(window, draw, recording);
            }
            return recording.Answered;
        }

        private static void PutBack(Window window, GUI.WindowFunction draw, DrawRecording recording)
        {
            if (recording.Pages > 1)
            {
                recording.BeginStill();
                Run(window, draw, recording, EventType.Ignore);
            }
        }

        private static void Run(Window window, GUI.WindowFunction draw, DrawRecording recording, EventType type)
        {
            Event shown = Event.current;
            bool enabled = GUI.enabled;
            Event.current = new Event { type = type, mousePosition = new Vector2(FarAway, FarAway) };
            DrawRecorder.Active = recording;
            try
            {
                // Puts the font, the anchor and the color back afterwards.
                using (TextBlock.Default())
                {
                    draw(window.ID);
                }
            }
            finally
            {
                DrawRecorder.Active = null;
                recording.End();
                Event.current = shown;
                GUI.enabled = enabled;
            }
        }
    }
}
