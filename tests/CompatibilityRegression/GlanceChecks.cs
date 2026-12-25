using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Verse;

// What a player sees at a glance: which way a threat moves, whether an illness is being beaten, who is
// walled off, who is in a mental break, and the stop for threats that come close.
internal static partial class Program
{
    private const int FarAway = 60;
    private const int AStep = 5;
    private const float TwoDays = 2f;
    private const float ThreeDays = 3f;
    private const float UnderADay = 0.9f;
    private const int NearPawn = 501;
    private const int NearFriend = 502;
    private const int NearCells = 30;
    private const int DigestLimit = 2048;
    private const int LongSection = 700;
    private static readonly string[] ThreeDangers = { "first", "second", "third" };

    private static void RegisterGlanceChecks()
    {
        Test("G1_threat_trend", CheckThreatTrend);
        Test("G2_oldest_sighting", CheckOldestSighting);
        Test("G3_illness_race", CheckIllnessRace);
        Test("G4_walled_off", CheckWalledOff);
        Test("G5_threat_rows", CheckThreatRows);
        Test("G6_hostiles_near", CheckHostilesNear);
        Test("G7_mental_break", CheckMentalBreakRow);
        Test("G8_risks_kept", CheckRisksKept);
        Test("G9_examples_shed", CheckExamplesShed);
    }

    private static string Trend(int then, int now)
    {
        return (string)Invoke("RiMCP.Read.ThreatParty", "Trend", then, now);
    }

    private static void CheckThreatTrend()
    {
        Check(Trend(FarAway, FarAway - AStep) == "closing" && Trend(FarAway, FarAway - AStep + 1) == "holding", "five cells nearer is closing, four is not");
        Check(Trend(FarAway, FarAway + AStep) == "leaving" && Trend(FarAway, FarAway + AStep - 1) == "holding", "five cells farther is leaving, four is not");
    }

    private static object Sighting(int tick, int distance)
    {
        object sample = Activator.CreateInstance(ReadType("ThreatHistory+Sample"));
        SetFields(sample, "Tick", tick, "Distance", distance);
        return sample;
    }

