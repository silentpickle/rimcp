using System;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld.Planet;

// What set_caravan_route and preview_caravan_route do with each arrival action before the game is
// asked. Whether the game then takes the route needs a world, so it can only be checked live
// (docs/verification.md, Caravans).
internal static partial class Program
{
    private const string UnsupportedArrival = "This destination does not support that action.";
    private const string PeacefulTarget = "Attack requires an already-hostile settlement.";

    private static void RegisterCaravanArrivalChecks()
    {
        Test("CV1_unsupported_target", CheckUnsupportedArrivals);
        Test("CV2_unknown_action", CheckUnknownArrival);
    }

    private static T Loose<T>()
    {
        // Without the constructor, which asks the running game for an id.
        return (T)FormatterServices.GetUninitializedObject(typeof(T));
    }

    // The reason an arrival is refused before the game is asked; no arrival comes with it.
    private static string ArrivalRefusal(WorldObject target, string action)
    {
        var arguments = new object[] { null, target, action, null };
        object arrival = ReadType("CaravanService").GetMethod("Arrival", Static).Invoke(null, arguments);
        Check(arrival == null, action + " must give no arrival for " + target.GetType().Name);
        return (string)arguments[arguments.Length - 1];
    }

    private static void CheckUnsupportedArrivals()
    {
        Site site = Loose<Site>();
        Settlement settlement = Loose<Settlement>();
        Check(ArrivalRefusal(site, "visit") == UnsupportedArrival, "only a settlement is visited");
        Check(ArrivalRefusal(settlement, "visitSite") == UnsupportedArrival, "only a site takes visitSite");
        Check(ArrivalRefusal(site, "attack") == PeacefulTarget, "only a settlement is attacked");
    }

    private static void CheckUnknownArrival()
    {
        foreach (string action in new[] { null, "", "Enter", "settle" })
        {
            Exception refusal = null;
            try { ArrivalRefusal(Loose<Site>(), action); }
            catch (TargetInvocationException e) { refusal = Unwrap(e); }
            Check(refusal?.GetType().Name == "BridgeException", "'" + action + "' must be refused");
            Check(refusal.Message == "Field 'action' must be enter, visit, visitSite, or attack.", "the refusal lists the actions: " + refusal.Message);
        }
    }
}
