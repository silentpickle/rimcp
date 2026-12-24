using System;
using System.Reflection;
using RimWorld;
using UnityEngine;
using Verse;

namespace RiMCP.Command
{
    // Stands in front of the game's widgets. With no read under way, each does nothing but look at
    // one field; during one, it notes what is drawn, and hands one control its answer.
    // The names __0, __1 and __result are Harmony's: the original's arguments, and what it returns.
    internal static class DrawRecorder
    {
        private const float BoxSide = 24f;
        private const float SameColor = 0.005f;
        private static readonly PropertyInfo Anchor = typeof(Text).GetProperty("Anchor", BindingFlags.Static | BindingFlags.Public);

        public static DrawRecording Active;

        // For a window's own code that agents must never see drawn: true during a read, which then ends
        // as a refusal.
        public static bool Refuses()
        {
            if (Active == null)
            {
                return false;
            }
            Active.Forbidden = true;
            return true;
        }

        private static void Label(Rect __0, string __1)
        {
            Active?.Show(new DrawnMark { Kind = DrawnKind.Label, Rect = Filled(__0, __1), Text = __1 });
        }

        // The part of a tall box that its words take up, so that a name in one still stands on its line.
        private static Rect Filled(Rect box, string text)
        {
            if (box.height > DrawnPlaces.TallestLine && IsAtTop() && !string.IsNullOrEmpty(text))
            {
                box.height = Mathf.Min(box.height, Text.CalcHeight(text, box.width));
            }
            return box;
        }

        // Through reflection, as the anchor's type lives in an assembly the mod doesn't build against.
        private static bool IsAtTop()
        {
            return Anchor.GetValue(null, null).ToString().StartsWith("Upper", StringComparison.Ordinal);
        }

        private static void ContentLabel(Rect __0, GUIContent __1)
        {
            Active?.Show(new DrawnMark { Kind = DrawnKind.Label, Rect = __0, Text = __1?.text });
        }

        private static void TextButton(Rect __0, string __1, bool __5)
        {
            Active?.Show(new DrawnMark { Kind = DrawnKind.Frame, Rect = __0, Text = __1, Disabled = !__5 });
        }

        private static void Icon(Rect __0, Texture2D __1)
        {
            Active?.Show(new DrawnMark { Kind = DrawnKind.Image, Rect = __0, Text = __1 == null ? null : __1.name });
        }

        private static void TickBox(float __0, float __1, bool __2, bool __3, float __4)
        {
            Active?.Show(new DrawnMark { Kind = DrawnKind.Tick, Rect = new Rect(__0, __1, __4, __4), On = __2, Disabled = __3 });
        }

        private static void RadioDot(float __0, float __1, bool __2, bool __3)
        {
            Active?.Show(new DrawnMark { Kind = DrawnKind.Dot, Rect = new Rect(__0, __1, BoxSide, BoxSide), On = __2, Disabled = __3 });
        }

        private static void ColorChoice(Rect __0, ref Color __1, Color __2)
        {
            if (Active == null)
            {
                return;
            }
            bool chosen = Mathf.Abs(__1.r - __2.r) + Mathf.Abs(__1.g - __2.g) + Mathf.Abs(__1.b - __2.b) < SameColor;
            Active.Show(new DrawnMark { Kind = DrawnKind.Color, Rect = __0, Text = "#" + ColorUtility.ToHtmlStringRGB(__2) + (chosen ? " (chosen)" : "") });
        }

        private static void TabFace(TabRecord __instance, Rect __0)
        {
            Active?.Show(new DrawnMark { Kind = DrawnKind.Tab, Rect = __0, Text = __instance.label, On = __instance.Selected });
        }

        private static void Tooltip(Rect __0, TipSignal __1)
        {
            if (Active == null)
            {
                return;
            }
            Func<string> getter = __1.textGetter;
            string text = __1.text;
            Active.Show(new DrawnMark { Kind = DrawnKind.Tip, Rect = __0, Tip = () => string.IsNullOrEmpty(text) && getter != null ? getter() : text });
        }

        private static bool Button(Rect __0, ref bool __result)
        {
            if (Active == null || !Active.Offer(new DrawnMark { Kind = DrawnKind.Click, Rect = __0 }))
            {
                return true;
            }
            __result = true;
            return false;
        }

        private static bool DraggableButton(Rect __0, ref Widgets.DraggableResult __result)
        {
            if (Active == null || !Active.Offer(new DrawnMark { Kind = DrawnKind.Click, Rect = __0 }))
            {
                return true;
            }
            __result = Widgets.DraggableResult.Pressed;
            return false;
        }

        private static bool TextBox(Rect __0, string __1, ref string __result)
        {
            if (Active == null || !Active.Offer(new DrawnMark { Kind = DrawnKind.Text, Rect = __0, Value = __1 ?? "" }))
            {
                return true;
            }
            __result = Active.Set;
            return false;
        }

        private static bool TextArea(Rect __0, string __1, bool __2, ref string __result)
        {
            if (!__2)
            {
                return TextBox(__0, __1, ref __result);
            }
            Label(__0, __1);
            return true;
        }

        private static bool Slider(Rect __0, float __1, float __2, float __3, string __5, float __8, ref float __result)
        {
            if (Active == null || !Active.Offer(new DrawnMark { Kind = DrawnKind.Slider, Rect = __0, Text = __5, Value = DrawnValue.Text(__1), Min = __2, Max = __3 }))
            {
                return true;
            }
            __result = DrawnValue.Number(Active.Set, __2, __3, __8);
            return false;
        }

        private static bool NumberRange(Rect __0, ref FloatRange __2, float __3, float __4, float __7, float __10)
        {
            if (Active == null || !Active.Offer(new DrawnMark { Kind = DrawnKind.Range, Rect = __0, Value = DrawnValue.Text(DrawnValue.Text(__2.min), DrawnValue.Text(__2.max)), Min = __3, Max = __4, Gap = __7, RoundTo = __10 }))
            {
                return true;
            }
            DrawnValue.Read(Active.Set, ref __2, __10);
            return false;
        }

        private static bool WholeRange(Rect __0, ref IntRange __2, int __3, int __4, int __6)
        {
            if (Active == null || !Active.Offer(new DrawnMark { Kind = DrawnKind.Range, Rect = __0, Value = DrawnValue.Text(DrawnValue.Text(__2.min), DrawnValue.Text(__2.max)), Min = __3, Max = __4, Gap = __6 }))
            {
                return true;
            }
            DrawnValue.Read(Active.Set, ref __2);
            return false;
        }

        private static bool Qualities(Rect __0, ref QualityRange __2)
        {
            if (Active == null || !Active.Offer(new DrawnMark { Kind = DrawnKind.Range, Rect = __0, Value = DrawnValue.Text(__2.min.ToString(), __2.max.ToString()) }))
            {
                return true;
            }
            DrawnValue.Read(Active.Set, ref __2);
            return false;
        }

        private static void ScrollBegins(Rect __0, ref Vector2 __1, Rect __2)
        {
            Active?.Scroll(__0, ref __1, __2);
        }

        private static void ScrollBegun()
        {
            Active?.Scrolled();
        }

        private static bool UnderMouse(ref bool __result)
        {
            if (Active == null || !Active.Hover)
            {
                return true;
            }
            __result = true;
            return false;
        }
    }
}
