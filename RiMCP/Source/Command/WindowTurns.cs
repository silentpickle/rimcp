using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using RiMCP.Bridge;
using UnityEngine;
using Verse;

namespace RiMCP.Command
{
    // Work that can only be done while a window draws. A request asks for it, the window's own turn on
    // the screen does it, and the reply waits off the main thread until then. Main thread only.
    // Why: docs/DESIGN.md#any-window
    internal static class WindowTurns
    {
        private const float MostSeconds = 5f;
        private const int MouseButtons = 3;
        private static readonly FieldInfo Drawing = typeof(Window).GetField("innerWindowOnGUICached", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly List<Turn> Waiting = new List<Turn>();
        private static readonly Dictionary<Window, GUI.WindowFunction> Joined = new Dictionary<Window, GUI.WindowFunction>();
        // The request being handled, whose reply waits for the turns it asks for.
        private static Batch asking;

        private sealed class Turn
        {
            public WindowHandle Handle;
            // The one joined for it; null until the game has drawn one.
            public Window Window;
            public Action<Window, GUI.WindowFunction> Work;
            // Told why when the window never came to draw.
            public Action<string> Lapsed;
            public float Until;
            public Batch Batch;
        }

        private sealed class Batch
        {
            public readonly ManualResetEventSlim Done;
            public int Open;

            public Batch(ManualResetEventSlim done)
            {
                Done = done;
            }
        }

        public static bool Ready
        {
            get { return Drawing != null; }
        }

        // Runs a request's handler. A reply that shows windows is built again once they have been read.
        public static BridgeResponse During(Func<BridgeResponse> handle)
        {
            Batch batch = new Batch(new ManualResetEventSlim(false));
            BridgeResponse response = Under(batch, handle);
            if (batch.Open == 0 || response?.Rebuild == null || response.Deferred != null)
            {
                return response;
            }
            Func<BridgeResponse> rebuild = response.Rebuild;
            response.Deferred = new DeferredReply(batch.Done, MostSeconds, () =>
            {
                Waiting.Where(turn => turn.Batch == batch).ToList().ForEach(turn => Lapse(turn, NotDrawn()));
                return rebuild();
            });
            return response;
        }

        // False outside a request, when nothing would wait for the answer.
        public static bool Ask(WindowHandle handle, Action<Window, GUI.WindowFunction> work, Action<string> lapsed)
        {
            if (asking == null)
            {
                return false;
            }
            asking.Open++;
            Turn turn = new Turn { Handle = handle, Work = work, Lapsed = lapsed, Until = Time.realtimeSinceStartup + MostSeconds, Batch = asking };
            Waiting.Add(turn);
            Find(turn);
            return true;
        }

        public static void Update()
        {
            if (Waiting.Count == 0)
            {
                return;
            }
            float now = Time.realtimeSinceStartup;
            foreach (Turn turn in Waiting.Where(each => now > each.Until || !each.Handle.IsOpen).ToList())
            {
                Lapse(turn, turn.Handle.IsOpen ? NotDrawn() : "The window closed.");
            }
            Waiting.ForEach(Find);
        }

        // Joins the window a turn waits for once there is one, and again when the game has made another.
        private static void Find(Turn turn)
        {
            Window window = turn.Handle.Now;
            if (window == null || window == turn.Window)
            {
                return;
            }
            Window before = turn.Window;
            turn.Window = window;
            Join(window);
            Leave(before);
        }

        // The player's own click or key goes first; the window is left alone until it is over.
        public static bool PlayerActing()
        {
            return Input.anyKey || GUIUtility.hotControl != 0 || Enumerable.Range(0, MouseButtons).Any(Input.GetMouseButtonUp);
        }

        private static string NotDrawn()
        {
            return PlayerActing()
                ? "The player is using the mouse or keyboard in the game."
                : "RimWorld did not draw the window within " + MostSeconds + " seconds. It may be hidden, minimized or loading.";
        }

        // The window draws through a delegate of its own, so only this one is touched, and only while
        // something waits for it.
        private static void Join(Window window)
        {
            if (Joined.ContainsKey(window))
            {
                return;
            }
            GUI.WindowFunction draw = (GUI.WindowFunction)Drawing.GetValue(window);
            Joined[window] = draw;
            GUI.WindowFunction joined = id =>
            {
                draw(id);
                TakeTurns(window, draw);
            };
            Drawing.SetValue(window, joined);
        }

        private static void TakeTurns(Window window, GUI.WindowFunction draw)
        {
            if (Event.current == null || Event.current.type != EventType.Repaint || PlayerActing())
            {
                return;
            }
            foreach (Turn turn in Waiting.Where(each => each.Window == window && each.Handle.IsOpen).ToList())
            {
                Take(turn, draw);
            }
        }

        private static void Take(Turn turn, GUI.WindowFunction draw)
        {
            try
            {
                Under(turn.Batch, () =>
                {
                    turn.Work(turn.Window, draw);
                    return true;
                });
            }
            finally
            {
                Finish(turn);
            }
        }

        private static T Under<T>(Batch batch, Func<T> work)
        {
            Batch before = asking;
            asking = batch;
            try
            {
                return work();
            }
            finally
            {
                asking = before;
            }
        }

        private static void Lapse(Turn turn, string reason)
        {
            turn.Lapsed(reason);
            Finish(turn);
        }

        private static void Finish(Turn turn)
        {
            Waiting.Remove(turn);
            Leave(turn.Window);
            if (--turn.Batch.Open == 0)
            {
                turn.Batch.Done.Set();
            }
        }

        // Gives a window its own delegate back once no turn waits for it.
        private static void Leave(Window window)
        {
            GUI.WindowFunction draw;
            if (window != null && Waiting.All(each => each.Window != window) && Joined.TryGetValue(window, out draw))
            {
                Drawing.SetValue(window, draw);
                Joined.Remove(window);
            }
        }
    }
}
