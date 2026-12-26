using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using RimWorld;

// Which settings set_pawn_assignment takes for each kind of pawn, and what the reply says of an allowed area the
// game is not applying. The rules take plain values; reading them from a pawn can only be checked live.
internal static partial class Program
{
    private const string SettingRules = "RiMCP.Command.PawnSettingRules";
    private const string StandingType = "RiMCP.Command.PawnStanding";
    private const string AllSettings = "schedule,apparel policy,food policy,drug policy,reading policy,medicalCare,selfTend,hostilityResponse,allowedArea,carryMedicine,clearForcedApparel";

    private static void RegisterPawnSettingChecks()
    {
        Test("PN1_colonist_settings", CheckColonistSettings);
        Test("PN2_guest_settings", CheckGuestSettings);
        Test("PN3_other_pawns", CheckOtherPawnSettings);
        Test("PN4_refusal_text", CheckSettingRefusalText);
        Test("PN5_area_notes", CheckAreaNotes);
        Test("PN6_ideoligion_certainty", CheckIdeoligionCertainty);
        Test("PN7_filter_roles", CheckPawnFilterRoles);
        Test("PN8_filter_names", CheckPawnFilterNames);
        Test("PN9_batch_refusals", CheckBatchRefusals);
        Test("PN10_batch_reply", CheckBatchReply);
        Test("PN11_kind_names", CheckAssignmentKindNames);
    }

    private static void CheckBatchRefusals()
    {
        const int TooManyPawns = 101;
        Func<string[], string, string, string, string> refusal = (ids, filter, kind, mode) => (string)Invoke(PrisonerService, "BatchRefusal", ids, filter, kind, mode);
        string[] one = { "Human1" };
        string[] blank = { " " };
        Check(refusal(one, null, "allowedArea", null) == null && refusal(null, "Colonists", "allowedArea", null) == null, "pawnIds or a filter is enough");
        Check(refusal(Array.Empty<string>(), "colonists", "allowedArea", null) == null, "an empty pawnIds leaves the choice to the filter");
        Check(!(bool)Invoke(PrisonerService, "NamesPawns", (object)Array.Empty<string>()) && (bool)Invoke(PrisonerService, "NamesPawns", (object)one), "and only listed ids replace it");
        Check(refusal(null, null, "schedule", null) != null && refusal(one, "colonists", "schedule", null) != null, "neither and both are refused");
        Check(refusal(Enumerable.Repeat("Human1", TooManyPawns).ToArray(), null, "schedule", null) != null, "the batch has a limit");
        Check(refusal(blank, null, "schedule", null) != null, "an empty id is refused");
        Check(refusal(null, "robots", "schedule", null).Contains("mechs"), "an unknown filter lists the known ones");
        Check(refusal(null, "prisoners", "prisonerInteraction", "Convert") == null, "prisoners can be set to Convert together");
        foreach (string mode in new[] { "Release", "execution" })
        {
            Check(refusal(one, null, "prisonerInteraction", mode) != null, mode + " is one prisoner at a time");
        }
    }

