using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using static RiMCP.Util.GameText;

namespace RiMCP.Command
{
    // Any window without an adapter of its own, a mod's included, read and answered through what it
    // draws. Why: docs/DESIGN.md#any-window
    internal static class WindowDialog
    {
        public const string Kind = "window";
        public const string HoldsSettings = "This window shows RimMCP's own settings, which only the player may see and change.";

        // Windows that could change what agents may do, or that belong to the program and not to the
        // colony. By the name of the class or of one it derives from, so a mod's own counts too.
        private static readonly HashSet<string> Barred = new HashSet<string>
        {
            "Dialog_Options", "Dialog_ModSettings", "Dialog_KeyBindings", "Dialog_DefineBinding", "Dialog_ModMismatch",
            "Dialog_FileList", "MainTabWindow_Menu", "EditWindow", "ImmediateWindow", "FloatMenu"
        };

        private static readonly string[] BarredWords = { "ModSettings", "ModsConfig", "ModOptions", "ModManager" };
        private const string DevelopmentTools = "LudeonTK";

        // Why no agent may read or answer this window, or null.
        public static string Bar(Window window)
        {
            if (window.IsDebug || window.onlyDrawInDevMode)
            {
                return GameActions.DevelopmentButton;
            }
            return Bar(window.GetType());
        }

        internal static string Bar(Type type)
        {
            if (type.Assembly == typeof(WindowDialog).Assembly)
            {
                return HoldsSettings;
            }
            for (Type each = type; each != null; each = each.BaseType)
            {
                if (each.Namespace == DevelopmentTools)
                {
                    return GameActions.DevelopmentButton;
                }
                if (Barred.Contains(each.Name) || BarredWords.Any(each.Name.Contains))
                {
                    return "This window belongs to the program or its settings, which are the player's.";
                }
            }
            return null;
        }

        public static bool Readable(Window window)
        {
            return Unreadable() == null && Bar(window) == null;
        }

        // Why no window at all can be read now, or null.
        public static string Unreadable()
        {
            return DrawPatches.Obstacle.Value ?? (Current.ProgramState == ProgramState.Playing && WindowTurns.Ready ? null : "Windows can be read only while a colony is on the screen.");
        }

        // For a window that an agent's call opened, or that agents may answer for nobody else will.
        public static DialogAdapter For(Window window)
        {
            if (!Readable(window))
            {
                return null;
            }
            WindowView view = new WindowView(new WindowHandle(window));
            return new DialogAdapter
            {
                Kind = Kind,
                Window = window,
                View = view,
                Takes = WindowAnswer.Takes,
                IsOpen = () => window.IsOpen,
                PageKey = () => window,
                Title = () => Title(window),
                Question = () => null,
                Options = () => view.Options,
                NotReady = option => null,
                CanCancel = () => CanClose(window),
                Cancel = () => window.Close(),
                Covered = () => DialogAdapter.Covers(window)
            };
        }

        private static string Title(Window window)
        {
            MainTabWindow tab = window as MainTabWindow;
            return tab != null && tab.def != null ? Clean(tab.def.LabelCap.Resolve()) : Clean(window.optionalTitle);
        }

        // As Escape, or the window's own X or Close button, would.
        private static bool CanClose(Window window)
        {
            return window.closeOnCancel || window.doCloseX || window.doCloseButton || window is MainTabWindow;
        }
    }
}
