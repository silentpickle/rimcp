using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

// Danger rows built from a snapshot whose fields are set by hand: the whole JSON of every row is
// compared, so a change to any row's text, count, severity, order or examples shows here.
internal static partial class Program
{
    private const int PinDowned = 1;
    private const int PinHungry = 2;
    private const int PinExposed = 3;
    private const int PinHostiles = 2;
    private const int PinManhunters = 1;
    private const int PinPredators = 1;
    private const int PinFires = 4;
    private const float PinRotsWithinDay = 3f;
    private const float PinEatenPerDay = 2f;
    private const float PinHarmSeverity = 0.4f;
    private const float PinStoredNutrition = 0.4f;
    private const float PinWantedNutrition = 12f;
    private const int PinDoctorNeeded = 2;
    private const int PinPawnNumber = 7;
    private const int PinSecondPawnNumber = 8;

    // Worst first; rows of one level keep the order they were added in.
    private const string PinnedRows =
        "["
        + "{\"category\":\"mood\",\"code\":\"breakRisk\",\"severity\":\"extreme\",\"label\":\"Core pawns are near a mental break by the game\\u0027s own thresholds for each pawn.\",\"count\":2,\"nextRead\":\"list_pawns?filter=core&include=needs\",\"examples\":[{\"id\":\"PinHuman7\",\"name\":\"Ada\",\"breakRisk\":\"extreme\",\"causes\":[]},{\"id\":\"PinHuman8\",\"name\":\"Bo\",\"breakRisk\":\"minor\",\"causes\":[]}]},"
        + "{\"category\":\"medical\",\"code\":\"downedCorePawns\",\"severity\":\"major\",\"label\":\"Downed core pawns need attention.\",\"count\":1,\"nextRead\":\"list_pawns?filter=core&include=health\"},"
        + "{\"category\":\"temperature\",\"code\":\"temperatureHarm\",\"severity\":\"major\",\"label\":\"Core pawns have heatstroke or hypothermia; move them somewhere temperate.\",\"count\":1,\"nextRead\":\"get_environment\",\"examples\":[{\"id\":\"PinHuman7\",\"name\":\"Ada\",\"hediff\":\"Heatstroke\",\"stage\":\"serious\",\"severity\":0.4}]},"
        + "{\"category\":\"resources\",\"code\":\"hungryPawns\",\"severity\":\"major\",\"label\":\"Core pawns are urgently hungry or starving.\",\"count\":2,\"nextRead\":\"list_pawns?filter=core&include=needs\"},"
        + "{\"category\":\"threat\",\"code\":\"hostilesPresent\",\"severity\":\"major\",\"label\":\"Hostile pawns are on the map.\",\"count\":2,\"nextRead\":\"list_threats\"},"
        + "{\"category\":\"threat\",\"code\":\"animalThreats\",\"severity\":\"major\",\"label\":\"Manhunters, or predators hunting the colony\\u0027s people or animals.\",\"count\":2,\"nextRead\":\"list_threats\"},"
        + "{\"category\":\"fire\",\"code\":\"fires\",\"severity\":\"major\",\"label\":\"Fires are burning in the home area.\",\"count\":4,\"nextRead\":\"list_threats\"},"
        + "{\"category\":\"resources\",\"code\":\"lowFood\",\"severity\":\"major\",\"label\":\"Stored human-edible nutrition is 0.4, below the game\\u0027s Low food threshold of 12 (4 per colonist): count is the nutrition still needed.\",\"count\":12,\"nextRead\":\"list_resources\"},"
        + "{\"category\":\"work\",\"code\":\"uncoveredWork\",\"severity\":\"major\",\"label\":\"Vital work is needed and nobody can do it now: turn it on for someone up and free.\",\"count\":2,\"nextRead\":\"list_work?sweep=true\",\"examples\":[{\"workType\":\"Doctor\",\"needed\":2,\"need\":\"people or animals need tending\"},{\"workType\":\"Growing\",\"needed\":1,\"need\":\"ripe crops in growing zones\"}]},"
        + "{\"category\":\"temperature\",\"code\":\"unsafeTemperature\",\"severity\":\"minor\",\"label\":\"Core pawns stand somewhere hotter or colder than they can take, so heatstroke or hypothermia will build.\",\"count\":3,\"nextRead\":\"get_environment\"},"
        + "{\"category\":\"resources\",\"code\":\"foodRotting\",\"severity\":\"minor\",\"label\":\"More stored food will rot within a day than the colonists eat in a day; cook it, or keep it cold.\",\"count\":3,\"nextRead\":\"list_resources\"}" + "]";

    private static void RegisterDangerRowChecks()
    {
        Test("R0_rows_golden", CheckPinnedRows);
        Test("R0_rows_quiet", CheckQuietRows);
        Test("R6_home_fires", CheckHomeFires);
    }

