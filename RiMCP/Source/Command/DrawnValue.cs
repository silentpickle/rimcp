using System;
using System.Globalization;
using RimWorld;
using UnityEngine;
using Verse;

namespace RiMCP.Command
{
    // The one text an answer gives a control, read as what the control takes. The refusals come
    // before the window draws; the readings are made while it does.
    internal static class DrawnValue
    {
        public const string Field = "set";
        public const int MostLetters = 2000;
        private const char Between = '~';
        private const int Ends = 2;
        // What counts as equal once two decimals were subtracted.
        private const float Slack = 0.0001f;

        // Why this control can't be given this, or null.
        public static string Refusal(DrawnControl control, string set)
        {
            if (control.Pressed)
            {
                return set == null ? null : "'" + control.Text + "' is pressed, not set; leave out set.";
            }
            if (set == null)
            {
                return "'" + control.Text + "' takes a value; give set: " + Takes(control) + ".";
            }
            return Fits(control, set) ? null : "'" + control.Text + "' takes " + Takes(control) + ".";
        }

        public static bool TryNumber(string text, out float number)
        {
            return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && !float.IsNaN(number) && !float.IsInfinity(number);
        }

        public static string Text(float number)
        {
            return number.ToString("0.###", CultureInfo.InvariantCulture);
        }

        public static string Text(string low, string high)
        {
            return low + Between + high;
        }

        // A slider hands back whole steps when it rounds.
        public static float Number(string set, float min, float max, float roundTo)
        {
            float number;
            TryNumber(set, out number);
            number = Mathf.Clamp(number, min, max);
            return Rounded(number, roundTo);
        }

        private static float Rounded(float number, float roundTo)
        {
            return roundTo > 0f ? Mathf.RoundToInt(number / roundTo) * roundTo : number;
        }

        public static void Read(string set, ref FloatRange range, float roundTo = 0f)
        {
            string[] ends = set.Split(Between);
            TryNumber(ends[0], out range.min);
            TryNumber(ends[1], out range.max);
            range.min = Rounded(range.min, roundTo);
            range.max = Rounded(range.max, roundTo);
        }

        public static void Read(string set, ref IntRange range)
        {
            FloatRange read = default(FloatRange);
            Read(set, ref read);
            range.min = Mathf.RoundToInt(read.min);
            range.max = Mathf.RoundToInt(read.max);
        }

        public static void Read(string set, ref QualityRange range)
        {
            string[] ends = set.Split(Between);
            Enum.TryParse(ends[0].Trim(), true, out range.min);
            Enum.TryParse(ends[1].Trim(), true, out range.max);
        }

        private static string Takes(DrawnControl control)
        {
            switch (control.Kind)
            {
                case DrawnControl.Tick: return DrawnControl.TickOn + " or " + DrawnControl.TickOff;
                case DrawnControl.Slider: return "a number from " + Text(control.Min ?? 0f) + " to " + Text(control.Max ?? 0f);
                case DrawnControl.Range: return control.Max == null
                    ? "two qualities, lowest first, such as " + Text(nameof(QualityCategory.Normal), nameof(QualityCategory.Legendary))
                    : "two numbers from " + Text(control.Min ?? 0f) + " to " + Text(control.Max.Value) + ", lowest first" + (control.Gap > 0f ? " and at least " + Text(control.Gap) + " apart" : "") + ", such as " + Text(Text(control.Min ?? 0f), Text(control.Max.Value));
                default: return "text of up to " + MostLetters + " characters";
            }
        }

        private static bool Fits(DrawnControl control, string set)
        {
            float number;
            switch (control.Kind)
            {
                case DrawnControl.Tick: return set == DrawnControl.TickOn || set == DrawnControl.TickOff;
                case DrawnControl.Slider: return TryNumber(set, out number) && number >= control.Min && number <= control.Max;
                case DrawnControl.Range: return FitsRange(control, set.Split(Between));
                default: return set.Length <= MostLetters;
            }
        }

        private static bool FitsRange(DrawnControl control, string[] ends)
        {
            if (ends.Length != Ends)
            {
                return false;
            }
            if (control.Max == null)
            {
                QualityCategory worst;
                QualityCategory best;
                return IsQuality(ends[0], out worst) && IsQuality(ends[1], out best) && worst <= best;
            }
            float low;
            float high;
            return TryNumber(ends[0], out low) && TryNumber(ends[1], out high) && low >= control.Min && high <= control.Max && low <= high && high - low >= control.Gap - Slack;
        }

        private static bool IsQuality(string text, out QualityCategory quality)
        {
            return Enum.TryParse(text.Trim(), true, out quality) && Enum.IsDefined(typeof(QualityCategory), quality);
        }
    }
}
