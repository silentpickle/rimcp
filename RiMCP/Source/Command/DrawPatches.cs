using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RiMCP.Util;
using UnityEngine;
using Verse;

namespace RiMCP.Command
{
    // Puts DrawRecorder in front of the widgets every window is drawn with, the first time a window is
    // read and never before. Why: docs/DESIGN.md#any-window
    internal static class DrawPatches
    {
        private const string Owner = "silentpickle.rimcp.windows";
        private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public;

        private const string Broken = "Windows cannot be read: joining Harmony failed; the game's log says why.";

        private static bool tried;
        private static string failure;

        private sealed class Patch
        {
            public string Name;
            public MethodInfo Original;
            public string Prefix;
            public string Postfix;
        }

        private static readonly Type Icon = typeof(Texture2D);

        // The widgets others are built from come first: a method joined later is compiled again, and must
        // then call these and not copies of them.
        private static readonly Patch[] All =
        {
            Of("Widgets.Label", typeof(Widgets).GetMethod("Label", Static, null, new[] { typeof(Rect), typeof(string) }, null), "Label"),
            Of("Widgets.Label (content)", typeof(Widgets).GetMethod("Label", Static, null, new[] { typeof(Rect), typeof(GUIContent) }, null), "ContentLabel"),
            Of("Widgets.CheckboxDraw", typeof(Widgets).GetMethod("CheckboxDraw", Static), "TickBox"),
            Of("Widgets.RadioButtonDraw", typeof(Widgets).GetMethod("RadioButtonDraw", Static), "RadioDot"),
            Of("TooltipHandler.TipRegion", typeof(TooltipHandler).GetMethod("TipRegion", Static, null, new[] { typeof(Rect), typeof(TipSignal) }, null), "Tooltip"),
            Of("Widgets.ButtonInvisible", typeof(Widgets).GetMethod("ButtonInvisible", Static), "Button"),
            Of("Widgets.ButtonInvisibleDraggable", typeof(Widgets).GetMethod("ButtonInvisibleDraggable", Static), "DraggableButton"),
            Of("Widgets.TextField", typeof(Widgets).GetMethod("TextField", Static, null, new[] { typeof(Rect), typeof(string) }, null), "TextBox"),
            Of("Widgets.TextArea", typeof(Widgets).GetMethod("TextArea", Static), "TextArea"),
            Of("Widgets.HorizontalSlider", typeof(Widgets).GetMethod("HorizontalSlider", Static, null,
                new[] { typeof(Rect), typeof(float), typeof(float), typeof(float), typeof(bool), typeof(string), typeof(string), typeof(string), typeof(float) }, null), "Slider"),
            Of("Widgets.FloatRange", typeof(Widgets).GetMethod("FloatRange", Static), "NumberRange"),
            Of("Widgets.IntRange", typeof(Widgets).GetMethod("IntRange", Static), "WholeRange"),
            Of("Widgets.QualityRange", typeof(Widgets).GetMethod("QualityRange", Static), "Qualities"),
            Of("Mouse.IsOver", typeof(Mouse).GetMethod("IsOver", Static), "UnderMouse"),
            Of("Widgets.ButtonTextWorker", typeof(Widgets).GetMethod("ButtonTextWorker", Static), "TextButton"),
            Of("Widgets.ButtonImage", typeof(Widgets).GetMethod("ButtonImage", Static, null, new[] { typeof(Rect), Icon, typeof(Color), typeof(Color), typeof(bool), typeof(string) }, null), "Icon"),
            Of("Widgets.ButtonImageFitted", typeof(Widgets).GetMethod("ButtonImageFitted", Static, null, new[] { typeof(Rect), Icon, typeof(Color), typeof(Color) }, null), "Icon"),
            Of("Widgets.ButtonImageDraggable", typeof(Widgets).GetMethod("ButtonImageDraggable", Static, null, new[] { typeof(Rect), Icon, typeof(Color), typeof(Color) }, null), "Icon"),
            Of("Widgets.ColorBox", typeof(Widgets).GetMethod("ColorBox", Static), "ColorChoice"),
            Of("TabRecord.Draw", typeof(TabRecord).GetMethod("Draw", Instance), "TabFace"),
            Of("Widgets.BeginScrollView", typeof(Widgets).GetMethod("BeginScrollView", Static), "ScrollBegins", "ScrollBegun")
        };

        // The widgets the game no longer has, or whose stand-in is gone.
        public static string[] Missing
        {
            get { return All.Where(patch => patch.Original == null || Recorder(patch.Prefix) == null || patch.Postfix != null && Recorder(patch.Postfix) == null).Select(patch => patch.Name).ToArray(); }
        }

        // Why no window can be read in this game, or null. Changes nothing.
        public static readonly Lazy<string> Obstacle = new Lazy<string>(FindObstacle);

        // Null once windows can be read; else why they can't. A failure is the log's, and not tried again.
        public static string Install()
        {
            if (!tried && Obstacle.Value == null)
            {
                tried = true;
                failure = Broken;
                HarmonyBinding harmony = HarmonyBinding.For(Owner);
                foreach (Patch patch in All)
                {
                    harmony.Patch(patch.Original, Recorder(patch.Prefix), patch.Postfix == null ? null : Recorder(patch.Postfix));
                }
                failure = null;
            }
            return Obstacle.Value ?? failure;
        }

        private static string FindObstacle()
        {
            if (Missing.Length > 0)
            {
                return "Windows cannot be read: this version of the game has no " + string.Join(", ", Missing) + ".";
            }
            return HarmonyBinding.Available ? null : "Reading this window needs the Harmony mod enabled.";
        }

        private static Patch Of(string name, MethodInfo original, string prefix, string postfix = null)
        {
            return new Patch { Name = name, Original = original, Prefix = prefix, Postfix = postfix };
        }

        private static MethodInfo Recorder(string name)
        {
            return typeof(DrawRecorder).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic);
        }
    }
}
