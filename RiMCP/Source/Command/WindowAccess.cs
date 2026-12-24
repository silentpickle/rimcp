using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Settings;
using RiMCP.Shared;
using Verse;

namespace RiMCP.Command
{
    // Keeps a window from doing what a tool that is switched off would do, however an agent came to it.
    // Why: docs/DESIGN.md#any-window
    internal static class WindowAccess
    {
        // A main tab reaches what tools of all these groups do.
        private static readonly string[] Groups = { ToolGroups.Administration, ToolGroups.Orders, ToolGroups.PawnControl, ToolGroups.Decisions };

        // Windows that are the work of one tool, by class name.
        private static readonly Dictionary<string, string> Owners = new Dictionary<string, string>
        {
            { "Dialog_LoadTransporters", "commit_launch" },
            { "Dialog_FormCaravan", "commit_caravan_draft" },
            { "Dialog_SplitCaravan", "order_caravan" },
            { "Dialog_Trade", "commit_trade" }
        };

        // Whether a window leads to nearly every other: a main tab, whatever opened it, and all that
        // comes from one.
        public static bool ReachesAll(string tool, Window window, Interaction from)
        {
            return tool == OpenWindowService.Tool || window is MainTabWindow || from != null && from.ReachesAll;
        }

        // Why agents can't answer this window, or null.
        public static string Refusal(AccessState access, Interaction interaction)
        {
            string window = interaction.Dialog.View?.Handle.Drawer?.Name ?? interaction.Dialog.Window?.GetType().Name;
            return Refusal(access, interaction.ReachesAll, interaction.Tool == BlockingWindows.Tool && interaction.Dialog.View != null, window) ??
                GameActions.SwitchedOff(interaction.Origin?.StandsFor, access);
        }

        // One nobody asked for could be about anything, so without an owner it takes every tool.
        internal static string Refusal(AccessState access, bool reachesAll, bool unasked, string window)
        {
            string owner = null;
            if (window != null)
            {
                Owners.TryGetValue(window, out owner);
            }
            if (reachesAll || unasked && owner == null)
            {
                return Closed(access);
            }
            ToolSpec spec = owner == null ? null : ToolManifest.McpTools.First(each => each.Name == owner);
            return spec == null || access.AllowsTool(spec) ? null : "This window does what " + owner + " does, which is off in RimMCP settings, so it is the player's to answer.";
        }

        // The tool that is off though a main tab would do its work all the same, as a refusal, or null.
        internal static string Closed(AccessState access)
        {
            ToolSpec off = ToolManifest.McpTools.FirstOrDefault(spec => Groups.Contains(spec.Group) && !access.AllowsTool(spec));
            return off == null ? null : "A window like this can do what " + off.Name + " does, which is off in RimMCP settings, so agents cannot use it.";
        }
    }
}
