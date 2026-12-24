using System.Collections.Generic;

// When an attack on a settlement needs declareWar, and what the refusal says. What the goodwill is and
// becomes comes from the game, so it can only be checked live (docs/verification.md, Attacks and war).
internal static partial class Program
{
    private const string WarType = "RiMCP.Command.WarDeclaration";
    private const int NeutralGoodwill = 20;
    private const int WarGoodwill = -75;
    private const int LowestGoodwill = -100;
    private const int HighestGoodwill = 100;

    private static void RegisterWarDeclarationChecks()
    {
        Test("WA1_undeclared_war", CheckUndeclaredWar);
        Test("WA2_goodwill_limits", CheckGoodwillLimits);
    }

    private static Dictionary<string, object> RegressionWar(bool startsWar)
    {
        return new Dictionary<string, object>
        {
            { "faction", "Rivertown" },
            { "startsWar", startsWar },
            { "goodwillNow", NeutralGoodwill },
            { "goodwillAfter", startsWar ? WarGoodwill : NeutralGoodwill },
            { "warning", "They are not your enemy." },
        };
    }

    private static string WarRefusal(Dictionary<string, object> war, bool declared)
    {
        return (string)Invoke(WarType, "Refusal", war, declared);
    }

    private static void CheckUndeclaredWar()
    {
        Check(WarRefusal(null, false) == null, "a hostile settlement needs no declaration");
        Check(WarRefusal(RegressionWar(true), true) == null, "a declared war goes ahead");
        string refusal = WarRefusal(RegressionWar(true), false);
        Check(refusal.Contains("war with Rivertown") && refusal.Contains("20") && refusal.Contains("-75") && refusal.Contains("declareWar true"), "the refusal gives the cost and the way on: " + refusal);
        string locked = WarRefusal(RegressionWar(false), false);
        Check(locked.Contains("cannot change") && !locked.Contains("war with"), "a locked goodwill starts no war: " + locked);
    }

    private static void CheckGoodwillLimits()
    {
        Check((int)Invoke(WarType, "GoodwillAfter", NeutralGoodwill, WarGoodwill - NeutralGoodwill) == WarGoodwill, "the change is added");
        Check((int)Invoke(WarType, "GoodwillAfter", WarGoodwill, WarGoodwill) == LowestGoodwill, "goodwill stops at its lowest");
        Check((int)Invoke(WarType, "GoodwillAfter", NeutralGoodwill, HighestGoodwill) == HighestGoodwill, "goodwill stops at its highest");
    }
}
