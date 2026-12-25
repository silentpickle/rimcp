using System;
using System.Collections.Generic;
using System.Linq;
using Verse;

// Danger rows for what a colony could lose without being told: a pawn bleeding on its feet,
// mechs that cannot recharge, and no research project chosen.
internal static partial class Program
{
    private const int HalfDayTicks = 30000;
    private const float LowMechEnergy = 0.1f;
    private const float MechShutdownEdge = 0.15f;
    // A human's comfortable temperatures, unclothed.
    private static readonly FloatRange ComfortableSleep = new FloatRange(16f, 26f);
    private const float HotBedroom = 42f;
    private const float HotCorridor = 55.4f;

    private static void RegisterDangerGapChecks()
    {
        Test("DG1_bleed_level", CheckBleedLevel);
        Test("DG2_bleed_row", CheckBleedRow);
        Test("DG3_charger_reason", CheckChargerReason);
        Test("DG4_mech_reason", CheckMechReason);
        Test("DG5_charge_row", CheckChargeRow);
        Test("DG6_research_row", CheckResearchRow);
        Test("DG7_bed_comfort", CheckBedComfort);
        Test("DG8_bed_row", CheckBedRow);
    }

    private static void CheckBleedLevel()
    {
        Check(LevelOf("BleedLevel", DayTicks - 1) == "Major", "bleeding to death within a day is major");
        Check(LevelOf("BleedLevel", DayTicks) == "Minor", "a whole day away is minor");
        Check(LevelOf("BleedLevel", new object[] { null }) == "Minor", "bleeding that will not kill is minor");
    }

    private static void CheckBleedRow()
    {
        object snapshot = NewRead("DangerSnapshot");
        AddPrivate(snapshot, "bleeders", "Bleeder", "Pawn", PinPawn("Scratched", PinPawnNumber), "TicksLeft", null);
        AddPrivate(snapshot, "bleeders", "Bleeder", "Pawn", PinPawn("Jesse", PinSecondPawnNumber), "Downed", true, "TicksLeft", HalfDayTicks);
        string rows = RowsJson(snapshot);
        Check(rows.Contains("\"code\":\"bleeding\",\"severity\":\"major\""), "the soonest to die sets the level: " + rows);
        Check(rows.IndexOf("Jesse", StringComparison.Ordinal) < rows.IndexOf("Scratched", StringComparison.Ordinal), "the soonest to die is named first: " + rows);
        Check(rows.Contains("\"downed\":true,\"ticksToBleedOut\":" + HalfDayTicks), "the row says how long is left: " + rows);
    }

    private static void CheckResearchRow()
    {
        Check(RowSummary(ProbeRows("ResearchProbe", "NoProject", true).Single()) == "noResearchProject|minor|1", "no project chosen makes a row");
        Check(ProbeRows("ResearchProbe").Count == 0, "a project chosen, or nothing to study, makes none");
    }

    private static float OutsideComfort(float temperature)
    {
        return (float)Invoke("RiMCP.Read.SleepComfort", "Outside", temperature, ComfortableSleep);
    }

    private static void CheckBedComfort()
    {
        Check(OutsideComfort(ComfortableSleep.min) == 0f && OutsideComfort(ComfortableSleep.max) == 0f, "both edges of the range are comfortable");
        Check(OutsideComfort(ComfortableSleep.max + 1f) == 1f, "a degree over is a degree outside");
        Check(OutsideComfort(ComfortableSleep.min - 1f) == 1f, "a degree under is a degree outside");
    }

    private static void CheckBedRow()
    {
        object probe = NewRead("SleepTemperatureProbe");
        AddPrivate(probe, "Found", "BadBed", "Sleeper", PinPawn("Warm", PinPawnNumber), "Temperature", ComfortableSleep.max + 1f, "Comfortable", ComfortableSleep);
        AddPrivate(probe, "Found", "BadBed", "Sleeper", PinPawn("Baked", PinSecondPawnNumber), "Temperature", HotBedroom, "Comfortable", ComfortableSleep);
        string row = BedRow(probe);
        Check(row.Contains("\"code\":\"uncomfortableBeds\",\"severity\":\"minor\"") && row.Contains("\"count\":2"), "the bed row: " + row);
        Check(row.IndexOf("Baked", StringComparison.Ordinal) < row.IndexOf("Warm", StringComparison.Ordinal), "the worst bed is named first: " + row);
        Check(row.Contains("\"bedTemperatureC\":42,\"comfortableC\":{\"min\":16,\"max\":26}"), "the bed and what suits its owner: " + row);
        Check(!row.Contains("indoorCoolers\":["), "no cooler to blame, none named: " + row);
        AddPrivate(probe, "Coolers", "IndoorCooler", "Cooler", PinBuilding("Cooler", PinPawnNumber), "ExhaustTemperature", HotCorridor);
        Check(BedRow(probe).Contains("\"exhaustTemperatureC\":55"), "the cooler heating the room is named: " + BedRow(probe));
        Check(ProbeRows("SleepTemperatureProbe").Count == 0, "comfortable beds make no row");
    }

    private static string BedRow(object probe)
    {
        var rows = new List<Dictionary<string, object>>();
        probe.GetType().GetMethod("AddRows").Invoke(probe, new object[] { rows });
        return Json.Serialize(rows);
    }

    private static string ChargerReason(params object[] changed)
    {
        object facts = NewRead("ChargerFacts", "Powered", true, "InArea", true, "Reachable", true, "Reservable", true);
        SetFields(facts, changed);
        return (string)Invoke("RiMCP.Read.MechCharging", "ChargerBlock", facts);
    }

