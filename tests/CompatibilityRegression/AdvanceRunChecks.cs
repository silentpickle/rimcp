using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Verse;

// advance_time's runs: when one ends, what stops it, retries, and waiting for its result.
internal static partial class Program
{
    private static void RegisterAdvanceRunChecks()
    {
        Test("advance runs complete at the target and end on outside changes", CheckAdvanceRunsCompleteAtTheTarget);
        Test("advance_dialog_blocks: a window that forces a pause ends the run while the speed stays selected", CheckAdvanceDialogBlocksAWindowThat);
        Test("unattended_hold_timer: a held clock is let go at the grace, and the player's input starts it again", CheckUnattendedHoldTimer);
        Test("advance stop conditions fire on changes during the run, not on the starting state", CheckAdvanceStopConditionsFireOnChanges);
        Test("advance stops when stored food drops low during the run, not when it starts low", CheckAdvanceStopsWhenStoredFoodDrops);
        Test("advance retries are recognised across recent runs and need matching arguments", CheckAdvanceReceipts);
        Test("get_advance answers for the requested run, and a deferred reply stays bound to it", CheckAdvanceWaitBinding);
        Test("a waiting request returns when its run ends, with that run's result", CheckDeferredDispatch);
        Test("an observation failure ends the run and pauses, while an outside pause is left alone", CheckObserverFailure);
        Test("get_advance only defaults to a run from the loaded game", CheckGetAdvanceOnlyDefaultsToA);
    }

    private static void RegisterAdvanceSeverityChecks()
    {
        Test("advance reports the most severe stop when several happen in one frame", CheckAdvanceReportsTheMostSevereStop);
    }

    private static void CheckAdvanceRunsCompleteAtTheTarget()
    {
        object game = new object();
        object done = AdvanceRun(game, Observation(game, 100, TimeSpeed.Superfast), null);
        Step(done, Observation(game, 150, TimeSpeed.Superfast));
        Check(Field<string>(done, "Status") == "running", "a run must keep going before its target");
        Step(done, Observation(game, 200, TimeSpeed.Superfast));
        Check(Field<string>(done, "Status") == "completed" && Field<int>(done, "EndTick") == 200, "a run must complete at its target tick");

        object paused = AdvanceRun(game, Observation(game, 100, TimeSpeed.Superfast), null);
        Step(paused, Observation(game, 150, TimeSpeed.Paused));
        Check(Field<string>(paused, "Status") == "interrupted" && Field<string>(paused, "EndReason") == "paused", "an outside pause must interrupt the run");

        object reloaded = AdvanceRun(game, Observation(game, 100, TimeSpeed.Superfast), null);
        Step(reloaded, Observation(new object(), 150, TimeSpeed.Superfast));
        Check(Field<string>(reloaded, "EndReason") == "gameUnloaded", "loading another game must interrupt the run");
    }

    private static void CheckAdvanceDialogBlocksAWindowThat()
    {
        object game = new object();
        object blocked = AdvanceRun(game, Observation(game, 100, TimeSpeed.Superfast), null);
        Step(blocked, Blocking(Observation(game, 150, TimeSpeed.Superfast), "Dialog_NodeTree"));
        Check(Field<string>(blocked, "Status") == "interrupted" && Field<string>(blocked, "EndReason") == "dialog" && Field<int>(blocked, "EndTick") == 150, "a forced pause must end the run with endReason dialog");
        Check((bool)blocked.GetType().GetProperty("PausesGameAtEnd").GetValue(blocked, null), "a run ended by a window must pause, so closing the window does not run on unwatched");

        object reached = AdvanceRun(game, Observation(game, 100, TimeSpeed.Superfast), null);
        Step(reached, Blocking(Observation(game, 200, TimeSpeed.Superfast), "Dialog_NodeTree"));
        Check(Field<string>(reached, "Status") == "completed", "reaching the target in the same frame still completes");

        object clear = AdvanceRun(game, Observation(game, 100, TimeSpeed.Superfast), null);
        Step(clear, Observation(game, 150, TimeSpeed.Superfast));
        Check(Field<string>(clear, "Status") == "running", "no blocking window keeps the run going");
    }

