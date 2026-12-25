using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Verse;

// Hostile sites (a sleeping mechanoid cluster, turrets, a hive): how things are joined into one
// site, what state and danger a site has, and its entry; and fires joined into blazes the same way,
// worst first. Finding them needs a live map.
internal static partial class Program
{
    private const int JoinReach = 12;
    private const int FarCell = 75;
    private const int DayTicks = 60000;
    private const float SiteShortRange = 25f;
    private const float SiteLongRange = 32f;
    private const int LaterTicks = 90000;
    private const int KindTurrets = 10;
    private const int KindCells = 8;

    private static void RegisterHostileSiteChecks()
    {
        Test("HS1_cells_joined", CheckCellsJoined);
        Test("HS1_closest_place", CheckClosestPlace);
        Test("HS2_site_state", CheckSiteState);
        Test("HS3_site_level", CheckSiteLevel);
        Test("HS4_cluster_entry", CheckClusterEntry);
        Test("HS7_kind_entry", CheckKindEntry);
        Test("HS5_blaze_groups", CheckBlazeGroups);
        Test("HS6_blaze_order", CheckBlazeOrder);
    }

    private static IntVec3[][] GroupCells(int reach, params IntVec3[] cells)
    {
        var groups = (IEnumerable)Invoke("RiMCP.Read.CellGroups", "Group", cells, reach);
        return groups.Cast<IEnumerable<IntVec3>>().Select(group => group.ToArray()).ToArray();
    }

    private static void CheckCellsJoined()
    {
        var first = new IntVec3(0, 0, 0);
        var onReach = new IntVec3(JoinReach, 0, 0);
        var pastReach = new IntVec3(JoinReach + 1, 0, 0);
        Check(GroupCells(JoinReach, first, onReach).Length == 1, "cells exactly the reach apart are one group");
        Check(GroupCells(JoinReach, first, pastReach).Length == 2, "cells one further are two");
        Check(GroupCells(JoinReach, first, onReach, new IntVec3(JoinReach, 0, JoinReach)).Length == 1, "a chain of cells is one group");
        Check(GroupCells(JoinReach, first, first).Single().Length == 1, "a cell given twice is counted once");
        Check(GroupCells(JoinReach).Length == 0, "no cells, no groups");
    }

    private static object HostileThing(string def, string state, bool attacks, int x, int? ticksLeft = null, float? range = null)
    {
        object value = Enum.Parse(ReadType("HostileState"), state);
        return NewRead("HostileThing", "Id", def + x, "Def", def, "Label", def, "Cell", new IntVec3(x, 0, 0), "State", value, "Attacks", attacks, "TicksLeft", ticksLeft, "Range", range);
    }

