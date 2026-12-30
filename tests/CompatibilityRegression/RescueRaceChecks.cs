using System.Collections;
using System.Linq;
using System.Reflection;

// preview_rescue's bleed-out race. Pathing and blood loss need a spawned map, so these check the
// pure comparison (RescueRace.Describe) the preview reports from them.
internal static partial class Program
{
    private const int BleedTicks = 5000;
    private const int QuickWalkTicks = 1250;
    private const int OneTickSlower = BleedTicks + 1;
    private const int OneTickFaster = BleedTicks - 1;
    private const double BleedHours = 2.0;
    private const double QuickWalkHours = 0.5;
    private const int QuickMargin = BleedTicks - QuickWalkTicks;

    private static void RegisterRescueRaceChecks()
    {
        Test("RR1_rescue_wins", CheckRescueWins);
        Test("RR1_race_edges", CheckRaceEdges);
        Test("RR2_not_bleeding", CheckNotBleeding);
        Test("RR3_no_path", CheckNoRescuePath);
    }

    private static IDictionary RescueRace(int? bleed, int? walk)
    {
        MethodInfo describe = mod.GetType("RiMCP.Command.RescueRace", true).GetMethod("Describe");
        return (IDictionary)describe.Invoke(null, new object[] { bleed, walk });
    }

    private static string RaceText(IDictionary race)
    {
        string[] keys = { "bleeding", "ticksToBleedOut", "hoursToBleedOut", "rescueWalkTicks", "rescueWalkHours", "rescueBeatsBleedOut", "marginTicks" };
        // Dto.Obj leaves out null fields, as every reply does.
        Check(race.Keys.Cast<string>().All(keys.Contains), "the race has only its seven fields");
        return string.Join("|", keys.Select(key => race.Contains(key) && race[key] != null ? race[key].ToString() : "null"));
    }

    private static void CheckRescueWins()
    {
        string expected = string.Join("|", new object[] { true, BleedTicks, BleedHours, QuickWalkTicks, QuickWalkHours, true, QuickMargin });
        string actual = RaceText(RescueRace(BleedTicks, QuickWalkTicks));
        Check(actual == expected, "a quick rescue beats the bleed-out with its margin: " + actual);
    }

    private static void CheckRaceEdges()
    {
        Check(Equals(RescueRace(BleedTicks, OneTickFaster)["rescueBeatsBleedOut"], true), "one tick faster wins");
        Check(Equals(RescueRace(BleedTicks, BleedTicks)["rescueBeatsBleedOut"], false), "arriving at the tick of death loses");
        IDictionary slower = RescueRace(BleedTicks, OneTickSlower);
        Check(Equals(slower["rescueBeatsBleedOut"], false) && Equals(slower["marginTicks"], -1), "one tick slower loses by one");
    }

    private static void CheckNotBleeding()
    {
        string actual = RaceText(RescueRace(null, QuickWalkTicks));
        Check(actual == "False|null|null|" + QuickWalkTicks + "|" + QuickWalkHours + "|null|null", "no bleeding means no race: " + actual);
    }

    private static void CheckNoRescuePath()
    {
        string actual = RaceText(RescueRace(BleedTicks, null));
        Check(actual == "True|" + BleedTicks + "|" + BleedHours + "|null|null|null|null", "no path leaves the race undecided: " + actual);
    }
}
