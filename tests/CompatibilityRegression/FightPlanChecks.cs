using System;
using System.Linq;
using System.Reflection;

// preview_fight and attack refusals. Range, line of sight and cover need a spawned map, so these
// check the pure decisions (FightPlanRules) the game-facing side reports from them, on each edge.
internal static partial class Program
{
    private const float FightRange = 25f;
    private const float FightRangeSquared = FightRange * FightRange;
    private const float FightMinRange = 3f;
    private const float FightMinSquared = FightMinRange * FightMinRange;
    private const float NoMinRange = 0f;
    private const float FightNear = 100f;
    private const float FightFar = 900f;
    private const int FightCap = 6;
    private const float AimShooter = 0.9f;
    private const float AimWeapon = 0.8f;
    private const float AimClear = 0.72f;
    private const float HalfCover = 0.5f;
    private const float AimHalfCover = 0.36f;
    private const float TinyFactor = 0.001f;
    private const float AimFloor = 0.0201f;
    private const float BigSize = 2f;
    private const float Tolerance = 0.0001f;
    private const float SmallBody = 0.4f;
    private const float HugeBody = 2.5f;
    private const float MinSize = 0.5f;
    private const float LyingEdge = 4.5f;
    private const float JustCloser = 4.4f;
    private const float LyingHalf = 0.5f;
    private const float EighthChance = 0.125f;
    private const int EighthPercent = 13;
    private const float OverChance = 1.2f;
    private const int FullPercent = 100;
    private const float LongRange = 25f;
    private const float ShortRange = 19f;
    private const float AlmostLong = 25.04f;
    private const float TargetDistance = 31.62f;

    private static void RegisterFightPlanChecks()
    {
        Test("F1_range_edges", CheckFightRangeEdges);
        Test("F1_minimum_edges", CheckFightMinimumEdges);
        Test("F2_reason_order", CheckFightReasonOrder);
        Test("F3_hit_chance", CheckFightHitChance);
        Test("F3_size_posture", CheckFightSizePosture);
        Test("F4_hit_percent", CheckFightHitPercent);
        Test("F5_list_caps", CheckFightCaps);
        Test("F5_cell_parse", CheckFightCellParse);
        Test("F6_who_outranges", CheckFightOutranges);
        Test("F7_refusal_text", CheckFightRefusalText);
        Test("F7_refusal_join", CheckFightRefusalJoin);
        Test("F8_default_fighters", CheckDefaultFighters);
    }

    // Live check 2026-11-29: a downed colonist was offered as a default fighter.
    private static void CheckDefaultFighters()
    {
        Check((bool)Fight("CanFightNow", false, false, true, false), "a standing, calm, violent-capable colonist fights");
        Check(!(bool)Fight("CanFightNow", true, false, true, false), "a downed colonist is left out");
        Check(!(bool)Fight("CanFightNow", false, true, true, false), "a colonist in a mental state is left out");
        Check(!(bool)Fight("CanFightNow", false, false, false, false), "a non-humanlike pawn is left out");
        Check(!(bool)Fight("CanFightNow", false, false, true, true), "a colonist incapable of violence is left out");
    }

    private static object Fight(string method, params object[] args)
    {
        MethodInfo info = mod.GetType("RiMCP.Read.FightPlanRules", true).GetMethod(method, BindingFlags.Public | BindingFlags.Static);
        return info.Invoke(null, args);
    }

    private static string FightReason(bool violent, bool armed, float distanceSquared, float minRange, bool apparel, bool sight)
    {
        return (string)Fight("Reason", violent, armed, distanceSquared, FightRange, minRange, apparel, sight);
    }

    private static void CheckFightRangeEdges()
    {
        Check(FightReason(true, true, FightRangeSquared, NoMinRange, false, true) == null, "exactly at range is in range");
        Check(FightReason(true, true, FightRangeSquared + 1, NoMinRange, false, true) == "outOfRange", "one step past range is out of range");
        Check(FightReason(true, false, FightRangeSquared + 1, NoMinRange, false, true) == "noWeapon", "unarmed and out of reach says noWeapon");
        Check(FightReason(true, false, FightRangeSquared, NoMinRange, false, true) == null, "unarmed within reach can hit");
    }

    private static void CheckFightMinimumEdges()
    {
        Check(FightReason(true, true, FightMinSquared, FightMinRange, false, true) == null, "exactly at the minimum is not too close");
        Check(FightReason(true, true, FightMinSquared - 1, FightMinRange, false, true) == "tooClose", "inside the minimum is too close");
    }

    private static void CheckFightReasonOrder()
    {
        string[] actual =
        {
            FightReason(false, true, FightFar, FightMinRange, true, false),
            FightReason(true, true, FightFar, FightMinRange, true, false),
            FightReason(true, true, 1, FightMinRange, true, false),
            FightReason(true, true, FightNear, FightMinRange, true, false),
            FightReason(true, true, FightNear, FightMinRange, false, false),
            FightReason(true, true, FightNear, FightMinRange, false, true)
        };
        string expected = "incapable|outOfRange|tooClose|apparelBlocks|noLineOfSight|null";
        string text = string.Join("|", actual.Select(reason => reason ?? "null"));
        Check(text == expected, "reasons come in the game's order: " + text);
    }

    private static float FightHit(float shooter, float weapon, float size, float posture, float cover)
    {
        return (float)Fight("HitChance", shooter * weapon, 0f, size, posture, cover);
    }

