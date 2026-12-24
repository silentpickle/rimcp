using System;
using System.Collections;
using Verse;

// What advance_time counts as harm to the colony's own people.
internal static partial class Program
{
    private const int HarmStart = 100;
    private const int HarmFrame = HarmStart + 10;
    private const string HarmedId = "Human4";

    private static void RegisterAdvanceColonistChecks()
    {
        Test("CO1_baby_fits", CheckBabyFits);
        Test("CO2_harm_defaults", CheckHarmDefaults);
        Test("CO3_kidnap_stops", CheckKidnapStops);
    }

    private static object Kidnaps(object game, int tick, params string[] carried)
    {
        object observation = Observation(game, tick, TimeSpeed.Superfast);
        foreach (string id in carried)
        {
            Field<IDictionary>(observation, "Kidnaps")[id] = New("KidnapSight", "Id", id, "Name", "Jesse", "Carrier", "Lows (Human9)");
        }
        return observation;
    }

    private static void CheckHarmDefaults()
    {
        Func<object, string> reason = after =>
        {
            object game = new object();
            object run = AdvanceRun(game, Observation(game, HarmStart, TimeSpeed.Superfast, colonists: new[] { Colonist(HarmedId) }));
            Step(run, Observation(game, HarmFrame, TimeSpeed.Superfast, colonists: new[] { after }));
            return Field<string>(run, "EndReason");
        };
        Check(reason(Colonist(HarmedId, bleeding: true)) == "injured", "a colonist who starts to bleed stops a default run");
        Check(reason(Colonist(HarmedId, downed: true)) == "downed", "so does one who goes down");
        Check(reason(Colonist(HarmedId)) == null, "an unhurt colonist does not");
    }

    private static void CheckKidnapStops()
    {
        object game = new object();
        object run = AdvanceRun(game, Kidnaps(game, HarmStart));
        Step(run, Kidnaps(game, HarmFrame, HarmedId));
        object stop = Field<object>(run, "StoppedBy");
        Check(Field<string>(run, "EndReason") == "kidnapping" && Field<string>(stop, "PawnId") == HarmedId, "a kidnapping stops a default run and names who is taken");
        Check(Field<string>(stop, "Detail") == "carried off by Lows (Human9)", "and who carries them");
        object going = AdvanceRun(game, Kidnaps(game, HarmStart, HarmedId));
        Step(going, Kidnaps(game, HarmFrame, HarmedId));
        Check(Field<string>(going, "Status") == "running", "one already under way does not stop it again");
    }

    private static void CheckBabyFits()
    {
        Func<MentalStateDef, string> label = def => (string)Invoke("RiMCP.Command.AdvanceRunner", "BreakLabel", def);
        Check(label(new MentalStateDef { defName = "Crying", label = "crying", stopsJobs = false }) == null, "a fit that leaves jobs alone is not a break");
        Check(label(new MentalStateDef { defName = "Berserk", label = "berserk" }) == "Berserk", "any other state is, by its label");
        Check(label(null) == null, "nor is no state at all");
    }
}
