using System;
using System.Collections.Generic;
using System.Linq;
using Verse;

// clear_notifications: which letters go, which stay and why, and what a call may ask for.
internal static partial class Program
{
    private const string NotificationService = "RiMCP.Command.NotificationCommandService";
    private const int KeepTicks = 2500;
    private const int LongAgo = 1000000;
    private const int RefusedStatus = 400;
    private const int NoGameStatus = 409;
    private static readonly string[] LessonsTwice = { "lessons", "lessons" };

    private static void RegisterNotificationChecks()
    {
        Test("N2_letters_kept", CheckLettersKept);
        Test("N3_clear_arguments", CheckClearArguments);
        Test("N4_status_letters", CheckStatusLetters);
    }

    private static string KeptBecause(bool canDismiss, bool answerable, int age, int keep)
    {
        return (string)Invoke(NotificationService, "KeptBecause", canDismiss, answerable, age, keep);
    }

    private static void CheckLettersKept()
    {
        Check(KeptBecause(true, false, LongAgo, 0) == null, "an old letter that asks nothing goes");
        Check(KeptBecause(true, false, 0, 0) == null, "with no hours to keep, one that just came goes too");
        Check(KeptBecause(true, true, LongAgo, 0) == "waitsForAnswer", "one with a choice to make stays, however old");
        Check(KeptBecause(false, false, LongAgo, 0) == "waitsForAnswer", "one the game won't dismiss stays: it is answered in its own window");
        Check(KeptBecause(true, false, KeepTicks - 1, KeepTicks) == "recent", "one inside the hours to keep stays");
        Check(KeptBecause(true, false, KeepTicks, KeepTicks) == null, "one exactly that old goes");
    }

    private static int ClearStatus(string body)
    {
        object reply = Invoke("RiMCP.Bridge.BridgeRouter", "Handle", Request("/v1/notifications/clear", "POST", body));
        return (int)reply.GetType().GetField("StatusCode").GetValue(reply);
    }

    private static void CheckClearArguments()
    {
        Func<string[], string> kinds = what => string.Join(",", (string[])Invoke(NotificationService, "Kinds", new object[] { what }));
        Check(kinds(null) == "letters,lessons" && kinds(Array.Empty<string>()) == "letters,lessons", "both kinds unless told otherwise");
        Check(kinds(LessonsTwice) == "lessons", "one kind named twice is one kind");
        Check(ClearStatus("{\"what\":[\"alerts\"]}") == RefusedStatus, "a kind it doesn't clear is refused");
        Check(ClearStatus("{\"keepHours\":-1}") == RefusedStatus, "hours below zero are refused");
        Check(ClearStatus("{}") == NoGameStatus, "it needs a loaded game");
    }

    // get_colony_status lists the letters the player sees, in plain words.
    private static void CheckStatusLetters()
    {
        WithSightGame(sight =>
        {
            sight.Game.letterStack = Blank<LetterStack>();
            SetSightField(sight.Game.letterStack, "letters", new List<Letter>
            {
                new StatusLetter(true) { Label = "<color=red>Raid</color>", Text = "(*Threat)Pirates(/Threat) come." },
                new StatusLetter(false) { Label = "Hidden", Text = "Nobody sees this." }
            });
            string rows = Json.Serialize(Invoke("RiMCP.Read.GameReadService", "RecentEvents", LongAgo));
            Check(rows == "[{\"kind\":\"letter\",\"label\":\"Raid\",\"text\":\"Pirates come.\"}]", "status letters: " + rows);
        });
    }

    private sealed class StatusLetter : ChoiceLetter
    {
        private readonly bool shown;

        public StatusLetter(bool shown)
        {
            this.shown = shown;
        }

        public override bool CanShowInLetterStack => shown;

        public override IEnumerable<DiaOption> Choices => Enumerable.Empty<DiaOption>();
    }
}
