using System;
using System.Reflection;
using System.Runtime.Serialization;
using UnityEngine;
using Verse;

// focus_camera: zoom levels, the player's hold on the camera, and argument checks.
internal static partial class Program
{
    // The game's normal camera size range (CameraMapConfig.sizeRange).
    private const float CameraMinSize = 11f;
    private const float CameraMaxSize = 60f;
    private const float HoldSeconds = 5f;
    private const float JustUnder = 0.01f;
    private const float MoveTolerance = 0.5f;
    private const float SizeTolerance = 0.25f;
    private const float FullPanCells = 70f;
    private const float PanSeconds = 2f;
    private const float MaxPanSeconds = 5f;
    private const int MapA = 0;
    private const int MapB = 1;
    private const float StartX = 100f;
    private const float StartZ = 120f;
    private const float StartSize = 24f;
    private const int BadRequest = 400;

    private static void RegisterCameraChecks()
    {
        Test("P1_zoom_levels", CheckZoomLevels);
        Test("P1_zoom_edges", CheckZoomEdges);
        Test("P2_player_hold", CheckPlayerHold);
        Test("P2_move_tolerance", CheckMoveTolerance);
        Test("P2_other_game", CheckOtherGameCamera);
        Test("P3_focus_arguments", CheckFocusArguments);
        Test("P3_pan_duration", CheckPanDuration);
        Test("P3_map_edge", CheckMapEdge);
    }

    private static Type CameraType(string name)
    {
        return mod.GetType("RiMCP.Command." + name, true);
    }

    private static float ZoomSize(string level)
    {
        return (float)Invoke(CameraType("CameraZoom"), "Size", level, CameraMinSize, CameraMaxSize);
    }

    private static string ZoomLevel(float size)
    {
        return (string)Invoke(CameraType("CameraZoom"), "Level", size, CameraMinSize, CameraMaxSize);
    }

    private static object Invoke(Type type, string method, params object[] args)
    {
        try
        {
            return type.GetMethod(method, Static).Invoke(null, args);
        }
        catch (TargetInvocationException e)
        {
            throw e.InnerException ?? e;
        }
    }

    // Every level's size reads back as that level, and sizes grow with distance.
    private static void CheckZoomLevels()
    {
        string[] levels = { "closest", "close", "middle", "far", "furthest" };
        float last = 0f;
        foreach (string level in levels)
        {
            float size = ZoomSize(level);
            Check(ZoomLevel(size) == level, level + " size " + size + " reads back as " + ZoomLevel(size));
            Check(size > last && size >= CameraMinSize && size <= CameraMaxSize, level + " size " + size + " must grow and stay in range");
            last = size;
        }
        Check(ZoomSize("closest") == CameraMinSize && ZoomSize("furthest") == CameraMaxSize, "the ends are the game's limits");
    }

    // The band edges are the game's CurrentZoom thresholds: below the edge is the nearer level.
    private static void CheckZoomEdges()
    {
        float[] edges = { CameraMinSize + 1f, CameraMaxSize * 0.23f, CameraMaxSize * 0.7f, CameraMaxSize * 0.95f };
        string[] below = { "closest", "close", "middle", "far" };
        string[] at = { "close", "middle", "far", "furthest" };
        for (int i = 0; i < edges.Length; i++)
        {
            Check(ZoomLevel(edges[i] - JustUnder) == below[i], "just under " + edges[i] + " is " + below[i]);
            Check(ZoomLevel(edges[i]) == at[i], "at " + edges[i] + " is " + at[i]);
        }
    }

    private static object View(int map, float x, float z, float size)
    {
        return Activator.CreateInstance(CameraType("CameraView"), map, x, z, size);
    }

    private static void Observe(object view, float now)
    {
        Invoke(CameraType("CameraWatch"), "Observe", view, now);
    }

    private static float? Hold(float now)
    {
        return (float?)Invoke(CameraType("CameraWatch"), "HoldRemaining", now);
    }

