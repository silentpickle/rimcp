using System;

// get_anomaly's two judgements: whether a platform is strong enough, and the days between escape attempts. The rest
// reads a loaded game with Anomaly, so docs/verification.md lists it as a live check.
internal static partial class Program
{
    private const string AnomalyRead = "RiMCP.Read.AnomalyReadService";
    private const float ContainmentNeeded = 60f;
    private const float JustUnderNeeded = 59.9f;
    private const float EscapeMeanDays = 12.34f;
    private const double EscapeDaysShown = 12.3;

    private static void RegisterAnomalyChecks()
    {
        Test("AN1_containment_edge", CheckContainmentEdge);
        Test("AN2_escape_days", CheckEscapeDays);
    }

    private static void CheckContainmentEdge()
    {
        bool Held(float strength) => (bool)Invoke(AnomalyRead, "Contained", strength, ContainmentNeeded);
        Check(Held(ContainmentNeeded), "exactly enough is contained");
        Check(!Held(JustUnderNeeded), "any less is not");
    }

    private static void CheckEscapeDays()
    {
        Func<float, object> days = mean => Invoke(AnomalyRead, "EscapeDays", mean);
        Check(Equals(days(EscapeMeanDays), EscapeDaysShown), "the mean is rounded");
        Check(days(-1f) == null && days(0f) == null, "an entity that can't escape has none");
    }
}
