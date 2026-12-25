using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

// Installing and moving buildings, and the settings and orders of the Animals, Prisoner, Slave and caravan tabs:
// the rules that take plain values. Reading them from a pawn or a building can only be checked live.
internal static partial class Program
{
    private const string MoveRulesType = "RiMCP.Command.MoveRules";

    private static void RegisterPlacingChecks()
    {
        Test("PL1_move_refusals", CheckMoveRefusals);
        Test("PL2_move_fields", CheckMoveFields);
        Test("PL3_move_costs", CheckMoveCosts);
        Test("PL4_moved_routes", CheckMovedBuildingOpensItsCells);
        Test("PL5_animal_settings", CheckAnimalSettings);
        Test("PL6_slave_settings", CheckSlaveSettings);
        Test("PL7_slaughter_limits", CheckSlaughterLimits);
        Test("PL8_accept_first", CheckConsentText);
        Test("PL9_banish_rules", CheckBanishRules);
        Test("PL10_gear_arguments", CheckGearArguments);
        Test("PL11_gear_hooks", CheckGearHooks);
        Test("PL12_held_settings", CheckHeldSettings);
        Test("PL13_kinds_listed", CheckKindsListed);
        Test("PL14_big_herd", CheckBigHerd);
    }

    private static string MoveRefusal(bool packed, bool minifiable, bool ours)
    {
        return (string)Invoke(MoveRulesType, "Refusal", "Bed", packed, minifiable, ours);
    }

    private static void CheckMoveRefusals()
    {
        Check(MoveRefusal(true, false, false) == null, "a packed item can be installed whoever made it");
        Check(MoveRefusal(false, true, true) == null, "the colony's own building can move");
        Check(MoveRefusal(false, false, true).Contains("cannot be packed up"), "a wall cannot move, even the colony's");
        Check(MoveRefusal(false, true, false).Contains("does not belong"), "another faction's bed cannot move");
        CheckGolden((string)Invoke(MoveRulesType, "InOwnWay", "Space already occupied.", "Blueprint_Install7", 12, 9),
            "Space already occupied. It is already ordered to 12,9, which may be what is in the way: cancel Blueprint_Install7 with designate first.",
            "an earlier order is named");
    }

    private static void CheckMoveFields()
    {
        Func<string, string, string, string> extra = (def, stuff, shape) => (string)Invoke(MoveRulesType, "ExtraField", def, stuff, shape, null);
        Check(extra(null, " ", null) == null, "thingId alone is enough");
        Check(extra("Bed", "Steel", "line").Contains("leave out def"), "def comes first");
        Check(extra(null, "Steel", null).Contains("leave out stuff") && extra(null, null, "line").Contains("leave out shape"), "each field is named");
        Check(((string)Invoke(MoveRulesType, "ExtraField", null, null, null, "Dominion")).Contains("leave out ideoligion"), "a standing building keeps its ideoligion");
        Func<string, string> repeated = ids => (string)Invoke(MoveRulesType, "Repeated", (object)ids.Split('|').Select(id => id.Length == 0 ? null : id));
        Check(repeated("Bed1|||Bed2") == null, "placements without a thingId repeat nothing");
        Check(repeated("Bed1|Bed2| Bed1") == "Bed1", "the same building twice is caught");
        object twice = Entry(null, 1, 1);
        SetProps(twice, "ThingId", "Bed1");
        object again = Entry(null, 2, 1);
        SetProps(again, "ThingId", "Bed1");
        ExpectCommandError(BadRequest400, () => Invoke(BuildServiceType, "Expand", Plan(twice, again)));
        object shaped = Entry("Bed", 1, 1);
        SetProps(shaped, "ThingId", "Bed1");
        ExpectCommandError(BadRequest400, () => Invoke(BuildServiceType, "Expand", Plan(shaped)));
    }

