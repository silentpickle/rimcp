using Verse;

namespace RiMCP.Util
{
    internal static class GameText
    {
        // Game text as an agent should read it: rich-text tags removed and surrounding space trimmed.
        public static string Clean(string text)
        {
            return string.IsNullOrEmpty(text) ? text : text.StripTags().Trim();
        }
    }
}
