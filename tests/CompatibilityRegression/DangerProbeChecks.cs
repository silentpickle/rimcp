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
    private const float JustBelowHalf = 0.49f;
    private const float Half = 0.5f;
    private const float Hurt = 0.3f;
    private const int FuelToFill = 50;
    private const float LowFuelDays = 3f;
    private const float GeneratorBurn = 22f;
    private const float TwoDaysOfFuel = 2f;
    private const int SkillFloor = 6;
    private const int SkillCeiling = 20;
    private const int LowSkill = 3;
    private const float Skilled = 8f;
    private const float FarBetter = 12f;
    private const float NearlyFarBetter = 11.9f;
    // The game's English text for Frame.FailConstruction's message.
    private const string ConstructionTemplate = "{WORKER_labelShort} failed while constructing a {0}. Some resources have been wasted.";

    private const int LastCoveringPriority = 2;
    // What Pawn_WorkSettings.GetPriority says of any active work while manual priorities are off.
    private const int UnnumberedPriority = 3;

    private static void RegisterDangerProbeChecks()
    {
        Test("R1_medicine_days", CheckMedicineDays);
        Test("R9_prison_food", CheckPrisonFood);
        Test("R11_fuel_level", CheckFuelLevel);
        Test("R11_fuel_days", CheckFuelDays);
        Test("R11_fuel_row", CheckFuelRow);
        Test("R2_unarmed_fighter", CheckUnarmedFighter);
        Test("R12_left_drafted", CheckLeftDrafted);
        Test("R3_repeat_subdue", CheckRepeatSubdue);
        Test("R5_kidnap_risk", CheckKidnapRisk);
        Test("R4_power_faults", CheckPowerFaults);
        Test("R7_work_mismatch", CheckWorkMismatch);
        Test("R7_skill_suggestions", CheckSkillSuggestions);
        Test("R8_bill_skill", CheckBillSkillFloor);
        Test("R0_probe_digest", CheckProbeDigest);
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
        Check(((string)rows[0]["label"]).Contains("stored or loose"), "the row says that loose medicine counts too: " + rows[0]["label"]);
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

    private static object ProbeWith(string type, string nested, params object[][] entries)
    {
        object probe = NewRead(type);
        foreach (object[] fields in entries)
        {
            AddPrivate(probe, "Found", nested, fields);
        }
        return probe;
    }

    private static string RowsOf(object probe)
    {
        var rows = new List<Dictionary<string, object>>();
        probe.GetType().GetMethod("AddRows").Invoke(probe, new object[] { rows });
        return Json.Serialize(rows);
    }

    private static void CheckUnarmedFighter()
    {
        Check(Decide("UnarmedProbe", "LevelOf", false, true, true, false) == "Major", "drafted with no weapon is major");
        Check(Decide("UnarmedProbe", "LevelOf", false, true, false, true) == "Minor", "a hunter with no weapon is minor");
        Check(Decide("UnarmedProbe", "LevelOf", true, true, true, true) == "None", "armed is fine");
        Check(Decide("UnarmedProbe", "LevelOf", false, false, true, true) == "None", "a pawn who cannot fight is not a fighter");
        Check(Decide("UnarmedProbe", "LevelOf", false, true, false, false) == "None", "unarmed and not hunting or drafted is fine");
        object probe = ProbeWith("UnarmedProbe", "Unarmed",
            new object[] { "Pawn", PinPawn("Bo", PinSecondPawnNumber), "Level", Level("Minor"), "Why", "hunter" },
            new object[] { "Pawn", PinPawn("Ada", PinPawnNumber), "Level", Level("Major"), "Why", "drafted" });
        string rows = RowsOf(probe);
        Check(rows.Contains("\"code\":\"unarmedFighter\",\"severity\":\"major\"") && rows.Contains("\"count\":2"), "the unarmed row is as bad as its worst pawn: " + rows);
        Check(rows.Contains("[{\"id\":\"PinHuman7\",\"name\":\"Ada\",\"why\":\"drafted\"},{\"id\":\"PinHuman8\",\"name\":\"Bo\",\"why\":\"hunter\"}]"), "examples name each pawn, worst first: " + rows);
        Check(RowsOf(NewRead("UnarmedProbe")) == "[]", "nobody unarmed, no row");
    }

    private static void CheckLeftDrafted()
    {
        Check(Decide("LeftDraftedProbe", "IsLeft", true, true, false) == "True", "drafted and standing with nobody to fight");
        Check(Decide("LeftDraftedProbe", "IsLeft", true, true, true) == "False", "standing ready while a hostile is about");
        Check(Decide("LeftDraftedProbe", "IsLeft", true, false, false) == "False", "drafted and still busy with an order");
        Check(Decide("LeftDraftedProbe", "IsLeft", false, true, false) == "False", "not drafted");
        object probe = ProbeWith("LeftDraftedProbe", "Waiting",
            new object[] { "Pawn", PinPawn("Bo", PinSecondPawnNumber), "Food", 1f },
            new object[] { "Pawn", PinPawn("Ada", PinPawnNumber), "Food", Half });
        string rows = RowsOf(probe);
        Check(rows.Contains("\"code\":\"leftDrafted\",\"severity\":\"minor\"") && rows.Contains("\"count\":2"), "the left drafted row: " + rows);
        Check(rows.Contains("[{\"id\":\"PinHuman7\",\"name\":\"Ada\",\"foodPercent\":50},{\"id\":\"PinHuman8\",\"name\":\"Bo\",\"foodPercent\":100}]"), "the hungriest is named first: " + rows);
        Check(RowsOf(NewRead("LeftDraftedProbe")) == "[]", "nobody left drafted, no row");
    }

    private static void CheckRepeatSubdue()
    {
        Check(Decide("SubdueProbe", "LevelOf", JustBelowHalf, false) == "Minor", "below half health is minor");
        Check(Decide("SubdueProbe", "LevelOf", Half, false) == "None", "at half health it is fine");
        Check(Decide("SubdueProbe", "LevelOf", 1f, true) == "Major", "downed earlier is major whatever its health");
        object probe = ProbeWith("SubdueProbe", "Target",
            new object[] { "Attacker", PinPawn("Ada", PinPawnNumber), "Pawn", PinPawn("Raider", PinSecondPawnNumber), "Health", Hurt, "DownedBefore", true, "Level", Level("Major") });
        string rows = RowsOf(probe);
        Check(rows.Contains("\"code\":\"repeatSubdue\",\"severity\":\"major\""), "the subdue row: " + rows);
        Check(rows.Contains("{\"id\":\"PinHuman8\",\"name\":\"Raider\",\"attacker\":\"Ada\",\"health\":0.3,\"downedBefore\":true}"), "the example names target and attacker: " + rows);
    }

    private static void CheckKidnapRisk()
    {
        Check((bool)Invoke("RiMCP.Read.ThreatReadService", "IsKidnap", true, true), "a hostile carrying a colony pawn is a kidnap");
        Check(!(bool)Invoke("RiMCP.Read.ThreatReadService", "IsKidnap", false, true), "a friend carrying a colonist is a rescue");
        Check(!(bool)Invoke("RiMCP.Read.ThreatReadService", "IsKidnap", true, false), "a raider carrying its own is no kidnap");
        object probe = NewRead("KidnapProbe");
        object kidnap = NewRead("ThreatReadService+Kidnap", "Carrier", PinPawn("Raider", PinSecondPawnNumber), "Carried", PinPawn("Ada", PinPawnNumber));
        ((System.Collections.IList)probe.GetType().GetField("Found").GetValue(probe)).Add(kidnap);
        string rows = RowsOf(probe);
        Check(rows.Contains("\"code\":\"kidnapRisk\",\"severity\":\"major\"") && rows.Contains("\"name\":\"Ada\",\"carrierId\":\"PinHuman8\",\"carrier\":\"Raider\""), "the kidnap row: " + rows);
    }

    private static Building PinBuilding(string def, int number)
    {
        return new Building { def = PlainDef(def), thingIDNumber = number };
    }

    private static void CheckFuelLevel()
    {
        Check(Decide("FuelSupply", "Level", FuelToFill, FuelToFill, 1, null) == "None", "a stock that fills everything is no danger, even with one empty");
        Check(Decide("FuelSupply", "Level", 0, FuelToFill, 1, null) == "Major", "one stands empty and nothing is left to put in it");
        Check(Decide("FuelSupply", "Level", FuelToFill - 1, FuelToFill, 1, null) == "Minor", "one stands empty, and the stock can fill some of it");
        Check(Decide("FuelSupply", "Level", 0, FuelToFill, 0, LowFuelDays) == "None", "three days left is time enough");
        Check(Decide("FuelSupply", "Level", 0, FuelToFill, 0, LowFuelDays - 1f) == "Minor", "under three days is short");
        Check(Decide("FuelSupply", "Level", 0, FuelToFill, 0, null) == "None", "a stove with fuel in it does not run down by itself");
    }

    private static float? DaysToFirstOut(float stock, List<float> fuel, List<float> burned)
    {
        return (float?)Invoke("RiMCP.Read.FuelSupply", "DaysToFirstOut", stock, fuel, burned);
    }

    private static void CheckFuelDays()
    {
        var burning = new List<float> { GeneratorBurn };
        var both = new List<float> { GeneratorBurn, GeneratorBurn };
        Check(DaysToFirstOut(GeneratorBurn, burning, burning) == TwoDaysOfFuel, "a day in it and a day in stock");
        Check(DaysToFirstOut(0f, both, new List<float> { GeneratorBurn, 1f }) == 1f, "a full lamp does not keep the generator going");
        Check(DaysToFirstOut(GeneratorBurn + GeneratorBurn, new List<float> { 0f, GeneratorBurn }, both) == 1f + Half, "two share the stock once both need it");
        Check(DaysToFirstOut(GeneratorBurn, burning, new List<float> { 0f }) == null, "nothing that burns all day has no days");
    }

    private static void AddBurner(object group, params object[] fields)
    {
        ((System.Collections.IList)group.GetType().GetField("Burners").GetValue(group)).Add(NewRead("FuelProbe+Burner", fields));
    }

    // A generator with a day left and an empty stove, and no wood on the map.
    private static void CheckFuelRow()
    {
        object group = NewRead("FuelProbe+Group", "Fuel", "wood");
        AddBurner(group, "Building", PinBuilding("WoodFiredGenerator", PinPawnNumber), "Fuel", GeneratorBurn, "ToFill", FuelToFill, "BurnedPerDay", GeneratorBurn);
        AddBurner(group, "Building", PinBuilding("FueledStove", PinSecondPawnNumber), "ToFill", FuelToFill, "Empty", true);
        object probe = NewRead("FuelProbe");
        ((System.Collections.IList)probe.GetType().GetField("Groups").GetValue(probe)).Add(group);
        string row = BedRow(probe);
        Check(row.Contains("\"code\":\"fuelShort\",\"severity\":\"major\"") && row.Contains("\"count\":2"), "the fuel row: " + row);
        Check(row.Contains("need " + (FuelToFill + FuelToFill) + " to be full and the map has 0 allowed. 1 of them"), "the label counts: " + row);
        Check(row.Contains("goes out in about 1 days"), "the label says how long: " + row);
        Check(row.IndexOf("FueledStove", StringComparison.Ordinal) < row.IndexOf("WoodFiredGenerator", StringComparison.Ordinal), "the empty one is named first: " + row);
        AddBurner(group, "Building", PinBuilding("TorchLamp", PinFires), "Fuel", GeneratorBurn - 1f, "BurnedPerDay", 1f);
        row = BedRow(probe);
        Check(row.IndexOf("WoodFiredGenerator", StringComparison.Ordinal) < row.IndexOf("TorchLamp", StringComparison.Ordinal), "a generator with a day left comes before a lamp with less fuel and more days: " + row);
        SetFields(group, "Stock", FuelToFill + FuelToFill);
        Check(BedRow(probe) == "[]", "enough wood to fill both makes no row: " + BedRow(probe));
    }

    private static void CheckPowerFaults()
    {
        Func<string, object[], bool> decide = (method, args) => (bool)Invoke("RiMCP.Read.PowerReadService", method, args);
        Check(decide("LostPower", new object[] { true, false, true }), "a cooler switched on with no power has lost power");
        Check(!decide("LostPower", new object[] { true, false, false }), "a cooler the player switched off is no fault");
        Check(!decide("LostPower", new object[] { false, false, true }), "an unpowered lamp is not a temperature fault");
        Check(!decide("LostPower", new object[] { true, true, true }), "a powered cooler is fine");
        Check(decide("OutOfFuel", new object[] { true, false, true }), "a generator switched on with no fuel is out");
        Check(!decide("OutOfFuel", new object[] { false, false, true }), "an unfueled stove is not a generator");
        Check(!decide("OutOfFuel", new object[] { true, true, true }), "a fueled generator is fine");
        object probe = NewRead("PowerProbe");
        var found = (System.Collections.IList)probe.GetType().GetField("Found").GetValue(probe);
        found.Add(NewRead("PowerReadService+PowerFault", "Building", PinBuilding("Cooler", PinPawnNumber), "Code", "powerLoss"));
        found.Add(NewRead("PowerReadService+PowerFault", "Building", PinBuilding("WoodFiredGenerator", PinSecondPawnNumber), "Code", "fuelOut"));
        found.Add(NewRead("PowerReadService+PowerFault", "Building", PinBuilding("StandingLamp", PinFires), "Code", "offGrid"));
        var rows = new List<Dictionary<string, object>>();
        probe.GetType().GetMethod("AddRows").Invoke(probe, new object[] { rows });
        string summary = string.Join(" ", rows.Select(RowSummary));
        Check(summary == "powerLoss|major|1 fuelOut|major|1 offGrid|minor|1", "one row for each kind of fault: " + summary);
        Check(Json.Serialize(rows[0]["examples"]) == "[{\"id\":\"Cooler7\",\"def\":\"Cooler\"}]", "examples name the building: " + Json.Serialize(rows[0]["examples"]));
    }

    private static void CheckWorkMismatch()
    {
        Func<object[], bool> matches = args => (bool)Invoke("RiMCP.Read.MessageTemplates", "Matches", args);
        Check(matches(new object[] { "Bo failed while constructing a wall. Some resources have been wasted.", ConstructionTemplate }), "a construction failure matches its template");
        Check(!matches(new object[] { "Bo constructed a wall.", ConstructionTemplate }), "another message does not");
        Check(!matches(new object[] { "Some resources have been wasted. Bo failed while constructing a wall.", ConstructionTemplate }), "the parts must come in order");
        string named = (string)Invoke("RiMCP.Read.MessageTemplates", "NamedIn", "Annabel failed while constructing a wall.", new[] { "Ann", "Annabel", "Bo" });
        Check(named == "Annabel", "the longest name in the text is the worker: " + named);
        Func<string, string, string[], bool> mismatch = (failer, best, doers) => (bool)Invoke("RiMCP.Read.WorkFailureProbe", "Mismatch", failer, best, doers);
        Check(mismatch("Bo", "Ada", new string[0]), "a failure by someone other than the best is a mismatch");
        Check(!mismatch("Ada", "Ada", new string[0]), "the best failing is bad luck, not a mismatch");
        Check(mismatch(null, "Ada", new[] { "Ada", "Bo" }), "a poisoned meal with another cook working is a mismatch");
        Check(!mismatch(null, "Ada", new[] { "Ada" }), "only the best cooking is no mismatch");
        Check(!mismatch("Bo", null, new string[0]), "nobody capable means nobody better");
        object probe = NewRead("WorkFailureProbe");
        object failure = NewRead("WorkFailure", "Failure", "constructionFailed", "WorkType", "Construction", "Pawn", PinPawn("Bo", PinSecondPawnNumber), "Best", PinPawn("Ada", PinPawnNumber));
        ((System.Collections.IList)probe.GetType().GetField("Found").GetValue(probe)).Add(failure);
        string rows = RowsOf(probe);
        Check(rows.Contains("\"code\":\"workMismatch\",\"severity\":\"minor\""), "the mismatch row: " + rows);
        Check(rows.Contains("[{\"failure\":\"constructionFailed\",\"workType\":\"Construction\",\"pawnId\":\"PinHuman8\",\"pawn\":\"Bo\",\"bestSkilledId\":\"PinHuman7\",\"bestSkilled\":\"Ada\"}]"), "the example names the pawn, the work and the best: " + rows);
    }

    private static void CheckSkillSuggestions()
    {
        Func<object[], object> reason = args => Invoke("RiMCP.Read.WorkSkill", "SuggestionReason", args);
        Check((string)reason(new object[] { false, 0, 0f, Skilled }) == "uncovered", "uncovered work goes to the best");
        Check((string)reason(new object[] { false, 1, Skilled, FarBetter }) == "betterSkilled", "four levels better is worth a suggestion");
        Check(reason(new object[] { false, 1, Skilled, NearlyFarBetter }) == null, "under four levels better is not");
        Check(reason(new object[] { true, 1, FarBetter, FarBetter }) == null, "the best already doing it needs nothing");
        Func<int, bool, bool> covers = (priority, manual) => (bool)Invoke("RiMCP.Read.WorkSkill", "Covers", priority, manual);
        Check(covers(LastCoveringPriority, true) && !covers(LastCoveringPriority + 1, true), "with manual priorities only the first two cover the work");
        Check(covers(UnnumberedPriority, false), "without them the game gives every active work the same number, and it covers");
        Check(!covers(0, false) && !covers(0, true), "work that is off never covers");
    }

    private static void CheckBillSkillFloor()
    {
        var range = new IntRange(SkillFloor, SkillCeiling);
        Func<int[], bool> excludes = levels => (bool)Invoke("RiMCP.Read.BillSkillProbe", "ExcludesAll", range, levels.ToList());
        Check(excludes(new[] { LowSkill, SkillFloor - 1 }), "every worker below the floor is left out");
        Check(!excludes(new[] { LowSkill, SkillFloor }), "one worker at the floor can do it");
        Check(!excludes(new int[0]), "no workers is the noWorker blocker, not this row");
        object probe = NewRead("BillSkillProbe");
        object bill = NewRead("BillSkillProbe+SkillFloorBill", "Label", "Make simple meal", "WorkType", "Cooking", "Skill", "Cooking", "Range", range,
            "Workers", new List<Pawn> { PinPawn("Bo", PinSecondPawnNumber) }, "Levels", new List<int> { LowSkill });
        ((System.Collections.IList)probe.GetType().GetField("Found").GetValue(probe)).Add(bill);
        string rows = RowsOf(probe);
        Check(rows.Contains("\"code\":\"billSkillFloor\",\"severity\":\"minor\""), "the bill skill row: " + rows);
        Check(rows.Contains("{\"label\":\"Make simple meal\",\"workType\":\"Cooking\",\"skill\":\"Cooking\",\"skillRange\":{\"min\":6,\"max\":20},\"workers\":[{\"name\":\"Bo\",\"level\":3}]}"), "the example names the range and each worker's level: " + rows);
    }

    // A probe's row joins the snapshot's rows, and the digest names it briefly.
    private static void CheckProbeDigest()
    {
        object snapshot = NewRead("DangerSnapshot");
        object probe = NewRead("MedicineProbe", "Medicine", 0, "Colonists", 2, "NeedTending", 1);
        ((System.Collections.IList)snapshot.GetType().GetField("Probes").GetValue(snapshot)).Add(probe);
        string brief = Json.Serialize(snapshot.GetType().GetMethod("ProbeSummary").Invoke(snapshot, null));
        Check(brief == "[{\"code\":\"medicineDays\",\"severity\":\"major\",\"count\":0}]", "the digest names the probe's row: " + brief);
        Check(RowsJson(snapshot).Contains("\"code\":\"medicineDays\""), "the probe's row is among the danger rows");
        Check(snapshot.GetType().GetMethod("ProbeSummary").Invoke(NewRead("DangerSnapshot"), null) == null, "no probe rows, nothing in the digest");
    }
}
