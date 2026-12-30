using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

// Refusals that say how to go on: the game's real save-name limit, research prerequisites, unbuilt
// workshops, pawn fields, ignored materials, wild prisoners and unknown trait names.
internal static partial class Program
{
    // GenText.IsValidFilename: the game refuses save names longer than this.
    private const int GameSaveNameLimit = 40;

    private static void RegisterErrorClarityChecks()
    {
        Test("EC1_save_limit", CheckSaveNameLimit);
        Test("EC2_research_prerequisites", CheckResearchPrerequisites);
        Test("EC3_unbuilt_workshop", CheckUnbuiltWorkshop);
        Test("EC4_pawn_fields", CheckPawnFields);
        Test("EC5_ignored_stuff", CheckIgnoredStuff);
        Test("EC6_wild_prisoner", CheckWildPrisonerRefusal);
        Test("EC7_trait_names", CheckUnknownTraitNames);
    }

    private const int MaintainOrder = 0;
    private const int RecruitOrder = 10;
    private const int ReleaseOrder = 35;
    private const int ExecuteOrder = 40;
    private const int BloodfeedOrder = 50;

    private const float FrameProgress = 0.354f;

    private const float ResearchCost = 100f;
    private const float PartialProgress = 40f;

    // The message of the CommandException the action throws, or a failed check if none.
    private static string CommandRefusal(int status, Action action)
    {
        try
        {
            action();
        }
        catch (Exception e) when (Unwrap(e).GetType().Name == "CommandException")
        {
            Exception inner = Unwrap(e);
            int code = (int)inner.GetType().GetField("StatusCode").GetValue(inner);
            Check(code == status, "expected status " + status + ", got " + code + ": " + inner.Message);
            return inner.Message;
        }
        throw new Exception("expected a refusal with status " + status);
    }

    private static Exception Unwrap(Exception e)
    {
        return e is TargetInvocationException && e.InnerException != null ? e.InnerException : e;
    }

    // A name at the game's limit is kept; one character more is refused, naming the real limit.
    private static void CheckSaveNameLimit()
    {
        Type session = mod.GetType("RiMCP.Command.SessionCommandService", true);
        MethodInfo validate = session.GetMethod("ValidateSaveName", Static);
        string atLimit = new string('a', GameSaveNameLimit);
        Check(GenText.IsValidFilename(atLimit) && !GenText.IsValidFilename(atLimit + "a"), "the game's own limit is " + GameSaveNameLimit);
        Check((string)validate.Invoke(null, new object[] { atLimit, "saveFirst" }) == atLimit, "a name at the limit must be kept");
        string message = CommandRefusal(BadRequest, () => validate.Invoke(null, new object[] { atLimit + "a", "saveFirst" }));
        Check(message.Contains("saveFirst") && message.Contains("at most " + GameSaveNameLimit + " characters"), "the refusal must name the field and the real limit: " + message);
        string bad = CommandRefusal(BadRequest, () => validate.Invoke(null, new object[] { "a:b", "name" }));
        Check(bad.Contains("leave out"), "a bad character is refused for what it is: " + bad);
    }