    // A move costs nothing, and the plan's preview says so without asking the game for its price.
    private static void CheckMoveCosts()
    {
        Type type = mod.GetType("RiMCP.Command.MovePlacement", true);
        object move = FormatterServices.GetUninitializedObject(type);
        Check(((List<ThingDefCountClass>)type.GetMethod("Cost").Invoke(move, null)).Count == 0, "a move needs no material");
        Check(type.GetMethod("Unavailable").Invoke(move, new object[] { null }) == null, "and no research");
    }

    // The cells a moved building leaves are open again, whether it was a door or closed them.
    private static void CheckMovedBuildingOpensItsCells()
    {
        const int Width = 10;
        Map map = PlaceMap();
        Func<ThingDef, bool[]> left = def =>
        {
            var building = (Building)FormatterServices.GetUninitializedObject(typeof(Building));
            building.def = def;
            typeof(Thing).GetField("positionInt", PlaceInstance).SetValue(building, new IntVec3(1, 0, 1));
            typeof(Thing).GetField("rotationInt", PlaceInstance).SetValue(building, Rot4.North);
            var open = new bool[Width * Width];
            Invoke("RiMCP.Command.PlannedRoutes", "OpenLeft", open, map, building);
            return open;
        };
        Check(left(PlaceWallDef()).Count(cell => cell) == 1 && left(PlaceWallDef())[Width + 1], "a machine leaves its cell open");
        Check(!left(PlaceDef("Bed", "bed", typeof(Building))).Any(cell => cell), "a bed closed nothing, so nothing changes");
    }

    private const string AnimalKinds = "master,followDrafted,followFieldwork,animalDig,animalForage,autoSlaughter";
    private const string LimitsType = "RiMCP.Command.AutoSlaughterLimits";

    private static string OpenAnimalSettings(params string[] flags)
    {
        object animal = Standing("Animal,Flesh,HasSettings".Split(',').Concat(flags).ToArray());
        return string.Join(",", AnimalKinds.Split(',').Where(kind => Invoke(SettingRules, "Refusal", kind, animal) == null).ToArray());
    }

    private static void CheckAnimalSettings()
    {
        CheckGolden(OpenAnimalSettings("OfColony", "KnowsObedience", "AutoSlaughters"), "master,followDrafted,followFieldwork,autoSlaughter", "an obedient dog");
        CheckGolden(OpenAnimalSettings("OfColony", "KnowsDig", "KnowsForage", "AutoSlaughters"), "animalDig,animalForage,autoSlaughter", "an animal that only digs and forages");
        CheckGolden(OpenAnimalSettings("OfColony"), "", "a dryad that has learned nothing");
        CheckGolden(OpenAnimalSettings("KnowsObedience", "AutoSlaughters"), "", "another faction's animal");
        Check(((string)Invoke(SettingRules, "Refusal", "master", Standing("Animal", "OfColony"))).Contains("has not learned obedience"), "a refusal says what to teach");
        Check(((string)Invoke(SettingRules, "Refusal", "animalDig", HumanStanding("OfColony", "KnowsDig"))).Contains("only for the colony's animals"), "a person does not dig as an animal");
    }

    private static void CheckSlaveSettings()
    {
        Check(Invoke(SettingRules, "Refusal", "slaveInteraction", HumanStanding("OfColony", "Slave")) == null, "a slave has a slave mode");
        Check(Invoke(SettingRules, "Refusal", "slaveInteraction", HumanStanding("OfColony", "Prisoner")) != null, "a prisoner does not");
        Func<string, string, string> batch = (kind, mode) => (string)Invoke(PrisonerService, "BatchRefusal", null, "colony", kind, mode);
        Check(batch("slaveInteraction", "Suppress") == null, "slaves can be set to Suppress together");
        Check(batch("slaveInteraction", "Execute") != null && batch("slaveInteraction", "emancipate") != null, "killing or freeing one is one at a time");
    }

    private static object Limits(int? total, int? males, bool? pregnant)
    {
        object limits = Activator.CreateInstance(mod.GetType(LimitsType, true));
        SetProps(limits, "Total", total, "Males", males, "Pregnant", pregnant);
        return limits;
    }

