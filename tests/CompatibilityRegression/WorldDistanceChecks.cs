using System.Collections.Generic;

// list_world's distance from home. Measuring it, and a faction's goodwill, need a world, so those can only
// be checked live (docs/verification.md, World).
internal static partial class Program
{
    private const float NearHome = 4.26f;
    private const float FarHome = 17.5f;
    private const double NearHomeRounded = 4.3;

    private static void RegisterWorldDistanceChecks()
    {
        Test("WD1_nearest_home", () => Check(NearestHome(FarHome, NearHome) == NearHomeRounded, "the nearest of several homes, to a tenth of a tile"));
        Test("WD2_own_home", () => Check(NearestHome(FarHome, 0f) == 0.0, "a home is no distance from itself"));
        Test("WD3_without_home", () => Check(NearestHome() == null, "no distance without a home, rather than zero"));
    }

    private static double? NearestHome(params float[] distances)
    {
        return (double?)ReadType("QuestWorldReadService").GetMethod("Nearest", Static).Invoke(null, new object[] { new List<float>(distances) });
    }
}
