using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

// Windows read through what they draw: how marks become lines and controls, which ids last, what a
// control may be given, whose window it is, and what is never opened. Drawing one needs a running game.
internal static partial class Program
{
    private const string WindowCommands = "RiMCP.Command.";
    private const float LineHeight = 30f;
    private const float CellWidth = 100f;
    private const float BoxSide = 24f;
    private const int ListSpace = 1;
    private const int SecondPage = 1;
    private const string FirstCount = "250";
    private const string LaterCount = "249";
    private static readonly string[] PlayGroups = { "observe", "administration", "orders", "pawnControl", "decisions" };
    private static readonly string[] AllPeople = { "Ann", "Bea", "Cid" };
    private static readonly string[] TwoPeople = { "Ann", "Cid" };
    private static readonly string[] PlayersWindows =
    {
        "RimWorld.Dialog_Options", "RimWorld.Dialog_ModSettings", "RimWorld.Page_ModsConfig", "RimWorld.Dialog_SaveFileList_Load", "RimWorld.MainTabWindow_Menu", "LudeonTK.Dialog_Debug"
    };
    private static readonly string[] PlayWindows =
    {
        "RimWorld.Dialog_AutoSlaughter", "RimWorld.Dialog_StylingStation", "RimWorld.Dialog_LoadTransporters", "RimWorld.MainTabWindow_Animals"
    };

    private static void RegisterAnyWindowChecks()
    {
        Test("AW1_draw_members", CheckDrawMembers);
        Test("AW2_line_text", CheckLineText);
        Test("AW3_tick_states", CheckTickStates);
        Test("AW4_lasting_ids", CheckLastingIds);
        Test("AW5_scrolled_rows", CheckScrolledRows);
        Test("AW6_set_values", CheckSetValues);
        Test("AW7_barred_windows", CheckBarredWindows);
        Test("AW8_window_owner", CheckWindowOwner);
        Test("AW9_page_changes", CheckPageChanges);
        Test("AW10_tab_access", CheckTabAccess);
        Test("AW11_shut_tabs", CheckShutTabs);
        Test("AW12_answer_inputs", CheckWindowAnswerInputs);
        Test("AW13_windows_allowed", CheckWindowsNowAllowed);
        Test("AW14_name_sources", CheckNameSources);
        Test("AW15_table_columns", CheckTableColumns);
        Test("AW16_sorted_table", CheckSortedTable);
        Test("AW17_worded_row", CheckWordedRow);
        Test("AW18_swapped_rows", CheckSwappedRows);
        Test("AW19_range_gap", CheckRangeGap);
        Test("AW20_same_depth", CheckSameDepth);
        Test("AW21_player_back", CheckPlayerBack);
        Test("AW22_changes_budget", CheckChangesBudget);
        Test("AW23_window_access", CheckWindowAccess);
        Test("AW24_row_tooltip", CheckRowTooltip);
    }

    private static Type WindowType(string name)
    {
        return mod.GetType(WindowCommands + name, true);
    }

    private static object Mark(string kind, float x, float y, float width, string text = null, int space = 0, float height = LineHeight)
    {
        object mark = Activator.CreateInstance(WindowType("DrawnMark"));
        Type type = mark.GetType();
        type.GetField("Kind").SetValue(mark, Enum.Parse(WindowType("DrawnKind"), kind));
        type.GetField("Rect").SetValue(mark, new Rect(x, y, width, height));
        type.GetField("Text").SetValue(mark, text);
        type.GetField("Space").SetValue(mark, space);
        return mark;
    }

    private static object With(object mark, string field, object value)
    {
        mark.GetType().GetField(field).SetValue(mark, value);
        return mark;
    }

    private static object[] TextButton(string text, float x, float y, int space = 0)
    {
        return new[] { Mark("Frame", x, y, CellWidth, text, space), Mark("Label", x, y, CellWidth, text, space), Mark("Click", x, y, CellWidth, null, space) };
    }

