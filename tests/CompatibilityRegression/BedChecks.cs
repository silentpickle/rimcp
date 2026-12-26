using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

// Which beds have room for whom, on plain facts about each bed. Reading those facts from a real bed (its cell, fire,
// vacuum and who lies in it), and the game's own answer for one pawn, need a map with rooms and the game's mod list, so
// they stay with the live checks in docs/verification.md.
internal static partial class Program
{
    private const string BedReadType = "RiMCP.Read.BedRead";
    private const int DoubleSlots = 2;

    private static readonly string[] SleeperKinds = { "colonist", "slave", "prisoner", "baby", "animal", "patient" };

    private static void RegisterBedChecks()
    {
        Test("BD1_newcomer_beds", CheckNewcomerBeds);
        Test("BD2_captive_beds", CheckCaptiveBeds);
        Test("BD3_unusable_beds", CheckUnusableBeds);
        Test("BD4_patient_slots", CheckPatientSlots);
        Test("BD5_baby_beds", CheckBabyBeds);
        Test("BD6_animal_beds", CheckAnimalBeds);
        Test("BD7_casket_kinds", CheckCasketKinds);
        Test("BD8_every_kind", CheckEveryKind);
        Test("BD9_owner_type", CheckOwnerType);
    }

    // A bed for this kind of owner; what isn't named is an unowned, empty single.
    private static object BedOf(string owner, params object[] changed)
    {
        object facts = NewRead("BedFacts", "For", owner, "Slots", 1, "OwnerSlots", 1);
        SetFields(facts, changed);
        return facts;
    }

    private static object DoubleOf(string owner, params object[] changed)
    {
        object facts = BedOf(owner, "Slots", DoubleSlots, "OwnerSlots", DoubleSlots);
        SetFields(facts, changed);
        return facts;
    }

    private static int? FreePlaces(object bed)
    {
        return (int?)Invoke(BedReadType, "Free", bed);
    }

    // The kinds the bed has room for, with commas.
    private static string Welcome(object bed)
    {
        return string.Join(",", SleeperKinds.Where(kind => (bool)Invoke(BedReadType, "Welcomes", kind, bed)).ToArray());
    }

    // The first colonist to lie down makes the bed theirs, so a double is no better than a single.
    private static void CheckNewcomerBeds()
    {
        Check(FreePlaces(BedOf("colonist")) == 1, "an unowned single");
        Check(FreePlaces(DoubleOf("colonist")) == 1, "an unowned double takes one stranger, not two");
        Check(FreePlaces(DoubleOf("colonist", "Owners", 1)) == 0, "beside an owner only a partner sleeps");
        Check(FreePlaces(DoubleOf("colonist", "Occupants", 1)) == 1, "the other half of an unowned double");
        Check(FreePlaces(BedOf("colonist", "Occupants", 1)) == 0, "an unowned single that someone lies in");
    }

    // Slaves and prisoners share with anyone.
    private static void CheckCaptiveBeds()
    {
        foreach (string captive in new[] { "slave", "prisoner" })
        {
            Check(FreePlaces(DoubleOf(captive)) == DoubleSlots, captive + "s fill a double");
            Check(FreePlaces(DoubleOf(captive, "Owners", 1)) == 1, "half a double is left for " + captive + "s");
            Check(FreePlaces(DoubleOf(captive, "Owners", DoubleSlots)) == 0, "a double with two " + captive + "s is full");
            Check(FreePlaces(DoubleOf(captive, "Owners", 1, "Occupants", DoubleSlots)) == 0, "no place to lie for " + captive + "s");
            Check(FreePlaces(DoubleOf(captive, "OwnerSlots", 1)) == 1, "a mod's wide bed for one " + captive);
        }
    }

    private static void CheckUnusableBeds()
    {
        foreach (string owner in new[] { "colonist", "slave", "prisoner", "animal" })
        {
            Check(FreePlaces(BedOf(owner, "Unusable", true)) == 0, "a burning, airless or cell-less bed for a " + owner);
            Check(FreePlaces(BedOf(owner, "Unusable", true, "Medical", true)) == 0, "the same as a medical bed for a " + owner);
        }
    }

