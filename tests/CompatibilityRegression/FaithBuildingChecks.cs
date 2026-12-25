using System;
using System.Collections;
using System.Linq;

// Whose altar or ideogram a placement is: the one asked for, else the main ideoligion's.
internal static partial class Program
{
    private const string FaithService = "RiMCP.Command.FaithBuildings";
    private const string AnIdeogram = "ideogram";

    private static void RegisterFaithBuildingChecks()
    {
        Test("I1_whose_building", CheckWhoseBuilding);
        Test("I2_faith_note", CheckFaithNote);
    }

    private static object FaithBuilding(string name, string ideoligion, string id, bool primary)
    {
        object building = Activator.CreateInstance(CommandType("FaithBuilding"));
        SetSightField(building, "Name", name);
        SetSightField(building, "Ideoligion", ideoligion);
        SetSightField(building, "IdeoligionId", id);
        SetSightField(building, "Primary", primary);
        return building;
    }

    private static IList Faiths(params object[] buildings)
    {
        Type list = typeof(System.Collections.Generic.List<>).MakeGenericType(CommandType("FaithBuilding"));
        var known = (IList)Activator.CreateInstance(list);
        buildings.ToList().ForEach(each => known.Add(each));
        return known;
    }

    private static object ChooseFaith(IList known, string asked)
    {
        return Invoke(FaithService, "Choose", known, asked, AnIdeogram, "");
    }

    private static void CheckWhoseBuilding()
    {
        object theirs = FaithBuilding("Powerist Image", "Bloody Abattoir", "7", false);
        object ours = FaithBuilding("Sworn Image", "Dominion", "3", true);
        IList both = Faiths(theirs, ours);
        Check(ReferenceEquals(ChooseFaith(both, null), ours), "the main ideoligion's by default, wherever it is listed");
        Check(ReferenceEquals(ChooseFaith(Faiths(theirs), " "), theirs), "the only one there is, when the main one has none");
        Check(ChooseFaith(Faiths(), null) == null, "a plain one when no ideoligion has its own");
        foreach (string asked in new[] { "7", "bloody abattoir", " Powerist Image " })
        {
            Check(ReferenceEquals(ChooseFaith(both, asked), theirs), "'" + asked + "' names it");
        }
        ExpectCommandError(BadRequest400, () => ChooseFaith(both, "Nobody"));
        ExpectCommandError(BadRequest400, () => ChooseFaith(Faiths(), "Dominion"));
    }

    private static void CheckFaithNote()
    {
        object theirs = FaithBuilding("Powerist Image", "Bloody Abattoir", "7", false);
        object ours = FaithBuilding("Sworn Image", "Dominion", "3", true);
        Func<IList, object, string> note = (known, chosen) => (string)Invoke(FaithService, "Note", known, chosen, AnIdeogram);
        Check(note(Faiths(), null) == null, "nothing to say of a plain one");
        Check(note(Faiths(theirs), theirs) == "The ideogram is Powerist Image of Bloody Abattoir.", "whose it is");
        Check(note(Faiths(theirs, ours), ours).EndsWith("Give ideoligion for another: Powerist Image of Bloody Abattoir.", StringComparison.Ordinal), "and whose it could be");
    }
}
