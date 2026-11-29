using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Verse;

// AgentLog.End, the router's end of a call: every branch, each entry compared in full with a golden.
internal static partial class Program
{
    // Conflict (409) comes from TradeChecks.cs.
    private const int Ok = 200;
    private const int LastSuccess = 399;
    private const int FirstRefusal = 400;
    private const int LastRefusal = 499;
    private const int FirstFailure = 500;
    private const int BadGateway = 502;
    private const int Busy = 503;
    private const int GatewayTimeout = 504;

    private sealed class EndCase
    {
        public string Name;
        public Action Drive;
        public string Expected;
    }

    private static void RegisterAgentLogEndChecks()
    {
        Test("A1_skipped_calls", () => CheckEndCases(SkippedCases()));
        Test("A2_refusal_entries", () => CheckEndCases(RefusalCases()));
        Test("A3_success_entries", () => CheckEndCases(SuccessCases()));
        Test("A4_waiting_entries", () => CheckEndCases(WaitingCases()));
    }

    private static object[] NoLogTargets()
    {
        return Array.Empty<object>();
    }

    private static object[] LogTargets(string label)
    {
        object target = Activator.CreateInstance(mod.GetType("RiMCP.Command.AgentTarget", true), "id-" + label, label, new IntVec3(1, 0, 2), null);
        return new[] { target };
    }

    private static void EndCall(int status, string error, bool? changed)
    {
        LogCall("End", status, error, changed);
    }

    private static EndCase EndCaseOf(string name, string expected, Action drive)
    {
        return new EndCase { Name = name, Expected = expected, Drive = drive };
    }

    // Public or internal: DoneLine and WaitingOn are internal to the mod.
    private static object EntryField(object entry, string name)
    {
        return entry.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(entry);
    }

    private static string FullEntry(object entry)
    {
        IEnumerable<object> targets = ((System.Collections.IEnumerable)Field<object>(entry, "Targets")).Cast<object>();
        IEnumerable<string> waiting = ((IEnumerable<string>)EntryField(entry, "WaitingOn")).OrderBy(key => key, StringComparer.Ordinal);
        return string.Join("|", new[]
        {
            Field<string>(entry, "Tool") ?? "-",
            Field<string>(entry, "Client") ?? "-",
            Field<string>(entry, "Outcome"),
            Field<string>(entry, "Line") ?? "-",
            Field<string>(entry, "Detail") ?? "-",
            "decision=" + Field<bool>(entry, "Decision"),
            "note=" + Field<bool>(entry, "Note"),
            "attention=" + Field<bool>(entry, "Attention"),
            "text=" + (Field<string>(entry, "Text") ?? "-"),
            "targets=" + string.Join(",", targets.Select(target => Field<string>(target, "Label")).ToArray()),
            "done=" + ((string)EntryField(entry, "DoneLine") ?? "-"),
            "waiting=" + string.Join(",", waiting.ToArray()),
        });
    }

    // What is wrong with one case's entries: a different entry than today's, or a failure the log swallowed.
    private static List<string> EndCaseProblems(EndCase each, FieldInfo warned)
    {
        each.Drive();
        List<object> entries = LogEntries();
        string actual = entries.Count == 0 ? "none" : string.Join(" || ", entries.Select(FullEntry).ToArray());
        var problems = new List<string>();
        if (actual != each.Expected)
        {
            problems.Add(each.Name + ": expected <" + each.Expected + "> got <" + actual + ">");
        }
        if ((bool)warned.GetValue(null))
        {
            problems.Add(each.Name + ": the agent log failed inside and skipped its work");
        }
        return problems;
    }