    private static string FromChargers(params string[] blocks)
    {
        return (string)Invoke("RiMCP.Read.MechCharging", "FromChargers", new object[] { blocks });
    }

    private static void CheckChargerReason()
    {
        Check(ChargerReason() == null, "nothing stops a working recharger");
        Check(ChargerReason("FullOfWaste", true, "Powered", false) == "fullOfWastepacks", "a full recharger is full before it is unpowered");
        Check(ChargerReason("Powered", false) == "noPower", "an unpowered recharger");
        Check(ChargerReason("InArea", false, "Forbidden", true) == "outsideAllowedArea", "the area is why the game calls it forbidden");
        Check(ChargerReason("Forbidden", true) == "forbidden", "a forbidden recharger");
        Check(ChargerReason("Reachable", false) == "unreachable", "a walled-off recharger");
        Check(ChargerReason("InUse", true) == "inUse", "a busy recharger");
        Check(ChargerReason("Reservable", false) == "reserved", "a reserved recharger");
        Check(FromChargers() == "noRecharger", "none for its kind");
        Check(FromChargers("fullOfWastepacks", null) == "rechargerFree", "one free recharger is enough");
        Check(FromChargers("fullOfWastepacks", "fullOfWastepacks", "inUse") == "waitingForRecharger", "a busy one will come free");
        Check(FromChargers("noPower", "fullOfWastepacks", "fullOfWastepacks") == "fullOfWastepacks", "the commonest fault is the reason");
    }

    private static object MechFacts(float energy, params object[] changed)
    {
        object facts = NewRead("MechChargeFacts", "Controlled", true, "WorkMode", "Work", "Energy", energy, "ChargeBelow", Half, "HasRange", true);
        SetFields(facts, changed);
        return facts;
    }

    private static bool NeedsCharge(object facts)
    {
        return (bool)Invoke("RiMCP.Read.MechCharging", "NeedsCharge", facts);
    }

    private static string MechReason(object facts)
    {
        return (string)Invoke("RiMCP.Read.MechCharging", "MechBlock", facts);
    }

    private static void CheckMechReason()
    {
        Check(NeedsCharge(MechFacts(JustBelowHalf)), "below its group's range a mech needs to recharge");
        Check(!NeedsCharge(MechFacts(Half)), "at the range it does not");
        Check(!NeedsCharge(MechFacts(LowMechEnergy, "Charging", true)), "a mech on a recharger is seen to");
        Check(NeedsCharge(MechFacts(LowMechEnergy, "ChargeBelow", 0f)), "a low mech is named though its group would not send it");
        Check(!NeedsCharge(MechFacts(JustBelowHalf, "ChargeBelow", 1f, "HasRange", false)), "without a group's range a mech short of full is not low");
        Check(NeedsCharge(MechFacts(LowMechEnergy, "ChargeBelow", 1f, "HasRange", false)), "but one under the low mark is");
        Check(MechReason(MechFacts(LowMechEnergy)) == null, "nothing stops a mech at work from going");
        Check(MechReason(MechFacts(LowMechEnergy, "ChargeBelow", 0f)) == "aboveGroupChargeRange", "its group's range keeps it away");
        Func<string, string, string> reason = (mech, charger) => (string)Invoke("RiMCP.Read.MechCharging", "Reason", mech, charger);
        Check(reason(null, "noPower") == "noPower", "with nothing in its orders the recharger is the reason");
        Check(reason("aboveGroupChargeRange", "rechargerFree") == "aboveGroupChargeRange", "a mech at work above its range is as it should be");
        Check(reason("aboveGroupChargeRange", "fullOfWastepacks") == "fullOfWastepacks", "a lasting fault is named before the mech drops below its range");
        Check(reason("escortMode", "fullOfWastepacks") == "escortMode", "other orders come before the recharger");
        Check(MechReason(MechFacts(LowMechEnergy, "WorkMode", "Escort")) == "escortMode", "Escort never sends a mech to recharge");
        Check(MechReason(MechFacts(LowMechEnergy, "WorkMode", "SelfShutdown")) == "dormantMode", "a dormant mech stays put");
        Check(MechReason(MechFacts(LowMechEnergy, "Drafted", true, "WorkMode", "Escort")) == "drafted", "the draft comes first");
    }

    private static List<Dictionary<string, object>> ChargeRows(float energy)
    {
        object probe = NewRead("MechChargeProbe");
        object problem = NewRead("ChargeProblem", "Pawn", PinPawn("Militor 1", PinPawnNumber), "Energy", energy, "Why", "fullOfWastepacks");
        ((System.Collections.IList)probe.GetType().GetField("Found").GetValue(probe)).Add(problem);
        var rows = new List<Dictionary<string, object>>();
        probe.GetType().GetMethod("AddRows").Invoke(probe, new object[] { rows });
        return rows;
    }

    private static void CheckChargeRow()
    {
        Check(RowSummary(ChargeRows(LowMechEnergy).Single()) == "mechsNotCharging|major|1", "a mech near shutdown is major");
        Check(RowSummary(ChargeRows(MechShutdownEdge).Single()) == "mechsNotCharging|minor|1", "above that it is minor");
        Check(Json.Serialize(ChargeRows(LowMechEnergy)).Contains("\"why\":\"fullOfWastepacks\""), "the row says why");
        Check(ProbeRows("MechChargeProbe").Count == 0, "no mechs in trouble, no row");
        var full = new List<Thing> { new Thing { def = PlainDef("PinRecharger"), thingIDNumber = PinPawnNumber } };
        Check(RowSummary(ProbeRows("MechChargeProbe", "FullRechargers", full).Single()) == "rechargersFull|minor|1", "a full recharger is named before any mech is low");
    }
}