    private static IList Sightings(params object[] samples)
    {
        var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(ReadType("ThreatHistory+Sample")));
        foreach (object sample in samples)
        {
            list.Add(sample);
        }
        return list;
    }

    private static void CheckOldestSighting()
    {
        object oldest = Invoke("RiMCP.Read.ThreatHistory", "Oldest", Sightings(Sighting(1, AStep), Sighting(0, FarAway), Sighting(0, FarAway - 1)));
        Check(Field<int>(oldest, "Tick") == 0 && Field<int>(oldest, "Distance") == FarAway - 1, "the oldest sighting, and the closest of the group then");
        Check(Invoke("RiMCP.Read.ThreatHistory", "Oldest", Sightings()) == null, "nobody watched, nothing to compare");
        var history = (IDictionary)Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(typeof(int), Sightings().GetType()));
        history.Add(NearPawn, Sightings(Sighting(0, FarAway)));
        history.Add(NearFriend, Sightings(Sighting(0, FarAway), Sighting(1, FarAway)));
        Invoke("RiMCP.Read.ThreatHistory", "Forget", history, 1);
        Check(!history.Contains(NearPawn) && ((IList)history[NearFriend]).Count == 1, "old sightings go, and a pawn with none left goes with them");
    }

    private static string IllnessLevel(float? death, float? immunity)
    {
        return Invoke("RiMCP.Read.IllnessProbe", "LevelOf", death, immunity).ToString();
    }

    private static void CheckIllnessRace()
    {
        Check(IllnessLevel(ThreeDays, TwoDays) == "Minor" && IllnessLevel(TwoDays, TwoDays) == "Minor", "immunity first, or both at once, is being beaten");
        Check(IllnessLevel(TwoDays, ThreeDays) == "Major" && IllnessLevel(TwoDays, null) == "Major", "death first is losing, and so is no immunity at all");
        Check(IllnessLevel(UnderADay, TwoDays) == "Extreme" && IllnessLevel(1f, TwoDays) == "Major", "less than a day left is extreme");
        Check(IllnessLevel(null, null) == "Minor", "an illness that isn't getting worse isn't losing");
        Check(Invoke("RiMCP.Read.IllnessProbe", "DaysUntil", 1f, 0f) == null, "what doesn't rise never arrives");
        Check((float)Invoke("RiMCP.Read.IllnessProbe", "DaysUntil", 1f, Half) == TwoDays, "one to go at a half a day is two days");
        var found = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(ReadType("IllnessProbe+Case")));
        found.Add(NewRead("IllnessProbe+Case", "Pawn", PinPawn("Shun", NearPawn), "Illness", "Flu", "Severity", Half, "Immunity", Hurt, "DaysToDeath", TwoDays, "DaysToImmunity", ThreeDays));
        Dictionary<string, object> row = ProbeRows("IllnessProbe", "Found", found)[0];
        Check(RowSummary(row) == "illness|major|1", "a lost race is major");
        string example = Json.Serialize(((object[])row["examples"])[0]);
        Check(example == "{\"id\":\"PinHuman501\",\"name\":\"Shun\",\"illness\":\"Flu\",\"losing\":true,\"severityPercent\":50,\"immunityPercent\":30,\"daysToDeath\":2,\"daysToImmunity\":3}", "the race in numbers: " + example);
    }

    private static string[] Apart(Func<string, string, bool> reaches, params string[] people)
    {
        apartOfStrings = apartOfStrings ?? ReadType("CutOffProbe").GetMethod("Apart", Static).MakeGenericMethod(typeof(string));
        return ((IEnumerable<string>)apartOfStrings.Invoke(null, new object[] { people, reaches })).ToArray();
    }

    private static System.Reflection.MethodInfo apartOfStrings;

    private static void CheckWalledOff()
    {
        Func<string, string, bool> sameRoom = (one, other) => one[0] == other[0];
        Check(Apart(sameRoom, "a1", "b1", "a2", "a3", "b2").SequenceEqual(new List<string> { "b1", "b2" }), "the smaller group is cut off, in the order met");
        Check(Apart(sameRoom, "a1", "a2").Length == 0 && Apart(sameRoom).Length == 0, "nobody is cut off when all can meet");
        Check(ProbeRows("CutOffProbe").Count == 0, "and then there is no row");
    }

    private static void CheckThreatRows()
    {
        object party = NewRead("ThreatParty", "Id", "PinHuman501", "Label", "Pirates", "Count", 2, "Stage", "AssaultColony", "Distance", NearCells, "DistanceThen", FarAway, "TicksAgo", QuarterHour + QuarterHour);
        var parties = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(ReadType("ThreatParty")));
        parties.Add(party);
        object threats = NewRead("ThreatReadService+ThreatCounts", "Hostiles", 2);
        object snapshot = NewRead("DangerSnapshot", "Threats", threats, "Approach", parties);
        string rows = RowsJson(snapshot);
        Check(rows.Contains("\"severity\":\"major\"") && rows.Contains("\"cellsFromBase\":30,\"trend\":\"closing\",\"cellsThen\":60,\"hoursAgo\":0.5"), "the row says how close and which way: " + rows);
        SetFields(party, "Inside", true);
        Check(RowsJson(snapshot).Contains("\"severity\":\"extreme\""), "hostiles in a room are extreme");
    }

    private static object NearThreats(object game, int tick, params object[] near)
    {
        object observation = Fires(game, tick);
        IList list = Field<IList>(observation, "Near");
        foreach (object sight in near)
        {
            list.Add(sight);
        }
        return observation;
    }

    private static object NearThreat(int id, string party)
    {
        object sight = Activator.CreateInstance(mod.GetType("RiMCP.Command.NearSight", true), true);
        SetFields(sight, "Id", id, "Party", party, "Label", "Pirates", "Distance", NearCells);
        return sight;
    }

    private static string[] NearStops(object[] before, object[] now)
    {
        object game = new object();
        object run = AdvanceRun(game, NearThreats(game, FireStart, before));
        Step(run, NearThreats(game, FireFrame, now));
        return Events(run);
    }

    private static void CheckHostilesNear()
    {
        object raider = NearThreat(NearPawn, "raid");
        object friend = NearThreat(NearFriend, "raid");
        Check(NearStops(Array.Empty<object>(), new[] { raider, friend }).Length == 1, "a raid that comes close is one stop");
        Check(NearStops(new[] { raider }, new[] { raider, friend }).Length == 0, "more of the same raid is not another");
        Check(NearStops(new[] { raider }, new[] { NearThreat(NearPawn, "assault") }).Length == 0, "nor is a raid that regroups");
        Check(NearStops(new[] { raider }, new[] { raider, NearThreat(NearFriend, "wargs") }).Length == 1, "another party is");
    }

    private static void CheckMentalBreakRow()
    {
        var found = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(ReadType("MentalStateProbe+Broken")));
        found.Add(NewRead("MentalStateProbe+Broken", "Pawn", PinPawn("Ada", NearPawn), "State", "Wander_Sad"));
        Check(RowSummary(ProbeRows("MentalStateProbe", "Found", found)[0]) == "inMentalBreak|minor|1", "wandering in sadness is minor");
        found.Add(NewRead("MentalStateProbe+Broken", "Pawn", PinPawn("Bo", NearFriend), "State", "Berserk", "Violent", true));
        Dictionary<string, object> row = ProbeRows("MentalStateProbe", "Found", found)[0];
        Check(RowSummary(row) == "inMentalBreak|major|2" && Json.Serialize(((object[])row["examples"])[0]).Contains("Bo"), "someone violent is major and named first");
    }

    // An over-long digest gives up what it can say elsewhere before it gives up the dangers.
    private static void CheckRisksKept()
    {
        var fields = new Dictionary<string, object>
        {
            { "risks", new string('r', LongSection) }, { "movers", new string('m', LongSection - 1) },
            { "food", new string('f', LongSection - 1) }, { "recentLetters", new string('l', LongSection) }
        };
        var priorities = (string[])ReadType("DigestReadService").GetField("PriorityFields", Static).GetValue(null);
        string body = BudgetedReply(new Dictionary<string, object> { { "data", fields } }, DigestLimit, detailSection: "recentLetters", priorityFields: priorities);
        Check(body.Contains("\"risks\":") && !body.Contains("\"movers\":"), "the dangers stay, though they are the biggest section, and another one goes: " + body);
    }

    private static List<Dictionary<string, object>> LongRows()
    {
        return ThreeDangers.Select(code => new Dictionary<string, object> { { "code", code }, { "examples", new string('x', LongSection) } }).ToList();
    }

    private static string[] WithExamples(int maxBytes)
    {
        var rows = (List<Dictionary<string, object>>)Invoke("RiMCP.Read.DangerSnapshot", "Within", LongRows(), maxBytes);
        Check(rows.Count == LongRows().Count && rows.All(row => row.ContainsKey("examples") != row.ContainsKey("examplesOmitted")), "every danger stays, and says when its examples went");
        return rows.Where(row => row.ContainsKey("examples")).Select(row => (string)row["code"]).ToArray();
    }

    private static void CheckExamplesShed()
    {
        int whole = Encoding.UTF8.GetByteCount(Json.Serialize(LongRows()));
        Check(WithExamples(whole).Length == LongRows().Count, "a list that just fits keeps everything");
        Check(string.Join(",", WithExamples(whole - 1)) == "first,second", "one byte less, and the least severe gives up its examples");
        Check(WithExamples(1).Length == 0, "with no room at all the rows are still there");
    }
}