    private static Type ReadType(string name)
    {
        return mod.GetType("RiMCP.Read." + name, true);
    }

    private static object NewRead(string type, params object[] fields)
    {
        object value = Activator.CreateInstance(ReadType(type), true);
        SetFields(value, fields);
        return value;
    }

    private static void SetFields(object value, params object[] fields)
    {
        for (int i = 0; i < fields.Length; i += 2)
        {
            value.GetType().GetField((string)fields[i], Members).SetValue(value, fields[i + 1]);
        }
    }

    private static Pawn PinPawn(string name, int number)
    {
        ThingDef human = PlainDef("PinHuman");
        return new Pawn { def = human, thingIDNumber = number, Name = new NameSingle(name) };
    }

    private static void AddPrivate(object owner, string list, string nested, params object[] fields)
    {
        object entry = Activator.CreateInstance(owner.GetType().GetNestedType(nested, Members), true);
        SetFields(entry, fields);
        ((IList)owner.GetType().GetField(list, Members).GetValue(owner)).Add(entry);
    }

    private static object WorkGap(string work, int needed, string need, string level)
    {
        return NewRead("WorkGap", "WorkType", work, "Needed", needed, "Need", need, "Level", Level(level));
    }

    private static string RowsJson(object snapshot)
    {
        return Json.Serialize(snapshot.GetType().GetMethod("Rows").Invoke(snapshot, null));
    }

    private static object PinnedSnapshot()
    {
        object food = NewRead("FoodSummary", "RotsWithinDay", PinRotsWithinDay, "EatenPerDay", PinEatenPerDay);
        SetFields(food, "Stored", NewRead("FoodSample"));
        object threats = NewRead("ThreatReadService+ThreatCounts", "Hostiles", PinHostiles, "Manhunters", PinManhunters, "Predators", PinPredators, "Fires", PinFires);
        object snapshot = NewRead("DangerSnapshot", "Downed", PinDowned, "UrgentlyHungry", PinHungry, "Exposed", PinExposed, "LowFood", true, "StoredNutrition", PinStoredNutrition, "WantedNutrition", PinWantedNutrition, "Food", food, "Threats", threats);
        IList work = (IList)snapshot.GetType().GetField("Work").GetValue(snapshot);
        work.Add(WorkGap("Doctor", PinDoctorNeeded, "people or animals need tending", "Major"));
        work.Add(WorkGap("Growing", 1, "ripe crops in growing zones", "Minor"));
        Pawn ada = PinPawn("Ada", PinPawnNumber);
        AddPrivate(snapshot, "breakRisk", "AtRisk", "Pawn", ada, "Level", Level("Extreme"));
        AddPrivate(snapshot, "breakRisk", "AtRisk", "Pawn", PinPawn("Bo", PinSecondPawnNumber), "Level", Level("Minor"));
        object harm = NewRead("TemperatureHarm", "Kind", "Heatstroke", "Severity", PinHarmSeverity, "Stage", "serious", "Level", Level("Major"));
        AddPrivate(snapshot, "harmed", "Harmed", "Pawn", ada, "Harm", harm);
        return snapshot;
    }

    private static void CheckPinnedRows()
    {
        string rows = RowsJson(PinnedSnapshot());
        Check(rows == PinnedRows, "danger rows changed: " + rows);
    }

    // Every count at zero, food eaten exactly as fast as it rots, and no threats read: no rows.
    private static void CheckQuietRows()
    {
        object food = NewRead("FoodSummary", "RotsWithinDay", PinEatenPerDay, "EatenPerDay", PinEatenPerDay);
        SetFields(food, "Stored", NewRead("FoodSample"));
        string none = RowsJson(NewRead("DangerSnapshot", "Food", food));
        Check(none == "[]", "a quiet colony has no danger rows: " + none);
        object threats = NewRead("ThreatReadService+ThreatCounts");
        string calm = RowsJson(NewRead("DangerSnapshot", "Threats", threats));
        Check(calm == "[]", "zero threats make no rows: " + calm);
    }

    // A wildfire outside the home area is not a danger row, as the game's alert ignores it.
    private static void CheckHomeFires()
    {
        var home = new IntVec3(1, 0, 1);
        var wild = new IntVec3(PinFires, 0, PinFires);
        Func<IntVec3, bool> inHome = cell => cell == home;
        Func<IntVec3[], int> count = cells => (int)Invoke("RiMCP.Read.ThreatReadService", "DangerousFires", cells, inHome);
        Check(count(new[] { home, wild, wild }) == 1, "only the fire in the home area counts");
        Check(count(new[] { wild }) == 0, "a fire outside the home area alone is no danger");
        Check(count(new IntVec3[0]) == 0, "no fires, none counted");
    }
}
