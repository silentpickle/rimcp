using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;

// list_operations and set_operation without a loaded game: arguments, which warnings need accept, places in the
// order, how offered rows are worded and grouped, and the warnings about a lost part and a death. The Health tab's list,
// the other warnings and booking need a map, so they can only be checked live (docs/verification.md, Operations).
internal static partial class Program
{
    private const string SurgeryCommand = "RiMCP.Command.SurgeryCommandService";
    private const string SurgeryWarnings = "RiMCP.Command.OperationWarnings";
    private const string SurgeryOptionsType = "RiMCP.Read.SurgeryOptions";
    private const string SurgeryPath = "/v1/surgery/x";
    private const int BookedOperations = 3;
    private const int ThirdPlace = 3;
    private const int KidneyRows = 2;
    private const int WholePercent = 100;
    private const int LikelyPercent = 98;
    private const float LikelyChance = 0.98f;
    private const float AboveCertain = 1.4f;

    private static readonly string[] BadOperationBodies =
    {
        "{}",
        "{\"action\":\"operate\",\"recipe\":\"Euthanize\"}",
        "{\"action\":\"add\"}",
        "{\"action\":\"add\",\"recipe\":\" \"}",
        "{\"action\":\"remove\"}",
        "{\"action\":\"suspend\",\"recipe\":\"Euthanize\"}",
        "{\"action\":\"move\",\"id\":\"Bill_1\"}",
        "{\"action\":\"remove\",\"id\":\"Bill_1\",\"preview\":true}",
        "{\"action\":\"remove\",\"id\":\"Bill_1\",\"requestId\":\" \"}"
    };

    private static readonly string[] NoMedicine = { "no medicine" };
    private static readonly string[] NoMedicineOrWood = { "no medicine", "no wood" };
    private static readonly int[] OperationRowSizes = { KidneyRows, 1, 1, 1 };

    private static void RegisterSurgeryChecks()
    {
        Test("OP1_action_arguments", CheckOperationArguments);
        Test("OP2_accept_needed", CheckOperationAccept);
        Test("OP3_move_offset", CheckOperationMove);
        Test("OP4_disabled_reason", CheckOperationDisabledReason);
        Test("OP5_parts_grouped", CheckOperationGrouping);
        Test("OP6_percent_edges", CheckOperationPercent);
        Test("OP7_game_members", CheckOperationGameMembers);
        Test("OP8_natural_part", CheckOperationNaturalPart);
        Test("OP9_deadly_operation", CheckOperationDeadly);
    }

    private static void CheckOperationArguments()
    {
        foreach (string json in BadOperationBodies)
        {
            ExpectCommandError(BadRequest400, () => Invoke(SurgeryCommand, "Set", Request(SurgeryPath, "PUT", json), Route()));
        }
        ExpectCommandError(Conflict, () => Invoke(SurgeryCommand, "Set", Request(SurgeryPath, "PUT", "{\"action\":\"add\",\"recipe\":\"Euthanize\"}"), Route()));
    }

    private static Array OperationWarningList(params bool[] serious)
    {
        Type type = mod.GetType("RiMCP.Command.OperationWarning", true);
        Array warnings = Array.CreateInstance(type, serious.Length);
        for (int i = 0; i < serious.Length; i++)
        {
            warnings.SetValue(Activator.CreateInstance(type, "kind" + i, "Warning " + i + ".", serious[i]), i);
        }
        return warnings;
    }

    private static void CheckOperationAccept()
    {
        Func<Array, bool, string> refusal = (warnings, accepted) => (string)Invoke(SurgeryWarnings, "AcceptRefusal", warnings, accepted);
        Check(refusal(OperationWarningList(), false) == null, "no warnings need no accept");
        Check(refusal(OperationWarningList(false, false), false) == null, "a missing bed needs no accept");
        Check(refusal(OperationWarningList(true), false) != null, "one serious warning is enough to refuse");
        Check(refusal(OperationWarningList(true, true), true) == null, "accept covers every serious warning");
        string refused = refusal(OperationWarningList(false, true, true), false);
        Check(refused != null && refused.Contains("accept: true"), "a serious warning is refused, and the refusal says how to go ahead: " + refused);
        Check(refused.Contains("Warning 1.") && refused.Contains("Warning 2.") && !refused.Contains("Warning 0."), "the refusal gives every serious warning and no other");
        Check(refusal(OperationWarningList(false, true), true) == null, "accept goes ahead");
    }

