using System;
using System.Reflection;

// The name a mood thought is given when the game cannot label it. One such thought on a captive used to
// fail list_threats, get_colony_status and get_pawn whole.
internal static partial class Program
{
    private const string ThoughtDefName = "RegressionThought";

    private static void RegisterThoughtLabelChecks()
    {
        Test("TL1_game_label", () => Check(ThoughtLabel(() => "Ate a meal") == "Ate a meal", "the game's label is kept"));
        Test("TL2_missing_label", CheckMissingThoughtLabel);
        Test("TL3_failing_label", CheckFailingThoughtLabel);
    }

    private static string ThoughtLabel(Func<string> label)
    {
        return (string)ReadType("PawnDetails").GetMethod("LabelOr", Static).Invoke(null, new object[] { label, ThoughtDefName });
    }

    private static void CheckMissingThoughtLabel()
    {
        Check(ThoughtLabel(() => null) == ThoughtDefName, "a thought without a label is named by its def");
        Check(ThoughtLabel(() => "") == ThoughtDefName, "a thought with an empty label is named by its def");
    }

    private static void CheckFailingThoughtLabel()
    {
        string leader = null;
        Check(ThoughtLabel(() => leader.Trim()) == ThoughtDefName, "a label built from a missing leader falls back to the def");
        Exception other = null;
        try { ThoughtLabel(() => throw new InvalidOperationException("other")); }
        catch (TargetInvocationException e) { other = Unwrap(e); }
        Check(other is InvalidOperationException, "any other failure still surfaces");
    }
}
