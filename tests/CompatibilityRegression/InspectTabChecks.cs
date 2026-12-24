using System;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using RimWorld;
using UnityEngine;
using Verse;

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
        Test("IT9_late_window", CheckLateWindow);
    }

    private static void CheckDevelopmentLabels()
    {
        Func<string, bool> shut = label => (bool)Invoke(WindowCommands + "GameActions", "DevelopmentOnly", label);
        string open = string.Join(", ", DevelopmentLabels.Where(label => !shut(label)).ToArray());
        Check(open.Length == 0, "these are development tools: " + open);
        string wrong = string.Join(", ", PlayLabels.Where(shut).ToArray());
        Check(wrong.Length == 0 && !shut(null), "and these are not: " + wrong);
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
}