    private static void CheckOperationMove()
    {
        Func<int, int, object> offset = (index, position) => Invoke(SurgeryCommand, "MoveOffset", index, BookedOperations, position);
        Check((int)offset(0, 1) == 0, "the first is already first");
        Check((int)offset(0, ThirdPlace) == ThirdPlace - 1, "first to last");
        Check((int)offset(ThirdPlace - 1, 1) == 1 - ThirdPlace, "last to first");
        ExpectCommandError(BadRequest400, () => offset(0, 0));
        ExpectCommandError(BadRequest400, () => offset(0, BookedOperations + 1));
    }

    private static void CheckOperationDisabledReason()
    {
        Func<string, string[], string> reason = (reported, missing) => (string)Invoke(SurgeryOptionsType, "DisabledReason", reported, missing);
        Check(reason(null, Array.Empty<string>()) == null && reason("", Array.Empty<string>()) == null, "nothing missing leaves it enabled");
        Check(reason("Too small", NoMedicine) == "Too small", "the game's own reason comes before missing ingredients");
        Func<Type, object> fromItem = worker => Invoke(SurgeryOptionsType, "BookedFromItem", new RecipeDef { defName = "RegressionItem", workerClass = worker });
        Check(fromItem(typeof(Recipe_ImplantXenogerm)) != null && fromItem(typeof(Recipe_ImplantEmbryo)) != null, "a xenogerm or embryo is booked from the item");
        Check(fromItem(typeof(Recipe_RemoveBodyPart)) == null, "any other operation is booked here");
        Check(reason(null, NoMedicineOrWood) == "no medicine, no wood", "each missing ingredient is named");
    }

    private static object RegressionOption(RecipeDef recipe, string label, string disabled)
    {
        Type type = mod.GetType("RiMCP.Read.SurgeryOption", true);
        object option = Activator.CreateInstance(type);
        type.GetField("Recipe").SetValue(option, recipe);
        type.GetField("Label").SetValue(option, label);
        type.GetField("Disabled").SetValue(option, disabled);
        return option;
    }

    private static void CheckOperationGrouping()
    {
        var remove = new RecipeDef { defName = "RegressionRemove" };
        var drug = new RecipeDef { defName = "RegressionDrug" };
        object[] rows =
        {
            RegressionOption(remove, "Harvest", null), RegressionOption(drug, "Give", null), RegressionOption(remove, "Harvest", null),
            RegressionOption(remove, "Amputate", null), RegressionOption(remove, "Harvest", "no medicine")
        };
        Array options = Array.CreateInstance(rows[0].GetType(), rows.Length);
        rows.CopyTo(options, 0);
        List<int> sizes = ((IEnumerable)Invoke("RiMCP.Read.SurgeryReadService", "Grouped", options)).Cast<ICollection>().Select(group => group.Count).ToList();
        Check(sizes.SequenceEqual(OperationRowSizes), "only the same recipe, label and reason share a row, in the tab's order: " + string.Join(",", sizes));
    }

    private static void CheckOperationPercent()
    {
        Func<float, int> percent = chance => (int)Invoke("RiMCP.Read.SurgeryDoctors", "Percent", chance);
        Check(percent(0f) == 0 && percent(-1f) == 0, "never below 0");
        Check(percent(1f) == WholePercent && percent(AboveCertain) == WholePercent, "never above 100");
        Check(percent(LikelyChance) == LikelyPercent, "a chance reads as a whole percent");
        Func<SurgeryOutcomeEffectDef, object> death = effect => Invoke("RiMCP.Read.SurgeryDoctors", "DeathIfFailsPercent",
            HealthPawn(), new RecipeDef { surgeryOutcomeEffect = effect, deathOnFailedSurgeryChance = LikelyChance });
        Check(death(null) == null, "an operation that can't fail has no chance of death");
        Check((int)death(new SurgeryOutcomeEffectDef()) == LikelyPercent, "one that can fail gives the recipe's");
    }

