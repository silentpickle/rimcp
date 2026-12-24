using System;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using Verse;

// New-game setup: what the agent log records while a game exists but has not started.
internal static partial class Program
{
    private static readonly Regex ClockTime = new Regex(@"^\d\d:\d\d:\d\d$");

    private static void RegisterNewGameSetupChecks()
    {
        Test("SU6_setup_entry", CheckSetupLogEntry);
    }

    // The game's date needs a world, which a new game has none of until one is generated.
    private static void CheckSetupLogEntry()
    {
        var game = (Game)FormatterServices.GetUninitializedObject(typeof(Game));
        game.tickManager = (TickManager)FormatterServices.GetUninitializedObject(typeof(TickManager));
        typeof(Game).GetField("initData", Members).SetValue(game, FormatterServices.GetUninitializedObject(typeof(GameInitData)));
        Current.Game = game;
        try
        {
            LogCall("Begin", "generate_world", "Setup");
            LogCall("Done", "Generated a world", Array.Empty<object>());
            LogCall("End", Ok, null, (bool?)true);
            object entry = LogEntries().Last();
            Check(Field<string>(entry, "Tool") == "generate_world" && Field<string>(entry, "Line") == "Generated a world", "a change made in setup is logged");
            Check(Field<int?>(entry, "Tick") == null && ClockTime.IsMatch(Field<string>(entry, "When")), "with the clock's time, since the new game has no date yet: " + Field<string>(entry, "When"));
        }
        finally
        {
            Current.Game = null;
            LogCall("Reset");
        }
    }
}
