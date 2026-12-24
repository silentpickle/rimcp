using System.Collections.Generic;
using System.Linq;
using RiMCP.Bridge;
using UnityEngine;
using Verse;

namespace RiMCP.Command
{
    // While Unattended play is on, no window holds the clock for longer than the grace.
    // Why: docs/DESIGN.md#unattended-play
    internal static class UnattendedPlay
    {
        private const float GraceSeconds = 60f;
        private static readonly HoldTimer Timer = new HoldTimer(GraceSeconds);
        private static readonly List<Window> Released = new List<Window>();
        private static Vector3 lastMouse;
        private static float lastPresent = float.NegativeInfinity;
        private static bool letGo;

        public static void Update()
        {
            bool playerPresent = PlayerPresent();
            lastPresent = playerPresent ? Time.realtimeSinceStartup : lastPresent;
            RestoreClosed();
            if (!BridgeRuntime.UnattendedPlay || Current.ProgramState != ProgramState.Playing)
            {
                Timer.Step(false, playerPresent, Time.realtimeSinceStartup);
                letGo = false;
                return;
            }

            List<Window> holding = BlockingWindows.Now();
            RetireReopened(holding.Count > 0);
            if (Timer.Step(holding.Count > 0, playerPresent, Time.realtimeSinceStartup))
            {
                holding.ForEach(Release);
                letGo = true;
            }
        }

        // Released windows still on screen: each is a choice nobody has made.
        public static List<Window> Waiting()
        {
            return Released.Where(window => window.IsOpen).ToList();
        }

        // On, and nobody has touched the game for as long as it takes to let a window go.
        public static bool PlayerAway
        {
            get { return BridgeRuntime.UnattendedPlay && Away(lastPresent, Time.realtimeSinceStartup); }
        }

        internal static bool Away(float lastPresent, float now)
        {
            return now - lastPresent >= GraceSeconds;
        }

        public static bool LetGo(Window window)
        {
            return Released.Contains(window);
        }

        // The game keeps some windows, such as the Escape menu, and opens the same one again.
        private static void RestoreClosed()
        {
            Released.Where(window => !window.IsOpen).ToList().ForEach(window => window.forcePause = true);
            Released.RemoveAll(window => !window.IsOpen);
        }

        // Once a hold is let go, the game opens the first letter on its last tick again before that tick
        // can pass, so the clock would never move. Its window is on screen now; the letter is done.
        private static void RetireReopened(bool held)
        {
            if (!letGo)
            {
                return;
            }
            Letter due = Find.LetterStack.LettersListForReading.FirstOrDefault(letter => letter.ShouldAutomaticallyOpenLetter);
            if (due == null)
            {
                letGo = false;
                return;
            }
            if (held)
            {
                Find.LetterStack.RemoveLetter(due);
                letGo = false;
            }
        }

        private static void Release(Window window)
        {
            window.forcePause = false;
            Released.Add(window);
            Log.Message("[RimMCP] Unattended play: " + window.GetType().Name + " held the clock for " + GraceSeconds + " seconds. The game plays on and the window stays open.");
        }

        private static bool PlayerPresent()
        {
            Vector3 mouse = Input.mousePosition;
            bool moved = mouse != lastMouse;
            lastMouse = mouse;
            return Application.isFocused && (moved || Input.anyKey);
        }
    }
}