    private static void CheckUnattendedHoldTimer()
    {
        const float Grace = 60f;
        const float Start = 100f;
        const float Under = 59f;
        const float Over = 61f;
        Type type = mod.GetType("RiMCP.Command.HoldTimer", true);
        Func<object> timer = () => Activator.CreateInstance(type, Grace);
        Func<object, bool, bool, float, bool> step = (each, held, player, now) => (bool)type.GetMethod("Step").Invoke(each, new object[] { held, player, now });

        object waited = timer();
        Check(!step(waited, true, false, Start), "the first frame of a hold must not let go");
        Check(!step(waited, true, false, Start + Under), "a hold under the grace must not let go");
        Check(step(waited, true, false, Start + Grace), "a hold must let go at the grace");
        Check(step(waited, true, false, Start + Over), "a hold must let go after the grace");

        object attended = timer();
        step(attended, true, false, Start);
        Check(!step(attended, true, true, Start + Over), "the player's input must start the grace again");
        Check(!step(attended, true, false, Start + Over + Under), "the grace must count from the player's last input");
        Check(step(attended, true, false, Start + Over + Grace), "the hold must let go once the player has been away for the grace");

        object closed = timer();
        step(closed, true, false, Start);
        step(closed, false, false, Start + Under);
        Check(!step(closed, true, false, Start + Over), "a new hold must start its own grace");
    }

    private static void CheckAdvanceStopConditionsFireOnChanges()
    {
        object game = new object();
        object start = Observation(game, 100, TimeSpeed.Superfast, null,
            new[] { Colonist("A", bleeding: true), Colonist("B") }, new[] { Letter(1, "Old raid", true) });
        object run = AdvanceRun(game, start, null);
        Step(run, Observation(game, 110, TimeSpeed.Superfast, null,
            new[] { Colonist("A", bleeding: true), Colonist("B") }, new[] { Letter(1, "Old raid", true), Letter(2, "Trader", false) }));
        Check(Field<string>(run, "Status") == "running", "existing injuries, old letters, and unrequested conditions must not stop the run");
        Check(Events(run).Single() == "letter", "unrequested conditions must still be recorded");
        Step(run, Observation(game, 120, TimeSpeed.Superfast, null,
            new[] { Colonist("A", bleeding: true), Colonist("B", injuries: 1) }, new[] { Letter(1, "Old raid", true), Letter(2, "Trader", false) }));
        object stoppedBy = Field<object>(run, "StoppedBy");
        Check(Field<string>(run, "Status") == "stopped" && Field<string>(stoppedBy, "Kind") == "injured" && Field<string>(stoppedBy, "PawnId") == "B", "a new injury must stop the run");
    }

    private static void CheckAdvanceStopsWhenStoredFoodDrops()
    {
        object game = new object();
        object lowAtStart = AdvanceRun(game, LowFood(Observation(game, 100, TimeSpeed.Superfast), "low"), null);
        Step(lowAtStart, LowFood(Observation(game, 110, TimeSpeed.Superfast), "low"));
        Check(Field<string>(lowAtStart, "Status") == "running", "food that was already low must not stop the run");

        object run = AdvanceRun(game, Observation(game, 100, TimeSpeed.Superfast), null);
        Step(run, LowFood(Observation(game, 110, TimeSpeed.Superfast), "stored food is low"));
        object stoppedBy = Field<object>(run, "StoppedBy");
        Check(Field<string>(run, "Status") == "stopped" && Field<string>(stoppedBy, "Kind") == "lowFood" && Field<string>(stoppedBy, "Detail") == "stored food is low", "food dropping low must stop the run by default");
    }

    private static void CheckGetAdvanceOnlyDefaultsToA()
    {
        FieldInfo latest = mod.GetType("RiMCP.Command.AdvanceRunner", true).GetField("latest", Static);
        object game = new object();
        latest.SetValue(null, AdvanceRun(game, Observation(game, 100, TimeSpeed.Superfast)));
        try
        {
            Check(!Data(Call("TimeCommandService", "GetAdvance", "/v1/time/advance", null, null, "RiMCP.Command.")).ContainsKey("run"), "a run from another save must not be reported as current");
        }
        finally
        {
            latest.SetValue(null, null);
        }
    }

    private static void CheckAdvanceReportsTheMostSevereStop()
    {
        // The game pauses itself for threat letters, and the target can be reached in the same frame.
        object game = new object();
        object run = AdvanceRun(game, Observation(game, 100, TimeSpeed.Superfast, null, new[] { Colonist("A") }, Array.Empty<object>()), null);
        Step(run, Observation(game, 300, TimeSpeed.Paused, "Raider", new[] { Colonist("A", downed: true) }, new[] { Letter(7, "Raid", true) }));
        Check(Field<string>(run, "Status") == "stopped" && Field<string>(Field<object>(run, "StoppedBy"), "Kind") == "downed", "the downed colonist must be reported as the cause");
        Check(Events(run).SequenceEqual(new[] { "downed", "hostiles", "threatLetter" }), "every change must be recorded in severity order: " + string.Join(", ", Events(run)));
    }

