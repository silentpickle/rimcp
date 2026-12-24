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

        public static void Update()
        {
            bool playerPresent = PlayerPresent();
            RestoreClosed();
            if (!BridgeRuntime.UnattendedPlay || Current.ProgramState != ProgramState.Playing)
            {
                Timer.Step(false, playerPresent, Time.realtimeSinceStartup);
                return;
            }

            List<Window> holding = BlockingWindows.Now();
            if (Timer.Step(holding.Count > 0, playerPresent, Time.realtimeSinceStartup))
            {
                holding.ForEach(Release);
            }
        }

        // Released windows still on screen: each is a choice nobody has made.
        public static List<Window> Waiting()
        {
            return Released.Where(window => window.IsOpen).ToList();
        }

        // The game keeps some windows, such as the Escape menu, and opens the same one again.
        private static void RestoreClosed()
        {
            Released.Where(window => !window.IsOpen).ToList().ForEach(window => window.forcePause = true);
            Released.RemoveAll(window => !window.IsOpen);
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