    // A move nobody asked for holds agents off for HoldSeconds; an agent's own move does not.
    private static void CheckPlayerHold()
    {
        Type watch = CameraType("CameraWatch");
        Invoke(watch, "Reset");
        try
        {
            object start = View(MapA, StartX, StartZ, StartSize);
            Observe(start, 0f);
            Observe(start, 1f);
            Check(Hold(1f) == null, "a still camera holds nothing");

            Invoke(watch, "Expect", View(MapA, StartX + FullPanCells, StartZ, StartSize), PanSeconds, 1f);
            Observe(View(MapA, StartX + 10f, StartZ, StartSize), 2f);
            Observe(View(MapA, StartX + FullPanCells, StartZ, StartSize), 4f);
            Check(Hold(4f) == null, "an agent's pan, mid-way and at its end, is not the player's");

            Observe(View(MapA, StartX + FullPanCells, StartZ + 10f, StartSize), 10f);
            float? held = Hold(10f);
            Check(held.HasValue && held.Value == HoldSeconds, "a player move holds for " + HoldSeconds + "s, got " + held);
            Check(Hold(10f + HoldSeconds - JustUnder).HasValue, "the hold lasts until its end");
            Check(Hold(10f + HoldSeconds) == null, "the hold ends after " + HoldSeconds + "s");

            Observe(View(MapB, StartX, StartZ, StartSize), 20f);
            Check(Hold(20f).HasValue, "the player switching maps holds too");

            Invoke(watch, "Expect", View(MapA, StartX, StartZ, StartSize), PanSeconds, 30f);
            Observe(View(MapA, StartX + 30f, StartZ, StartSize), 30f + PanSeconds + 1f);
            Check(Hold(30f + PanSeconds + 1f).HasValue, "a pan the player interrupted ends somewhere else, which holds");
        }
        finally
        {
            Invoke(watch, "Reset");
        }
    }

    // Another game's camera starts elsewhere; that is no move of the player's.
    private static void CheckOtherGameCamera()
    {
        Type watch = CameraType("CameraWatch");
        Type oldGames = CameraType("OldGames");
        Invoke(watch, "Reset");
        try
        {
            Observe(View(MapA, StartX, StartZ, StartSize), 0f);
            Observe(View(MapA, StartX + FullPanCells, StartZ, StartSize), 1f);
            Check(Hold(1f).HasValue, "the player's move in the first game is seen");

            Current.Game = (Game)FormatterServices.GetUninitializedObject(typeof(Game));
            Invoke(oldGames, "Update");
            Check((float?)Invoke(watch, "SincePlayerMove", 1f) == null, "the move does not follow into another game");
            Observe(View(MapB, StartX, StartZ, StartSize), 1f);
            Check(Hold(1f) == null, "where another game's camera starts is not a move");
        }
        finally
        {
            Current.Game = null;
            Invoke(oldGames, "Update");
            Invoke(watch, "Reset");
        }
    }

    private static bool Moved(object before, object after)
    {
        return (bool)Invoke(CameraType("CameraWatch"), "Moved", before, after);
    }

    // Shakes and edge nudges under the tolerance are not moves; anything past it is.
    private static void CheckMoveTolerance()
    {
        object start = View(MapA, StartX, StartZ, StartSize);
        Check(!Moved(start, View(MapA, StartX + MoveTolerance, StartZ, StartSize)), "x at the tolerance is still");
        Check(Moved(start, View(MapA, StartX + MoveTolerance + JustUnder, StartZ, StartSize)), "x past the tolerance moved");
        Check(!Moved(start, View(MapA, StartX, StartZ - MoveTolerance, StartSize)), "z at the tolerance is still");
        Check(Moved(start, View(MapA, StartX, StartZ - MoveTolerance - JustUnder, StartSize)), "z past the tolerance moved");
        Check(!Moved(start, View(MapA, StartX, StartZ, StartSize + SizeTolerance)), "zoom at the tolerance is still");
        Check(Moved(start, View(MapA, StartX, StartZ, StartSize + SizeTolerance + JustUnder)), "zoom past the tolerance moved");
        Check(Moved(start, View(MapB, StartX, StartZ, StartSize)), "another map moved");
    }

    private static object CloseBody(string targetId)
    {
        object made = FocusBody(targetId, null, null, null, null, null);
        made.GetType().GetProperty("Inspect").SetValue(made, "none");
        return made;
    }

