using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Verse;

// How near a fire is, when that is a danger, whether fires are growing, and the patches preview_fire
// offers for the home area. Reading a live map needs the game running, so these check the pure parts.
internal static partial class Program
{
    private const int AtBaseLimit = 10;
    private const int NearLimit = 35;
    private const int MapSide = 9;
    private const int MapCentre = 4;
    private const int ManyFires = 100;
    private const int JustGrowing = 125;
    private const int FewFires = 10;
    private const int FewGrown = 34;
    private const int QuarterHour = 625;
    private const int PatchSide = 16;
    private const int PatchEdge = 2;
    private const int WideMap = 250;
    private static readonly string[] WorstFirstStages = { "Inside", "AtBase", "Near", "Far" };

    private static void RegisterFirePlanChecks()
    {
        Test("FP1_fire_stages", CheckFireStages);
        Test("FP2_stage_levels", CheckStageLevels);
        Test("FP3_fire_growth", CheckFireGrowth);
        Test("FP4_base_distance", CheckBaseDistance);
        Test("FP5_home_patches", CheckHomePatches);
        Test("FP6_fire_rows", CheckFireRows);
        Test("FP7_game_closed", CheckWatchesClosed);
    }

    private static string StageOf(bool indoors, bool home, int distance)
    {
        return InvokeOverload("RiMCP.Read.FireStages", "Of", new[] { typeof(bool), typeof(bool), typeof(int) }, indoors, home, distance).ToString();
    }

    private static void CheckFireStages()
    {
        Check(StageOf(true, false, 1) == "Inside", "a fire in a room is inside");
        Check(StageOf(false, false, AtBaseLimit) == "AtBase" && StageOf(false, false, AtBaseLimit + 1) == "Near", "ten cells is at the base, eleven is near");
        Check(StageOf(false, false, NearLimit) == "Near" && StageOf(false, false, NearLimit + 1) == "Far", "thirty-five cells is near, thirty-six is far");
        Check(StageOf(false, true, NearLimit + 1) == "AtBase", "a fire in the home area is at the base wherever that is");
    }

    private static string FireLevel(string stage, bool growing)
    {
        return Invoke("RiMCP.Read.FireStages", "Level", Enum.Parse(ReadType("FireStage"), stage), growing).ToString();
    }

    private static void CheckStageLevels()
    {
        string steady = string.Join(",", WorstFirstStages.Select(stage => FireLevel(stage, false)));
        Check(steady == "Extreme,Major,Minor,None", "steady fires: " + steady);
        string growing = string.Join(",", WorstFirstStages.Select(stage => FireLevel(stage, true)));
        Check(growing == "Extreme,Major,Major,Minor", "growing fires: " + growing);
    }

    // For a frame after a game closes the program still says it is playing.
    private static void CheckWatchesClosed()
    {
        ProgramState before = Current.ProgramState;
        Current.ProgramState = ProgramState.Playing;
        try
        {
            Invoke("RiMCP.Read.FireHistory", "Update");
            Invoke("RiMCP.Read.ThreatHistory", "Update");
        }
        finally
        {
            Current.ProgramState = before;
        }
    }

    private static object FireSample(int tick, int fires)
    {
        object sample = Activator.CreateInstance(ReadType("FireHistory+Sample"));
        SetFields(sample, "Tick", tick, "Fires", fires);
        return sample;
    }

