using System;
using System.Globalization;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld.Planet;
using Verse;

// preview_launch and commit_launch where no pod is needed: which loads are refused, how ids become
// counts, the range, and how an arrival is chosen and recognised. Loading and flying need a map, so
// they can only be checked live (docs/verification.md, Transport pods).
internal static partial class Program
{
    private const string LaunchType = "RiMCP.Command.LaunchService";
    private const string LoadingType = "RiMCP.Command.LaunchLoading";
    private const string FlightType = "RiMCP.Command.LaunchFlight";
    private const string SupplyType = "RiMCP.Command.LaunchSupply";
    private const int LaunchFar = 30;
    private const int LaunchFarther = 60;
    private const int MealCount = 12;
    private const int TooManyLoaded = 101;

    private static void RegisterLaunchChecks()
    {
        Test("PO1_load_lines", CheckLoadLines);
        Test("PO2_load_counts", CheckLoadCounts);
        Test("PO3_launch_range", CheckLaunchRange);
        Test("PO4_arrival_choice", CheckArrivalChoice);
        Test("PO5_arrival_type", CheckArrivalType);
        Test("PO6_unloaded_pods", CheckUnloadedPods);
        Test("PO7_shuttle_buttons", CheckShuttleButtons);
        Test("PO8_second_load", CheckSecondLoad);
    }

    private static string[] Ids(params string[] ids)
    {
        return ids;
    }

    private static Array LaunchSupplies(params object[] idsAndCounts)
    {
        Type type = mod.GetType(SupplyType, true);
        Array lines = Array.CreateInstance(type, idsAndCounts.Length / 2);
        for (int i = 0; i < lines.Length; i++)
        {
            object line = Activator.CreateInstance(type, true);
            type.GetProperty("Id").SetValue(line, idsAndCounts[i * 2]);
            type.GetProperty("Count").SetValue(line, idsAndCounts[i * 2 + 1]);
            lines.SetValue(line, i);
        }
        return lines;
    }

    private static void CheckLoadLines()
    {
        Func<string[], Array, string> invalid = (pawns, goods) => (string)Invoke(LaunchType, "Invalid", pawns, goods);
        string[] nobody = Array.Empty<string>();
        Check(invalid(Ids("a", "b"), LaunchSupplies("meal", MealCount)) == null, "distinct pawns and a counted supply pass");
        Check(invalid(Ids("a", "a"), LaunchSupplies()) != null && invalid(Ids(" "), LaunchSupplies()) != null, "a pawn named twice or blank is refused");
        Check(invalid(nobody, LaunchSupplies("meal", 0)) != null && invalid(nobody, LaunchSupplies("meal", null)) != null, "a supply needs a count of 1 or more");
        Check(invalid(nobody, LaunchSupplies("meal", 1, "meal", 1)) != null, "a supply named twice is refused");
        Check(invalid(Enumerable.Range(0, TooManyLoaded).Select(i => "p" + i).ToArray(), LaunchSupplies()) != null, "too many pawns are refused");
    }

    // Three groups: one colonist, two animals that share a group, and a stack of meals.
    private static IDictionary WantedLoad(string[] pawns, Array goods)
    {
        var ids = new Dictionary<string, string[]> { { "colonist", Ids("a") }, { "animals", Ids("b", "c") }, { "meals", Ids("m1", "m2") } };
        Func<string, IEnumerable<string>> idsOf = group => ids[group];
        Func<string, bool> isPawn = group => group != "meals";
        MethodInfo wanted = mod.GetType(LoadingType, true).GetMethod("Wanted", Static).MakeGenericMethod(typeof(string));
        return (IDictionary)wanted.Invoke(null, new object[] { ids.Keys, idsOf, isPawn, pawns, goods });
    }

    private static void CheckLoadCounts()
    {
        IDictionary load = WantedLoad(Ids("b", "c"), LaunchSupplies("m2", MealCount));
        Check(load.Count == 2 && (int)load["animals"] == 2 && (int)load["meals"] == MealCount, "animals that share a group add up, and any id of a stack names it");
        Check(!load.Contains("colonist"), "whoever is not named stays");
        ExpectCommandError(Conflict, () => WantedLoad(Ids("m1"), LaunchSupplies()));
        ExpectCommandError(Conflict, () => WantedLoad(Array.Empty<string>(), LaunchSupplies("a", 1)));
        ExpectCommandError(Conflict, () => WantedLoad(Ids("stranger"), LaunchSupplies()));
    }

    private static void CheckSecondLoad()
    {
        Func<bool, string, string> refusal = (loading, button) => (string)Invoke(LoadingType, "LoadRefusal", loading, button);
        Check(refusal(true, null).Contains("action cancel"), "pods already loading take no second load, though the game shows its button");
        Check(refusal(true, "no fuel").Contains("action cancel"), "being loaded is said before the button's own reason");
        Check(refusal(false, null) == null && refusal(false, "no fuel") == "no fuel", "otherwise the button decides");
    }