    private static void CheckEndCases(IEnumerable<EndCase> cases)
    {
        // The log swallows its own failures and warns once; a case must not need that.
        FieldInfo warned = AgentLogType().GetField("warned", BindingFlags.Static | BindingFlags.NonPublic);
        object warnedBefore = warned.GetValue(null);
        var wrong = new List<string>();
        foreach (EndCase each in cases)
        {
            LogCall("Reset");
            warned.SetValue(null, false);
            try
            {
                wrong.AddRange(EndCaseProblems(each, warned));
            }
            finally
            {
                LogCall("Reset");
                warned.SetValue(null, warnedBefore);
            }
        }
        Check(wrong.Count == 0, string.Join("\n  ", wrong.ToArray()));
    }

    // No entry: no call began, a retry answered from its receipt, or a busy game.
    private static IEnumerable<EndCase> SkippedCases()
    {
        yield return EndCaseOf("no call", "none", () => EndCall(Ok, null, true));
        yield return EndCaseOf("replayed", "none", () =>
        {
            LogCall("Begin", "set_game_speed", "c");
            LogCall("Done", "Set the speed", NoLogTargets());
            LogCall("Replayed");
            EndCall(Ok, null, true);
        });
        yield return EndCaseOf("busy", "none", () =>
        {
            LogCall("Begin", "set_game_speed", "c");
            LogCall("Done", "Set the speed", NoLogTargets());
            EndCall(Busy, "RimWorld is loading.", null);
        });
        yield return EndCaseOf("ended once", "set_game_speed|c|done|Set the speed|-|decision=False|note=False|attention=False|text=-|targets=|done=-|waiting=", () =>
        {
            LogCall("Begin", "set_game_speed", "c");
            LogCall("Done", "Set the speed", NoLogTargets());
            EndCall(Ok, null, true);
            EndCall(Ok, null, true);
        });
    }

    // 400 to 499 refuse, 500 and up (but 503) fail; the line, detail and targets fall back in order.
    private static IEnumerable<EndCase> RefusalCases()
    {
        yield return EndCaseOf("first refusal", "designate|c|refused|Haul it|No path.|decision=False|note=False|attention=False|text=-|targets=About|done=-|waiting=", () =>
        {
            LogCall("Begin", "designate", "c");
            LogCall("About", "Haul it", LogTargets("About"));
            EndCall(FirstRefusal, "No path.", null);
        });
        yield return EndCaseOf("last refusal", "designate|c|refused|Haul it|No path.|decision=False|note=False|attention=False|text=-|targets=About|done=-|waiting=", () =>
        {
            LogCall("Begin", "designate", "c");
            LogCall("About", "Haul it", LogTargets("About"));
            EndCall(LastRefusal, "No path.", null);
        });
        yield return EndCaseOf("first failure", "designate|c|failed|Haul it|Broke. It may have partly run.|decision=False|note=False|attention=False|text=-|targets=About|done=-|waiting=", () =>
        {
            LogCall("Begin", "designate", "c");
            LogCall("About", "Haul it", LogTargets("About"));
            EndCall(FirstFailure, "Broke.", null);
        });
        yield return EndCaseOf("bad gateway", "designate|-|failed|designate|Broke. It may have partly run.|decision=False|note=False|attention=False|text=-|targets=|done=-|waiting=", () =>
        {
            LogCall("Begin", "designate", null);
            EndCall(BadGateway, "Broke.", null);
        });
        yield return EndCaseOf("gateway timeout", "designate|-|failed|designate|Broke. It may have partly run.|decision=False|note=False|attention=False|text=-|targets=|done=-|waiting=", () =>
        {
            LogCall("Begin", "designate", null);
            EndCall(GatewayTimeout, "Broke.", null);
        });
        yield return EndCaseOf("about beats line", "use_gizmo|c|refused|Asked|No.|decision=False|note=False|attention=False|text=-|targets=Reported|done=-|waiting=", () =>
        {
            LogCall("Begin", "use_gizmo", "c");
            LogCall("About", "Asked", LogTargets("About"));
            LogCall("Done", "Reported", LogTargets("Reported"));
            EndCall(Conflict, "No.", null);
        });
        yield return EndCaseOf("line without about", "use_gizmo|c|refused|Reported|No.|decision=False|note=False|attention=False|text=-|targets=Reported|done=-|waiting=", () =>
        {
            LogCall("Begin", "use_gizmo", "c");
            LogCall("Done", "Reported", LogTargets("Reported"));
            EndCall(Conflict, "No.", null);
        });
        yield return EndCaseOf("tool label", "-|c|refused|An agent call|No.|decision=False|note=False|attention=False|text=-|targets=|done=-|waiting=", () =>
        {
            LogCall("Begin", null, "c");
            EndCall(Conflict, "No.", null);
        });
        yield return EndCaseOf("refused note keeps no text", "tell_player|c|refused|\"Hello\"|Too many.|decision=True|note=False|attention=False|text=-|targets=|done=-|waiting=", () =>
        {
            LogCall("Begin", "tell_player", "c");
            LogCall("Decision");
            LogCall("Note", "Hello", true, NoLogTargets());
            EndCall(FirstRefusal, "Too many.", null);
        });
        yield return EndCaseOf("refused waits for nothing", "save_game|c|refused|Save as A|Busy.|decision=False|note=False|attention=False|text=-|targets=|done=-|waiting=", () =>
        {
            LogCall("Begin", "save_game", "c");
            LogCall("Expect", "Save as A", "Saved as A", NoLogTargets());
            LogCall("WaitFor", "op-1", null);
            EndCall(Conflict, "Busy.", null);
        });
    }

