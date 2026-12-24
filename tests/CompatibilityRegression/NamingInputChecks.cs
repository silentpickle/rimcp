using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;

// Names an agent gives a naming window: checked against its fields and by the window's own validator, and
// given only when both agree. Naming a pawn and renaming a thing need a running game.
internal static partial class Program
{
    private const string NameRules = "RiMCP.Command.NameRules";
    private const string NewFaction = "The Dominion";
    private const string NewSettlement = "Iron Reach";
    private const int ShortLimit = 4;
    private static readonly string[] NewNames = { "  " + NewFaction + " ", NewSettlement };
    private static readonly string[] OneName = { NewFaction };
    private static readonly string[] AtLimit = { "Anne", "Brown" };
    private static readonly string[] OverLimit = { "Annie", "Brown" };
    private static readonly string[] LockedChanged = { "Anne", "Green" };
    private static readonly string[] MissingName = { null, "Brown" };

    private static void RegisterNamingInputChecks()
    {
        Test("SU4_names_given", CheckNamesGiven);
        Test("SU4_names_refused", CheckNamesRefused);
        Test("SU4_name_fields", CheckNameFields);
        Test("SU4_window_members", CheckNamingWindowMembers);
    }

    private static void CheckNamesGiven()
    {
        NamingStage stage = StageNaming(FactionName, SettlementName);
        AnswerPage(stage.Interaction, Field<int>(stage.Interaction, "Page"), "accept", null, DialogInputOf("Names", NewNames));
        Check(stage.Dialog.GivenFirst == NewFaction && stage.Dialog.GivenSecond == NewSettlement, "the names given are trimmed and used instead of those shown");
        Check(!stage.Open && stage.Notices.Count == 1, "the window closes and the game's message is sent once");
    }

    private static void CheckNamesRefused()
    {
        NamingStage stage = StageNaming(FactionName, SettlementName);
        int page = Field<int>(stage.Interaction, "Page");
        ExpectCommandError(409, () => AnswerPage(stage.Interaction, page, "accept", null, DialogInputOf("Names", OneName)));
        ExpectCommandError(409, () => AnswerPage(stage.Interaction, page, "accept", null, DialogInputOf("Names", new string('a', NameLimit + 1), NewSettlement)));
        stage.Dialog.Rejected = NewFaction;
        ExpectCommandError(409, () => AnswerPage(stage.Interaction, page, "accept", null, DialogInputOf("Names", NewNames)));
        Check(stage.Dialog.GivenFirst == null && stage.Dialog.GivenSecond == null && stage.Open, "too few names, one over the limit and one the window refuses name nothing");
        stage.Dialog.Rejected = FactionName;
        AnswerPage(stage.Interaction, page, "accept", null, DialogInputOf("Names", NewNames));
        Check(stage.Dialog.GivenFirst == NewFaction, "names of your own are taken even where the ones shown would be refused");
        mod.GetType("RiMCP.Command.Interactions", true).GetMethod("Reset", Static).Invoke(null, null);
    }

    private static object NameFieldsOf()
    {
        Type fieldType = mod.GetType("RiMCP.Command.NameField", true);
        var fields = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(fieldType));
        fields.Add(NameFieldOf(fieldType, "first", "Ann", ShortLimit, false));
        fields.Add(NameFieldOf(fieldType, "last", "Brown", NameLimit, true));
        return fields;
    }

    private static object NameFieldOf(Type fieldType, string role, string value, int limit, bool locked)
    {
        object field = Activator.CreateInstance(fieldType);
        fieldType.GetField("Role").SetValue(field, role);
        fieldType.GetField("Value").SetValue(field, value);
        fieldType.GetField("MaxLength").SetValue(field, limit);
        fieldType.GetField("Locked").SetValue(field, locked);
        return field;
    }

    private static void CheckNameFields()
    {
        Func<string[], string> refusal = names => (string)Invoke(NameRules, "Refusal", NameFieldsOf(), names);
        Check(refusal(null) == null, "no names keep the ones shown");
        Check(refusal(AtLimit) == null, "a name at the limit is taken");
        Check(refusal(OverLimit)?.Contains("first") == true, "one character more is refused, saying which");
        Check(refusal(LockedChanged)?.Contains("last") == true, "a field the game locks stays as it is");
        Check(refusal(MissingName) != null, "a missing name is refused");
        Check(refusal(OneName)?.Contains("first, last") == true, "too few names say what is asked for, in order");
        var chosen = (string[])Invoke(NameRules, "Chosen", NameFieldsOf(), null);
        Check(chosen.Length == AtLimit.Length && chosen[1] == AtLimit[1], "without names, the ones shown are chosen");
    }

    private static void CheckNamingWindowMembers()
    {
        Type window = mod.GetType("RiMCP.Command.PawnNameDialog", true);
        Check((bool)window.GetMethod("Complete", Static).Invoke(null, null), "the pawn naming window still has every member the mod uses");
        Func<Type, Type> renameBase = type => (Type)Invoke("RiMCP.Command.RenameDialog", "RenameBase", type);
        Check(renameBase(typeof(Dialog_RenameArea)) == typeof(Dialog_Rename<Area>), "an area's rename window is recognised by its base");
        Check(renameBase(typeof(Dialog_RenameAnimalPen)) == typeof(Dialog_Rename<CompAnimalPenMarker>), "so is a pen's");
        Check(renameBase(typeof(Dialog_MessageBox)) == null, "another window is not");
    }
}
