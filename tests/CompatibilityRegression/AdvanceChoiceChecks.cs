using System;
using System.Collections;
using System.Linq;
using Verse;

// advance_time's choiceLetter stop: a letter with options waits for the player, so it stops the
// run by default and reports the letter id answer_letter takes.
internal static partial class Program
{
    private const int ChoiceStart = 100;
    private const int ChoiceFrame = ChoiceStart + 10;
    private const int JoinerLetterId = 12;
    private const int PlainLetterId = 13;
    private const int RansomLetterId = 14;
    private const string ChoiceKind = "choiceLetter";

    private static void RegisterAdvanceChoiceChecks()
    {
        Test("C1_choice_stops", CheckChoiceLetterStops);
        Test("C1_plain_letter", CheckPlainLetterRuns);
        Test("C2_threat_choice", CheckThreatChoiceLetter);
        Test("C3_default_on", CheckChoiceLetterDefault);
        Test("C4_letter_alias", CheckChoiceLetterAlias);
        Test("C5_letters_counted", CheckChoiceLetterCounted);
    }

    private static object ChoiceLetter(int id, string label, bool threat = false)
    {
        return New("LetterState", "Id", id, "Label", label, "Threat", threat, "Choice", true);
    }

    private static object ChoiceRun(string[] stopOn, params object[] letters)
    {
        object game = new object();
        object run = AdvanceRun(game, Observation(game, ChoiceStart, TimeSpeed.Superfast), stopOn);
        Step(run, Observation(game, ChoiceFrame, TimeSpeed.Superfast, letters: letters));
        return run;
    }

    private static void CheckChoiceLetterStops()
    {
        object run = ChoiceRun(null, ChoiceLetter(JoinerLetterId, "Wanderer joins"));
        object stop = Field<object>(run, "StoppedBy");
        Check(Field<string>(run, "Status") == "stopped" && Field<string>(run, "EndReason") == ChoiceKind,
            "a new choice letter must stop a default run as choiceLetter");
        Check(Field<int?>(stop, "LetterId") == JoinerLetterId && Field<string>(stop, "Detail") == "Wanderer joins",
            "the stop must carry the letter's label and id for answer_letter");
        Check(Events(run).SequenceEqual(new[] { ChoiceKind, "letter" }), "a choice letter is also a letter: " + string.Join(", ", Events(run)));
    }

    private static void CheckPlainLetterRuns()
    {
        object run = ChoiceRun(null, Letter(PlainLetterId, "Trader arrives", false));
        Check(Field<string>(run, "Status") == "running" && Events(run).SequenceEqual(new[] { "letter" }),
            "a letter without choices must not stop a default run");
        object letterEvent = Field<IList>(run, "Events")[0];
        Check(Field<int?>(letterEvent, "LetterId") == PlainLetterId, "every letter event carries its letter id");
    }

    private static void CheckThreatChoiceLetter()
    {
        object run = ChoiceRun(null, ChoiceLetter(RansomLetterId, "Ransom demand", threat: true));
        Check(Field<string>(run, "EndReason") == "threatLetter", "a threat that is also a choice stops as threatLetter first");
        Check(Events(run).SequenceEqual(new[] { "threatLetter", ChoiceKind }), "both letter kinds are recorded: " + string.Join(", ", Events(run)));
    }

    private static void CheckChoiceLetterDefault()
    {
        Type type = mod.GetType("RiMCP.Command.AdvanceRun", true);
        string[] defaults = (string[])type.GetField("DefaultStopOn").GetValue(null);
        string[] conditions = (string[])type.GetField("Conditions").GetValue(null);
        Check(defaults.Contains(ChoiceKind) && conditions.Contains(ChoiceKind), "choiceLetter must be a condition, on by default");
        Check(!defaults.Contains("letter"), "the generic letter stop stays off by default");
        object off = ChoiceRun(new string[0], ChoiceLetter(JoinerLetterId, "Wanderer joins"));
        Check(Field<string>(off, "Status") == "running", "an empty stopOn turns the choice stop off");
    }

    private static void CheckChoiceLetterAlias()
    {
        object run = ChoiceRun(new[] { "letter" }, ChoiceLetter(JoinerLetterId, "Refugee"));
        Check(Field<string>(run, "EndReason") == ChoiceKind, "stopOn letter also matches a choice letter, which fires first");
        object only = ChoiceRun(new[] { ChoiceKind }, Letter(PlainLetterId, "Trader arrives", false), ChoiceLetter(JoinerLetterId, "Refugee"));
        Check(Field<string>(only, "EndReason") == ChoiceKind && Field<int?>(Field<object>(only, "StoppedBy"), "LetterId") == JoinerLetterId,
            "stopOn choiceLetter alone skips the plain letter and stops on the choice one");
    }

    private static void CheckChoiceLetterCounted()
    {
        object run = ChoiceRun(new string[0], ChoiceLetter(JoinerLetterId, "Wanderer joins"), Letter(PlainLetterId, "Trader arrives", false));
        object summary = Field<object>(run, "Summary");
        var dto = (IDictionary)summary.GetType().GetMethod("ToDto").Invoke(summary, null);
        Check((int)dto["newLetters"] == 2, "a choice letter counts once among new letters: " + dto["newLetters"]);
    }
}