    private static void CheckBigHerd()
    {
        const int Named = 20;
        const int Herd = 60;
        Func<int, string> refusal = count => (string)Invoke(PrisonerService, "SlaughterAtOnce", (object)Enumerable.Range(1, count).Select(number => "Chicken " + number).ToArray());
        Check(refusal(Named).EndsWith("Chicken 20.", StringComparison.Ordinal), "a small herd is named in full: " + refusal(Named));
        Check(refusal(Named + 1).Contains("21 animals") && refusal(Named + 1).EndsWith("Chicken 20 and 1 more.", StringComparison.Ordinal), "past that the rest are counted: " + refusal(Named + 1));
        var reply = new Dictionary<string, object>();
        Invoke(PrisonerService, "AddMarked", reply, Enumerable.Repeat((Pawn)null, Herd).ToList(), (Func<Pawn, object>)(pawn => "a chicken"));
        Check((int)reply["toSlaughterCount"] == Herd && ((object[])reply["toSlaughter"]).Length == Named, "the reply counts the herd and names the first");
    }

    private static void CheckSlaughterLimits()
    {
        const int Kept = 4;
        const int Males = 1;
        const int BelowNone = -2;
        Func<object, string> invalid = limits => (string)Invoke(LimitsType, "Invalid", limits);
        Check(invalid(null) != null && invalid(Limits(null, null, null)) != null, "a call must change something");
        Check(invalid(Limits(BelowNone, null, null)) != null, "nothing below -1");
        Check(invalid(Limits(AutoSlaughterConfig.NoLimit, 0, null)) == null && invalid(Limits(null, null, true)) == null, "no limit, zero and a lone checkbox are fine");
        var config = new AutoSlaughterConfig { maxMales = Kept, allowSlaughterBonded = true, uiMaxTotalBuffer = "9" };
        object previous = Invoke(LimitsType, "Of", config);
        object wanted = previous.GetType().GetMethod("With").Invoke(previous, new[] { Limits(null, Males, true) });
        Check(!(bool)wanted.GetType().GetMethod("Same").Invoke(wanted, new[] { previous }), "a change is seen");
        Check((bool)previous.GetType().GetMethod("Same").Invoke(previous, new[] { Invoke(LimitsType, "Of", config) }), "and no change is too");
        wanted.GetType().GetMethod("Write").Invoke(wanted, new object[] { config });
        object now = Invoke(LimitsType, "Of", config);
        CheckGolden(Json.Serialize(now.GetType().GetMethod("Describe").Invoke(now, null)),
            "{\"total\":-1,\"males\":1,\"malesYoung\":-1,\"females\":-1,\"femalesYoung\":-1,\"pregnant\":true,\"bonded\":true}",
            "only what was asked changes");
        Check(typeof(AutoSlaughterConfig).GetField("uiMaxTotalBuffer").GetValue(config) == null, "the window's typed text goes with the old value");
        object none = Invoke(LimitsType, "Of", new AutoSlaughterConfig());
        Check(none.GetType().GetMethod("DescribeIfAny").Invoke(none, null) == null, "a species without limits shows none");
    }

    private static void CheckConsentText()
    {
        CheckGolden((string)Invoke("RiMCP.Command.Consent", "Ask", "A warden will kill Ana."), "A warden will kill Ana. Send accept: true to go ahead.", "the question names the argument");
        Invoke("RiMCP.Command.Consent", "Require", true, "x");
        ExpectCommandError(Conflict, () => Invoke("RiMCP.Command.Consent", "Require", false, "x"));
        ExpectCommandError(Conflict, () => Invoke("RiMCP.Command.Consent", "Require", null, "x"));
    }

    private static string BanishRefusal(params string[] flags)
    {
        return (string)Invoke(SettingRules, "Refusal", "banish", HumanStanding(flags.Concat("OfColony,Colonist".Split(',')).ToArray()));
    }

