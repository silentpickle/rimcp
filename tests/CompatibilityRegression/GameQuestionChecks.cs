using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

internal static partial class Program
{
    private const string LoadRefused = "The save changed while the game was asking.";

    private static void RegisterGameQuestionChecks()
    {
        Test("GQ1_question_offered", CheckQuestionOffered);
        Test("GQ2_load_accepted", CheckLoadAccepted);
        Test("GQ3_stale_refused", CheckStaleRefused);
    }

    private static void CheckQuestionOffered()
    {
        AskToLoad(true, null, (operation, loaded) => Check((string)Asked(operation)["answeredBy"] == "agent", "with unattended setup an agent answers about a save"));
        AskToLoad(false, null, (operation, loaded) =>
        {
            Check((string)Asked(operation)["answeredBy"] == "player", "without it the player does");
            Check(AnswerOf(operation) == null, "and an agent has nothing to answer with");
        });
    }

    private static void CheckLoadAccepted()
    {
        AskToLoad(true, null, (operation, loaded) =>
        {
            Check(AnswerOf(operation)(true) == null, "yes is taken");
            Check(loaded.Count == 1, "yes loads the save, once");
        });
        AskToLoad(true, null, (operation, loaded) =>
        {
            Check(AnswerOf(operation)(false) == null, "no is taken");
            Check(loaded.Count == 0, "no loads nothing");
        });
    }

    private static void CheckStaleRefused()
    {
        AskToLoad(true, LoadRefused, (operation, loaded) =>
        {
            Check(AnswerOf(operation)(true) == LoadRefused, "a yes to a question about a changed file is refused, with why");
            Check(loaded.Count == 0, "and loads nothing");
        });
    }

    // The game's own question about a save's mods, on the window stack, with an operation waiting for the answer.
    private static void AskToLoad(bool unattended, string stale, Action<object, List<string>> check)
    {
        bool asked = false;
        List<string> loaded = new List<string>();
        Dialog_ModMismatch question = (Dialog_ModMismatch)FormatterServices.GetUninitializedObject(typeof(Dialog_ModMismatch));
        typeof(Dialog_ModMismatch).GetField("loadAction", Instance).SetValue(question, (Action)(() => loaded.Add("loaded")));
        MethodInfo configure = mod.GetType("RiMCP.Bridge.BridgeRuntime", true).GetMethod("Configure", Static);
        object settings = Activator.CreateInstance(mod.GetType("RiMCP.Settings.RiMCPSettings", true));
        settings.GetType().GetField("UnattendedSetup").SetValue(settings, unattended);
        configure.Invoke(null, new[] { settings });
        try
        {
            OnIdeoScreen<object>(null, () =>
            {
                object operation = StartOperation("load_game", "gameSetup", null, null, _ => TwoSteps(new List<string>()));
                IEnumerator steps = ((IEnumerable)Invoke("RiMCP.Command.Confirmations", "Await", operation, new List<Window> { question }, "modMismatch", "Other mods.",
                    (Func<bool>)(() => loaded.Count > 0), (Func<string>)(() => asked ? stale : null), null, NoDetails())).GetEnumerator();
                Check(steps.MoveNext(), "the operation waits while the game asks");
                asked = true;
                check(operation, loaded);
                return null;
            }, question);
        }
        finally
        {
            configure.Invoke(null, new object[] { null });
            Runner().GetMethod("Reset", Static).Invoke(null, null);
        }
    }

    private static Array NoDetails()
    {
        ParameterInfo[] parameters = mod.GetType("RiMCP.Command.Confirmations", true).GetMethod("Await", Static).GetParameters();
        return Array.CreateInstance(parameters[parameters.Length - 1].ParameterType.GetElementType(), 0);
    }

    private static Dictionary<string, object> Asked(object operation)
    {
        return (Dictionary<string, object>)OperationField(operation, "Confirmation");
    }

    private static Func<bool, string> AnswerOf(object operation)
    {
        return (Func<bool, string>)OperationField(operation, "Answer");
    }

    private static object OperationField(object operation, string name)
    {
        return operation.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(operation);
    }
}