    private static object AdvanceRun(object game, object baseline, string[] stopOn = null, string requestId = null, int id = 1)
    {
        Type type = mod.GetType("RiMCP.Command.AdvanceRun", true);
        stopOn = stopOn ?? (string[])type.GetField("DefaultStopOn").GetValue(null);
        int start = Field<int>(baseline, "Tick");
        return Activator.CreateInstance(type, new object[] { id, requestId, game, TimeSpeed.Superfast, start, start + 100, 1f, stopOn, baseline, null });
    }

    private static void CheckAdvanceReceipts()
    {
        // FindReceipt is what advance_time consults before starting a run.
        Type runType = mod.GetType("RiMCP.Command.AdvanceRun", true);
        MethodInfo find = mod.GetType("RiMCP.Command.AdvanceRunner", true).GetMethod("FindReceipt");
        string[] stopOn = (string[])runType.GetField("DefaultStopOn").GetValue(null);
        object game = new object();
        object first = AdvanceRun(game, Observation(game, 100, TimeSpeed.Superfast), requestId: "first", id: 1);
        object second = AdvanceRun(game, Observation(game, 200, TimeSpeed.Superfast), requestId: "second", id: 2);
        Array runs = Array.CreateInstance(runType, 2);
        runs.SetValue(first, 0);
        runs.SetValue(second, 1);
        Func<object, string, float, object> receipt = (forGame, requestId, hours) =>
            find.Invoke(null, new object[] { runs, forGame, requestId, hours, TimeSpeed.Superfast, stopOn, null });

        Check(receipt(game, "first", 1f) == first, "a retry must find a run that is no longer the latest");
        Check(receipt(game, "third", 1f) == null && receipt(game, null, 1f) == null, "new or missing ids must start a run");
        Check(receipt(new object(), "first", 1f) == null, "runs from another loaded game must not match");
        ExpectCommandError(409, () => receipt(game, "first", 2f));
    }

    private static void CheckAdvanceWaitBinding()
    {
        // Two runs where the requested one is not the latest. Runs belong to the loaded game, which
        // is null in this harness.
        Type runner = mod.GetType("RiMCP.Command.AdvanceRunner", true);
        IList history = (IList)runner.GetField("history", Static).GetValue(null);
        FieldInfo latest = runner.GetField("latest", Static);
        object first = AdvanceRun(null, Observation(null, 100, TimeSpeed.Superfast), id: 1);
        object second = AdvanceRun(null, Observation(null, 200, TimeSpeed.Superfast), id: 2);
        history.Add(first);
        history.Add(second);
        latest.SetValue(null, second);
        Func<object, int> runId = response => (int)((Dictionary<string, object>)Data(Json.Deserialize<Dictionary<string, object>>(
            (string)response.GetType().GetField("Body").GetValue(response)))["run"])["id"];
        try
        {
            object response = Invoke("RiMCP.Command.TimeCommandService", "GetAdvance", Request("/v1/time/advance?runId=1&waitSeconds=5"), Route());
            Check(runId(response) == 1, "runId must select that run, not the latest");
            object deferred = response.GetType().GetField("Deferred").GetValue(response);
            Check(deferred != null, "waiting on a running run must defer the reply");
            Check(runId(((Delegate)deferred.GetType().GetField("Reply").GetValue(deferred)).DynamicInvoke()) == 1, "the deferred reply must describe the same run");
            object unknown = Invoke("RiMCP.Command.TimeCommandService", "GetAdvance", Request("/v1/time/advance?runId=9"), Route());
            Check((int)unknown.GetType().GetField("StatusCode").GetValue(unknown) == 404, "an unknown run must be reported");
        }
        finally
        {
            history.Clear();
            latest.SetValue(null, null);
        }
    }