    private static object PageOf(params object[][] marks)
    {
        IList list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(WindowType("DrawnMark")));
        foreach (object mark in marks.SelectMany(each => each)) list.Add(mark);
        return Invoke(WindowCommands + "DrawnPageBuilder", "Build", list, false);
    }

    private static List<object> LinesOf(object page)
    {
        return Field<IEnumerable>(page, "Rows").Cast<object>().ToList();
    }

    private static List<object> ControlsOf(object page)
    {
        return LinesOf(page).SelectMany(row => Field<IEnumerable>(row, "Controls").Cast<object>()).ToList();
    }

    private static string Texts(IEnumerable<object> all)
    {
        return string.Join(",", all.Select(each => Field<string>(each, "Text") ?? "-").ToArray());
    }

    // Every widget the recorder stands in front of, on the game being tested.
    private static void CheckDrawMembers()
    {
        string[] missing = (string[])WindowType("DrawPatches").GetProperty("Missing", Static).GetValue(null);
        Check(missing.Length == 0, "the game no longer has " + string.Join(", ", missing));
        Check((bool)WindowType("WindowTurns").GetProperty("Ready", Static).GetValue(null), "a window still draws through the delegate it keeps");
    }

    private static object[][] StockLine(string count)
    {
        return new[]
        {
            new[] { Mark("Label", 0, 0, CellWidth, "Steel"), Mark("Label", CellWidth, 0, CellWidth, count) },
            TextButton("Take", CellWidth * 2, 0),
            TextButton("Accept", 0, LineHeight * 2)
        };
    }

    private static void CheckLineText()
    {
        List<object> rows = LinesOf(PageOf(StockLine(FirstCount)));
        Check(Texts(rows) == "Steel | 250,-", "a line's labels are its text, and a button's own label is not: " + Texts(rows));
        Check(Texts(ControlsOf(PageOf(StockLine(FirstCount)))) == "Take,Accept", "each button goes by its label");
        Func<object, bool> alone = row => (bool)row.GetType().GetProperty("OnlyButtons").GetValue(row);
        Check(!alone(rows[0]) && alone(rows[1]), "a button with nothing beside it is one of the window's options");
    }

    private static void CheckTickStates()
    {
        object ticked = PageOf(new[]
        {
            Mark("Label", 0, 0, CellWidth, "Slaughter"), Mark("Click", 0, 0, CellWidth + BoxSide),
            With(Mark("Tick", CellWidth, 0, BoxSide, null, 0, BoxSide), "On", true),
            Mark("Label", 0, LineHeight, CellWidth, "Locked"),
            With(Mark("Tick", CellWidth, LineHeight, BoxSide, null, 0, BoxSide), "Disabled", true)
        });
        List<object> controls = ControlsOf(ticked);
        Check(controls.All(each => Field<string>(each, "Kind") == "tick"), "a box makes its control a tick");
        Check(Field<string>(controls[0], "Value") == "on" && Field<string>(controls[1], "Value") == "off", "with the state drawn");
        Check(Field<string>(controls[0], "DisabledReason") == null && Field<object>(controls[0], "Mark") != null, "one that takes a click can be answered");
        Check(Field<string>(controls[1], "DisabledReason") != null && Field<string>(controls[1], "Text") == "Locked", "one that takes none cannot");
    }

    private static string[] IdsOf(object page)
    {
        return ControlsOf(page).Select(control => Field<string>(control, "Id")).ToArray();
    }

    private static object PeopleTable(params string[] people)
    {
        return PageOf(people.SelectMany((name, row) => new[]
        {
            new[] { Mark("Label", 0, row * LineHeight, CellWidth, name) }, TextButton("Drop", CellWidth, row * LineHeight)
        }).ToArray());
    }

    private static void CheckLastingIds()
    {
        Check(IdsOf(PageOf(StockLine(FirstCount))).SequenceEqual(IdsOf(PageOf(StockLine(LaterCount)))), "a changing count keeps the ids");
        string[] three = IdsOf(PeopleTable(AllPeople));
        Check(three.Distinct().Count() == three.Length, "the same button on each line has an id of its own");
        Check(IdsOf(PeopleTable(TwoPeople)).SequenceEqual(new[] { three[0], three[2] }), "and keeps it when another line goes");
        string[] twins = IdsOf(PeopleTable("Ann", "Ann"));
        Check(twins[0] != twins[1], "two lines with one name still have two ids");
        object before = PeopleTable("Ann", "Bea");
        Check(!(bool)before.GetType().GetMethod("Matches").Invoke(before, new[] { PeopleTable("Ann") }), "a page with a control gone is another page");
        Check((bool)before.GetType().GetMethod("Matches").Invoke(before, new[] { PeopleTable("Bea", "Ann") }), "the same controls in another order are not");
    }

    private static void CheckScrolledRows()
    {
        object marks = Activator.CreateInstance(WindowType("DrawnMarks"));
        MethodInfo add = marks.GetType().GetMethod("Add");
        Action<object> draw = mark => add.Invoke(marks, new[] { mark });
        Action done = () => marks.GetType().GetMethod("EndPass").Invoke(marks, null);
        draw(Mark("Label", 0, 0, CellWidth, "Title"));
        draw(Mark("Label", 0, 0, CellWidth, "First", ListSpace));
        draw(Mark("Label", 0, LineHeight, CellWidth, "Second", ListSpace));
        draw(Mark("Label", 0, LineHeight * 9, CellWidth, "Footer"));
        done();
        draw(Mark("Label", 0, 0, CellWidth, "Title"));
        draw(With(Mark("Label", 0, LineHeight, CellWidth, "Second", ListSpace), "Scroll", SecondPage));
        draw(With(Mark("Label", 0, LineHeight * 2, CellWidth, "Third", ListSpace), "Scroll", SecondPage));
        done();
        IEnumerable all = (IEnumerable)marks.GetType().GetProperty("All").GetValue(marks);
        Check(Texts(all.Cast<object>()) == "Title,First,Second,Third,Footer", "a row found by scrolling follows its list, and nothing is listed twice: " + Texts(all.Cast<object>()));
    }

    private static object Settable(string kind, float? min = null, float? max = null)
    {
        object control = Activator.CreateInstance(WindowType("DrawnControl"));
        With(control, "Kind", kind);
        With(control, "Text", kind);
        With(control, "Min", min);
        return With(control, "Max", max);
    }

    // What a control takes and refuses, each separated by a space; none stands for giving nothing.
    private static void CheckTakes(object control, string taken, string refused)
    {
        Func<string, bool> takes = set => Invoke(WindowCommands + "DrawnValue", "Refusal", control, set == "none" ? null : set) == null;
        string wrong = string.Join(", ", taken.Split(' ').Where(set => !takes(set)).Concat(refused.Split(' ').Where(takes)).ToArray());
        Check(wrong.Length == 0, "a " + Field<string>(control, "Kind") + " got the wrong answer for " + wrong);
    }

    private static void CheckSetValues()
    {
        const float Most = 10f;
        CheckTakes(Settable("button"), "none", "on");
        CheckTakes(Settable("tick"), "on off", "yes none");
        CheckTakes(Settable("slider", 0f, Most), "0 10 4.5", "-0.1 10.1 NaN much");
        CheckTakes(Settable("range", 0f, Most), "0~10 3~3", "5~4 0~11 -1~4 4 1~2~3");
        CheckTakes(Settable("range"), "Normal~Legendary Good~Good", "Legendary~Normal 0~99 Fine~Good");
        int letters = (int)WindowType("DrawnValue").GetField("MostLetters", Static).GetValue(null);
        CheckTakes(Settable("text"), new string('a', letters), new string('a', letters + 1));
    }

    private static string BarOf(Type window)
    {
        return (string)WindowType("WindowDialog").GetMethod("Bar", Static, null, new[] { typeof(Type) }, null).Invoke(null, new object[] { window });
    }

    private static Type GameWindow(string name)
    {
        return typeof(Verse.Window).Assembly.GetType(name, true);
    }

    private static void CheckBarredWindows()
    {
        foreach (string name in PlayersWindows)
            Check(BarOf(GameWindow(name)) != null, name + " stays the player's");
        Check(BarOf(mod.GetType("RiMCP.UI.Window_AgentLog", true)) != null, "and so do RimMCP's own windows");
        foreach (string name in PlayWindows)
            Check(BarOf(GameWindow(name)) == null, name + " is part of play");
    }

    private static void CheckWindowOwner()
    {
        Type[] rule = { typeof(bool), typeof(bool), typeof(bool), typeof(bool) };
        MethodInfo method = WindowType("WindowOwners").GetMethod("MayOffer", Static, null, rule, null);
        Func<bool, bool, bool, bool, bool> may = (players, holdsClock, letGo, playerAway) => (bool)method.Invoke(null, new object[] { players, holdsClock, letGo, playerAway });
        Check(may(false, true, false, false), "a window the game opened that stops the clock is offered");
        Check(!may(false, false, false, false), "one that stops nothing is nobody's question");
        Check(!may(true, true, false, false) && !may(true, true, false, true), "the player's own is theirs until Unattended play lets it go");
        Check(may(true, false, true, true) && !may(true, false, true, false), "and again from when they are back");
        Check(may(false, false, true, false), "one the game opened stays on offer after it was let go");
    }

    private static void CheckPageChanges()
    {
        MethodInfo of = WindowType("DrawnChanges").GetMethod("Of", Static);
        Check(of.Invoke(null, new[] { PageOf(StockLine(FirstCount)), PageOf(StockLine(FirstCount)) }) == null, "nothing changed is null");
        var changes = (Dictionary<string, object>)of.Invoke(null, new[] { PageOf(StockLine(FirstCount)), PageOf(StockLine(LaterCount)) });
        Check(!changes.ContainsKey("controls") && ((object[])changes["newLines"]).Length == 1 && (string)((object[])changes["goneLines"])[0] == "Steel | 250", "a line whose text changed is gone and new");
    }

    // Rows told apart by a number alone share an id key, so the id alone can't say which one is meant.
    private static void CheckSwappedRows()
    {
        MethodInfo swapped = WindowType("DrawnPage").GetMethod("Swapped", Static);
        Func<object, object, string> answer = (before, after) => (string)swapped.Invoke(null, new[] { ControlsOf(before)[0], ControlsOf(after)[0] });
        object read = PeopleTable("Muffalo 1", "Muffalo 2");
        object sorted = PeopleTable("Muffalo 2", "Muffalo 1");
        Check(IdsOf(read).SequenceEqual(IdsOf(sorted)), "the ids alone don't show the swap");
        string refused = answer(read, sorted);
        Check(refused != null && refused.Contains("Muffalo 2") && refused.Contains("Muffalo 1"), "the refusal names both rows: " + refused);
        Check(answer(read, PeopleTable("Muffalo 1", "Muffalo 2")) == null, "a row still in its place is answered");
        Check(answer(PageOf(StockLine(FirstCount)), PageOf(StockLine(LaterCount))) == null, "a count that changes beside a control is no swap");
    }

    private static void CheckRangeGap()
    {
        const float Gap = 0.05f;
        object range = With(Settable("range", 0f, 1f), "Gap", Gap);
        CheckTakes(range, "0.3~0.8 0.5~0.55", "0.5~0.5 0.5~0.54");
        string refusal = (string)Invoke(WindowCommands + "DrawnValue", "Refusal", range, "0.5~0.5");
        Check(refusal.Contains("0.05 apart"), "the refusal says how far apart: " + refusal);
    }

    // A read before an answer goes as far as the one it is held against, however long that takes.
    private static void CheckSameDepth()
    {
        const int Pages = 20;
        const int ReadBefore = 14;
        const long Quick = 1;
        const long Slow = 5000;
        MethodInfo goesOn = WindowType("WindowPasses").GetMethod("GoesOn", Static);
        Func<int, int, long, int?, bool> on = (read, pages, spent, asFar) => (bool)goesOn.Invoke(null, new object[] { read, pages, spent, asFar });
        Check(on(1, Pages, Quick, null) && !on(1, Pages, Slow, null), "a first read stops when it takes too long");
        Check(on(ReadBefore - 1, Pages, Slow, ReadBefore) && !on(ReadBefore, Pages, Quick, ReadBefore), "the next goes exactly as far");
        Check(!on(1, 1, Quick, ReadBefore), "or to the end of a list that got shorter");
    }

    private static void CheckPlayerBack()
    {
        const float Grace = 60f;
        const float Touched = 1000f;
        MethodInfo away = WindowType("UnattendedPlay").GetMethod("Away", Static);
        Func<float, bool> after = seconds => (bool)away.Invoke(null, new object[] { Touched, Touched + seconds });
        Check(!after(0f) && !after(Grace - 1f) && after(Grace), "the player counts as away once nothing was touched for the grace");
    }

    private static void CheckChangesBudget()
    {
        const int Lines = 12;
        const int Letters = 300;
        const int Most = 1400;
        object[][] lines = Enumerable.Range(0, Lines).Select(row => new[] { Mark("Label", 0, row * LineHeight, CellWidth, new string((char)('a' + row), Letters)) }).ToArray();
        object changes = WindowType("DrawnChanges").GetMethod("Of", Static).Invoke(null, new[] { PageOf(StockLine(FirstCount)), PageOf(lines) });
        string text = (string)Invoke("RiMCP.Util.Json", "Serialize", changes);
        Check(text.Length < Most && text.Contains("more; get_dialog"), "long lines are cut to a share of the reply, and counted: " + text.Length);
    }

    private static object AccessWith(string[] groups, params string[] toolsOff)
    {
        Type type = mod.GetType("RiMCP.Settings.AccessState", true);
        return Activator.CreateInstance(type, "custom", groups, Array.Empty<string>(), toolsOff, 1, true);
    }

    private static void CheckTabAccess()
    {
        Func<object, string> closed = access => (string)Invoke(WindowCommands + "WindowAccess", "Closed", access);
        Check(closed(AccessWith(PlayGroups)) == null, "main tabs open when every tool for running the colony is on");
        Check(closed(AccessWith(PlayGroups.Where(group => group != "decisions").ToArray())) != null, "and not with a group off");
        string refused = closed(AccessWith(PlayGroups, "respond_to_quest"));
        Check(refused != null && refused.Contains("respond_to_quest"), "nor with one tool off, which the refusal names: " + refused);
    }

    // Turning a tool off also shuts the windows that do its work, whichever press led to them.
    private static void CheckWindowAccess()
    {
        MethodInfo refusal = WindowType("WindowAccess").GetMethods(Static).Single(each => each.Name == "Refusal" && each.GetParameters().Length == 4);
        Func<object, bool, bool, string, string> refuse = (access, reachesAll, unasked, window) => (string)refusal.Invoke(null, new[] { access, reachesAll, unasked, window });
        object all = AccessWith(PlayGroups);
        object noLaunch = AccessWith(PlayGroups, "commit_launch");
        object noQuests = AccessWith(PlayGroups, "respond_to_quest");
        Check(refuse(all, true, true, "Dialog_Any") == null && refuse(all, false, true, "Dialog_LoadTransporters") == null, "nothing is shut while every tool is on");
        Check(refuse(noLaunch, false, false, "Dialog_LoadTransporters").Contains("commit_launch"), "the loading window needs the tool that loads");
        Check(refuse(noQuests, false, false, "Dialog_LoadTransporters") == null, "and no other");
        Check(refuse(noQuests, true, false, "MainTabWindow_Quests").Contains("respond_to_quest"), "a main tab needs them all, whatever opened it");
        Check(refuse(noQuests, false, true, "Dialog_Any") != null && refuse(noQuests, false, true, "Dialog_FormCaravan") == null, "so does a window nobody asked for, unless its tool is known");
        Check(refuse(noQuests, false, false, "Dialog_Any") == null, "one that a tool opened stays that tool's");
    }

    private static void CheckShutTabs()
    {
        Func<string, string, string> shut = (tab, window) => (string)Invoke(WindowCommands + "OpenWindowService", "ShutReason", tab, GameWindow(window));
        Check(shut("Architect", "RimWorld.MainTabWindow_Architect").Contains("place_blueprint"), "the architect tab names the tools instead");
        Check(shut("Menu", "RimWorld.MainTabWindow_Menu") != null && shut("AnyName", "RimWorld.MainTabWindow_Menu") != null, "the menu stays shut under any name");
        Check(shut("Animals", "RimWorld.MainTabWindow_Animals") == null, "the animals tab opens");
    }

    private static void CheckWindowAnswerInputs()
    {
        object input = Activator.CreateInstance(WindowType("DialogInput"));
        With(input, "Label", TwoPeople);
        MethodInfo unwanted = input.GetType().GetMethod("Unwanted");
        Check((string)unwanted.Invoke(input, new object[] { null }) == "label", "a dialog of another kind takes no label");
        object takes = WindowType("WindowAnswer").GetField("Takes", Static).GetValue(null);
        Check(unwanted.Invoke(input, new[] { takes }) == null, "a window does");
        With(input, "Picks", TwoPeople);
        Check((string)unwanted.Invoke(input, new[] { takes }) == "picks", "but no picks");
    }

    private static void CheckWindowsNowAllowed()
    {
        var buttons = (Dictionary<string, string>)WindowType("GameActions").GetField("ButtonTypes", Static).GetValue(null);
        Check(buttons["Command_LoadToTransporter"] == null, "the loading window opens from its button");
        Check(Invoke(WindowCommands + "GameActions", "ButtonOriginReason", "AnomalyUtility") == null, "so does the entity codex");
        object obstacle = WindowType("DrawPatches").GetField("Obstacle", Static).GetValue(null);
        Check(obstacle.GetType().GetProperty("Value").GetValue(obstacle) != null, "windows are not read without Harmony");
    }

    private static object At(object mark, float x, float y)
    {
        return With(mark, "At", new Vector2(x, y));
    }

    // Two animals in a scrolling list, each with two boxes, under headings outside the list.
    private static void CheckTableColumns()
    {
        Func<string> males = () => "Most males\nCounts adults";
        const float Second = CellWidth * 2;
        IEnumerable<object[]> body = AllPeople.Select((name, row) => new[]
        {
            At(Mark("Label", 0, row * LineHeight, CellWidth, name, ListSpace), 0, (row + 1) * LineHeight),
            At(Mark("Text", CellWidth, row * LineHeight, BoxSide, null, ListSpace), CellWidth, (row + 1) * LineHeight),
            At(Mark("Text", Second, row * LineHeight, BoxSide, null, ListSpace), Second, (row + 1) * LineHeight)
        });
        object[] headings =
        {
            Mark("Label", 0, 0, CellWidth, "Animal"),
            At(Mark("Label", CellWidth, 0, CellWidth, "Total"), CellWidth, 0),
            At(Mark("Label", Second, 0, CellWidth, "Max"), Second, 0),
            With(At(Mark("Tip", Second, 0, CellWidth), Second, 0), "Tip", males)
        };
        List<object> controls = ControlsOf(PageOf(new[] { headings }.Concat(body).ToArray()));
        Check(Texts(controls) == "Ann,Ann,Bea,Bea,Cid,Cid", "a box with no words goes by its line: " + Texts(controls));
        string columns = string.Join(",", controls.Select(control => Field<string>(control, "Column")).ToArray());
        Check(columns == "Total,Most males,Total,Most males,Total,Most males", "and by the heading over it, not the line above: " + columns);
    }

    // A table whose headings sort it: a tall label, and a lower strip of it that is clicked. Two of the
    // cells hold the same word.
    private static void CheckSortedTable()
    {
        const float HeadHeight = LineHeight * 3;
        const float Lowered = 3f;
        Func<string> sort = () => "Click to sort by this column.";
        Func<string, int, object[]> heading = (text, column) => new[]
        {
            At(Mark("Label", column * CellWidth, Lowered, CellWidth, text, 0, HeadHeight), column * CellWidth, Lowered),
            At(Mark("Click", column * CellWidth, HeadHeight - LineHeight, CellWidth), column * CellWidth, HeadHeight - LineHeight),
            With(At(Mark("Tip", column * CellWidth, HeadHeight - LineHeight, CellWidth), column * CellWidth, HeadHeight - LineHeight), "Tip", sort)
        };
        Func<string, float, IEnumerable<object>> cell = (text, x) => TextButton(text, x, 0, ListSpace).Select(mark => At(mark, x, HeadHeight));
        object[] row = cell("Ann", 0).Concat(cell("Anything", CellWidth)).Concat(cell("Anything", CellWidth * 2)).Concat(new[]
        {
            At(Mark("Text", CellWidth * 3, 0, BoxSide, null, ListSpace), CellWidth * 3, HeadHeight),
            At(Mark("Text", CellWidth * 4, 0, BoxSide, null, ListSpace), CellWidth * 4, HeadHeight)
        }).ToArray();
        string[] names = { "Name", "Apparel", "Reading", "Low", "High" };
        List<object> controls = ControlsOf(PageOf(names.Select(heading).Concat(new[] { row }).ToArray()));
        Check(Texts(controls).StartsWith("Name,Apparel,Reading,Low,High,", StringComparison.Ordinal), "a heading that sorts goes by its label: " + Texts(controls));
        string columns = string.Join(",", controls.Skip(names.Length).Select(control => Field<string>(control, "Column") ?? "-").ToArray());
        Check(columns == "-,Apparel,Reading,Low,High", "every cell but the first says its column: " + columns);
    }

    // The first animal's cells all have words, so only its place says that it belongs to the table.
    private static void CheckWordedRow()
    {
        const float Second = CellWidth * 2;
        Func<float, float, object[]> cells = (y, height) => new[]
        {
            Mark("Text", CellWidth, y, BoxSide, null, 0, height), Mark("Text", Second, y, BoxSide, null, 0, height)
        };
        Func<string> tame = () => "Tame it";
        object[] first = { Mark("Click", 0, LineHeight, CellWidth), Mark("Label", 0, LineHeight, CellWidth, "Ann"), Mark("Label", CellWidth * 3, LineHeight, CellWidth, "In pen"),
            Mark("Click", CellWidth, LineHeight, BoxSide), With(Mark("Tip", CellWidth, LineHeight, BoxSide), "Tip", tame),
            Mark("Click", Second, LineHeight, BoxSide), With(Mark("Tip", Second, LineHeight, BoxSide), "Tip", tame) };
        object[] headings = { Mark("Label", CellWidth, 0, CellWidth, "Tame"), Mark("Label", Second, 0, CellWidth, "Hunt") };
        object page = PageOf(new[] { headings, first, cells(LineHeight * 2, LineHeight) }.Select(marks => marks.Select(Placed).ToArray()).ToArray());
        string columns = string.Join(",", ControlsOf(page).Select(control => Field<string>(control, "Column") ?? "-").ToArray());
        Check(columns == "-,Tame,Hunt,Tame,Hunt", "a row in line with the table has its headings: " + columns);
        string rows = string.Join(";", LinesOf(page).Select(row => Field<string>(row, "Text") ?? "-").ToArray());
        Check(rows.Contains("Ann | In pen"), "a row leads with the name on it: " + rows);
    }

    // Where a mark stands in the window, for one that is in no scrolling list.
    private static object Placed(object mark)
    {
        Rect rect = (Rect)mark.GetType().GetField("Rect").GetValue(mark);
        return At(mark, rect.x, rect.y);
    }

    // A row's tooltip describes the thing the row is about, so a box on that row goes by the row's words.
    private static void CheckRowTooltip()
    {
        Func<string> describes = () => "A bland vegetarian mash.";
        Func<string> tells = () => "Allow this";
        Func<Func<string>, float, float, object[]> row = (tip, tipX, tipWidth) => new[]
        {
            Mark("Label", 0, 0, CellWidth, "Baby food"), Mark("Click", CellWidth, 0, BoxSide), Mark("Tick", CellWidth, 0, BoxSide, null, 0, BoxSide),
            With(Mark("Tip", tipX, 0, tipWidth), "Tip", tip)
        };
        string named = Texts(ControlsOf(PageOf(row(describes, 0, CellWidth + BoxSide))));
        Check(named == "Baby food", "a box goes by its row's words: " + named);
        named = Texts(ControlsOf(PageOf(row(tells, CellWidth, BoxSide + 1f))));
        Check(named == "Allow this", "and by its own tooltip where that covers it alone: " + named);
    }

    private static void CheckNameSources()
    {
        Func<string> tip = () => "Curly hair\nA style";
        object page = PageOf(
            new[] { Mark("Click", 0, 0, BoxSide), With(Mark("Tip", 0, 0, BoxSide), "Tip", tip), Mark("Image", 0, 0, BoxSide, "HairIcon") },
            new[] { Mark("Click", 0, LineHeight, BoxSide), Mark("Image", 0, LineHeight, BoxSide, "Delete") },
            new[] { Mark("Click", 0, LineHeight * 2, BoxSide), Mark("Color", 0, LineHeight * 2, BoxSide, "#FF0000") },
            new[] { Mark("Click", 0, LineHeight * 3, BoxSide), Mark("Image", 0, LineHeight * 3, BoxSide, "InfoButton") },
            new[] { Mark("Click", 0, LineHeight * 4, BoxSide) });
        object shut = ControlsOf(PageOf(TextButton("DEV: Show all", 0, 0)))[0];
        Check(Field<string>(shut, "DisabledReason") != null, "a development control is not for agents");
        Check(Texts(ControlsOf(page)) == "Curly hair,Delete,#FF0000,(button with no text)", "a control goes by its tooltip, its icon or its color, and info cards are left out: " + Texts(ControlsOf(page)));
    }
}
