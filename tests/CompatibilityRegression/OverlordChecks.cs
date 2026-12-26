using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Verse;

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
    private const int LogEntryId = 4207;
    private const int WorldObjectId = 31;
    private const int MostFollowed = 30;
    private const int SocialLogSize = 150;

    private static void RegisterOverlordChecks()
    {
        Test("OV1_role_order", CheckScreenRoleOrder);
        Test("OV2_player_camera", CheckScreenPlayerCamera);
        Test("OV3_tab_names", CheckInspectTabNames);
        Test("OV4_tab_matches", CheckInspectTabMatches);
        Test("OV5_log_cursor", CheckLogCursor);
        Test("OV6_log_losses", CheckLogLosses);
        Test("OV7_log_budget", CheckLogBudget);
        Test("OV8_world_focus", CheckWorldFocusArguments);
        Test("OV9_zone_middle", CheckZoneMiddle);
        Test("OV10_slow_pan", CheckSlowPlayerPan);
        Test("OV11_follow_arguments", CheckFollowArguments);
        Test("OV12_follow_pace", CheckFollowPace);
        Test("OV13_follow_yields", CheckFollowYields);
        Test("OV14_group_fit", CheckFollowGroupFit);
        Test("OV15_caption_arguments", CheckCaptionArguments);
        Test("OV16_caption_lines", CheckCaptionLines);
        Test("OV17_clean_shot", CheckCleanShotEnds);
        Test("OV18_card_arguments", CheckPawnCardArguments);
    }

    // Colonists come before raiders, and wild animals last, so a full list keeps who matters.
    private static void CheckScreenRoleOrder()
    {
        string[] order = { "colonist", "slave", "prisoner", "hostile", "guest", "ghoul", "colonyMech", "entity", "colonyAnimal", "other", "wildAnimal", "somethingNew" };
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

    private static object DecodeLogCursor(string text)
    {
        return Invoke("RiMCP.Read.LogCursor", "Decode", text);
    }

    private static void CheckLogCursor()
    {
        const string Load = "ab12cd34-2";
        object cursor = DecodeLogCursor(Load + ":" + LogEntryId);
        Check(Field<string>(cursor, "LoadId") == Load && Field<int>(cursor, "EntryId") == LogEntryId, "a cursor reads back");
        Check((string)cursor.GetType().GetMethod("Encode").Invoke(cursor, null) == Load + ":" + LogEntryId, "and writes the same text");
        Check(DecodeLogCursor(null) == null && DecodeLogCursor(" ") == null, "no cursor is a first read");
        foreach (string bad in new[] { "7", ":7", Load + ":", Load + ":x", Load + ":-7" })
        {
            ExpectBridgeError(BadRequest, () => DecodeLogCursor(bad));
        }
    }

    // Only a full social log with nothing left from before the cursor can have dropped entries.
    private static void CheckLogLosses()
    {
        Func<int, int, bool> lost = (count, oldest) => (bool)Invoke("RiMCP.Read.LogRules", "MayHaveLost", count, oldest, LogEntryId);
        Check(lost(SocialLogSize, LogEntryId + 1), "full, and all newer");
        Check(!lost(SocialLogSize - 1, LogEntryId + 1), "not full");
        Check(!lost(SocialLogSize, LogEntryId), "the entry last read is still there");
    }

    private static void CheckLogBudget()
    {
        MethodInfo fill = mod.GetType("RiMCP.Read.LogRules", true).GetMethod("Fill", Static).MakeGenericMethod(typeof(int));
        Func<int, int, int[], string> take = (limit, budget, sizes) =>
            string.Join(",", ((List<int>)fill.Invoke(null, new object[] { sizes, limit, budget, (Func<int, int>)(size => size) })).ToArray());
        int[] rows = { 5, 4, 3 };
        Check(take(rows.Length, 12, rows) == "5,4,3", "a budget just large enough takes all");
        Check(take(rows.Length, 11, rows) == "5,4", "one byte less leaves the last for the next page");
        Check(take(1, 12, rows) == "5", "the limit counts entries");
        Check(take(rows.Length, 1, rows) == "5", "one entry always goes, so a reader is never stuck");
        Check(take(rows.Length, 1, Array.Empty<int>()).Length == 0, "nothing to read is an empty page");
    }

    private static object WorldFocusBody(string targetId, int? x, int? z, string inspect)
    {
        object body = FocusBody(targetId, x, z, null, null, null);
        body.GetType().GetProperty("WorldObjectId").SetValue(body, WorldObjectId);
        body.GetType().GetProperty("Inspect").SetValue(body, inspect);
        return body;
    }

    private static void CheckWorldFocusArguments()
    {
        Check(FocusRefusal(WorldFocusBody(null, null, null, null)) == null, "a world object alone passes");
        Check(FocusRefusal(WorldFocusBody(null, null, null, "caravanHealth")) == null, "with any tab name");
        Check(FocusRefusal(WorldFocusBody("Human12", null, null, null)) != null, "with a thing too it is refused");
        Check(FocusRefusal(WorldFocusBody(null, 1, 1, null)) != null, "with a cell too it is refused");
        object cell = FocusBody(null, 1, 1, null, null, null);
        cell.GetType().GetProperty("Inspect").SetValue(cell, "health");
        Check(FocusRefusal(cell) != null, "a cell has no tab to open");
    }

    // The middle of an L or a ring is outside it; the cell shown must be one of its own.
    private static void CheckZoneMiddle()
    {
        Func<IntVec3[], IntVec3> middle = cells => (IntVec3)Invoke(CameraType("CameraCommandService"), "MiddleOf", new List<IntVec3>(cells));
        IntVec3 corner = new IntVec3(0, 0, 0);
        IntVec3 centre = new IntVec3(1, 0, 0);
        IntVec3 end = new IntVec3(2, 0, 0);
        Check(middle(new[] { corner, centre, end }) == centre, "a row is shown by its middle cell");
        Check(middle(new[] { corner, end }) != centre, "a gap in the middle is not shown");
        Check(middle(new[] { corner }) == corner, "one cell is its own middle");
    }

    // At a high frame rate, zoomed in, a player's pan moves less than the tolerance each frame.
    private static void CheckSlowPlayerPan()
    {
        const int Frames = 5;
        const float FrameSeconds = 0.01f;
        const float Step = MoveTolerance / 2f;
        Type watch = CameraType("CameraWatch");
        Invoke(watch, "Reset");
        try
        {
            for (int i = 0; i < Frames; i++)
            {
                Observe(View(MapA, StartX + i * Step, StartZ, StartSize), i * FrameSeconds);
            }
            Check(Hold(Frames * FrameSeconds).HasValue, "a slow pan holds the camera for the player");
        }
        finally
        {
            Invoke(watch, "Reset");
        }
    }

    private static object FollowBody(string[] targets, int? worldObject, bool stop, string zoom)
    {
        Type type = CameraType("CameraFollow").GetNestedType("FollowCameraBody", BindingFlags.NonPublic | BindingFlags.Public);
        object body = Activator.CreateInstance(type);
        type.GetProperty("TargetIds").SetValue(body, targets);
        type.GetProperty("WorldObjectId").SetValue(body, worldObject);
        type.GetProperty("Stop").SetValue(body, stop);
        type.GetProperty("Zoom").SetValue(body, zoom);
        return body;
    }

    private static void CheckFollowArguments()
    {
        Type follow = CameraType("CameraFollow");
        string[] one = { "Human12" };
        string[] most = Enumerable.Range(0, MostFollowed).Select(i => "Human" + i).ToArray();
        Action<object> accept = body => Invoke(follow, "Validate", body);
        Action<object> refuse = body => ExpectCommandError(BadRequest, () => Invoke(follow, "Validate", body));
        accept(FollowBody(one, null, false, "close"));
        accept(FollowBody(most, null, false, null));
        accept(FollowBody(null, WorldObjectId, false, null));
        accept(FollowBody(null, null, true, null));
        refuse(FollowBody(null, null, false, null));
        refuse(FollowBody(Array.Empty<string>(), null, false, null));
        refuse(FollowBody(one, WorldObjectId, false, null));
        refuse(FollowBody(one, null, true, null));
        refuse(FollowBody(one, null, false, "nearest"));
        refuse(FollowBody(most.Concat(one).ToArray(), null, false, null));
    }

    // The camera closes on its target every frame without passing it, and a long frame is no lurch.
    private static void CheckFollowPace()
    {
        const float LongestFrame = 0.1f;
        Func<float, float> share = seconds => (float)Invoke(CameraType("FollowRules"), "Share", seconds);
        Check(share(0f) == 0f, "no time, no move");
        Check(share(LongestFrame / 2f) > 0f && share(LongestFrame / 2f) < share(LongestFrame) && share(LongestFrame) < 1f, "longer frames close more, never all");
        Check(share(1f) == share(LongestFrame), "a hitch counts as the longest frame");
    }

    private static void CheckFollowYields()
    {
        const float Nudge = 0.05f;
        const float Rounding = 0.01f;
        Func<object, bool> disturbed = now => (bool)Invoke(CameraType("FollowRules"), "Disturbed", View(MapA, StartX, StartZ, StartSize), now);
        Check(!disturbed(View(MapA, StartX, StartZ, StartSize)), "the camera where it was put is undisturbed");
        Check(!disturbed(View(MapA, StartX + Rounding, StartZ - Rounding, StartSize)), "rounding is not the player");
        Check(disturbed(View(MapA, StartX + Nudge, StartZ, StartSize)) && disturbed(View(MapA, StartX, StartZ - Nudge, StartSize)), "the smallest pan is");
        Check(disturbed(View(MapA, StartX, StartZ, StartSize + Nudge)), "and so is zooming");
        Check(disturbed(View(MapB, StartX, StartZ, StartSize)), "and another map");
    }

    private static void CheckFollowGroupFit()
    {
        const float Wide = 80f;
        const float Tall = 40f;
        const float Square = 1f;
        const float TwiceAsWide = 2f;
        const float Margin = 6f;
        Func<float, float, float, float> fit = (width, height, aspect) => (float)Invoke(CameraType("FollowRules"), "FitSize", width, height, aspect, CameraMinSize, CameraMaxSize);
        Check(fit(0f, 0f, Square) == CameraMinSize, "a tight group is shown no closer than the game goes");
        Check(fit(0f, Tall, Square) == Tall / 2f + Margin, "a tall group fits by its height");
        Check(fit(Wide, 0f, TwiceAsWide) == Wide / TwiceAsWide / 2f + Margin, "a wide one by its width on this screen");
        Check(fit(Wide * Wide, 0f, Square) == CameraMaxSize, "a scattered one as far out as the game goes");
    }

    private static object CaptionBody(string text, int? seconds, bool clear)
    {
        Type type = CameraType("CaptionCommandService").GetNestedType("CaptionBody", BindingFlags.NonPublic | BindingFlags.Public);
        object body = Activator.CreateInstance(type);
        type.GetProperty("Text").SetValue(body, text);
        type.GetProperty("Seconds").SetValue(body, seconds);
        type.GetProperty("Clear").SetValue(body, clear);
        return body;
    }

    private static void CheckCaptionArguments()
    {
        const int Longest = 160;
        const int LongestSeconds = 300;
        Type service = CameraType("CaptionCommandService");
        Func<object, object> accept = body => Invoke(service, "Validate", body);
        Action<object> refuse = body => ExpectCommandError(BadRequest, () => Invoke(service, "Validate", body));
        Check((string)accept(CaptionBody(" Building the kitchen ", LongestSeconds, false)) == "Building the kitchen", "text is trimmed");
        Check(accept(CaptionBody(new string('x', Longest), 1, false)) != null, "the longest line passes");
        Check(accept(CaptionBody(null, null, true)) == null, "clearing needs no text");
        refuse(CaptionBody(null, null, false));
        refuse(CaptionBody("  ", null, false));
        refuse(CaptionBody("Both", null, true));
        refuse(CaptionBody(new string('x', Longest + 1), null, false));
        refuse(CaptionBody("Short", 0, false));
        refuse(CaptionBody("Long", LongestSeconds + 1, false));
    }

    // One line per agent, three at most, each gone when its time is up.
    private static void CheckCaptionLines()
    {
        const float Life = 10f;
        Type strip = mod.GetType("RiMCP.UI.CaptionStrip", true);
        string[] agents = { "main", "scribe", "medic", "scout" };
        Func<float, string> shown = now => string.Join(",", ((IEnumerable)Invoke(strip, "Shown", now)).Cast<object>().Select(line => Field<string>(line, "Who") + "=" + Field<string>(line, "Text")).ToArray());
        try
        {
            Invoke(strip, "Set", agents[0], "one", Life, 0f);
            Invoke(strip, "Set", agents[0], "two", Life, 1f);
            Check(shown(1f) == "main=two", "a new line replaces the agent's last, got " + shown(1f));
            Check(shown(Life) == "main=two" && shown(Life + 1f).Length == 0, "it lasts its time and no longer");
            foreach (string agent in agents)
            {
                Invoke(strip, "Set", agent, "x", Life, 0f);
            }
            Check(shown(0f) == "scribe=x,medic=x,scout=x", "a fourth agent pushes out the oldest line");
            Check((bool)Invoke(strip, "Clear", "medic") && !(bool)Invoke(strip, "Clear", "medic"), "clearing says whether there was a line");
            Check(shown(0f) == "scribe=x,scout=x", "and leaves the others");
        }
        finally
        {
            foreach (string agent in agents)
            {
                Invoke(strip, "Clear", agent);
            }
        }
    }

    // Whatever goes wrong, the interface comes back.
    private static void CheckCleanShotEnds()
    {
        Func<float, bool, bool, bool> over = (left, sameGame, needed) => (bool)Invoke(CameraType("CleanShot"), "Over", left, sameGame, needed);
        Check(!over(1f, true, false), "time left, same game, nobody needs it");
        Check(over(0f, true, false), "time is up");
        Check(over(1f, false, false), "another game");
        Check(over(1f, true, true), "the player or a window needs it");
        Func<bool, bool, string> refusal = (playersOwn, waiting) => (string)Invoke(CameraType("CleanShot"), "Refusal", playersOwn, waiting);
        Check(refusal(false, false) == null, "nothing in the way");
        Check(refusal(true, false) != null && refusal(false, true) != null, "the player's own mode and a waiting window are left alone");
    }

    private static void CheckPawnCardArguments()
    {
        const int LongestSeconds = 120;
        Type service = CameraType("PawnCardCommandService");
        Type type = service.GetNestedType("PawnCardBody", BindingFlags.NonPublic | BindingFlags.Public);
        Action<string, int?, bool> validate = (pawn, seconds, hide) =>
        {
            object body = Activator.CreateInstance(type);
            type.GetProperty("PawnId").SetValue(body, pawn);
            type.GetProperty("Seconds").SetValue(body, seconds);
            type.GetProperty("Hide").SetValue(body, hide);
            Invoke(service, "Validate", body);
        };
        validate("Human12", null, false);
        validate("Human12", LongestSeconds, false);
        validate(null, null, true);
        ExpectCommandError(BadRequest, () => validate(null, null, false));
        ExpectCommandError(BadRequest, () => validate("Human12", null, true));
        ExpectCommandError(BadRequest, () => validate("Human12", 0, false));
        ExpectCommandError(BadRequest, () => validate("Human12", LongestSeconds + 1, false));
    }
}
