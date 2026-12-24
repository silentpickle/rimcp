using System;
using System.Linq;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

// Options whose window opens once the pawn arrives: which are allowed, and how a call reads. The call
// itself needs a faction and a console, so it can only be checked live.
internal static partial class Program
{
    private const string CallsType = "RiMCP.Command.CommsCalls";

    private static void RegisterCommsCallChecks()
    {
        Test("CL1_later_windows", CheckLaterWindows);
        Test("CL2_call_title", CheckCallTitle);
        Test("CL3_call_options", CheckCallOptions);
        Test("CL4_call_adapter", CheckCallAdapter);
    }

    private static void CheckLaterWindows()
    {
        Func<string, string> option = type => (string)Invoke("RiMCP.Command.GameActions", "OptionOriginReason", type);
        foreach (string type in new[] { "Building_CommsConsole", "Faction", "CompUsable", "Building_CryptosleepCasket" })
            Check(option(type) == null, type + " asks in a window answer_dialog can drive");
        foreach (string type in new[] { "PassingShip", "TradeShip", "Building_VoidMonolith" })
            Check(option(type) == null, type + " opens a window answer_dialog gets");
        object obstacle = mod.GetType("RiMCP.Command.DrawPatches", true).GetField("Obstacle", Static).GetValue(null);
        Check(option("Building_StylingStation") == ((Lazy<string>)obstacle).Value, "the styling station is refused only when windows can't be read");
        Check(option("CompPilotConsole") != null, "a gravship is flown with a tile picker, which is no window");
    }

    private static void CheckCallTitle()
    {
        CheckTitleOf("Call with Rivertown (Outlander union, Goodwill: +20)", "Rivertown", "Outlander union\nGoodwill: +20");
    }

    private static void CheckTitleOf(string expected, string name, string info)
    {
        Type[] texts = { typeof(string), typeof(string) };
        string title = (string)mod.GetType(CallsType, true).GetMethod("Title", Static, null, texts, null).Invoke(null, new object[] { name, info });
        Check(title == expected, "a call's title names the faction and its goodwill: " + title);
    }

    private static void CheckCallOptions()
    {
        Func<string, bool, string, string> reason = (text, disabled, why) => (string)Invoke(CallsType, "DisabledReason", text, disabled, why);
        Check(reason("Request military aid", false, null) == null, "an open option has no reason");
        Check(reason("Request military aid", true, "must be an ally") == "must be an ally", "the game's reason is given");
        Check(reason("Request military aid", true, null) == "Unavailable.", "a closed option without a reason still says so");
        Check(reason("(Debug) Goodwill +10", false, null) != null, "development options are not part of play");
    }

    // The window a call opens is a dialog tree, so it is adopted like one.
    private static void CheckCallAdapter()
    {
        object window = FormatterServices.GetUninitializedObject(typeof(Dialog_Negotiation));
        Check(window is Dialog_NodeTree, "a call is a dialog tree");
        object adapter = Invoke("RiMCP.Command.DialogAdapter", "For", window);
        Check(adapter != null && Field<string>(adapter, "Kind") == "dialog", "answer_dialog drives a call");
    }
}
