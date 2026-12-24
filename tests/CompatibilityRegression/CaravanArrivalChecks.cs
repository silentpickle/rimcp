using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld.Planet;

// What set_caravan_route and preview_caravan_route do with each arrival action before the game is
// asked. Whether the game then takes the route needs a world, so it can only be checked live
// (docs/verification.md, Caravans).
internal static partial class Program
{
    private const string UnsupportedArrival = "This destination does not support that action.";
    private const string NoAttackTarget = "Only another faction's settlement can be attacked.";

    private static void RegisterCaravanArrivalChecks()
    {
        Test("CV1_unsupported_target", CheckUnsupportedArrivals);
        Test("CV2_unknown_action", CheckUnknownArrival);
        Test("CV3_peace_talks", CheckPeaceTalksArrival);
        Test("CV4_destination_kinds", CheckDestinationKinds);
        Test("CV5_gift_arrival", CheckGiftArrival);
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
        Check(ArrivalRefusal(site, "attack") == NoAttackTarget, "only a settlement is attacked");
    }

    private static void CheckUnknownArrival()
    {
        foreach (string action in new[] { null, "", "Enter", "settle" })
        {
            Exception refusal = null;
            try { ArrivalRefusal(Loose<Site>(), action); }
            catch (TargetInvocationException e) { refusal = Unwrap(e); }
            Check(refusal?.GetType().Name == "BridgeException", "'" + action + "' must be refused");
            Check(refusal.Message == "Field 'action' must be enter, visit, visitSite, attack, peaceTalks, giveGifts, travel, or settle.", "the refusal lists the actions: " + refusal.Message);
        }
    }

    // A peace talks site takes peaceTalks and nothing else, and nothing else takes peaceTalks.
    private static void CheckPeaceTalksArrival()
    {
        PeaceTalks talks = Loose<PeaceTalks>();
        var arrivals = (Dictionary<string, Func<WorldObject, CaravanArrivalAction>>)ReadType("CaravanService")
            .GetField("Arrivals", Static).GetValue(null);
        Check(arrivals["peaceTalks"](talks) is CaravanArrivalAction_VisitPeaceTalks, "the game's own arrival for peace talks");
        foreach (string action in new[] { "enter", "visit", "visitSite" })
            Check(ArrivalRefusal(talks, action) == UnsupportedArrival, "peace talks do not take " + action);
        Check(ArrivalRefusal(talks, "attack") == NoAttackTarget, "peace talks are not attacked");
        Check(ArrivalRefusal(Loose<Site>(), "peaceTalks") == UnsupportedArrival, "a site has no peace talks");
        Check(ArrivalRefusal(Loose<Settlement>(), "peaceTalks") == UnsupportedArrival, "a settlement has no peace talks");
    }

    // Only a hostile settlement takes giveGifts; anywhere else the refusal names the trade tool.
    private static void CheckGiftArrival()
    {
        foreach (WorldObject target in new WorldObject[] { Loose<Site>(), Loose<PeaceTalks>(), Loose<Settlement>() })
        {
            string refusal = ArrivalRefusal(target, "giveGifts");
            Check(refusal != null && refusal.Contains("hostile settlement") && refusal.Contains("commit_trade"), "giveGifts to " + target.GetType().Name + " is refused: " + refusal);
        }
    }

    private static void CheckDestinationKinds()
    {
        MethodInfo isDestination = ReadType("CaravanService").GetMethod("IsDestination", Static);
        Func<WorldObject, bool> accepted = target => (bool)isDestination.Invoke(null, new object[] { target });
        Check(accepted(Loose<Site>()) && accepted(Loose<Settlement>()) && accepted(Loose<PeaceTalks>()), "sites, settlements and peace talks are destinations");
        Check(!accepted(Loose<Caravan>()), "another caravan is not a destination");
    }
}
