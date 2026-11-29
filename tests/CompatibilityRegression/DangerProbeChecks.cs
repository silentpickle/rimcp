using System;
using System.Collections.Generic;
using System.Linq;
using Verse;

// The danger probes: each one's decision, on both sides of its limits, and the row it makes from
// findings set by hand. Reading a live map needs the game running, so Read is not called here.
internal static partial class Program
{
    private const int FiveColonists = 5;
    private const int NineMedicine = 9;
    private const int TenMedicine = 10;
    private const float SomeFood = 5f;
    private const float AFood = 1f;

    private static void RegisterDangerProbeChecks()
    {
        Test("R1_medicine_days", CheckMedicineDays);
        Test("R9_prison_food", CheckPrisonFood);
    }

    private static List<Dictionary<string, object>> ProbeRows(string type, params object[] fields)
    {
        object probe = NewRead(type, fields);
        var rows = new List<Dictionary<string, object>>();
        probe.GetType().GetMethod("AddRows").Invoke(probe, new object[] { rows });
        return rows;
    }

    private static string Decide(string type, string method, params object[] arguments)
    {
        return Invoke("RiMCP.Read." + type, method, arguments).ToString();
    }

    private static string RowSummary(Dictionary<string, object> row)
    {
        return row["code"] + "|" + row["severity"] + "|" + row["count"];
    }

    // Five colonists use one medicine a day at the planning rate, so ten days is ten medicine.
    private static void CheckMedicineDays()
    {
        float days = (float)Invoke("RiMCP.Read.MedicineSupply", "Days", TenMedicine, FiveColonists);
        Check(Math.Abs(days - TenMedicine) < AFood / TenMedicine, "ten medicine lasts five colonists ten days: " + days);
        Check(Decide("MedicineSupply", "Level", TenMedicine, FiveColonists, false) == "None", "exactly ten days is enough");
        Check(Decide("MedicineSupply", "Level", NineMedicine, FiveColonists, false) == "Minor", "under ten days is short");
        Check(Decide("MedicineSupply", "Level", 0, FiveColonists, false) == "Minor", "none, with nobody hurt, is short");
        Check(Decide("MedicineSupply", "Level", 0, FiveColonists, true) == "Major", "none while someone needs tending is major");
        Check(Decide("MedicineSupply", "Level", 0, 0, true) == "None", "no colonists, no medicine danger");
        List<Dictionary<string, object>> rows = ProbeRows("MedicineProbe", "Medicine", 0, "Colonists", 2, "NeedTending", 1);
        Check(rows.Count == 1 && RowSummary(rows[0]) == "medicineDays|major|0", "the medicine row: " + Json.Serialize(rows));
        Check(((string)rows[0]["label"]).Contains("1 need tending now"), "the row says who needs tending: " + rows[0]["label"]);
        Check(ProbeRows("MedicineProbe", "Medicine", TenMedicine, "Colonists", FiveColonists).Count == 0, "enough medicine makes no row");
    }

    private static void CheckPrisonFood()
    {
        Check(Decide("PrisonCellFood", "Level", 0f, SomeFood) == "Major", "food only in a prison cell is major");
        Check(Decide("PrisonCellFood", "Level", AFood, SomeFood) == "None", "any food colonists can eat is no prison danger");
        Check(Decide("PrisonCellFood", "Level", 0f, 0f) == "None", "no food at all is the low food row's danger");
        List<Dictionary<string, object>> rows = ProbeRows("PrisonFoodProbe", "ColonistFood", 0f, "PrisonFood", SomeFood);
        Check(rows.Count == 1 && RowSummary(rows[0]) == "foodOnlyInPrison|major|5", "the prison food row: " + Json.Serialize(rows));
    }
}