    private static bool Near(float actual, float expected)
    {
        return Math.Abs(actual - expected) < Tolerance;
    }

    private static void CheckFightHitChance()
    {
        Check(Near(FightHit(AimShooter, AimWeapon, 1f, 1f, 0f), AimClear), "aim is shooter times weapon in the open");
        Check(Near(FightHit(AimShooter, AimWeapon, 1f, 1f, HalfCover), AimHalfCover), "half cover halves the chance");
        Check(Near(FightHit(TinyFactor, 1f, 1f, 1f, 0f), AimFloor), "aim never falls below the game's floor");
        Check(Near(FightHit(1f, 1f, BigSize, 1f, 0f), 1f), "a big target cannot pass a certain hit");
        Check(Near(FightHit(AimShooter, AimWeapon, 1f, 1f, 1f), 0f), "full cover blocks every shot");
    }

    private static void CheckFightSizePosture()
    {
        Check(Near((float)Fight("SizeFactor", SmallBody), MinSize), "small bodies count as half size");
        Check(Near((float)Fight("SizeFactor", HugeBody), BigSize), "huge bodies count as double size");
        Check(Near((float)Fight("SizeFactor", 1f), 1f), "a human-sized body counts as itself");
        Check(Near((float)Fight("PostureFactor", true, LyingEdge), LyingHalf), "lying at the edge distance halves the chance");
        Check(Near((float)Fight("PostureFactor", true, JustCloser), 1f), "lying just closer than the edge does not");
        Check(Near((float)Fight("PostureFactor", false, FightNear), 1f), "standing never does");
    }

    private static void CheckFightHitPercent()
    {
        Check(Equals(Fight("HitPercent", (float?)EighthChance), EighthPercent), "a half percent rounds up");
        Check(Equals(Fight("HitPercent", (float?)OverChance), FullPercent), "a chance over one is capped at 100");
        Check(Fight("HitPercent", new object[] { null }) == null, "no shot has no percent");
    }

    private static void CheckFightCaps()
    {
        Check(Fight("TooMany", "cells", FightCap, FightCap) == null, "a list at its cap is accepted");
        string refusal = (string)Fight("TooMany", "cells", FightCap + 1, FightCap);
        Check(refusal == "Give at most 6 cells; 7 were given.", "one over the cap is refused: " + refusal);
    }

    private static string CellText(string text)
    {
        int[] cell = (int[])Fight("ParseCell", text);
        return cell == null ? "null" : string.Join(":", cell);
    }

    private static void CheckFightCellParse()
    {
        string text = string.Join("|", new[] { "120:85", " 3 : 4 ", "120,85", "a:b", "1:2:3", "" }.Select(CellText));
        Check(text == "120:85|3:4|null|null|null|null", "cells parse only as x:z: " + text);
    }

    private static void CheckFightOutranges()
    {
        string text = string.Join("|", new[]
        {
            (string)Fight("Outranges", LongRange, ShortRange),
            (string)Fight("Outranges", ShortRange, LongRange),
            (string)Fight("Outranges", AlmostLong, LongRange)
        });
        Check(text == "you|they|even", "ranges compare to a tenth of a cell: " + text);
    }

    // The game's label has no full stop, so the shot's explanation follows as its own sentence.
    private static void CheckFightRefusalJoin()
    {
        Func<string, string, string> join = (label, shot) => (string)Invoke("RiMCP.Command.PawnOrderCommandService", "WithShot", label, shot);
        string wall = "No line of sight: Marble wall (58%) at (109, 112) blocks the line.";
        string actual = string.Join("\n", new[]
        {
            join("Fire at Seabia: Cannot hit target", wall),
            join("Cannot hit target.", wall),
            join("Fire at Seabia: ", wall),
            join("Fire at Seabia: Cannot hit target", null)
        });
        string expected = string.Join("\n", new[]
        {
            "Fire at Seabia: Cannot hit target. " + wall,
            "Cannot hit target. " + wall,
            "Fire at Seabia: " + wall,
            "Fire at Seabia: Cannot hit target"
        });
        Check(actual == expected, "the explanation reads as its own sentence:\n" + actual);
    }

    private static void CheckFightRefusalText()
    {
        string[] reasons = { "incapable", "noWeapon", "outOfRange", "tooClose", "apparelBlocks", "noLineOfSight" };
        string actual = string.Join("\n", reasons.Select(reason => (string)Fight("Explain", reason, TargetDistance, FightRange, FightMinRange, "Granite wall at (10, 12)")))
            + "\n" + (string)Fight("Explain", "noLineOfSight", TargetDistance, FightRange, FightMinRange, null)
            + "\n" + ((string)Fight("Explain", null, TargetDistance, FightRange, FightMinRange, null) ?? "null");
        string expected = string.Join("\n", new[]
        {
            "The pawn is incapable of violence.",
            "No ranged weapon: the target is 31.6 cells away and fists reach only adjacent cells.",
            "Out of range: the target is 31.6 cells away, the weapon reaches 25.",
            "Too close: the target is 31.6 cells away, inside the weapon's minimum range of 3.",
            "Worn apparel prevents shooting: Granite wall at (10, 12).",
            "No line of sight: Granite wall at (10, 12) blocks the line.",
            "No line of sight from here, even leaning around cover.",
            "null"
        });
        Check(actual == expected, "each reason explains itself:\n" + actual);
    }
}