    // Two pawns refused for one reason share a row, and a pawn that changed keeps its note.
    private static void CheckBatchReply()
    {
        const int Refused = 2;
        Type type = mod.GetType(PrisonerService + "+PawnOutcome", true);
        var outcomes = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(type));
        Action<string, bool, string, string> add = (pawn, changed, refused, note) =>
        {
            object outcome = Activator.CreateInstance(type);
            type.GetField("Pawn").SetValue(outcome, pawn);
            type.GetField("Changed").SetValue(outcome, changed);
            type.GetField("Refusal").SetValue(outcome, refused);
            type.GetField("Note").SetValue(outcome, note);
            outcomes.Add(outcome);
        };
        add("Ana", true, null, "in a mental break");
        add("Bo", false, null, null);
        add("Cy", false, "a guest", null);
        add("Di", false, "a guest", null);
        var reply = (Dictionary<string, object>)Invoke(PrisonerService, "BatchReply", "allowedArea", outcomes);
        Check(string.Join(",", (string[])reply["applied"]) == "Ana" && (int)reply["alreadySatisfied"] == 1 && (int)reply["rejectedCount"] == Refused, "each pawn is counted once");
        var rejected = (Dictionary<string, object>)((object[])reply["rejected"]).Single();
        Check((string)rejected["reason"] == "a guest" && string.Join(",", (string[])rejected["pawns"]) == "Cy,Di", "a refusal says who and why");
        var note = (Dictionary<string, object>)((object[])reply["notes"]).Single();
        Check(string.Join(",", (string[])note["pawns"]) == "Ana", "a note names its pawn");
    }

    private static void CheckAssignmentKindNames()
    {
        Func<string, string> kind = name => (string)Invoke(PrisonerService, "NormalizeAssignmentKind", name);
        Check(kind("allowed_area") == "allowedArea" && kind(" Medical-Care ") == "medicalCare", "a kind is found in any spelling the tools have taken");
        ExpectCommandError(BadRequest400, () => kind("mood"));
        ExpectCommandError(BadRequest400, () => kind(" "));
    }

    private static string RolesMatching(string filter)
    {
        string[] roles = { "colonist", "slave", "prisoner", "guest", "colonyAnimal", "wildAnimal", "colonyMech", "ghoul", "hostile", "entity", "other" };
        return string.Join(",", roles.Where(role => (bool)Invoke("RiMCP.Read.PawnGroups", "Matches", filter, role, null)).ToArray());
    }

    private static void CheckPawnFilterRoles()
    {
        CheckGolden(RolesMatching("core"), "colonist,slave,prisoner", "core");
        CheckGolden(RolesMatching("colony"), "colonist,slave,prisoner,colonyAnimal,colonyMech,ghoul", "colony");
        CheckGolden(RolesMatching("mechs"), "colonyMech", "mechs");
        CheckGolden(RolesMatching("animals"), "colonyAnimal", "animals");
        CheckGolden(RolesMatching("threats"), "hostile", "threats");
        CheckGolden(RolesMatching("Guests"), "guest", "a role's plural, in any case");
        CheckGolden(RolesMatching("all"), "colonist,slave,prisoner,guest,colonyAnimal,wildAnimal,colonyMech,ghoul,hostile,entity,other", "all");
        CheckGolden(RolesMatching("core "), "", "a name that is no filter");
    }

    // Every filter the tool offers names a role or a group; babies, children, entities and held look at the pawn itself, and staying at its quests.
    private static void CheckPawnFilterNames()
    {
        string[] byPawn = { "babies", "children", "entities", "held", "staying" };
        var filters = (string[])mod.GetType("RiMCP.Shared.ReadShape", true).GetField("PawnFilters").GetValue(null);
        string[] empty = filters.Except(byPawn).Where(filter => RolesMatching(filter).Length == 0).ToArray();
        Check(empty.Length == 0, "these filters match nothing: " + string.Join(", ", empty));
        Check(byPawn.All(filters.Contains), "the tool offers the filters that look at the pawn");
    }

    private static void CheckIdeoligionCertainty()
    {
        const float Certainty = 0.41237f;
        const double Rounded = 0.412;
        var ideo = (Ideo)FormatterServices.GetUninitializedObject(typeof(Ideo));
        ideo.name = "Regression Faith";
        var row = (Dictionary<string, object>)Invoke("RiMCP.Read.IdeoligionReadService", "PawnIdeoligion", ideo, Certainty);
        Check((string)row["name"] == ideo.name && (double)row["certainty"] == Rounded, "the pawn's ideoligion carries its certainty: " + row["certainty"]);
    }

    // A standing with the named flags on.
    private static object Standing(params string[] flags)
    {
        Type type = mod.GetType(StandingType, true);
        object standing = Activator.CreateInstance(type);
        foreach (string flag in flags)
        {
            type.GetField(flag).SetValue(standing, true);
        }
        return standing;
    }

    private static object HumanStanding(params string[] flags)
    {
        string[] human = { "Humanlike", "Flesh", "HasSettings", "TakesAreas", "HasTimetable", "HasApparelPolicy", "HasDrugPolicy", "HasReadingPolicy", "HasStock" };
        return Standing(human.Concat(flags).ToArray());
    }

    private static string OpenSettings(object standing)
    {
        IEnumerable<string> settings = (AllSettings + ",prisonerInteraction").Split(',');
        return string.Join(",", settings.Where(setting => Invoke(SettingRules, "Refusal", setting, standing) == null).ToArray());
    }

    private static void CheckColonistSettings()
    {
        object colonist = HumanStanding("OfColony", "Colonist", "ChoosesHostility", "HasFoodPolicy");
        CheckGolden(OpenSettings(colonist), AllSettings, "a colonist, in a mental break or not");
        object lodger = HumanStanding("OfColony", "Colonist", "ChoosesHostility", "HasFoodPolicy");
        lodger.GetType().GetField("LockedApparel").SetValue(lodger, "Cannot change outfits.");
        CheckGolden(OpenSettings(lodger), AllSettings.Replace("apparel policy,", ""), "a quest lodger");
        object baby = HumanStanding("OfColony", "Colonist", "HasFoodPolicy", "Baby");
        CheckGolden(OpenSettings(baby), "medicalCare,allowedArea", "a baby");
    }

    private static void CheckGuestSettings()
    {
        CheckGolden(OpenSettings(HumanStanding("HostedByColony", "HostedByAnyone", "HasFoodPolicy")), "food policy,medicalCare", "a guest");
        CheckGolden(OpenSettings(HumanStanding("HostedByColony", "HostedByAnyone", "HasFoodPolicy", "Prisoner")), "food policy,medicalCare,prisonerInteraction", "a prisoner");
        CheckGolden(OpenSettings(HumanStanding()), "", "a visitor the colony does not host");
        CheckGolden(OpenSettings(HumanStanding("InColonyBed")), "medicalCare", "a wild person in a colony bed");
    }

    private static void CheckOtherPawnSettings()
    {
        CheckGolden(OpenSettings(Standing("Animal", "OfColony", "Flesh", "HasSettings", "TakesAreas")), "medicalCare,allowedArea", "a colony animal");
        CheckGolden(OpenSettings(Standing("Animal", "OfColony", "Flesh", "HasSettings", "PenAnimal")), "medicalCare", "a pen animal");
        CheckGolden(OpenSettings(Standing("Mech", "OfColony", "HasSettings", "TakesAreas")), "allowedArea", "a mech");
        CheckGolden(OpenSettings(HumanStanding("OfColony", "Subhuman", "HasFoodPolicy", "MutantWithoutPolicies")), "medicalCare,allowedArea", "a ghoul");
        CheckGolden(OpenSettings(HumanStanding("OfColony", "Subhuman", "MutantWithoutCare", "MutantWithoutAreas")), "", "a mutant with no care and no areas");
    }

    private static void CheckSettingRefusalText()
    {
        object guest = HumanStanding("HostedByColony", "HostedByAnyone", "HasFoodPolicy");
        CheckGolden((string)Invoke(SettingRules, "Refusal", "allowedArea", guest),
            "Can't set allowedArea: allowed areas are only for the colony's own free people, animals and mechs, and this is a guest. What can be set: food policy, medicalCare.",
            "a refusal gives the reason and what can be set");
        CheckGolden((string)Invoke(SettingRules, "Refusal", "drug policy", HumanStanding()),
            "Can't set drug policy: the Assign and Schedule tabs list only the colony's own people, and this is a pawn of no faction. The game has no settings for this pawn.",
            "a pawn that takes no setting");
    }

    private static void CheckAreaNotes()
    {
        Func<bool, bool, string, bool, bool, string> note = (applies, empty, mentalBreak, drafted, inGroup) =>
            (string)Invoke(SettingRules, "AreaNoteFor", "Ana", applies, empty, mentalBreak, drafted, inGroup);
        Check(note(true, false, null, false, false) == null, "an area the pawn respects needs no note");
        Check(note(false, false, "sad wander", true, true).Contains("mental break (sad wander)"), "a mental break is named first");
        Check(note(false, false, null, true, true).Contains("drafted"), "then the draft");
        Check(note(false, false, null, false, true).Contains("group"), "then a caravan or ritual");
        Check(note(false, false, null, false, false).Contains("right now"), "any other reason still says the area is not applied");
        Check(note(true, true, null, false, false).Contains("no cells"), "an empty area is ignored by the game");
    }
}
