using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using RimWorld;
using Verse;

// New-game setup: what the agent log records while a game exists but has not started.
internal static partial class Program
{
    private const float WholePlanet = 100f;
    private static readonly string[] ReplacingTools = { "load_game", "leave_game", "start_setup" };
    private static readonly Regex ClockTime = new Regex(@"^\d\d:\d\d:\d\d$");

    private static void RegisterNewGameSetupChecks()
    {
        Test("SU6_setup_entry", CheckSetupLogEntry);
        Test("SU7_planet_sizes", CheckPlanetSizes);
        Test("SU8_save_schemas", CheckSaveNameSchemas);
    }

    // Every tool that writes a save says how long its name may be; one that only loads takes any name.
    private static void CheckSaveNameSchemas()
    {
        Func<string, string, int?> limit = (tool, field) =>
        {
            var schema = (Dictionary<string, object>)ToolProperties(Tool(tool))[field];
            return schema.TryGetValue("maxLength", out object most) ? (int?)most : null;
        };
        Check(limit("save_game", "name") == GameSaveNameLimit, "save_game gives the limit on its name");
        foreach (string tool in ReplacingTools)
        {
            Check(limit(tool, "saveFirst") == GameSaveNameLimit, tool + " gives the limit on saveFirst");
        }
        Check(limit("load_game", "name") == null, "a save to load may have a longer name");
    }

    // The sizes offered are the world screen's own, its development-mode one included.
    private static void CheckPlanetSizes()
    {
        var offered = (float[])typeof(Page_CreateWorldParams).GetField("PlanetCoveragesDev", Static).GetValue(null);
        var taken = (int[])mod.GetType("RiMCP.Shared.WorldShape", true).GetField("Coverages", Static).GetValue(null);
        Check(taken.Select(percent => percent / WholePlanet).OrderBy(share => share).SequenceEqual(offered.OrderBy(share => share)), "generate_world takes every size the game offers: " + string.Join(", ", offered));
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