    private static void CheckBanishRules()
    {
        Check(BanishRefusal("FreeOnMap") == null, "a free colonist on a map can be banished");
        Check(BanishRefusal("FreeOnMap", "Downed").Contains("downed") && BanishRefusal("FreeOnMap", "Lodger").Contains("lodger"), "not when downed, nor a lodger");
        Check(BanishRefusal("InCaravan", "Downed") == null, "a caravan can leave anyone behind, downed or not");
        Check(BanishRefusal("InCaravan", "LastCaravanOwner").Contains("lead"), "but not the last who can lead it");
        Check(Invoke(SettingRules, "Refusal", "banish", Standing("Animal", "OfColony", "InCaravan")) == null, "animals too, from a caravan");
        Check(Invoke(SettingRules, "Refusal", "banish", Standing("Animal", "OfColony")) != null, "but not on a map");
        Check(Invoke(PrisonerService, "BatchRefusal", null, "colonists", "banish", null) != null, "one pawn at a time");
    }

    private static string ValidateGear(string action, string pawnId, string thing)
    {
        object body = Activator.CreateInstance(CommandType("CaravanOrders+OrderBody"));
        SetProps(body, "Action", action, "PawnId", pawnId, "Thing", thing, "ExpectedLoadId", "load-1");
        return (string)Invoke(CaravanOrdersType, "Validate", body);
    }

    private static void CheckGearArguments()
    {
        Check(ValidateGear("equip", "Human1", "Gun_Revolver2") == null, "equip takes a member and a thing");
        Check(ValidateGear("equip", null, "Gun_Revolver2") != null && ValidateGear("equip", "Human1", " ") != null, "and needs both");
        Check(ValidateGear("unequip", null, "Gun_Revolver2") == null, "unequip takes the thing");
        Check(ValidateGear("unequip", "Human1", "Gun_Revolver2") != null && ValidateGear("unequip", null, null) != null, "and only that");
        Check(ValidateGear("pause", null, "Gun_Revolver2") != null && ValidateGear("stop", "Human1", null) != null, "nothing else takes them");
    }

    // The Gear tab's private members the tool lets go of an item with.
    private static void CheckGearHooks()
    {
        foreach (string hook in "Dragged,DropOnPawn,DropOnCargo,ShowsWeapon".Split(','))
        {
            Check(CommandType("CaravanGear").GetField(hook, Static).GetValue(null) != null, hook + " is not in this game");
        }
    }

    private static void CheckHeldSettings()
    {
        Func<string, object, bool> takes = (kind, pawn) => Invoke(SettingRules, "Refusal", kind, pawn) == null;
        object entity = Standing("OnPlatform", "HasSettings");
        Check(takes("containment", entity) && takes("extractBioferrite", entity) && !takes("babyFeeder", entity), "an entity on a platform");
        object baby = HumanStanding("OfColony", "Colonist", "Baby", "Suckles");
        Check(Invoke(PrisonerService, "BatchRefusal", null, "held", "containment", "Release") != null, "letting entities loose is one at a time");
        Check(Invoke(PrisonerService, "BatchRefusal", null, "held", "containment", "Study") == null, "studying them is not");
        Check(takes("babyFeeder", baby) && takes("babyFood", baby) && !takes("containment", baby), "a baby");
    }

    // Every kind the tool offers has a handler and a rule, and the other way round.
    private static void CheckKindsListed()
    {
        var handled = (string[])mod.GetType(PrisonerService, true).GetProperty("KindNames", Static).GetValue(null);
        var schema = Field<Dictionary<string, object>>(Tool("set_pawn_assignment"), "InputSchema");
        var kind = (Dictionary<string, object>)((Dictionary<string, object>)schema["properties"])["assignmentKind"];
        string[] offered = ((System.Collections.IEnumerable)kind["enum"]).Cast<string>().ToArray();
        CheckGolden(string.Join(",", offered), string.Join(",", handled), "the kinds offered and handled");
        foreach (string name in handled.Where(name => name != "policy"))
        {
            Invoke(SettingRules, "Refusal", name, HumanStanding());
        }
    }
}