    // Under 400: the reported outcome, else noChange or done by changed; the line falls back in order.
    private static IEnumerable<EndCase> SuccessCases()
    {
        yield return EndCaseOf("last success", "set_game_speed|c|done|Set it|-|decision=False|note=False|attention=False|text=-|targets=Reported|done=-|waiting=", () =>
        {
            LogCall("Begin", "set_game_speed", "c");
            LogCall("Done", "Set it", LogTargets("Reported"));
            EndCall(LastSuccess, null, true);
        });
        yield return EndCaseOf("changed unknown", "set_game_speed|c|done|set game speed|-|decision=False|note=False|attention=False|text=-|targets=|done=-|waiting=", () =>
        {
            LogCall("Begin", "set_game_speed", "c");
            EndCall(Ok, null, null);
        });
        yield return EndCaseOf("changed nothing", "set_game_speed|c|noChange|set game speed|-|decision=False|note=False|attention=False|text=-|targets=|done=-|waiting=", () =>
        {
            LogCall("Begin", "set_game_speed", "c");
            EndCall(Ok, null, false);
        });
        yield return EndCaseOf("reported outcome wins", "set_game_speed|c|partlyDone|Some|Half.|decision=False|note=False|attention=False|text=-|targets=|done=-|waiting=", () =>
        {
            LogCall("Begin", "set_game_speed", "c");
            LogCall("Partly", "Some", "Half.", NoLogTargets());
            EndCall(Ok, null, false);
        });
        yield return EndCaseOf("done line when done", "save_game|c|done|Saved as A|-|decision=False|note=False|attention=False|text=-|targets=About|done=Saved as A|waiting=", () =>
        {
            LogCall("Begin", "save_game", "c");
            LogCall("Expect", "Save as A", "Saved as A", LogTargets("About"));
            EndCall(Ok, null, true);
        });
        yield return EndCaseOf("about when no change", "save_game|c|noChange|Save as A|-|decision=False|note=False|attention=False|text=-|targets=About|done=Saved as A|waiting=", () =>
        {
            LogCall("Begin", "save_game", "c");
            LogCall("Expect", "Save as A", "Saved as A", LogTargets("About"));
            EndCall(Ok, null, false);
        });
        yield return EndCaseOf("reported line beats done line", "save_game|c|done|Reported|-|decision=False|note=False|attention=False|text=-|targets=Reported|done=Saved as A|waiting=", () =>
        {
            LogCall("Begin", "save_game", "c");
            LogCall("Expect", "Save as A", "Saved as A", LogTargets("About"));
            LogCall("Done", "Reported", LogTargets("Reported"));
            EndCall(Ok, null, true);
        });
        yield return EndCaseOf("note", "tell_player|c|done|\"Hello\"|-|decision=True|note=True|attention=True|text=Hello|targets=Pawn|done=-|waiting=", () =>
        {
            LogCall("Begin", "tell_player", "c");
            LogCall("Decision");
            LogCall("Note", "Hello", true, LogTargets("Pawn"));
            EndCall(LastSuccess, null, true);
        });
    }

