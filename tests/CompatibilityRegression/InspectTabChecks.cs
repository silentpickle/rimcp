using System;
using System.Linq;

// Inspect tabs and information cards opened as windows: what is refused, whose tab is read, and which
// window on the stack is that tab's. Drawing one needs a running game.
internal static partial class Program
{
    // Buttons the game draws in its tabs and windows only in development mode, and names that look alike.
    private static readonly string[] DevelopmentLabels = { "DEV: AllRelations", "Dev tool...", "Devtool...", "Debug: Finish now", "(Debug) Add goodwill" };
    private static readonly string[] PlayLabels = { "Devilstrand", "Dev", "Dev Patel", "Developing", "Debugger" };

    private static void RegisterInspectTabChecks()
    {
        Test("IT1_development_labels", CheckDevelopmentLabels);
    }

    private static void CheckDevelopmentLabels()
    {
        Func<string, bool> shut = label => (bool)Invoke(WindowCommands + "GameActions", "DevelopmentOnly", label);
        string open = string.Join(", ", DevelopmentLabels.Where(label => !shut(label)).ToArray());
        Check(open.Length == 0, "these are development tools: " + open);
        string wrong = string.Join(", ", PlayLabels.Where(shut).ToArray());
        Check(wrong.Length == 0 && !shut(null), "and these are not: " + wrong);
    }
}
