using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RiMCP.Command
{
    // Shows viewers a pawn's inspect tab: selects the pawn and opens the tab, as clicking does.
    internal static class CameraInspect
    {
        public const string None = "none";

        private static readonly Dictionary<string, Type> Tabs = new Dictionary<string, Type>
        {
            { "needs", typeof(ITab_Pawn_Needs) },
            { "health", typeof(ITab_Pawn_Health) },
            { "gear", typeof(ITab_Pawn_Gear) },
            { "social", typeof(ITab_Pawn_Social) },
            { "character", typeof(ITab_Pawn_Character) },
        };

        public static void Validate(string inspect, string targetId)
        {
            if (inspect == null)
            {
                return;
            }
            if (inspect != None && !Tabs.ContainsKey(inspect))
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'inspect' must be one of " + string.Join(", ", Tabs.Keys.Concat(new[] { None })) + ".");
            }
            if (inspect != None && string.IsNullOrEmpty(targetId))
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'inspect' needs a pawn targetId.");
            }
        }

        // Clears the selection, which closes the inspect pane.
        public static string Close()
        {
            Find.Selector.ClearSelection();
            Find.MainTabsRoot.EscapeCurrentTab(false);
            return None;
        }

        // Returns the tab now open, or none.
        public static string Show(Thing thing, string inspect)
        {
            if (inspect == None)
            {
                return Close();
            }
            Find.Selector.ClearSelection();
            if (!(thing is Pawn))
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'inspect' opens a pawn's tabs; the target is not a pawn.");
            }
            Find.Selector.Select(thing, false, false);
            InspectTabBase tab = InspectPaneUtility.OpenTab(Tabs[inspect]);
            return tab == null ? None : inspect;
        }
    }
}