    // A medical bed has no owners: only who lies in it counts.
    private static void CheckPatientSlots()
    {
        Check(FreePlaces(DoubleOf("colonist", "Medical", true)) == DoubleSlots, "an empty double");
        Check(FreePlaces(DoubleOf("colonist", "Medical", true, "Occupants", 1)) == 1, "with one patient");
        Check(FreePlaces(DoubleOf("colonist", "Medical", true, "Occupants", DoubleSlots)) == 0, "with two");
        Check(FreePlaces(DoubleOf("colonist", "Medical", true, "OwnerSlots", 0)) == DoubleSlots, "owner slots don't matter");
    }

    private static void CheckBabyBeds()
    {
        CheckGolden(Welcome(BedOf("colonist", "Babies", true)), "baby", "a crib");
        CheckGolden(Welcome(BedOf("colonist", "Babies", true, "Owners", 1)), "", "someone's crib");
        CheckGolden(Welcome(BedOf("colonist")), "colonist,baby", "a colonist's bed holds a baby too");
        CheckGolden(Welcome(BedOf("colonist", "Babies", true, "Medical", true)), "", "a medical crib is for no kind");
    }

    // A pet's basket stays its own while it is out.
    private static void CheckAnimalBeds()
    {
        CheckGolden(Welcome(BedOf("animal")), "animal", "an empty basket");
        CheckGolden(Welcome(BedOf("animal", "Owners", 1)), "", "a pet's own");
        CheckGolden(Welcome(BedOf("animal", "Occupants", 1)), "", "one in use");
        CheckGolden(Welcome(BedOf("animal", "Medical", true)), "", "a medical basket is not for people");
    }

    private static void CheckCasketKinds()
    {
        object casket = BedOf("colonist", "Deathrest", true);
        Check(FreePlaces(casket) == null, "a deathrest casket counts no places");
        CheckGolden(Welcome(casket), "", "a deathrest casket");
    }

    // Every kind of sleeper against every kind of bed.
    private static void CheckEveryKind()
    {
        var beds = new List<string>();
        foreach (string owner in new[] { "colonist", "slave", "prisoner", "animal" })
        {
            beds.Add(owner + "=" + Welcome(BedOf(owner)));
            beds.Add(owner + " medical=" + Welcome(BedOf(owner, "Medical", true)));
        }
        const string expected = "colonist=colonist,baby | colonist medical=patient | slave=slave | slave medical= | prisoner=prisoner | prisoner medical= | animal=animal | animal medical=";
        CheckGolden(string.Join(" | ", beds.ToArray()), expected, "kinds by bed");
        string[] table = ((System.Collections.IDictionary)mod.GetType(BedReadType, true).GetField("Kinds", Static).GetValue(null)).Keys.Cast<string>().ToArray();
        string[] offered = (string[])mod.GetType("RiMCP.Shared.ReadShape", true).GetField("SleeperKinds", Static).GetValue(null);
        CheckGolden(string.Join(",", offered), string.Join(",", table), "the kinds freeFor offers");
        CheckGolden(string.Join(",", table), string.Join(",", SleeperKinds), "the kinds checked here");
    }

    private static void CheckOwnerType()
    {
        Func<BedOwnerType, bool, string> type = (owner, humanlike) =>
        {
            var bed = (Building_Bed)FormatterServices.GetUninitializedObject(typeof(Building_Bed));
            bed.def = PlainDef("Bed");
            bed.def.building = new BuildingProperties { bed_humanlike = humanlike };
            SetSightField(bed, "forOwnerType", owner);
            return (string)Invoke(BedReadType, "OwnerType", bed);
        };
        CheckGolden(type(BedOwnerType.Colonist, true) + "," + type(BedOwnerType.Slave, true) + "," + type(BedOwnerType.Prisoner, true), "colonist,slave,prisoner", "a bed for people");
        CheckGolden(type(BedOwnerType.Colonist, false), "animal", "an animal's bed, which the game calls a colonist's");
    }
}