    private static object FocusBody(string targetId, int? x, int? z, string zoom, string motion, float? seconds)
    {
        Type body = CameraType("CameraCommandService").GetNestedType("FocusCameraBody", BindingFlags.NonPublic | BindingFlags.Public);
        object made = Activator.CreateInstance(body);
        body.GetProperty("TargetId").SetValue(made, targetId);
        body.GetProperty("X").SetValue(made, x);
        body.GetProperty("Z").SetValue(made, z);
        body.GetProperty("Zoom").SetValue(made, zoom);
        body.GetProperty("Motion").SetValue(made, motion);
        body.GetProperty("Seconds").SetValue(made, seconds);
        return made;
    }

    private static string FocusRefusal(object body)
    {
        try
        {
            Invoke(CameraType("CameraCommandService"), "Validate", body);
            return null;
        }
        catch (Exception e) when (e.GetType().Name == "CommandException")
        {
            int status = (int)e.GetType().GetField("StatusCode").GetValue(e);
            return status == BadRequest ? e.Message : "status " + status;
        }
    }

    private static void CheckFocusArguments()
    {
        Check(FocusRefusal(FocusBody("Human12", null, null, "close", "pan", PanSeconds)) == null, "a target with options passes");
        Check(FocusRefusal(FocusBody(null, 10, 20, null, "cut", null)) == null, "a cell passes");
        Check(FocusRefusal(FocusBody(null, null, 20, null, null, null)) != null, "z alone is refused");
        Check(FocusRefusal(FocusBody(null, null, null, null, null, null)) != null, "nothing to look at is refused");
        Check(FocusRefusal(CloseBody(null)) == null, "closing the pane alone passes");
        Check(FocusRefusal(CloseBody("Human12")) == null, "closing the pane on a target passes");
        Check(FocusRefusal(FocusBody("Human12", 10, 20, null, null, null)) != null, "a target and a cell together are refused");
        Check(FocusRefusal(FocusBody("Human12", null, null, "nearest", null, null)) != null, "an unknown zoom is refused");
        Check(FocusRefusal(FocusBody("Human12", null, null, null, "dolly", null)) != null, "an unknown motion is refused");
        Check(FocusRefusal(FocusBody("Human12", null, null, null, null, MaxPanSeconds)) == null, "the longest pan passes");
        Check(FocusRefusal(FocusBody("Human12", null, null, null, null, MaxPanSeconds + JustUnder)) != null, "a longer pan is refused");
        Check(FocusRefusal(FocusBody("Human12", null, null, null, null, -JustUnder)) != null, "a negative pan is refused");
    }

    // Pans take the full time only over 70 cells or more, as the game's own pans do.
    private static void CheckPanDuration()
    {
        Type service = CameraType("CameraCommandService");
        Func<float, float> pan = distance => (float)Invoke(service, "PanSeconds", PanSeconds, distance);
        Check(pan(0f) == 0f, "no distance, no pan");
        Check(Math.Abs(pan(FullPanCells / 2f) - PanSeconds / 2f) < JustUnder, "half the distance, half the time");
        Check(pan(FullPanCells) == PanSeconds && pan(FullPanCells * 2f) == PanSeconds, "the full time from " + FullPanCells + " cells");
    }

    // Targets on the outer cells end where the game keeps the camera: 2 cells inside the edge.
    private static void CheckMapEdge()
    {
        const int MapCells = 250;
        const float Margin = 2f;
        const float Inside = 100.5f;
        IntVec3 size = new IntVec3(MapCells, 1, MapCells);
        Func<float, float, Vector3> inside = (x, z) => (Vector3)Invoke(CameraType("CameraCommandService"), "InsideEdge", new Vector3(x, 0f, z), size);
        Vector3 corner = inside(0.5f, MapCells - 0.5f);
        Check(corner.x == Margin && corner.z == MapCells - Margin, "a corner cell moves inside the margin, got " + corner);
        Vector3 middle = inside(Inside, Inside);
        Check(middle.x == Inside && middle.z == Inside, "a cell inside the margin stays put");
        Vector3 onEdge = inside(Margin, MapCells - Margin);
        Check(onEdge.x == Margin && onEdge.z == MapCells - Margin, "a cell on the margin stays put");
    }
}
