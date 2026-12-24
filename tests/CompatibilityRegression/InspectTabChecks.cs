using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

// Inspect tabs and information cards opened as windows: what is refused, whose tab is read, and which
// window on the stack is that tab's. Drawing one needs a running game.
internal static partial class Program
{
    // Buttons the game draws in its tabs and windows only in development mode, and names that look alike.
    private static readonly string[] DevelopmentLabels = { "DEV: AllRelations", "Dev tool...", "Devtool...", "Debug: Finish now", "(Debug) Add goodwill" };
    private static readonly string[] PlayLabels = { "Devilstrand", "Dev", "Dev Patel", "Developing", "Debugger" };

    // Two tabs of a mod's own, which the world view shows for an object of its own.
    private class FirstTab : InspectTabBase
    {
        protected override float PaneTopY => 0f;

        protected override bool StillValid => true;

        protected override void CloseTab()
        {
        }

        protected override void FillTab()
        {
        }
    }

    private sealed class SecondTab : FirstTab
    {
    }

    private const string TabOpener = WindowCommands + "InspectTabOpener";
    private const float SecondsHeld = 2.2f;

    private static void RegisterInspectTabChecks()
    {
        Test("IT1_development_labels", CheckDevelopmentLabels);
        Test("IT2_tab_owner", CheckTabOwner);
        Test("IT3_open_fields", CheckOpenFields);
        Test("IT4_shown_place", CheckShownPlace);
        Test("IT5_player_first", CheckPlayerFirst);
        Test("IT6_better_tools", CheckBetterTools);
        Test("IT7_tabs_allowed", CheckTabsAllowed);
        Test("IT8_camera_kept", CheckCameraKept);
        Test("IT9_late_window", CheckLateWindow);
        Test("IT10_selection_back", CheckSelectionBack);
        Test("IT11_followed_tab", CheckFollowedTab);
    }

    private static void CheckDevelopmentLabels()
    {
        Func<string, bool> shut = label => (bool)Invoke(WindowCommands + "GameActions", "DevelopmentOnly", label);
        string open = string.Join(", ", DevelopmentLabels.Where(label => !shut(label)).ToArray());
        Check(open.Length == 0, "these are development tools: " + open);
        string wrong = string.Join(", ", PlayLabels.Where(shut).ToArray());
        Check(wrong.Length == 0 && !shut(null), "and these are not: " + wrong);
    }