    private static void CheckFireGrowth()
    {
        Func<int, int, bool> growing = (before, now) => (bool)Invoke("RiMCP.Read.FireStages", "Growing", before, now);
        Check(growing(ManyFires, JustGrowing) && !growing(ManyFires, JustGrowing - 1), "a quarter more is growing, just under is not");
        Check(!growing(FewFires, FewGrown) && growing(FewFires, FewGrown + 1), "a few more fires are not a growing wildfire until there are 25 more");
        var history = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(ReadType("FireHistory+Sample")));
        history.Add(FireSample(0, FewFires));
        history.Add(FireSample(QuarterHour, ManyFires));
        Type[] shape = { history.GetType(), typeof(int) };
        Check(InvokeOverload("RiMCP.Read.FireHistory", "Earlier", shape, history, QuarterHour) == null, "a quarter of an hour is too short to compare");
        object earlier = InvokeOverload("RiMCP.Read.FireHistory", "Earlier", shape, history, QuarterHour + QuarterHour);
        Check(Field<int>(earlier, "Fires") == FewFires, "half an hour compares with the oldest count");
        string change = Json.Serialize(Invoke("RiMCP.Read.FireHistory", "Change", earlier, QuarterHour + QuarterHour, ManyFires));
        Check(change == "{\"hoursAgo\":0.5,\"firesThen\":10,\"firesNow\":100}", "the change says since when: " + change);
    }

    private static void CheckBaseDistance()
    {
        Func<int[], int[]> spread = sources => (int[])Invoke("RiMCP.Read.BaseDistance", "Spread", MapSide, MapSide, sources);
        int[] one = spread(new[] { MapCentre * MapSide + MapCentre });
        bool exact = Enumerable.Range(0, one.Length).All(index => one[index] == Math.Max(Math.Abs(index % MapSide - MapCentre), Math.Abs(index / MapSide - MapCentre)));
        Check(exact, "every cell is as many steps from the building as a king's walk: " + string.Join(",", one));
        int[] corners = spread(new[] { 0, MapSide * MapSide - 1 });
        Check(corners[MapSide - 1] == MapSide - 1 && corners[MapSide + 1] == 1 && corners[MapSide * MapSide - 1] == 0, "the nearest of two buildings counts, and no row runs on into the next");
        Check(spread(Array.Empty<int>()).All(cells => cells == MapSide + MapSide), "with nothing built, everywhere is far");
    }

    private static void CheckHomePatches()
    {
        var fires = new[] { new IntVec3(PatchSide, 0, PatchSide), new IntVec3(PatchSide + 1, 0, PatchSide), new IntVec3(0, 0, 0) };
        List<CellRect> patches = ((IEnumerable)Invoke("RiMCP.Read.FirePlan", "Patches", fires, WideMap, WideMap)).Cast<CellRect>().ToList();
        Check(patches.Count == 2, "fires far apart get a patch each");
        Check(patches[0] == CellRect.FromLimits(PatchSide - PatchEdge, PatchSide - PatchEdge, PatchSide + 1 + PatchEdge, PatchSide + PatchEdge), "the most fires first, with room around them: " + patches[0]);
        Check(patches[1] == CellRect.FromLimits(0, 0, PatchEdge, PatchEdge), "a patch stays on the map: " + patches[1]);
    }

    private static List<Dictionary<string, object>> FireRows(string stage, bool growing)
    {
        object blaze = BlazeOf(2, 1, 1);
        SetFields(blaze, "Stage", Enum.Parse(ReadType("FireStage"), stage));
        var blazes = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(ReadType("Blaze")));
        blazes.Add(blaze);
        return ProbeRows("FireProbe", "Blazes", blazes, "Count", 2, "Growing", growing);
    }

    private static void CheckFireRows()
    {
        Check(ProbeRows("FireProbe").Count == 0, "no fires, no row");
        Check(FireRows("Far", false).Count == 0, "a steady fire far away is no danger");
        Check(RowSummary(FireRows("Far", true)[0]) == "fires|minor|2", "one that grows is");
        Dictionary<string, object> row = FireRows("Inside", false)[0];
        Check(RowSummary(row) == "fires|extreme|2" && (string)row["nextRead"] == "preview_fire", "a fire inside is extreme and names the plan");
        string example = Json.Serialize(((object[])row["examples"])[0]);
        Check(example == "{\"stage\":\"inside\",\"fires\":2,\"homeFires\":1,\"cellsFromBase\":1,\"bounds\":{\"minX\":0,\"minZ\":0,\"maxX\":1,\"maxZ\":0}}", "the blaze in brief: " + example);
    }
}
