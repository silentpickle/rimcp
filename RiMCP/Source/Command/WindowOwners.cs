using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Verse;

namespace RiMCP.Command
{
    // Tells windows the player opened from those the game opened by itself: a window that appears within
    // a moment of a click or a key is the player's. Why: docs/DESIGN.md#any-window
    internal static class WindowOwners
    {
        private const float MomentSeconds = 1f;
        // Every window open, and whether it is the player's.
        private static readonly Dictionary<Window, bool> Players = new Dictionary<Window, bool>();
        private static float lastInput = float.NegativeInfinity;

        public static void Update()
        {
            float now = Time.realtimeSinceStartup;
            if (Input.anyKey)
            {
                lastInput = now;
            }
            WindowStack stack = Find.WindowStack;
            if (stack == null)
            {
                Players.Clear();
                return;
            }
            for (int i = 0; i < stack.Count; i++)
            {
                if (!Players.ContainsKey(stack[i]))
                {
                    Players[stack[i]] = now - lastInput < MomentSeconds;
                }
            }
            if (Players.Count > stack.Count)
            {
                Players.Keys.Where(each => !stack.IsOpen(each)).ToList().ForEach(each => Players.Remove(each));
            }
        }

        // Whether an agent may answer a window that no agent's call opened.
        public static bool MayOffer(Window window)
        {
            bool players;
            return MayOffer(!Players.TryGetValue(window, out players) || players, window.forcePause, UnattendedPlay.LetGo(window), UnattendedPlay.PlayerAway);
        }

        // One the game opened, if it stops the clock. The player's own only once Unattended play has
        // let go of it, and only while they stay away: back at the game, they have it to themselves.
        internal static bool MayOffer(bool players, bool holdsClock, bool letGo, bool playerAway)
        {
            return players ? playerAway && letGo : holdsClock || letGo;
        }
    }
}
