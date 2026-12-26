using System;
using Verse;

namespace RiMCP.Util
{
    internal static class GameText
    {
        // Game text as an agent should read it: rich-text tags removed and surrounding space trimmed.
        // Whether the text contains this, in any case.
        public static bool Mentions(string text, string query)
        {
            return text != null && text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // Why the game greys out a button or option.
        public static string DisabledReason(string reason)
        {
            return string.IsNullOrEmpty(reason) ? "Unavailable." : Clean(reason);
        }

        public static string Clean(string text)
        {
            return string.IsNullOrEmpty(text) ? text : text.StripTags().Trim();
        }
    }
}