    // The refusal names each unfinished prerequisite, hidden ones included, and no finished one.
    // Offline, only the prerequisite reason is driven: the others read ModsConfig, which needs
    // Unity's native runtime.
    private static void CheckResearchPrerequisites()
    {
        Game game = (Game)FormatterServices.GetUninitializedObject(typeof(Game));
        game.researchManager = new ResearchManager();
        var progress = (Dictionary<ResearchProjectDef, float>)typeof(ResearchManager)
            .GetField("progress", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(game.researchManager);
        ResearchProjectDef started = LooseProject("RegressionStarted");
        ResearchProjectDef done = LooseProject("RegressionDone");
        ResearchProjectDef secret = LooseProject("RegressionSecret");
        ResearchProjectDef target = LooseProject("RegressionTarget");
        target.prerequisites = new List<ResearchProjectDef> { started, done };
        target.hiddenPrerequisites = new List<ResearchProjectDef> { secret };
        progress[started] = PartialProgress;
        progress[done] = ResearchCost;
        MethodInfo reason = mod.GetType("RiMCP.Command.ResearchStartRefusal", true).GetMethod("Prerequisites", Static);
        Current.Game = game;
        try
        {
            string missing = (string)reason.Invoke(null, new object[] { target });
            Check(missing == "Finish first: RegressionStarted, RegressionSecret.", "unfinished prerequisites must be named: " + missing);
            progress[started] = ResearchCost;
            progress[secret] = ResearchCost;
            Check(reason.Invoke(null, new object[] { target }) == null, "finished prerequisites give no reason");
        }
        finally { Current.Game = null; }
    }

    // A blueprint or frame named as a workshop says it is not built yet, with a frame's progress.
    // Offline this drives the message; finding the blueprint needs a map.
    private static void CheckUnbuiltWorkshop()
    {
        MethodInfo message = mod.GetType("RiMCP.Command.UnbuiltWorkshop", true).GetMethod("Message", Static);
        string blueprint = (string)message.Invoke(null, new object[] { "Electric stove", "Blueprint_Install123", null });
        Check(blueprint == "Electric stove (Blueprint_Install123) is still a blueprint; construction has not started. It takes bills once it is built; get_construction shows what it waits for.", "a blueprint says construction has not started: " + blueprint);
        string frame = (string)message.Invoke(null, new object[] { "Electric stove", "Frame_ElectricStove7", FrameProgress });
        Check(frame.StartsWith("Electric stove (Frame_ElectricStove7) is still a frame, 35% built.", StringComparison.Ordinal), "a frame says how far it is built: " + frame);
    }

    // get_pawn and list_pawns accept incapable, incapableTags and thoughts as fields, and the
    // incapable tags read back by name. Serializing a pawn needs a spawned pawn, so the
    // projection itself is not driven offline.
    private static void CheckPawnFields()
    {
        var supported = (string[])mod.GetType("RiMCP.Shared.ReadShape", true).GetField("PawnFields", Static).GetValue(null);
        object request = Invoke("RiMCP.Read.ReadRequest", "FromUri", new Uri("http://localhost/v1/pawns/x?fields=incapable,incapableTags,thoughts"));
        Type projection = mod.GetType("RiMCP.Read.ReadProjection", true);
        object fields = projection.GetMethod("Parse", Static).Invoke(null, new[] { request, supported });
        MethodInfo includes = projection.GetMethod("Includes");
        foreach (string field in new[] { "incapable", "incapableTags", "thoughts" })
            Check((bool)includes.Invoke(fields, new object[] { field }), field + " must be a pawn field");
        MethodInfo names = mod.GetType("RiMCP.Read.PawnDetails", true).GetMethod("TagNames", Static);
        var tags = (string[])names.Invoke(null, new object[] { WorkTags.Violent | WorkTags.Caring });
        Check(string.Join(",", tags) == "Violent,Caring", "incapable tags read back by name: " + string.Join(",", tags));
        Check(((string[])names.Invoke(null, new object[] { WorkTags.None })).Length == 0, "no tags when capable of everything");
    }

    // A material given for a building made of none is noted, not refused, and placements share
    // one note. Resolving a def needs the game's build tool, so the note and the reply's notes
    // list are driven directly.
    private static void CheckIgnoredStuff()
    {
        Type placement = mod.GetType("RiMCP.Command.BuildPlacement", true);
        string note = (string)placement.GetMethod("IgnoredStuff", Static).Invoke(null, new object[] { "Campfire", " Steel ", "placements[2]." });
        Check(note == "Campfire is not made from a material, so placements[2].stuff 'Steel' was ignored.", "the note names the building, field and material: " + note);
        Func<string, object> noted = text =>
        {
            object built = FormatterServices.GetUninitializedObject(placement);
            placement.GetField("Note").SetValue(built, text);
            return built;
        };
        MethodInfo notes = placement.GetMethod("Notes", Static);
        Array many = Array.CreateInstance(placement, 3);
        many.SetValue(noted(note), 0);
        many.SetValue(noted(note), 1);
        many.SetValue(noted(null), 2);
        var listed = (string[])notes.Invoke(null, new object[] { many });
        Check(listed.Length == 1 && listed[0] == note, "a repeated note is listed once");
        Array none = Array.CreateInstance(placement, 1);
        none.SetValue(noted(null), 0);
        Check(notes.Invoke(null, new object[] { none }) == null, "no notes leaves the field out");
    }

    // Recruiting a wild person is refused with the way forward: tame with designate_animal, and
    // the exclusive modes wild people take, in the game's list order. The tameDesignated field
    // reads a map's designations, so it is not driven offline.
    private static void CheckWildPrisonerRefusal()
    {
        var recruit = new PrisonerInteractionModeDef { defName = "AttemptRecruit", listOrder = RecruitOrder, allowOnWildMan = false };
        var modes = new List<PrisonerInteractionModeDef>
        {
            new PrisonerInteractionModeDef { defName = "Execution", listOrder = ExecuteOrder },
            recruit,
            new PrisonerInteractionModeDef { defName = "Bloodfeed", listOrder = BloodfeedOrder, isNonExclusiveInteraction = true },
            new PrisonerInteractionModeDef { defName = "Release", listOrder = ReleaseOrder },
            new PrisonerInteractionModeDef { defName = "MaintainOnly", listOrder = MaintainOrder },
        };
        MethodInfo refusal = mod.GetType("RiMCP.Command.PawnAssignmentCommandService", true).GetMethod("WildManRefusal", Static);
        string message = (string)refusal.Invoke(null, new object[] { recruit, modes });
        Check(message.StartsWith("AttemptRecruit is not available for wild people", StringComparison.Ordinal), "the refusal names the mode: " + message);
        Check(message.Contains("designate_animal with action tame"), "the refusal says how to tame: " + message);
        Check(message.EndsWith("Prisoner modes wild people take: MaintainOnly, Release, Execution.", StringComparison.Ordinal), "the modes wild people take, in list order: " + message);
    }

    // An unknown trait lists the valid defNames alphabetically, all of them at the cap and the
    // cap plus how many more beyond it; DefList refuses through the same message.
    private static void CheckUnknownTraitNames()
    {
        Type setup = mod.GetType("RiMCP.Command.SetupCommandService", true);
        int cap = (int)setup.GetField("MaxListedDefNames", Static).GetValue(null);
        MethodInfo unknown = setup.GetMethod("UnknownDef", Static);
        Func<int, string> refuse = count => (string)unknown.Invoke(null, new object[] { "excludeTraits", "TraitDef", "Brave", TraitNames(count) });
        string few = (string)unknown.Invoke(null, new object[] { "excludeTraits", "TraitDef", "Brave", new[] { "Tough", "Abrasive", "Kind" } });
        Check(few == "Field 'excludeTraits' has an unknown TraitDef: Brave. Valid defNames: Abrasive, Kind, Tough.", "valid names in order: " + few);
        Check(!refuse(cap).Contains("more"), "a list at the cap is given whole");
        Check(refuse(cap + 1).EndsWith(", and 1 more.", StringComparison.Ordinal), "one over the cap says one more: " + refuse(cap + 1));
        DefDatabase<TraitDef>.Add(new TraitDef { defName = "RegressionTrait" });
        MethodInfo list = setup.GetMethod("DefList", Static).MakeGenericMethod(typeof(TraitDef));
        string refused = CommandRefusal(BadRequest, () => list.Invoke(null, new object[] { new[] { "NoSuchTrait" }, "excludeTraits" }));
        Check(refused.Contains("unknown TraitDef: NoSuchTrait") && refused.Contains("RegressionTrait"), "the refusal lists the game's traits: " + refused);
    }

    private static string[] TraitNames(int count)
    {
        var names = new string[count];
        for (int i = 0; i < count; i++)
            names[i] = "Trait" + i.ToString("D3");
        return names;
    }

    // A project outside the def database, so other checks never list it.
    private static ResearchProjectDef LooseProject(string name)
    {
        return new ResearchProjectDef { defName = name, label = name, baseCost = ResearchCost };
    }
}