    private static IList HostileThings(params object[] things)
    {
        IList list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(ReadType("HostileThing")));
        foreach (object thing in things)
        {
            list.Add(thing);
        }
        return list;
    }

    private static string SiteState(params object[] things)
    {
        return Decide("HostileSites", "StateOf", HostileThings(things));
    }

    private static void CheckClosestPlace()
    {
        const int far = 30;
        const int near = 12;
        int[] second = { 1, 4 };
        IntVec3[] corner = { new IntVec3(0, 0, 0), new IntVec3(10, 0, 0), new IntVec3(0, 0, 10) };
        Func<IntVec3[], int[]> closest = places =>
        {
            object[] call = { places, corner, 0 };
            int index = (int)mod.GetType("RiMCP.Read.CellGroups", true).GetMethod("Closest", Static).Invoke(null, call);
            return new[] { index, (int)call[2] };
        };
        Check(closest(new[] { new IntVec3(far, 0, 0), new IntVec3(near, 0, 0), new IntVec3(far, 0, far) }).SequenceEqual(second), "the closest place, by its nearest cell");
        Check(closest(new[] { new IntVec3(10, 0, 10), new IntVec3(near, 0, 0) }).SequenceEqual(second), "a place inside the bounds is measured to the cells, not the bounds");
        Check(closest(Array.Empty<IntVec3>())[0] == -1, "no places, none closest");
    }

    private static void CheckSiteState()
    {
        object asleep = HostileThing("Turret", "Dormant", true, 0);
        object awake = HostileThing("Turret", "Active", true, 1);
        object adjuster = HostileThing("ClimateAdjuster", "Active", false, 2);
        object countdown = HostileThing("ActivatorCountdown", "Countdown", false, 2, DayTicks);
        object spent = HostileThing("ActivatorCountdown", "Disabled", false, 2);
        Check(SiteState(asleep, adjuster) == "Dormant", "a running climate adjuster does not make a sleeping cluster active");
        Check(SiteState(asleep, adjuster, countdown) == "Countdown", "a countdown outranks sleep");
        Check(SiteState(asleep, countdown, awake) == "Active", "one waking turret makes the site active");
        Check(SiteState(adjuster, spent) == "Active", "a climate adjuster alone is active");
        Check(SiteState(spent) == "Disabled", "a spent activator alone is disabled");
    }

    private static string SiteLevel(string state, int? ticksLeft)
    {
        return Decide("HostileSites", "LevelOf", Enum.Parse(ReadType("HostileState"), state), ticksLeft);
    }

    private static void CheckSiteLevel()
    {
        Check(SiteLevel("Active", null) == "Major", "an active site is major");
        Check(SiteLevel("Dormant", null) == "Minor", "a sleeping site is minor");
        Check(SiteLevel("Disabled", null) == "None", "an unpowered turret is no danger as it stands");
        Check(Decide("HostileSites", "IsSpent", Enum.Parse(ReadType("HostileState"), "Disabled"), false) == "True", "a spent activator alone is not a site");
        Check(Decide("HostileSites", "IsSpent", Enum.Parse(ReadType("HostileState"), "Disabled"), true) == "False", "an unpowered turret still is");
        Check(SiteLevel("Countdown", DayTicks) == "Minor", "a countdown of a whole day is minor");
        Check(SiteLevel("Countdown", DayTicks - 1) == "Major", "a countdown under a day is major");
    }

    // The cluster that read as zero threats: sleeping turrets, a countdown and a climate adjuster.
    private static void CheckClusterEntry()
    {
        IList things = HostileThings(
            HostileThing("Turret", "Dormant", true, 0, null, SiteShortRange),
            HostileThing("Turret", "Dormant", true, 1, null, SiteLongRange),
            HostileThing("ActivatorCountdown", "Countdown", false, JoinReach, LaterTicks),
            HostileThing("ClimateAdjuster", "Active", false, 2),
            HostileThing("Hive", "Active", true, FarCell));
        object[] sites = ((IEnumerable)Invoke("RiMCP.Read.HostileSites", "Join", things)).Cast<object>().ToArray();
        Check(sites.Length == 2, "the cluster is one site and the far hive another: " + sites.Length);
        object cluster = sites[0];
        Func<string, object> read = name => cluster.GetType().GetProperty(name, Members).GetValue(cluster);
        Check(read("State").ToString() == "Countdown", "the cluster is counting down: " + read("State"));
        Check((int?)read("TicksLeft") == LaterTicks, "it names the ticks left");
        Check(read("Level").ToString() == "Minor", "with more than a day left it is minor");
        Check(((ICollection)cluster.GetType().GetField("Things", Members).GetValue(cluster)).Count == things.Count - 1, "everything in the cluster is in its entry");
    }

    // Ten turrets of one kind are one line with the longest range, and at most eight cells.
    private static void CheckKindEntry()
    {
        object[] turrets = Enumerable.Range(0, KindTurrets)
            .Select(x => HostileThing("Turret", "Dormant", true, x, null, x == 0 ? SiteLongRange : SiteShortRange)).ToArray();
        var line = (Dictionary<string, object>)Invoke("RiMCP.Read.HostileSite", "DescribeKind", HostileThings(turrets));
        Check((int)line["count"] == KindTurrets, "every turret is counted");
        Check((float)line["range"] == SiteLongRange, "the longest range is given: " + line["range"]);
        Check(((object[])line["cells"]).Length == KindCells, "the cells are capped");
        Check((string)line["state"] == "dormant", "the state is named in lower case: " + line["state"]);
        SetFields(turrets[1], "WakesWithin", (float?)SiteShortRange);
        line = (Dictionary<string, object>)Invoke("RiMCP.Read.HostileSite", "DescribeKind", HostileThings(turrets));
        Check((float)line["wakesWithin"] == SiteShortRange, "how close is too close is given: " + line["wakesWithin"]);
    }

    private static void CheckBlazeGroups()
    {
        int reach = (int)ReadType("FireBlazes").GetField("JoinDistance", Static).GetRawConstantValue();
        var gapped = new[] { new IntVec3(0, 0, 0), new IntVec3(reach, 0, reach), new IntVec3(reach + reach + 1, 0, reach) };
        Check(GroupCells(reach, gapped).Length == 2, "one cell between fires joins them and two do not");
        IntVec3[][] blazes = GroupCells(reach, new IntVec3(0, 0, 0), new IntVec3(FarCell, 0, 0), new IntVec3(1, 0, 0), new IntVec3(0, 0, FarCell));
        Check(string.Join(",", blazes.Select(cells => cells.Length)) == "2,1,1", "fires listed in mixed order still fall into three blazes");
    }

    private static object BlazeOf(int fires, int homeFires, int distance)
    {
        List<IntVec3> cells = Enumerable.Range(0, fires).Select(x => new IntVec3(x, 0, 0)).ToList();
        return NewRead("Blaze", "Cells", cells, "HomeFires", homeFires, "Distance", distance);
    }

    private static void CheckBlazeOrder()
    {
        object far = BlazeOf(FarCell, 0, FarCell);
        object near = BlazeOf(1, 0, 1);
        object nearBigger = BlazeOf(2, 0, 1);
        object home = BlazeOf(1, 1, FarCell);
        object inside = BlazeOf(1, 0, FarCell);
        SetFields(inside, "Stage", Enum.Parse(ReadType("FireStage"), "Inside"));
        object[] mixed = { far, near, nearBigger, home, inside };
        Array blazes = Array.CreateInstance(ReadType("Blaze"), mixed.Length);
        mixed.CopyTo((object[])blazes, 0);
        object[] sorted = ((IEnumerable)Invoke("RiMCP.Read.FireBlazes", "WorstFirst", new object[] { blazes })).Cast<object>().ToArray();
        Check(sorted.SequenceEqual(new[] { inside, home, nearBigger, near, far }), "inside first, then home fires, then the closest, then the biggest");
    }
}
