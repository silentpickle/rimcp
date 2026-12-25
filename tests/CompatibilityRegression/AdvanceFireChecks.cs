using System;
using System.Collections;
using System.Linq;
using Verse;

// advance_time's fire stops: once for each blaze that comes near, reaches the home area, or gets inside.
internal static partial class Program
{
    private const string HomeFireKind = "homeFire";
    private const int FireStart = 100;
    private const int FireFrame = FireStart + 10;
    private const int FireReach = 4;
    private const int KitchenX = 50;
    private const int BarnX = 90;
    private const int KitchenFire = 1;
    private const int SpreadFire = 2;
    private const int BarnFire = 3;
    private const int OtherMap = 7;
    private static readonly string[] NearStop = { "fireNear" };
    private static readonly string[] HomeStop = { HomeFireKind };
    private static readonly string[] InsideStop = { "fireInside" };
    private static readonly string[] EveryStop = { "fireInside", HomeFireKind, "fireNear" };
    private static readonly object[] NoFires = Array.Empty<object>();

    private static void RegisterAdvanceFireChecks()
    {
        Test("FI1_first_blaze", CheckFirstBlazeStops);
        Test("FI2_spread_quiet", CheckSpreadStaysQuiet);
        Test("FI3_second_blaze", CheckSecondBlazeStops);
        Test("FI4_outside_home", CheckFireOutsideHome);
        Test("FI5_moving_fire", CheckMovingFire);
        Test("FI6_closing_in", CheckClosingIn);
    }

    private static object FireAt(int id, int x, bool home = true, int map = 0)
    {
        return New("FireSight", "Id", id, "Map", map, "Cell", new IntVec3(x, 0, 0), "Home", home);
    }

    private static object Fires(object game, int tick, params object[] fires)
    {
        object observation = Observation(game, tick, TimeSpeed.Superfast);
        foreach (object fire in fires)
        {
            Field<IList>(observation, "Fires").Add(fire);
        }
        return observation;
    }

    // How many homeFire events a default run records between two frames.
    private static int NewBlazes(object[] before, object[] now)
    {
        object game = new object();
        object run = AdvanceRun(game, Fires(game, FireStart, before));
        Step(run, Fires(game, FireFrame, now));
        int count = Events(run).Count(kind => kind == HomeFireKind);
        Check((Field<string>(run, "Status") == "stopped") == (count > 0), "a run stops exactly when a new blaze is recorded");
        return count;
    }

    private static void CheckFirstBlazeStops()
    {
        object game = new object();
        object run = AdvanceRun(game, Fires(game, FireStart));
        Step(run, Fires(game, FireFrame, FireAt(KitchenFire, KitchenX), FireAt(SpreadFire, KitchenX + 1)));
        Check(Field<string>(run, "EndReason") == HomeFireKind && Events(run).Length == 1, "one blaze of two cells is one stop, on by default");
        Check(Field<string>(Field<object>(run, "StoppedBy"), "Detail") == "fire in the home area at " + KitchenX + ",0 on map 0 (2 burning cells)", "the stop names the cell");
    }

    private static void CheckSpreadStaysQuiet()
    {
        object[] kitchen = { FireAt(KitchenFire, KitchenX) };
        Check(NewBlazes(kitchen, kitchen) == 0, "a fire already burning does not stop the run");
        Check(NewBlazes(kitchen, new[] { FireAt(SpreadFire, KitchenX + FireReach) }) == 0, "a fire within reach of the earlier one is the same blaze");
        Check(NewBlazes(kitchen, new[] { FireAt(SpreadFire, KitchenX + FireReach + 1) }) == 1, "one just past reach, with nothing between, is new");
        Check(NewBlazes(kitchen, NoFires) == 0, "a fire going out is not a stop");
    }

    private static void CheckSecondBlazeStops()
    {
        object[] kitchen = { FireAt(KitchenFire, KitchenX) };
        Check(NewBlazes(kitchen, new[] { kitchen[0], FireAt(BarnFire, BarnX) }) == 1, "a second blaze far from the first stops the run");
        Check(NewBlazes(NoFires, new[] { kitchen[0], FireAt(BarnFire, BarnX) }) == 2, "two blazes at once are two events");
        Check(NewBlazes(kitchen, new[] { kitchen[0], FireAt(BarnFire, KitchenX, true, OtherMap) }) == 1, "the same cell on another map is another blaze");
    }

    private static void CheckFireOutsideHome()
    {
        object wild = FireAt(KitchenFire, KitchenX, home: false);
        Check(NewBlazes(NoFires, new[] { wild }) == 0, "a fire outside the home area is not a stop");
        Check(NewBlazes(new[] { wild }, new[] { wild, FireAt(SpreadFire, KitchenX + 1) }) == 1, "a wildfire that reaches the home area is");
        object[] reached = { wild, FireAt(SpreadFire, KitchenX + 1) };
        object[] wider = reached.Concat(new[] { FireAt(BarnFire, KitchenX - 1) }).ToArray();
        Check(NewBlazes(reached, wider) == 0, "the same wildfire crossing at another cell is not a second stop");
    }

    private static void CheckMovingFire()
    {
        Check(NewBlazes(new[] { FireAt(KitchenFire, KitchenX) }, new[] { FireAt(KitchenFire, BarnX) }) == 0,
            "a fire on a running pawn is the same fire wherever it goes");
    }

    private static string[] StopsFor(object[] before, object[] now)
    {
        object game = new object();
        object run = AdvanceRun(game, Fires(game, FireStart, before));
        Step(run, Fires(game, FireFrame, now));
        return Events(run);
    }

    // One wildfire stops a run as it comes near, reaches home and gets in, and at no step in between.
    private static void CheckClosingIn()
    {
        object near = FireAt(KitchenFire, KitchenX, home: false);
        SetFields(near, "Near", true);
        object home = FireAt(SpreadFire, KitchenX + 1);
        SetFields(home, "Near", true);
        object inside = FireAt(BarnFire, KitchenX + 2);
        SetFields(inside, "Near", true, "Inside", true);
        Check(StopsFor(NoFires, new[] { near }).SequenceEqual(NearStop), "a wildfire coming near is a stop");
        Check(StopsFor(new[] { near }, new[] { near }).Length == 0, "and only once");
        Check(StopsFor(new[] { near }, new[] { near, home }).SequenceEqual(HomeStop), "reaching the home area is the next");
        Check(StopsFor(new[] { near, home }, new[] { near, home, inside }).SequenceEqual(InsideStop), "getting inside is the last");
        Check(StopsFor(NoFires, new[] { inside }).SequenceEqual(EveryStop), "a fire that starts inside names the worst first");
    }
}
