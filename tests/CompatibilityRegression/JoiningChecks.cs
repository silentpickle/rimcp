using System;
using System.Linq;

// What would make an outsider join (joins), and a prisoner's numbers beside it.
internal static partial class Program
{
    private const float HardlyAny = 0.02f;
    private const double LeastShown = 0.1;
    private const float HalfWay = 3.25f;
    private const double HalfWayShown = 3.3;
    private const float NeverRolled = -1f;

    private static void RegisterJoiningChecks()
    {
        Test("JN12_tab_resistance", CheckTabResistance);
        Test("JN12_tab_will", CheckTabWill);
        Test("JN13_field_names", CheckCaptiveFields);
    }

    // The Prisoner tab never lets a resistance that is left read as nothing, and gives none to someone who can't be recruited.
    private static void CheckTabResistance()
    {
        Func<float, bool, object> resistance = (left, shown) => Invoke("RiMCP.Read.PawnDetails", "Resistance", left, shown);
        Check(Equals(resistance(HardlyAny, true), LeastShown), "a trace of it shows as the least there is: " + resistance(HardlyAny, true));
        Check(Equals(resistance(0f, true), 0d), "none is none");
        Check(Equals(resistance(HalfWay, true), HalfWayShown), "one decimal, rounded as the tab does: " + resistance(HalfWay, true));
        Check(resistance(HalfWay, false) == null, "loyal or wild: no number");
    }

    private static void CheckTabWill()
    {
        Func<float, bool, object> will = (left, shown) => Invoke("RiMCP.Read.PawnDetails", "Will", left, shown);
        Check(Equals(will(HalfWay, true), HalfWayShown), "one decimal: " + will(HalfWay, true));
        Check(Equals(will(0f, true), 0d), "a broken will is 0");
        Check(will(NeverRolled, true) == null, "someone who never had one");
        Check(will(HalfWay, false) == null, "wild, or without Ideology: no number");
    }

    private static void CheckCaptiveFields()
    {
        var supported = (string[])mod.GetType("RiMCP.Shared.ReadShape", true).GetField("PawnFields", Static).GetValue(null);
        Check(supported.Contains("prisoner") && supported.Contains("slave"), "a captive's parts of the row can be asked for");
    }
}
