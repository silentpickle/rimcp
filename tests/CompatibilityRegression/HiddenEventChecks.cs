using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using Verse;

internal static partial class Program
{
    private static void RegisterHiddenEventChecks()
    {
        Test("HE1_waited_frames", CheckWaitedFrames);
        Test("HE2_event_members", CheckLongEventMembers);
        Test("HE3_pods_landed", CheckPodsLanded);
        Test("HE4_nap_held", CheckNapHeld);
        Test("HE5_load_undisturbed", CheckLoadUndisturbed);
    }

    private static void CheckWaitedFrames()
    {
        const int before = 7;
        Func<bool, bool, int> waited = (same, undrawn) => (int)Invoke("RiMCP.Command.HiddenLongEvents", "Waited", same, undrawn, before);
        Check(waited(true, true) == before + 1, "an event still undrawn waits one frame more");
        Check(waited(true, false) == 0, "one that was drawn is left to the game");
        Check(waited(false, true) == 0, "another event starts from nothing");
    }

    // The names are the game's private ones: without them a covered window would hang an autosave again.
    private static void CheckLongEventMembers()
    {
        Type service = mod.GetType("RiMCP.Command.HiddenLongEvents", true);
        FieldInfo displayed = (FieldInfo)service.GetField("Displayed", Static).GetValue(null);
        Check(displayed != null && displayed.FieldType == typeof(bool), "the game still marks a long event as displayed");
    }

    // Asks the real system. The class it asks through comes with Foundation, which the game always loads.
    private static void CheckNapHeld()
    {
        const int Now = 2;
        bool mac = RuntimeInformation.IsOSPlatform(OSPlatform.OSX);
        Check(!mac || dlopen("/System/Library/Frameworks/Foundation.framework/Foundation", Now) != IntPtr.Zero, "Foundation loads");
        Check((bool)Invoke("RiMCP.Util.AppNap", "HoldOff") == mac, "macOS grants the activity, and no other system is asked");
        Check((bool)Invoke("RiMCP.Util.AppNap", "HoldOff") == mac, "a second call keeps the first");
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [DllImport("/usr/lib/libSystem.dylib", CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern IntPtr dlopen(string path, int mode);

    // A save's load empties the world on another thread, so nothing open may be looked at until it is over.
    private static void CheckLoadUndisturbed()
    {
        Type runner = mod.GetType("RiMCP.Command.Interactions", true);
        MethodInfo update = runner.GetMethod("Update", Static);
        runner.GetMethod("Reset", Static).Invoke(null, null);
        FakeDialog fake = new FakeDialog();
        object open = runner.GetMethod("Start", Static).Invoke(null, new object[] { "answer_letter", "Test letter", FakeAdapter(fake), null, null });
        fake.Open = false;
        object queue = typeof(LongEventHandler).GetField("eventQueue", Static).GetValue(null);
        Type loading = queue.GetType().GetGenericArguments()[0];
        queue.GetType().GetMethod("Enqueue").Invoke(queue, new[] { FormatterServices.GetUninitializedObject(loading) });
        try
        {
            update.Invoke(null, null);
            Check(Field<string>(open, "State") == "open", "nothing is looked at while the game loads");
        }
        finally
        {
            queue.GetType().GetMethod("Clear").Invoke(queue, null);
        }
        update.Invoke(null, null);
        Check(Field<string>(open, "State") == "closed", "what closed meanwhile is settled right after");
        runner.GetMethod("Reset", Static).Invoke(null, null);
    }

    private static void CheckPodsLanded()
    {
        const int flight = 5;
        Type type = mod.GetType("RiMCP.Command.AdvanceObservation", true);
        Func<string, object> observation = label =>
        {
            object made = Activator.CreateInstance(type, true);
            if (label != null)
            {
                ((Dictionary<int, string>)type.GetField("Flights").GetValue(made))[flight] = label;
            }
            return made;
        };
        object before = observation("Transport pods at Blue Banastra");
        Func<object, Dictionary<int, string>> arrivals = now =>
        {
            Invoke("RiMCP.Command.AdvanceWork", "Landed", before, now);
            return (Dictionary<int, string>)type.GetField("Arrivals").GetValue(now);
        };
        Check(arrivals(observation(null))[flight] == "Transport pods at Blue Banastra", "pods no longer in the air have landed");
        Check(arrivals(observation("Transport pods at Blue Banastra")).Count == 0, "pods still flying have not");
    }
}
