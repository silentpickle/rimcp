using System;
using System.Collections;
using System.Linq;
using Verse;

// What advance_time records of hostiles: deaths, downings, flights, and the last one gone.
internal static partial class Program
{
    private const int HostileStart = 100;
    private const int HostileFrame = HostileStart + 10;
    private const int HostileLater = HostileFrame + 10;
    private const int FirstRaider = 1;
    private const int RaidOfSeven = 7;
    private const int BackgroundLimit = 25;
    private static readonly string[] ClearedOnly = { "hostilesCleared" };

    private static void RegisterAdvanceHostileChecks()
    {
        Test("HO1_losses_recorded", CheckHostileLosses);
        Test("HO2_optin_stops", CheckHostileStops);
        Test("HO3_shared_event", CheckHostileSharedEvent);
        Test("HO4_event_room", CheckHostileEventRoom);
        Test("HO5_hostiles_cleared", CheckHostilesCleared);
        Test("HO5_hostiles_airborne", CheckHostilesAirborne);
        Test("HO6_dead_note", CheckDeadPawnNote);
        Test("HO7_digest_events", CheckDigestLeavesOutHostiles);
    }

    private static object Hostile(int id, params object[] state)
    {
        return New("HostileSight", new object[] { "Id", "Human" + id, "Name", "Raider" + id }.Concat(state).ToArray());
    }

    private static object Hostiles(object game, int tick, params object[] hostiles)
    {
        object observation = Observation(game, tick, TimeSpeed.Superfast);
        foreach (object hostile in hostiles)
        {
            int id = int.Parse(Field<string>(hostile, "Id").Substring("Human".Length), System.Globalization.CultureInfo.InvariantCulture);
            Field<IDictionary>(observation, "Hostiles")[id] = hostile;
        }
        return observation;
    }

    private static object HostileRun(string[] stopOn, object[] before, object[] now)
    {
        object game = new object();
        object run = AdvanceRun(game, Hostiles(game, HostileStart, before), stopOn);
        Step(run, Hostiles(game, HostileFrame, now));
        return run;
    }

    // The single event between two sights of one raider, as kind and detail, or null for none.
    private static string HostileChange(object before, object now)
    {
        object run = HostileRun(null, new[] { before }, new[] { now });
        Check(Field<string>(run, "Status") == "running", "a hostile's loss does not stop a default run");
        IList events = Field<IList>(run, "Events");
        Check(events.Count <= 1, "one change is at most one event: " + string.Join(", ", Events(run)));
        return events.Count == 0 ? null : Field<string>(events[0], "Kind") + ":" + Field<string>(events[0], "Detail");
    }

    private static void CheckHostileLosses()
    {
        object standing = Hostile(FirstRaider);
        object down = Hostile(FirstRaider, "Downed", true);
        object dead = Hostile(FirstRaider, "Dead", true);
        object fleeing = Hostile(FirstRaider, "Fleeing", true);
        object left = Hostile(FirstRaider, "Left", true);
        Check(HostileChange(standing, down) == "hostileDown:downed", "a raider going down is recorded");
        Check(HostileChange(standing, dead) == "hostileDied:died" && HostileChange(down, dead) == "hostileDied:died", "a death is recorded, standing or down");
        Check(HostileChange(standing, fleeing) == "hostileFled:fleeing" && HostileChange(standing, left) == "hostileFled:left the map", "so are fleeing and leaving");
        Check(HostileChange(fleeing, Hostile(FirstRaider, "Fleeing", true, "Left", true)) == null, "one who fled and then left is recorded once");
        Check(HostileChange(dead, dead) == null && HostileChange(down, down) == null && HostileChange(standing, standing) == null, "no change is no event");
    }

    private static void CheckHostileStops()
    {
        object[] standing = { Hostile(FirstRaider) };
        Func<string, object, string> reason = (stop, now) => Field<string>(HostileRun(new[] { stop }, standing, new[] { now }), "EndReason");
        Check(reason("hostileDown", Hostile(FirstRaider, "Downed", true)) == "hostileDown", "hostileDown stops on a downing");
        Check(reason("hostileDown", Hostile(FirstRaider, "Dead", true)) == "hostileDied", "and on a death");
        Check(reason("hostileDied", Hostile(FirstRaider, "Downed", true)) == null, "hostileDied does not stop on a downing");
        Check(reason("hostileFled", Hostile(FirstRaider, "Fleeing", true)) == "hostileFled", "hostileFled stops on a flight");
    }

