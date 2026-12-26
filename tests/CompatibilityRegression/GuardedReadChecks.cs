using System;
using System.Collections.Generic;

// A value the game or a mod fails to give is left out of the reply, and the log says why.
internal static partial class Program
{
    private static void RegisterGuardedReadChecks()
    {
        Test("GR1_failed_read", CheckFailedRead);
    }

    private static object GuardedRead(Func<object> read, object otherwise)
    {
        return mod.GetType("RiMCP.Read.Guarded", true).GetMethod("Read", Static).MakeGenericMethod(typeof(object))
            .Invoke(null, new[] { "a test value", read, otherwise });
    }

    private static void CheckFailedRead()
    {
        Check((string)GuardedRead(() => "read", "otherwise") == "read", "a value that reads is given as it is");
        int logged = LogCount();
        Check((string)GuardedRead(() => throw new InvalidOperationException("mod broke"), "otherwise") == "otherwise", "one that fails gives the fallback");
        Check(LogCount() == logged + 1, "the log says why");
        GuardedRead(() => throw new InvalidOperationException("mod broke"), null);
        Check(LogCount() == logged + 1, "once, however often it fails");
    }

    // How many messages the game has logged once. The messages themselves need Unity's own log.
    private static int LogCount()
    {
        return ((HashSet<int>)typeof(Verse.Log).GetField("usedKeys", Static).GetValue(null)).Count;
    }
}
