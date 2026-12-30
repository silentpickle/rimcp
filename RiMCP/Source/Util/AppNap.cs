#nullable enable
using System;
using System.Runtime.InteropServices;

namespace RiMCP.Util
{
    // Tells macOS that the game is at work, so that it isn't slowed to a crawl while another window
    // covers it. Why: docs/DESIGN.md#a-covered-game-window
    internal static class AppNap
    {
        private const string ObjectiveC = "/usr/lib/libobjc.A.dylib";
        // NSActivityUserInitiatedAllowingIdleSystemSleep: the Mac may still go to sleep by itself.
        private const ulong AtWork = 0x00EFFFFFUL;
        private const string Reason = "RimWorld is played through RimMCP";

        private static IntPtr held;

        // Held until the game quits. False where there is no App Nap to hold off.
        public static bool HoldOff()
        {
            if (held == IntPtr.Zero && RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                IntPtr process = Send(Class("NSProcessInfo"), Selector("processInfo"));
                IntPtr reason = SendText(Class("NSString"), Selector("stringWithUTF8String:"), Reason);
                held = Send(SendActivity(process, Selector("beginActivityWithOptions:reason:"), AtWork, reason), Selector("retain"));
            }
            return held != IntPtr.Zero;
        }

        [DllImport(ObjectiveC, EntryPoint = "objc_getClass", CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
        private static extern IntPtr Class(string name);

        [DllImport(ObjectiveC, EntryPoint = "sel_registerName", CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
        private static extern IntPtr Selector(string name);

        [DllImport(ObjectiveC, EntryPoint = "objc_msgSend")]
        private static extern IntPtr Send(IntPtr target, IntPtr selector);

        [DllImport(ObjectiveC, EntryPoint = "objc_msgSend", CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
        private static extern IntPtr SendText(IntPtr target, IntPtr selector, string text);

        [DllImport(ObjectiveC, EntryPoint = "objc_msgSend")]
        private static extern IntPtr SendActivity(IntPtr target, IntPtr selector, ulong options, IntPtr reason);
    }
}