    // A call that waits stays pending until every key finishes; work that finished first counts.
    private static IEnumerable<EndCase> WaitingCases()
    {
        yield return EndCaseOf("waits", "save_game|c|pending|Save as A|-|decision=False|note=False|attention=False|text=-|targets=About|done=Saved as A|waiting=op-1", () =>
        {
            LogCall("Begin", "save_game", "c");
            LogCall("Expect", "Save as A", "Saved as A", LogTargets("About"));
            LogCall("WaitFor", "op-1", null);
            EndCall(Ok, null, true);
        });
        yield return EndCaseOf("waits on two", "save_game|c|pending|Save as A|-|decision=False|note=False|attention=False|text=-|targets=About|done=Saved as A|waiting=op-1,op-2", () =>
        {
            LogCall("Begin", "save_game", "c");
            LogCall("Expect", "Save as A", "Saved as A", LogTargets("About"));
            LogCall("WaitFor", "op-1", null);
            LogCall("WaitFor", "op-2", null);
            EndCall(Ok, null, true);
        });
        yield return EndCaseOf("reported refusal waits for nothing", "place_blueprint|c|refused|Place wall|All blocked.|decision=False|note=False|attention=False|text=-|targets=|done=-|waiting=", () =>
        {
            LogCall("Begin", "place_blueprint", "c");
            LogCall("WaitFor", "op-1", null);
            LogCall("Refused", "Place wall", "All blocked.", NoLogTargets());
            EndCall(Ok, null, false);
        });
        yield return EndCaseOf("finished early", "save_game|c|done|Saved as A|-|decision=False|note=False|attention=False|text=-|targets=About|done=Saved as A|waiting=", () =>
        {
            LogCall("Begin", "save_game", "c");
            LogCall("Expect", "Save as A", "Saved as A", LogTargets("About"));
            LogCall("WaitFor", "op-1", null);
            LogCall("Finish", "op-1", "done", null, null);
            EndCall(Ok, null, true);
        });
        yield return EndCaseOf("one of two finished early", "save_game|c|pending|Save as A|Half there.|decision=False|note=False|attention=False|text=-|targets=About|done=Saved as A|waiting=op-2", () =>
        {
            LogCall("Begin", "save_game", "c");
            LogCall("Expect", "Save as A", "Saved as A", LogTargets("About"));
            LogCall("WaitFor", "op-1", null);
            LogCall("WaitFor", "op-2", null);
            LogCall("Finish", "op-1", "done", null, "Half there.");
            EndCall(Ok, null, true);
        });
        yield return EndCaseOf("finished early, failed", "save_game|c|failed|Save failed|Disk full.|decision=False|note=False|attention=False|text=-|targets=About|done=Saved as A|waiting=", () =>
        {
            LogCall("Begin", "save_game", "c");
            LogCall("Expect", "Save as A", "Saved as A", LogTargets("About"));
            LogCall("WaitFor", "op-1", null);
            LogCall("Finish", "op-1", "failed", "Save failed", "Disk full.");
            EndCall(Ok, null, true);
        });
        yield return EndCaseOf("wait line", "advance_time|c|pending|Running|-|decision=False|note=False|attention=False|text=-|targets=|done=Advanced|waiting=advance-1", () =>
        {
            LogCall("Begin", "advance_time", "c");
            LogCall("Done", "Running", NoLogTargets());
            LogCall("WaitFor", "advance-1", "Advanced");
            EndCall(Ok, null, true);
        });
    }
}
