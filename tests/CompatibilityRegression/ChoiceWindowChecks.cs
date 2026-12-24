using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

// Windows answered by picking from lists, such as a growth moment: which picks answer them, and that the
// game still has the members the mod drives them by. Making the choice needs a running game.
internal static partial class Program
{
    private const string PickRulesType = "RiMCP.Command.PickRules";
    private const string LockedChoice = "trait:Tough";
    private const int PassionsToPick = 2;
    private const int MostWanderers = 6;
    private static readonly string[] PassionIds = { "passion:Shooting", "passion:Cooking", "passion:Mining" };
    private static readonly string[] TraitIds = { "trait:Kind", LockedChoice };
    private static readonly string[] ChoiceWindows = { "RiMCP.Command.GrowthDialog", "RiMCP.Command.DryadCasteDialog", "RiMCP.Command.WanderersDialog" };

    private static void RegisterChoiceWindowChecks()
    {
        Test("SU9_pick_rules", CheckPickRules);
        Test("SU9_pick_order", CheckPickOrder);
        Test("SU9_choice_members", CheckChoiceWindowMembers);
        Test("SU9_wanderer_options", CheckWandererOptions);
    }

    // The options that can be chosen with this many people in the window.
    private static string[] WandererOptions(int people)
    {
        string[] names = Enumerable.Range(1, people).Select(number => "P" + number).ToArray();
        return ((IEnumerable)Invoke("RiMCP.Command.WanderersDialog", "Options", new object[] { names })).Cast<object>()
            .Where(option => Field<string>(option, "DisabledReason") == null).Select(option => Field<string>(option, "Id")).ToArray();
    }

    private static void CheckWandererOptions()
    {
        Check(string.Join(" ", WandererOptions(1)) == "confirm add", "the last person can't be left out");
        Check(string.Join(" ", WandererOptions(MostWanderers - 1)) == "confirm add remove1 remove2 remove3 remove4 remove5", "one more fits below the limit");
        Check(!WandererOptions(MostWanderers).Contains("add"), "and none at it");
    }

    private static object PickGroupOf(string role, int choose, string[] ids)
    {
        Type choiceType = mod.GetType("RiMCP.Command.PickChoice", true);
        object group = Activator.CreateInstance(mod.GetType("RiMCP.Command.PickGroup", true));
        group.GetType().GetField("Role").SetValue(group, role);
        group.GetType().GetField("Choose").SetValue(group, choose);
        var choices = (IList)group.GetType().GetField("Choices").GetValue(group);
        foreach (string id in ids)
        {
            object choice = Activator.CreateInstance(choiceType);
            choiceType.GetField("Id").SetValue(choice, id);
            choiceType.GetField("Label").SetValue(choice, id);
            choiceType.GetField("DisabledReason").SetValue(choice, id == LockedChoice ? "Not now." : null);
            choices.Add(choice);
        }
        return group;
    }

    private static IList GrowthGroups()
    {
        Type groupType = mod.GetType("RiMCP.Command.PickGroup", true);
        var groups = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(groupType));
        groups.Add(PickGroupOf("passion", PassionsToPick, PassionIds));
        groups.Add(PickGroupOf("trait", 1, TraitIds));
        return groups;
    }

    // Picks separated by spaces, or null for none given.
    private static string PickRefusal(string picks)
    {
        return (string)Invoke(PickRulesType, "Refusal", GrowthGroups(), picks?.Split(' '));
    }

    private static void CheckPickRules()
    {
        Check(PickRefusal("passion:Shooting passion:Cooking trait:Kind") == null, "as many as each group asks answers the window");
        Check(PickRefusal(null)?.Contains("passion") == true, "no picks are refused, saying what to pick");
        Check(PickRefusal("passion:Shooting trait:Kind")?.Contains("2 passion") == true, "one too few is refused, with the number");
        Check(PickRefusal("passion:Shooting passion:Cooking passion:Mining trait:Kind")?.Contains("2 passion") == true, "one too many as well");
        Check(PickRefusal("passion:Shooting passion:Cooking")?.Contains("1 trait") == true, "each group must be answered");
        Check(PickRefusal("passion:Shooting passion:Shooting trait:Kind")?.Contains("twice") == true, "a pick counts once");
        Check(PickRefusal("passion:Shooting passion:Dancing trait:Kind")?.Contains("passion:Dancing") == true, "a pick the window doesn't list is named");
        Check(PickRefusal("passion:Shooting passion:Cooking trait:Tough")?.Contains("Not now.") == true, "a locked choice is refused with the game's reason");
    }

    private static void CheckPickOrder()
    {
        object group = GrowthGroups()[0];
        var picked = ((IEnumerable)Invoke(PickRulesType, "In", group, new[] { PassionIds[1], PassionIds[0] })).Cast<object>().Select(choice => Field<string>(choice, "Id"));
        Check(picked.SequenceEqual(PassionIds.Take(PassionsToPick)), "picks are read in the window's order");
        Check((string)Invoke(PickRulesType, "Wanted", GrowthGroups()) == "2 passion, 1 trait", "the option says what to pick");
    }

    private static void CheckChoiceWindowMembers()
    {
        foreach (string window in ChoiceWindows)
        {
            Check((bool)mod.GetType(window, true).GetProperty("Complete", Static).GetValue(null), "the game still has every member " + window + " uses");
        }
    }
}
