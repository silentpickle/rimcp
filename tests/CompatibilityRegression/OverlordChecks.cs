using System;
using System.Collections.Generic;
using System.Linq;

// What the narrator reads and shows: the order of pawns on screen, the player's camera in the reply,
// and inspect tab names. Reading a real screen needs a running game.
internal static partial class Program
{
    private const string ScreenService = "RiMCP.Read.ScreenReadService";
    private const string InspectTabNames = "RiMCP.Command.InspectTabs";
    private const float MovedAgo = 3.9f;
    private const float HeldFor = 1.1f;
    private const int MovedSeconds = 3;
    private const int HeldSeconds = 2;

    private static void RegisterOverlordChecks()
    {
        Test("OV1_role_order", CheckScreenRoleOrder);
        Test("OV2_player_camera", CheckScreenPlayerCamera);
        Test("OV3_tab_names", CheckInspectTabNames);
        Test("OV4_tab_matches", CheckInspectTabMatches);
    }

    // Colonists come before raiders, and wild animals last, so a full list keeps who matters.
    private static void CheckScreenRoleOrder()
    {
        string[] order = { "colonist", "slave", "prisoner", "hostile", "guest", "colonyAnimal", "other", "wildAnimal", "somethingNew" };
        int[] ranks = order.Select(role => (int)Invoke(ScreenService, "Rank", role)).ToArray();
        Check(ranks.SequenceEqual(ranks.OrderBy(rank => rank)) && ranks.Distinct().Count() == order.Length, "ranks " + string.Join(",", ranks));
    }

    private static void CheckScreenPlayerCamera()
    {
        var still = (Dictionary<string, object>)Invoke(ScreenService, "Player", null, null);
        Check(still.Count == 0, "a player who never moved the camera has nothing to say");
        var moved = (Dictionary<string, object>)Invoke(ScreenService, "Player", MovedAgo, HeldFor);
        Check((int)moved["movedCameraSecondsAgo"] == MovedSeconds && (int)moved["cameraHeldForSeconds"] == HeldSeconds, "seconds round down since the move and up for the hold");
        var after = (Dictionary<string, object>)Invoke(ScreenService, "Player", MovedAgo, null);
        Check(!after.ContainsKey("cameraHeldForSeconds"), "no hold is left out");
    }

    private static string TabName(string key, string type)
    {
        return (string)Invoke(InspectTabNames, "NameOf", key, type);
    }

    private static void CheckInspectTabNames()
    {
        Check(TabName("TabHealth", "ITab_Pawn_Health") == "health", "TabHealth is health");
        Check(TabName("TabCasketContents", "ITab_ContentsCasket") == "casketContents", "only the prefix goes");
        Check(TabName("Nutrition", "ITab_BiosculpterNutritionStorage") == "nutrition", "a key with no prefix keeps its words");
        Check(TabName("Tab", "ITab_Mod") == "tab", "a bare prefix is kept");
        Check(TabName(null, "ITab_Mod") == "iTab_Mod" && TabName("", "ITab_Mod") == "iTab_Mod", "a tab with no key goes by its class");
    }

    private static void CheckInspectTabMatches()
    {
        Func<string, string, bool> matches = (asked, label) => (bool)Invoke(InspectTabNames, "Matches", asked, "TabCharacter", "ITab_Pawn_Character", label);
        Check(matches("character", "Bio") && matches("CHARACTER", "Bio"), "by name, in any case");
        Check(matches("bio", "Bio"), "by the label on the tab");
        Check(!matches("gear", "Bio") && !matches("gear", null), "another tab is not it");
    }
}
