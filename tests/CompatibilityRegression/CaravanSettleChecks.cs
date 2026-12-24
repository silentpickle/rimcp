using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;

// Which caravan actions take a tile, the search for a settleable tile nearby, and settle_caravan's
// refusal without confirm. Whether the game allows a tile needs a world, so it can only be checked live.
internal static partial class Program
{
    private const string TilesType = "RiMCP.Read.CaravanTiles";
    private const string SettleType = "RiMCP.Command.SettleService";
    private const int SearchStart = 10;
    private const int SearchRings = 3;
    private const int SearchMax = 5;

    private static void RegisterCaravanSettleChecks()
    {
        Test("SE1_tile_actions", CheckTileActions);
        Test("SE2_nearby_search", CheckNearbySearch);
        Test("SE3_unconfirmed_settling", CheckUnconfirmedSettling);
        Test("SE4_tile_text", CheckTileText);
    }

    private static void CheckTileActions()
    {
        foreach (string action in new[] { "travel", "settle" })
            Check((bool)Invoke(TilesType, "Takes", action), action + " takes a tile");
        foreach (string action in new[] { null, "", "enter", "attack", "Settle" })
            Check(!(bool)Invoke(TilesType, "Takes", action), "'" + action + "' does not");
    }

    // On a line of tiles, where each ring adds the two next to the last ones.
    private static List<int> SearchLine(Func<int, bool> accept, int rings, int max)
    {
        Func<int, IEnumerable<int>> neighbors = tile => new[] { tile - 1, tile + 1 };
        MethodInfo nearest = ReadType("CaravanTiles").GetMethod("Nearest", Static).MakeGenericMethod(typeof(int));
        return (List<int>)nearest.Invoke(null, new object[] { SearchStart, neighbors, accept, rings, max });
    }

    private static string Listed(IEnumerable<int> tiles)
    {
        return string.Join(",", tiles.Select(tile => tile.ToString(CultureInfo.InvariantCulture)).ToArray());
    }

    private static void CheckNearbySearch()
    {
        Check(Listed(SearchLine(tile => true, SearchRings, SearchMax)) == "9,11,8,12,7", "nearest first, the start left out, up to the limit");
        Check(Listed(SearchLine(tile => tile > SearchStart, SearchRings, SearchMax)) == "11,12,13", "only tiles within the rings that are accepted");
        Check(SearchLine(tile => false, SearchRings, SearchMax).Count == 0, "nothing accepted gives nothing");
    }

    private static void CheckUnconfirmedSettling()
    {
        Check(Invoke(SettleType, "Unconfirmed", true, "Caravan", Array.Empty<string>()) == null, "confirmed settling goes ahead");
        string[] warnings = { "Rivertown is near." };
        string refusal = (string)Invoke(SettleType, "Unconfirmed", false, "Caravan", warnings);
        Check(refusal.Contains("new colony") && refusal.Contains("Rivertown is near.") && refusal.Contains("confirm true"), "the refusal says what happens and the game's warnings: " + refusal);
    }

    private static void CheckTileText()
    {
        foreach (string text in new[] { null, "", " ", "north" })
            ExpectBridgeError(BadRequest400, () => Invoke(TilesType, "RequireTile", text));
    }
}
