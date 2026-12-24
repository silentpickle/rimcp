using System.Reflection;
using RiMCP.Util;
using RimWorld;
using Verse;

namespace RiMCP.Command
{
    // The tool the player was placing or marking with. It goes back as it was, not through the manager's
    // Select: that turns a building to its usual facing and reads what is selected at that moment.
    // Why: docs/DESIGN.md#options-that-ask-for-a-target
    internal sealed class HeldTool
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly FieldInfo Tool = typeof(DesignatorManager).GetField("selectedDesignator", Private);
        private static readonly FieldInfo Style = typeof(DesignatorManager).GetField("selectedStyle", Private);

        private readonly DesignatorManager hand;
        private readonly Designator tool;
        private readonly DrawStyleDef style;
        // The area brushes share one area, so the same brush can come back painting another.
        private readonly Area brushArea;

        public HeldTool(DesignatorManager hand)
        {
            this.hand = hand;
            tool = hand.SelectedDesignator;
            style = hand.SelectedStyle;
            brushArea = Designator_AreaAllowed.SelectedArea;
        }

        // Puts away a tool that has come to hand since, and gives back the player's own. On another map
        // it stays away, as the game has it. Returns the label of the tool put away, or null.
        public string GiveBack(bool sameMap)
        {
            string given = PutAway();
            Designator_AreaAllowed.selectedArea = sameMap ? brushArea : null;
            if (sameMap && tool != null && Tool != null && Style != null)
            {
                Tool.SetValue(hand, tool);
                Style.SetValue(hand, style);
            }
            return given;
        }

        private string PutAway()
        {
            Designator now = hand.SelectedDesignator;
            if (now == null || (now == tool && Designator_AreaAllowed.SelectedArea == brushArea))
            {
                return null;
            }
            string label = GameText.Clean(now.Label);
            hand.Deselect();
            return label;
        }
    }
}