    private static void CheckDeferredDispatch()
    {
        // The whole bridge path: the request waits off the main thread, returns as soon as its run
        // ends, and the reply is built for that run. The test thread plays the main thread.
        Type runner = mod.GetType("RiMCP.Command.AdvanceRunner", true);
        Type bridge = mod.GetType("RiMCP.Bridge.BridgeRuntime", true);
        IList history = (IList)runner.GetField("history", Static).GetValue(null);
        FieldInfo latest = runner.GetField("latest", Static);
        object first = AdvanceRun(null, Observation(null, 100, TimeSpeed.Superfast), id: 1);
        object second = AdvanceRun(null, Observation(null, 200, TimeSpeed.Superfast), id: 2);
        history.Add(first);
        history.Add(second);
        latest.SetValue(null, second);
        try
        {
            System.Diagnostics.Stopwatch elapsed = System.Diagnostics.Stopwatch.StartNew();
            Task<object> call = Task.Run(() => Result(bridge.GetMethod("DispatchAsync", Static).Invoke(null, new[] { Request("/v1/time/advance?runId=1&waitSeconds=10") })));
            MethodInfo pump = bridge.GetMethod("ProcessMainThreadQueue", Static);
            bool ended = false;
            while (!call.IsCompleted && elapsed.Elapsed.TotalSeconds < 8)
            {
                pump.Invoke(null, null);
                if (!ended && elapsed.Elapsed.TotalMilliseconds > 300)
                {
                    Field<System.Threading.ManualResetEventSlim>(first, "Ended").Set();
                    ended = true;
                }
                Thread.Sleep(5);
            }
            Check(call.IsCompleted && elapsed.Elapsed.TotalSeconds < 3, "the wait must end when its run ends, not at the timeout");
            object response = call.Result;
            string body = (string)response.GetType().GetField("Body").GetValue(response);
            Check((int)((Dictionary<string, object>)Data(Json.Deserialize<Dictionary<string, object>>(body))["run"])["id"] == 1, "the reply must describe the awaited run: " + body);
        }
        finally
        {
            history.Clear();
            latest.SetValue(null, null);
        }
    }

    private static void Step(object run, object observation)
    {
        run.GetType().GetMethod("Step").Invoke(run, new[] { observation });
    }

    private static object Observation(object game, int tick, TimeSpeed speed, string threat = null, object[] colonists = null, object[] letters = null)
    {
        object observation = New("AdvanceObservation", "Game", game, "Playing", true, "Tick", tick, "Speed", speed, "Threat", threat);
        IDictionary colonistsById = Field<IDictionary>(observation, "Colonists");
        foreach (object colonist in colonists ?? Array.Empty<object>()) colonistsById[Field<string>(colonist, "Id")] = colonist;
        IDictionary lettersById = Field<IDictionary>(observation, "Letters");
        foreach (object letter in letters ?? Array.Empty<object>()) lettersById[Field<int>(letter, "Id")] = letter;
        return observation;
    }

    private static object Blocking(object observation, string window)
    {
        Field<IList>(observation, "Blocking").Add(window);
        return observation;
    }

    private static object LowFood(object observation, string detail)
    {
        observation.GetType().GetField("LowFood").SetValue(observation, detail);
        return observation;
    }

    private static object Colonist(string id, bool downed = false, bool bleeding = false, int injuries = 0)
    {
        return New("ColonistState", "Id", id, "Name", id, "Downed", downed, "Bleeding", bleeding, "Injuries", injuries);
    }

    private static object Letter(int id, string label, bool threat)
    {
        return New("LetterState", "Id", id, "Label", label, "Threat", threat);
    }

    private static string[] Events(object run)
    {
        return Field<IEnumerable>(run, "Events").Cast<object>().Select(change => Field<string>(change, "Kind")).ToArray();
    }

    private static void CheckObserverFailure()
    {
        Type runner = mod.GetType("RiMCP.Command.AdvanceRunner", true);
        Type observationType = mod.GetType("RiMCP.Command.AdvanceObservation", true);
        FieldInfo observer = runner.GetField("Observer", Static);
        FieldInfo latest = runner.GetField("latest", Static);
        object original = observer.GetValue(null);
        object run = AdvanceRun(null, Observation(null, 100, TimeSpeed.Superfast));
        observer.SetValue(null, Expression.Lambda(typeof(Func<>).MakeGenericType(observationType),
            Expression.Throw(Expression.New(typeof(InvalidOperationException).GetConstructor(new[] { typeof(string) }), Expression.Constant("probe")), observationType)).Compile());
        latest.SetValue(null, run);
        try
        {
            runner.GetMethod("Update", Static).Invoke(null, null);
            Check(Field<string>(run, "Status") == "interrupted" && Field<string>(run, "EndReason").StartsWith("error: InvalidOperationException: probe"), "a failed observation must end the run with the error");
            Check((bool)run.GetType().GetProperty("PausesGameAtEnd").GetValue(run), "a failed run must pause the game it was running");
            Check(Field<System.Threading.ManualResetEventSlim>(run, "Ended").IsSet, "waiting requests must be released");
        }
        finally
        {
            observer.SetValue(null, original);
            latest.SetValue(null, null);
        }

        object game = new object();
        object paused = AdvanceRun(game, Observation(game, 100, TimeSpeed.Superfast));
        Step(paused, Observation(game, 150, TimeSpeed.Paused));
        Check(!(bool)paused.GetType().GetProperty("PausesGameAtEnd").GetValue(paused), "a pause by someone else must not trigger another pause");
    }
}
