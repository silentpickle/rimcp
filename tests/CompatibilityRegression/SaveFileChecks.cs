using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;

// Save files: replacing a colony, a complete file, errors while saving, and the header.
internal static partial class Program
{
    private static void RegisterSaveFileChecks()
    {
        Test("replacing a loaded colony needs a save or a discard, and commitment mode keeps the game's rules", CheckReplaceRefusal);
        Test("a save file passes only when written by the save, complete, and plain XML with its header", CheckSaveFileCheck);
        Test("the save log watch counts errors on the saving thread and sees its marker", CheckSaveLogWatch);
        Test("save headers give version, mods, and commitment mode, and mods match as the game checks", CheckSaveHeader);
    }

    private static void CheckReplaceRefusal()
    {
        MethodInfo refusal = mod.GetType("RiMCP.Command.SessionCommandService", true).GetMethod("ReplaceRefusal", Static);
        Func<bool, bool, bool, string, string, string> why = (colony, commitment, discard, saveFirst, action) => (string)refusal.Invoke(null, new object[] { colony, commitment, discard, saveFirst, action });
        Check(why(false, false, false, null, "load") == null, "nothing to replace at the main menu");
        Check((why(true, false, false, null, "leave") ?? "").Contains("saveFirst"), "a loaded colony needs saveFirst or discardUnsaved, even with no detectable changes");
        Check(why(true, false, true, null, "leave") == null && why(true, false, false, "Backup", "load") == null, "either choice is enough");
        Check((why(true, false, true, "Backup", "load") ?? "").Contains("not both"), "both at once is refused");
        Check(why(true, true, false, null, "leave") == null, "commitment mode leaves, saving to its own slot");
        Check(why(true, true, true, null, "leave") != null && why(true, true, false, "Other", "leave") != null, "commitment mode takes neither discardUnsaved nor saveFirst");
        Check((why(true, true, false, null, "load") ?? "").Contains("commitment"), "commitment mode refuses loading another save, as in game");
    }