    // Two of the tab's checks are private in the game, so a game update can take them away.
    private static void CheckOperationGameMembers()
    {
        Check(mod.GetType(SurgeryOptionsType, true).GetField("TabAllows", Static).GetValue(null) is MethodInfo, "the Health tab's check of who can be operated on exists");
        Check(mod.GetType(SurgeryWarnings, true).GetField("CareAllowsRecipe", Static).GetValue(null) is MethodInfo, "the Health tab's medicine check exists");
    }

    private static Hediff OnPart(Type hediffClass, BodyPartRecord part, bool bad)
    {
        var hediff = (Hediff)Activator.CreateInstance(hediffClass);
        hediff.def = new HediffDef { defName = "RegressionOn" + hediffClass.Name, isBad = bad };
        typeof(Hediff).GetField("part", HealthFields).SetValue(hediff, part);
        return hediff;
    }

    // The kind of warning a check gives for one operation on a patient with these hediffs; null for none.
    private static string OperationWarningKind(string check, Type worker, BodyPartRecord part, params Hediff[] hediffs)
    {
        Pawn patient = HealthPawn();
        patient.Name = new NameSingle("Patient");
        AddHediffs(patient, hediffs);
        var recipe = new RecipeDef { defName = "RegressionOperation", workerClass = worker };
        object warning = Invoke(SurgeryWarnings, check, patient, recipe, part);
        Check(warning == null || Field<bool>(warning, "NeedsAccept"), check + " warns only of what needs accept");
        return warning == null ? null : Field<string>(warning, "Kind");
    }

    private static void CheckOperationNaturalPart()
    {
        BodyPartRecord leg = Part("left leg", null);
        Func<Type, BodyPartRecord, Hediff[], string> kind = (worker, part, hediffs) => OperationWarningKind("LosesPart", worker, part, hediffs);
        Type remove = typeof(Recipe_RemoveBodyPart);
        Type install = typeof(Recipe_InstallArtificialBodyPart);
        var none = Array.Empty<Hediff>();
        Check(kind(remove, leg, none) == "losesPart", "taking a natural part off is for good");
        Check(kind(remove, leg, new[] { OnPart(typeof(Hediff), leg, true) }) == "losesPart", "a diseased one too");
        Check(kind(remove, leg, new[] { OnPart(typeof(Hediff_AddedPart), leg, false) }) == null, "a prosthetic comes off and can go back");
        Check(kind(remove, null, none) == null, "an operation on the whole body takes no part");
        Check(kind(install, leg, none) == "losesPart", "a prosthetic in place of a healthy part loses that part");
        Check(kind(install, leg, new[] { OnPart(typeof(Hediff), leg, true) }) == null, "one in place of a diseased part is the cure");
        Check(kind(install, leg, new[] { OnPart(typeof(Hediff_Injury), leg, true) }) == "losesPart", "a bruise heals, so the part under it is still a loss");
        Check(kind(install, leg, new[] { OnPart(typeof(Hediff_MissingPart), leg, true) }) == null, "one where the part is gone loses nothing");
        Check(kind(typeof(Recipe_RemoveImplant), leg, none) == null, "an implant comes out without the part");
    }

    private static void CheckOperationDeadly()
    {
        Check(OperationWarningKind("Kills", typeof(Recipe_ExecuteByCut), null) == "kills", "an execution kills");
        Check(OperationWarningKind("Kills", typeof(Recipe_RemoveHediff), null) == null, "a cure doesn't");
        Check(OperationWarningKind("LastingChange", typeof(Recipe_TerminatePregnancy), null) == "cannotBeUndone", "a pregnancy ended stays ended");
        Check(OperationWarningKind("LastingChange", typeof(Recipe_RemoveHediff), null) == null, "a cure is no loss");
    }
}
