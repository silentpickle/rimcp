using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;

// How get_events shortens its sections to fit maxBytes, and which letters it lists.
internal static partial class Program
{
    private const string EventBudgetType = "RiMCP.Read.EventBudget";
    private const string EventReadType = "RiMCP.Read.EventReadService";
    private const int AllCulprits = 10;
    private const int SomeCulprits = 3;
    private const int AlertsDropped = -1;
    private const int HistoryKept = 5;
    private const int TwoLetters = 2;
    private const int ManyRows = 100;
    private const int LetterSize = 10;
    private const int LateLetter = 9;
    private const int EarlyLetter = 4;
    private const int UnknownFilter = 400;

    private static void RegisterEventBudgetChecks()
    {
        Test("EB1_everything_fits", CheckEventsAllFit);
        Test("EB2_history_shortened", CheckEventsHistoryShortened);
        Test("EB3_letters_shortened", CheckEventsLettersShortened);
        Test("EB4_alerts_shortened", CheckEventsAlertsShortened);
        Test("EB5_letters_paged", CheckLettersPaged);
        Test("EB6_letter_filter", CheckLetterFilter);
        Test("EB7_culprits_cut", CheckCulpritsCut);
    }

    // The share picked when a reply's size is size(culprits, letters, history) and room is what fits.
    private static int[] EventShareOf(int letters, int history, int room, Func<int, int, int, int> size)
    {
        Type share = mod.GetType("RiMCP.Read.EventShare", true);
        ParameterExpression asked = Expression.Parameter(share);
        Func<int, int, int, bool> fits = (culprits, shown, entries) => size(culprits, shown, entries) <= room;
        Expression call = Expression.Invoke(Expression.Constant(fits), Expression.Field(asked, "Culprits"), Expression.Field(asked, "Letters"), Expression.Field(asked, "History"));
        Delegate test = Expression.Lambda(typeof(Func<,>).MakeGenericType(share, typeof(bool)), call, asked).Compile();
        object picked = Invoke(EventBudgetType, "Fit", letters, history, test);
        return new[] { Field<int>(picked, "Culprits"), Field<int>(picked, "Letters"), Field<int>(picked, "History") };
    }

    private static void ExpectShare(int[] share, int culprits, int letters, int history, string reason)
    {
        Check(share.SequenceEqual(new[] { culprits, letters, history }), reason + ": " + string.Join(", ", share));
    }

    private static int RowsOnly(int culprits, int letters, int history)
    {
        return letters * LetterSize + history;
    }

    private static void CheckEventsAllFit()
    {
        ExpectShare(EventShareOf(TwoLetters, ManyRows, int.MaxValue, RowsOnly), AllCulprits, TwoLetters, ManyRows, "a reply with room shows everything");
        ExpectShare(EventShareOf(0, 0, int.MaxValue, RowsOnly), AllCulprits, 0, 0, "nothing to show is nothing cut");
    }

    private static void CheckEventsHistoryShortened()
    {
        int room = RowsOnly(0, TwoLetters, ManyRows) - 1;
        ExpectShare(EventShareOf(TwoLetters, ManyRows, room, RowsOnly), AllCulprits, TwoLetters, ManyRows - 1, "history gives up just the rows that don't fit");
    }

    private static void CheckEventsLettersShortened()
    {
        int room = RowsOnly(0, TwoLetters, HistoryKept);
        ExpectShare(EventShareOf(ManyRows, ManyRows, room, RowsOnly), AllCulprits, TwoLetters, HistoryKept, "letters stop where a few history entries still fit");
        ExpectShare(EventShareOf(ManyRows, ManyRows, room - 1, RowsOnly), AllCulprits, 1, HistoryKept + LetterSize - 1, "history takes the room a letter could not use");
        ExpectShare(EventShareOf(1, ManyRows, LetterSize - 1, RowsOnly), AllCulprits, 0, LetterSize - 1, "a letter too long for the reply leaves history in it");
    }

    private static void CheckEventsAlertsShortened()
    {
        Func<int, int, int, int> crowded = (culprits, letters, history) => (culprits + 1) * ManyRows + RowsOnly(culprits, letters, history);
        int needed = LetterSize + HistoryKept;
        ExpectShare(EventShareOf(1, HistoryKept, (SomeCulprits + 1) * ManyRows + needed, crowded), SomeCulprits, 1, HistoryKept, "alerts name fewer culprits to make room");
        ExpectShare(EventShareOf(1, HistoryKept, ManyRows + needed, crowded), 0, 1, HistoryKept, "then none");
        ExpectShare(EventShareOf(1, HistoryKept, needed, crowded), AlertsDropped, 1, HistoryKept, "and only then are they left out");
    }

    private static void CheckLettersPaged()
    {
        MethodInfo after = mod.GetType(EventBudgetType, true).GetMethod("After", Static).MakeGenericMethod(typeof(int));
        Func<int?, string> page = last => string.Join(",", (List<int>)after.Invoke(null, new object[] { new[] { LateLetter, 1, EarlyLetter }, (Func<int, int>)(id => id), last }));
        Check(page(null) == "1,4,9", "letters are listed in the order of their ids");
        Check(page(EarlyLetter) == "9", "the next page starts after the last id, though that letter may be gone");
        Check(page(LateLetter).Length == 0, "nothing follows the last letter");
    }

    private static void CheckLetterFilter()
    {
        Func<string, string> filter = value => (string)Invoke(EventReadType, "LetterFilter", value);
        Check(filter(null) == "all" && filter(" waiting ") == "waiting" && filter("none") == "none", "letters takes all, waiting or none");
        ExpectBridgeError(UnknownFilter, () => filter("unread"));
        Func<bool, bool, bool> waits = (options, player) => (bool)Invoke(EventReadType, "Waits", options, player);
        Check(waits(true, false) && waits(false, true) && !waits(false, false), "a letter waits when it has options or only the player can answer it");
    }

    private static void CheckCulpritsCut()
    {
        var alert = new Dictionary<string, object> { { "label", "Need tend" }, { "culprits", new object[] { "a", "b", "c", "d" } }, { "culpritCount", EarlyLetter } };
        Func<int, Dictionary<string, object>> shorten = count => (Dictionary<string, object>)Invoke(EventReadType, "ShortenAlert", alert, count);
        Check(ReferenceEquals(shorten(EarlyLetter), alert), "an alert short enough is left alone");
        Dictionary<string, object> three = shorten(SomeCulprits);
        Check(((object[])three["culprits"]).Length == SomeCulprits && (bool)three["truncated"] && (int)three["culpritCount"] == EarlyLetter, "a cut alert says so and keeps its count");
        Check(!shorten(0).ContainsKey("culprits") && alert.ContainsKey("culprits"), "with no room the names go, from a copy");
    }
}