    private static void CheckSaveFileCheck()
    {
        MethodInfo check = mod.GetType("RiMCP.Command.SaveVerifier", true).GetMethod("CheckFile", Static);
        Func<string, DateTime?, string> verdict = (path, before) => (string)check.Invoke(null, new object[] { path, before });
        string dir = Path.Combine(Path.GetTempPath(), "rimmcp-save-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string good = Path.Combine(dir, "good.rws");
            string xml = "\uFEFF<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<savegame>\n\t<meta>\n\t\t<gameVersion>1.6.4871 rev591</gameVersion>\n\t</meta>\n\t<game>\n\t\t<info />\n\t</game>\n</savegame>";
            File.WriteAllText(good, xml, new System.Text.UTF8Encoding(false));
            Check(verdict(good, null) == null, "a complete save with its header passes: " + verdict(good, null));
            Check((verdict(good, DateTime.UtcNow.AddHours(1)) ?? "").Contains("not updated"), "a file older than the save attempt was not written by it");
            Check((verdict(Path.Combine(dir, "missing.rws"), null) ?? "").Contains("not written"), "a missing file was not written");

            string cut = Path.Combine(dir, "cut.rws");
            File.WriteAllText(cut, xml.Substring(0, xml.Length - 14), new System.Text.UTF8Encoding(false));
            Check((verdict(cut, null) ?? "").Contains("incomplete"), "a file cut short is incomplete: " + verdict(cut, null));

            string headless = Path.Combine(dir, "headless.rws");
            File.WriteAllText(headless, "<savegame><game /></savegame>");
            Check((verdict(headless, null) ?? "").Contains("meta header"), "a save without its meta header is refused");

            string packed = Path.Combine(dir, "packed.rws");
            File.WriteAllBytes(packed, new byte[] { 0x04, 0x22, 0x4D, 0x18, 0x60, 0x40, 0x82 });
            Check((verdict(packed, null) ?? "").Contains("not plain XML"), "a file in another format cannot be checked, and says so");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static void CheckSaveLogWatch()
    {
        // Built without its constructor, which attaches to Unity's log; OnLog is what Unity calls.
        Type watchType = mod.GetType("RiMCP.Command.SaveVerifier+LogWatch", true);
        object watch = FormatterServices.GetUninitializedObject(watchType);
        BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        watchType.GetField("thread", any).SetValue(watch, Thread.CurrentThread.ManagedThreadId);
        watchType.GetField("Marker").SetValue(watch, "RimMCP: saving \"Test\" (1)");
        MethodInfo onLog = watchType.GetMethod("OnLog", any);
        Action<string, UnityEngine.LogType> log = (message, type) => onLog.Invoke(watch, new object[] { message, "", type });

        log("unrelated message", UnityEngine.LogType.Log);
        Check(!Field<bool>(watch, "MarkerSeen"), "only the marker shows the log is working");
        log("RimMCP: saving \"Test\" (1)", UnityEngine.LogType.Log);
        Check(Field<bool>(watch, "MarkerSeen") && Field<int>(watch, "Errors") == 0, "the marker is seen and is not an error");
        log("a warning", UnityEngine.LogType.Warning);
        log("Exception while saving Map: boom", UnityEngine.LogType.Error);
        log("second", UnityEngine.LogType.Exception);
        Check(Field<int>(watch, "Errors") == 2 && Field<string>(watch, "FirstError") == "Exception while saving Map: boom", "errors and exceptions count, warnings do not");
        Task.Run(() => log("another thread", UnityEngine.LogType.Error)).Wait();
        Check(Field<int>(watch, "Errors") == 2, "errors from other threads are not the save's");
    }

    private static void CheckSaveHeader()
    {
        Type header = mod.GetType("RiMCP.Command.SaveHeader", true);
        MethodInfo read = header.GetMethod("Read", Static);
        string dir = Path.Combine(Path.GetTempPath(), "rimmcp-save-header-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string path = Path.Combine(dir, "commit.rws");
            File.WriteAllText(path, "<?xml version=\"1.0\" encoding=\"utf-8\"?><savegame><meta><gameVersion>1.6.4871 rev591</gameVersion><modIds><li>ludeon.rimworld</li><li>Rakanssh.RimCP</li></modIds><modNames><li>Core</li><li>RimMCP</li></modNames></meta><game><currentMapIndex>0</currentMapIndex><info><permadeathMode>True</permadeathMode><permadeathModeUniqueName>Colony</permadeathModeUniqueName></info><world>" + new string('x', 200) + "</world></game></savegame>");
            object parsed = read.Invoke(null, new object[] { path });
            Check(Field<string>(parsed, "GameVersion") == "1.6.4871 rev591" && Field<bool>(parsed, "CommitmentMode") && Field<string>(parsed, "Problem") == null, "version and commitment mode come from the header");
            Check(((IList)header.GetField("ModIds").GetValue(parsed)).Cast<string>().SequenceEqual(new[] { "ludeon.rimworld", "Rakanssh.RimCP" }), "mod ids come from meta/modIds only, not modNames");
            MethodInfo match = header.GetMethod("ModsMatch");
            Check((bool)match.Invoke(parsed, new object[] { new List<string> { "Ludeon.RimWorld", "rakanssh.rimcp" }, new List<string> { "Core", "RimMCP" } }), "mods match in order, ignoring case");
            Check(!(bool)match.Invoke(parsed, new object[] { new List<string> { "rakanssh.rimcp", "ludeon.rimworld" }, new List<string>() }), "a different order does not match, as the game checks");

            string plain = Path.Combine(dir, "plain.rws");
            File.WriteAllText(plain, "<savegame><meta><gameVersion>1.6</gameVersion></meta><game><info><realPlayTimeInteracting>10</realPlayTimeInteracting></info></game></savegame>");
            Check(!Field<bool>(read.Invoke(null, new object[] { plain }), "CommitmentMode"), "without permadeathMode it is not commitment mode");
            string broken = Path.Combine(dir, "broken.rws");
            File.WriteAllText(broken, "not xml");
            Check(Field<string>(read.Invoke(null, new object[] { broken }), "Problem") != null, "an unreadable header reports a problem");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