    private static void CheckHostileSharedEvent()
    {
        object[] raid = Enumerable.Range(FirstRaider, RaidOfSeven).Select(id => Hostile(id)).ToArray();
        object[] running = Enumerable.Range(FirstRaider, RaidOfSeven).Select(id => Hostile(id, "Fleeing", true)).ToArray();
        object run = HostileRun(null, raid, running);
        object only = Field<IList>(run, "Events").Cast<object>().Single();
        Check(Field<int>(only, "Count") == RaidOfSeven && Field<string>(only, "PawnId") == "Human1", "a raid breaking is one event with a count");
        Check(Field<string>(only, "Detail") == "fleeing, with Raider2, Raider3, Raider4, Raider5 and 2 more", "it names the first few: " + Field<string>(only, "Detail"));
        object summary = Field<object>(run, "Summary");
        var dto = (IDictionary)summary.GetType().GetMethod("ToDto").Invoke(summary, null);
        Check((int)dto["hostilesFled"] == RaidOfSeven && !dto.Contains("hostilesDied"), "the summary counts pawns, and leaves out what did not happen");
    }

    private static void CheckHostileEventRoom()
    {
        object game = new object();
        object run = AdvanceRun(game, Hostiles(game, HostileStart, Hostile(FirstRaider)));
        for (int i = 0; i <= BackgroundLimit; i++)
        {
            Step(run, Hostiles(game, HostileFrame, Hostile(FirstRaider, "Downed", true)));
            Step(run, Hostiles(game, HostileFrame, Hostile(FirstRaider)));
        }
        Check(Events(run).Length == BackgroundLimit && Field<int>(run, "DroppedEvents") == 1, "hostile events fill only their share of the list");
        Step(run, Observation(game, HostileLater, TimeSpeed.Superfast, letters: new[] { Letter(FirstRaider, "Trader", false) }));
        Check(Events(run).Last() == "letter", "the colony's own events still have room");
    }

    private static void CheckHostilesAirborne()
    {
        Func<string, bool, string> threat = (earlier, flying) =>
            (string)Invoke("RiMCP.Command.AdvanceHostiles", "InFlight", earlier, (Func<bool>)(() => flying));
        Check(threat("Bulbfreak", true) == "Bulbfreak", "a threat stands while a hostile is in the air");
        Check(threat("Bulbfreak", false) == null, "and is gone when none is");
        Check(threat(null, true) == null, "a hostile in the air starts no threat before it lands");
    }

    private static void CheckHostilesCleared()
    {
        object game = new object();
        Func<string[], object> run = stopOn =>
        {
            object started = AdvanceRun(game, Observation(game, HostileStart, TimeSpeed.Superfast, "Raider"), stopOn);
            Step(started, Observation(game, HostileFrame, TimeSpeed.Superfast));
            return started;
        };
        Check(Field<string>(run(ClearedOnly), "EndReason") == "hostilesCleared", "the last threat gone stops a run that asks");
        object quiet = run(null);
        Check(Field<string>(quiet, "Status") == "running" && Events(quiet).SequenceEqual(ClearedOnly), "and is only recorded in one that does not");
    }

    private static void CheckDigestLeavesOutHostiles()
    {
        object game = new object();
        object run = AdvanceRun(game, Hostiles(game, HostileStart, Hostile(FirstRaider)));
        object frame = Observation(game, HostileFrame, TimeSpeed.Superfast, letters: new[] { Letter(FirstRaider, "Trader", false) });
        Field<IDictionary>(frame, "Hostiles")[FirstRaider] = Hostile(FirstRaider, "Dead", true);
        Step(run, frame);
        Check(string.Join(",", Events(run)) == "letter,hostileDied", "the run records both: " + string.Join(", ", Events(run)));
        object[] recent = ((IEnumerable)Invoke("RiMCP.Read.DigestReadService", "RecentEvents", run)).Cast<object>().ToArray();
        Check(recent.Length == 1 && Field<string>(recent[0], "Kind") == "letter", "the digest's few latest events are the colony's own");
    }

    private static void CheckDeadPawnNote()
    {
        Func<bool, string> note = hasCorpse => (string)Invoke("RiMCP.Read.DeadPawnRead", "Note", hasCorpse);
        Check(note(true).Contains("corpse says where"), "a dead pawn's reply points at the body");
        Check(note(false).Contains("no loaded map"), "or says there is none to find");
    }
}