    private static void CheckLaunchRange()
    {
        Func<int, int, int, string> refusal = (distance, now, ever) => (string)Invoke(FlightType, "RangeRefusal", distance, now, ever);
        Check(refusal(LaunchFar, LaunchFar, LaunchFarther) == null, "the edge of the range is in range");
        Check(refusal(LaunchFar + 1, LaunchFar, LaunchFarther).Contains("NotEnoughFuel"), "past this fuel is short of fuel");
        Check(refusal(LaunchFarther, LaunchFar, LaunchFarther).Contains("NotEnoughFuel"), "a full tank would still reach its edge");
        Check(refusal(LaunchFarther + 1, LaunchFar, LaunchFarther).Contains("MaximumRange"), "past any fuel is out of range");
        Check(refusal(int.MaxValue, int.MaxValue, int.MaxValue).Contains("MaximumRange"), "a place with no way to it is out of range, whatever the range");
        Check(Invoke(FlightType, "Finite", double.PositiveInfinity) == null && Invoke(FlightType, "Finite", (double)int.MaxValue) == null, "no limit is left out");
        Check((double)Invoke(FlightType, "Finite", (double)LaunchFar) == LaunchFar, "a limit is given");
        Func<float, int, object> range = (fuel, game) => Invoke(FlightType, "Range", fuel, game);
        Check(Equals(range(0f, int.MaxValue), 0), "an empty pod goes nowhere, though the game gives it no limit");
        Check(range(float.PositiveInfinity, int.MaxValue) == null, "one that burns no fuel has no limit");
        Check(Convert.ToInt32(range(1f, LaunchFar), CultureInfo.InvariantCulture) == LaunchFar, "with fuel the range is the game's");
    }

    private static void CheckArrivalChoice()
    {
        Func<string[], string, int> choose = (labels, arrival) => (int)Invoke(FlightType, "Choose", labels, arrival);
        string[] one = { "Form caravan here" };
        string[] two = { "Attack at the edge", "Give gift" };
        Check(choose(one, null) == 0 && choose(two, "Give gift") == 1, "a label picks its option, and the only option needs none");
        ExpectCommandError(Conflict, () => choose(two, null));
        ExpectCommandError(Conflict, () => choose(one, "Give gift"));
        ExpectCommandError(Conflict, () => choose(Array.Empty<string>(), null));
    }

    // Built as the game builds its options: a lambda in a method generic in the arrival.
    private static Action ArrivalOption<T>(Func<T> arrival) where T : TransportersArrivalAction
    {
        return () => arrival();
    }

    private static void CheckArrivalType()
    {
        Func<Delegate, Type> typeOf = action => (Type)Invoke(FlightType, "ArrivalType", action);
        Check(typeOf(ArrivalOption<TransportersArrivalAction_GiveGift>(() => null)) == typeof(TransportersArrivalAction_GiveGift), "the arrival is read from the option");
        Action plain = () => { };
        Check(typeOf(plain) == null && typeOf(null) == null, "an option without one has none");
    }

    private static void CheckUnloadedPods()
    {
        string[] left = { "Meal x4" };
        Check(Invoke(FlightType, "Unloaded", Array.Empty<string>(), false) == null, "loaded pods fly");
        Check(Invoke(FlightType, "Unloaded", left, true) == null, "leaving things behind is allowed when asked for");
        string refusal = (string)Invoke(FlightType, "Unloaded", left, false);
        Check(refusal.Contains("Meal x4") && refusal.Contains("leaveBehind true"), "otherwise the refusal names what is left: " + refusal);
        Check((string)Invoke(LaunchType, "State", false, 0) == "empty" && (string)Invoke(LaunchType, "State", true, 1) == "loading" && (string)Invoke(LaunchType, "State", true, 0) == "loaded", "the three states");
    }

    // The names are the compiler's for the lambdas in the game's ShipJob_Wait.
    private static void CheckShuttleButtons()
    {
        Func<string, string, string> reason = (type, method) => (string)Invoke("RiMCP.Command.GameActions", "ShuttleReason", type, method);
        Check(reason("ShipJob_Wait", "<LaunchAction>b__13_0") != null, "a royal shuttle's launch picks a world target");
        Check(reason("ShipJob_Wait", "<GetJobGizmos>b__12_1") == null, "sending or dismissing a shuttle does not");
        Check(reason("CompShuttle", "<LaunchAction>b__13_0") == null && reason("ShipJob_Wait", null) == null, "other buttons are not judged here");
    }
}