    // The game's own drawing code for a window that a tab has asked for, holding that tab as it would.
    private static Action DrawsFor(Type owner, InspectTabBase tab)
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (Type code in owner.GetNestedTypes(BindingFlags.NonPublic))
        {
            FieldInfo holds = code.GetFields(Any).FirstOrDefault(field => field.FieldType.IsInstanceOfType(tab) && typeof(InspectTabBase).IsAssignableFrom(field.FieldType));
            MethodInfo draw = code.GetMethods(Any | BindingFlags.DeclaredOnly).FirstOrDefault(method => method.ReturnType == typeof(void) && method.GetParameters().Length == 0);
            if (holds == null || draw == null) continue;
            object closure = FormatterServices.GetUninitializedObject(code);
            holds.SetValue(closure, tab);
            return (Action)Delegate.CreateDelegate(typeof(Action), closure, draw);
        }
        throw new InvalidOperationException(owner.Name + " no longer draws through code that holds the tab");
    }

    // Tips, alerts and a caravan tab's second pane are drawn in the same kind of window.
    private static void CheckTabOwner()
    {
        Func<Action, InspectTabBase, bool> draws = (draw, tab) => (bool)Invoke(WindowCommands + "InspectTabDialog", "Draws", draw, tab);
        var gear = (InspectTabBase)FormatterServices.GetUninitializedObject(typeof(ITab_Pawn_Gear));
        var health = (InspectTabBase)FormatterServices.GetUninitializedObject(typeof(WITab_Caravan_Health));
        Check(draws(DrawsFor(typeof(InspectTabBase), gear), gear), "the window that the game draws a tab in is that tab's");
        Check(!draws(DrawsFor(typeof(InspectTabBase), health), gear), "and no other tab's");
        Check(!draws(DrawsFor(typeof(WITab_Caravan_Health), health), health), "one that a tab draws beside itself is not");
        Check(!draws(() => Check(gear != null, "unused"), gear) && !draws(null, gear), "nor is one drawn by other code");
    }

    private static object OpenBody(params object[] fields)
    {
        object body = Activator.CreateInstance(WindowType("OpenWindowBody"));
        for (int i = 0; i < fields.Length; i += 2) body.GetType().GetProperty((string)fields[i]).SetValue(body, fields[i + 1]);
        return body;
    }

    private static void CheckOpenFields()
    {
        Func<object[], string> wrong = fields =>
        {
            object body = OpenBody(fields);
            return (string)body.GetType().GetMethod("Wrong").Invoke(body, null);
        };
        object[][] taken =
        {
            new object[] { "Tab", "Animals" }, new object[] { "MechanitorId", "Human1", "Group", 1 }, new object[] { "ThingId", "Human1", "Card", true },
            new object[] { "ThingId", "Human1", "Inspect", "gear" }, new object[] { "ZoneId", "zone:0:1", "Inspect", "fishing" },
            new object[] { "WorldObjectId", 0, "Inspect", "items" }, new object[] { "Tile", "12", "Inspect", "terrain" }, new object[] { "ThingId", "Human1" },
            new object[] { "ThingId", "Shelf1", "Rename", true }
        };
        object[][] refused =
        {
            Array.Empty<object>(), new object[] { "Tab", "Animals", "ThingId", "Human1" }, new object[] { "Tile", "12", "WorldObjectId", 0 }, new object[] { "Inspect", "gear" },
            new object[] { "Tile", "12", "Card", true }, new object[] { "ThingId", "Human1", "Card", true, "Inspect", "gear" }, new object[] { "Tab", "Animals", "Inspect", "gear" },
            new object[] { "ZoneId", "zone:0:1", "Rename", true }, new object[] { "ThingId", "Human1", "Card", true, "Rename", true }
        };
        foreach (object[] fields in taken) Check(wrong(fields) == null, "taken: " + string.Join(" ", fields) + ", not " + wrong(fields));
        foreach (object[] fields in refused) Check(wrong(fields) != null, "refused: " + string.Join(" ", fields));
    }

    // A tab is drawn over what is on the screen, and opening one never changes what that is.
    private static void CheckShownPlace()
    {
        Func<bool, bool, bool, string> notShown = (ofWorld, worldShown, samePlace) => (string)Invoke(TabOpener, "NotShown", ofWorld, worldShown, samePlace);
        Check(notShown(false, false, true) == null && notShown(true, true, true) == null, "on the map shown, or in the world view");
        Check(notShown(true, false, true).Contains("worldObjectId") && notShown(false, true, true).Contains("targetId"), "from the other view the refusal says how to get there");
        Check(notShown(false, false, false).Contains("another map") && notShown(true, true, false).Contains("another layer"), "another map or layer is not shown");
    }

    private static void CheckPlayerFirst()
    {
        Func<float?, bool, string> turn = (hold, acting) => (string)Invoke(TabOpener, "PlayersTurn", hold, acting);
        Check(turn(null, false) == null, "a player who is not at it is not waited for");
        Check(turn(null, true) != null, "a hand on the mouse or keyboard is");
        Check(turn(SecondsHeld, false).Contains(" 3 seconds"), "and so is a camera moved moments ago, for the seconds left: " + turn(SecondsHeld, false));
    }

    private static void CheckBetterTools()
    {
        Func<Type, string> better = tab => (string)Invoke(TabOpener, "BetterTool", tab);
        Check(better(typeof(ITab_Bills)).Contains("set_bill") && better(typeof(ITab_Storage)).Contains("set_storage"), "bills and storage have tools");
        Check(better(typeof(ITab_Shells)) == better(typeof(ITab_Storage)) && better(typeof(ITab_Pawn_Prisoner)).Contains("set_pawn_assignment"), "so do the tabs built on them");
        Check(better(typeof(ITab_Pawn_Gear)) == null && better(typeof(ITab_Fishing)) == null, "a tab that nothing else does names none");
        var named = (Dictionary<string, string>)WindowType("InspectTabOpener").GetField("Better", Static).GetValue(null);
        string[] games = typeof(InspectTabBase).Assembly.GetTypes().Where(type => typeof(InspectTabBase).IsAssignableFrom(type)).Select(type => type.Name).ToArray();
        string gone = string.Join(", ", named.Keys.Except(games).ToArray());
        Check(gone.Length == 0, "the game no longer has " + gone);
    }

    private static void CheckTabsAllowed()
    {
        IEnumerable<Type> tabs = typeof(InspectTabBase).Assembly.GetTypes().Where(type => typeof(InspectTabBase).IsAssignableFrom(type));
        string barred = string.Join(", ", tabs.Where(tab => BarOf(tab) != null).Select(tab => tab.Name).ToArray());
        Check(barred.Length == 0, "every tab of the game is part of play: " + barred);
        Check(BarOf(typeof(ImmediateWindow)) != null, "a window drawn for one frame stays barred on its own");
    }

    private static void CheckCameraKept()
    {
        Check((bool)WindowType("PlayerView").GetProperty("CameraKept", Static).GetValue(null), "the camera keeps its place and pan where a press puts them back");
    }

    // Runs what asks for a window's turn as a request's handler would.
    private static void AsRequest(Action ask)
    {
        MethodInfo during = WindowType("WindowTurns").GetMethod("During", Static);
        Type handler = during.GetParameters()[0].ParameterType;
        Expression nothing = Expression.Constant(null, handler.GetGenericArguments()[0]);
        during.Invoke(null, new object[] { Expression.Lambda(handler, Expression.Block(Expression.Invoke(Expression.Constant(ask)), nothing)).Compile() });
    }

    // The game makes a tab's window a frame after the tab opens, and may make another later.
    private static void CheckLateWindow()
    {
        FieldInfo drawing = typeof(Window).GetField("innerWindowOnGUICached", BindingFlags.Instance | BindingFlags.NonPublic);
        Window[] made = { new ImmediateWindow(), new ImmediateWindow() };
        object[] own = made.Select(drawing.GetValue).ToArray();
        Func<int, bool> joined = number => !ReferenceEquals(drawing.GetValue(made[number]), own[number]);
        Window now = null;
        bool open = true;
        string lapsed = null;
        object handle = Activator.CreateInstance(WindowType("WindowHandle"), (Func<Window>)(() => now), (Func<bool>)(() => open), (Func<Type>)(() => typeof(ITab_Pawn_Gear)));
        Action update = () => Invoke(WindowCommands + "WindowTurns", "Update");
        AsRequest(() => Invoke(WindowCommands + "WindowTurns", "Ask", handle, (Action<Window, GUI.WindowFunction>)((window, draw) => { }), (Action<string>)(reason => lapsed = reason)));
        update();
        Check(!joined(0) && lapsed == null, "a turn waits for a window that is yet to come");
        now = made[0];
        update();
        Check(joined(0), "and joins it once it is there");
        now = made[1];
        update();
        Check(!joined(0) && joined(1), "another in its place is joined instead, and the first is as it was");
        open = false;
        update();
        Check(!joined(1) && lapsed != null, "a closed tab ends the wait and leaves nothing joined");
    }

    // Made without its constructor, which for much of the game loads pictures or reads a map.
    private static T Bare<T>() where T : new()
    {
        return (T)FormatterServices.GetUninitializedObject(typeof(T));
    }

    // The world view on the screen, with three objects in it and the player's selection on the first.
    private static void InWorldView(Action<WorldObject[], WorldSelector, WorldInspectPane> check)
    {
        World world = Bare<World>();
        world.renderer = Bare<WorldRenderer>();
        world.renderer.wantedMode = WorldRenderMode.Planet;
        world.UI = Bare<WorldInterface>();
        world.UI.selector = new WorldSelector();
        world.UI.inspectPane = new WorldInspectPane();
        world.worldObjects = new WorldObjectsHolder();
        var def = new WorldObjectDef { inspectorTabsResolved = new List<InspectTabBase> { new FirstTab(), new SecondTab() } };
        WorldObject[] objects = { new WorldObject { def = def, ID = 1 }, new WorldObject { def = def, ID = 2 }, new WorldObject { def = def, ID = 3 } };
        var held = (HashSet<WorldObject>)typeof(WorldObjectsHolder).GetField("worldObjectsHashSet", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(world.worldObjects);
        held.UnionWith(objects);
        world.UI.selector.Select(objects[0], false);
        Game game = Bare<Game>();
        game.World = world;
        FieldInfo shown = WindowType("InspectTabs").GetField("WorldShown", Static);
        object before = shown.GetValue(null);
        Current.Game = game;
        shown.SetValue(null, (Func<bool>)(() => true));
        try
        {
            check(objects, world.UI.selector, world.UI.inspectPane);
        }
        finally
        {
            shown.SetValue(null, before);
            Current.Game = null;
        }
    }

    // As open_window does it, on the object given.
    private static object OpenedOn(WorldObject target, WorldInspectPane pane)
    {
        object before = Activator.CreateInstance(WindowType("PlayerSelection"));
        Invoke(WindowCommands + "CameraInspect", "Select", target);
        pane.OpenTabType = typeof(FirstTab);
        object dialog = Activator.CreateInstance(WindowType("InspectTabDialog"), target, before);
        return dialog.GetType().GetMethod("Adapter").Invoke(dialog, null);
    }

    private static bool StillOpen(object dialog)
    {
        return Field<Func<bool>>(dialog, "IsOpen")();
    }

    private static void CheckSelectionBack()
    {
        InWorldView((objects, selector, pane) =>
        {
            object dialog = OpenedOn(objects[1], pane);
            Check(StillOpen(dialog) && selector.SingleSelectedObject == objects[1], "the tab is open on the agent's target");
            Field<Action>(dialog, "Cancel")();
            Check(!StillOpen(dialog) && selector.SingleSelectedObject == objects[0] && pane.OpenTabType == null, "closing it gives the player's selection back, with no tab open");

            dialog = OpenedOn(objects[1], pane);
            pane.CloseOpenTab();
            Field<Action>(dialog, "Pressed")();
            Check(!StillOpen(dialog) && selector.SingleSelectedObject == objects[0], "so does a press that closes it");

            dialog = OpenedOn(objects[1], pane);
            selector.ClearSelection();
            selector.Select(objects[2], false);
            Check(!StillOpen(dialog), "once the player selects something else the tab is theirs");
            Field<Action>(dialog, "Cancel")();
            Check(selector.SingleSelectedObject == objects[2] && pane.OpenTabType == typeof(FirstTab), "and nothing of it is touched");
        });
    }

    private static void CheckFollowedTab()
    {
        InWorldView((objects, selector, pane) =>
        {
            object dialog = OpenedOn(objects[1], pane);
            pane.OpenTabType = typeof(SecondTab);
            Check(!StillOpen(dialog), "a tab the player changed to is theirs");
            Field<Action>(dialog, "Pressed")();
            Check(StillOpen(dialog) && selector.SingleSelectedObject == objects[1], "one the agent's own press led to is the same dialog");
        });
    }
}
