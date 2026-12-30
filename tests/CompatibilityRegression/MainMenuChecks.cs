using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Verse;

// What the reads answer before a colony is loaded, and searching the definitions.
internal static partial class Program
{
    private static void RegisterMainMenuChecks(ResearchProjectDef alpha)
    {
        Test("research listing at main menu retains definitions without colony progress", CheckResearchListingAtMainMenuRetains);
        Test("research definition lookup at main menu", () => CheckResearchDefinitionLookupAtMainMenu(alpha));
        Test("research definition search at main menu", CheckResearchDefinitionSearchAtMainMenu);
        Test("quest listing at main menu is empty", CheckQuestListingAtMainMenuIs);
        Test("events need a loaded game", CheckEventsNeedALoadedGame);
    }

    private static void RegisterMainMenuWorldChecks()
    {
        Test("ideology enumeration without a world is empty", CheckIdeologyEnumerationWithoutAWorldIs);
        Test("world listing at main menu is empty", CheckWorldListingAtMainMenuIs);
        Test("research write at main menu rejects with 409", CheckResearchWriteAtMainMenuRejects);
    }

    private static void RegisterDefSearchChecks()
    {
        Test("numeric cursor survives JSON and selects the next page", CheckNumericCursorSurvivesJSONAndSelects);
        Test("def subclass kinds search their ancestor's database", CheckDefSubclassKindsSearchTheirAncestor);
    }

    private static void CheckResearchListingAtMainMenuRetains()
    {
        Dictionary<string, object> data = Data(Call("ResearchReadService", "GetResearch", "/v1/research?detail=full"));
        var rows = Rows(data["projects"]);
        Check(rows.Count == 3, "expected three seeded research definitions");
        foreach (Dictionary<string, object> row in rows) CheckResearchMetadata(row);
        Check(!data.ContainsKey("current"), "no selected colony project exists");
        Check(!data.ContainsKey("blockers"), "blockers describe a colony, so there are none at the main menu");
        ExpectBridgeError(409, () => Invoke("RiMCP.Read.ResearchReadService", "GetResearch", Request("/v1/research?availableOnly=true"), Route(null, null)));
    }

    private static void CheckResearchDefinitionLookupAtMainMenu(ResearchProjectDef alpha)
    {
        var data = Data(Call("DefReadService", "GetDef", "/v1/defs/RegressionAlpha?kind=research", "defName", alpha.defName));
        CheckResearchMetadata((Dictionary<string, object>)data["research"]);
    }

    private static void CheckResearchDefinitionSearchAtMainMenu()
    {
        var data = Data(Call("DefReadService", "SearchDefs", "/v1/defs?kind=ResearchProject&query=Regression&limit=10"));
        var rows = Rows(data["defs"]);
        Check(rows.Count == 3, "research search must include every seeded match");
        foreach (Dictionary<string, object> row in rows) CheckResearchMetadata((Dictionary<string, object>)row["research"]);
    }

    private static void CheckQuestListingAtMainMenuIs()
    {
        Check(Rows(Data(Call("QuestWorldReadService", "ListQuests", "/v1/quests"))["quests"]).Count == 0, "quests must be empty");
        Check(Rows(Data(Call("QuestWorldReadService", "ListQuests", "/v1/quests?tab=available"))["quests"]).Count == 0, "a tab of no quests must be empty");
        ExpectBridgeError(400, () => Invoke("RiMCP.Read.QuestWorldReadService", "ListQuests", Request("/v1/quests?tab=finished"), Route()));
    }

    private static void CheckEventsNeedALoadedGame()
    {
        ExpectBridgeError(409, () => Invoke("RiMCP.Read.EventReadService", "GetEvents", Request("/v1/events"), Route()));
    }

    private static void CheckIdeologyEnumerationWithoutAWorldIs()
    {
        // This is the exact enumerable used by both ideology endpoints.
        // Calling it directly avoids ModsConfig's native-engine startup.
        var ideos = (IEnumerable)Invoke("RiMCP.Read.IdeoligionReadService", "Ideos");
        Check(!ideos.Cast<object>().Any(), "ideologies must be empty");
    }

    private static void CheckWorldListingAtMainMenuIs()
    {
        var data = Data(Call("QuestWorldReadService", "ListWorld", "/v1/world"));
        Check(!data.ContainsKey("playerFaction"), "no player faction exists");
        Check(Rows(data["factions"]).Count == 0, "factions must be empty");
        Check(Rows(data["worldObjects"]).Count == 0, "world objects must be empty");
    }

    private static void CheckResearchWriteAtMainMenuRejects()
    {
        ExpectCommandError(409, () => Invoke("RiMCP.Command.ResearchCommandService", "SetCurrent",
            Request("/v1/research/current", "PUT", "{\"projectDefName\":\"RegressionAlpha\"}"), Route()));
    }

    private static void CheckNumericCursorSurvivesJSONAndSelects()
    {
        const string path = "/v1/defs?kind=workType&query=RegressionWork&limit=1";
        var first = Call("DefReadService", "SearchDefs", path);
        Check(first["nextCursor"] is int, "nextCursor must be a JSON number, not a string");
        Check((bool)first["truncated"], "first page must be truncated");
        int cursor = (int)first["nextCursor"];
        var second = Call("DefReadService", "SearchDefs", path + "&cursor=" + cursor);
        var firstRow = (Dictionary<string, object>)Rows(Data(first)["defs"])[0];
        var secondRow = (Dictionary<string, object>)Rows(Data(second)["defs"])[0];
        Check((string)firstRow["defName"] == "RegressionWorkAlpha" && (string)secondRow["defName"] == "RegressionWorkBeta", "cursor skipped or repeated a definition");
        var last = Call("DefReadService", "SearchDefs", path + "&cursor=" + (int)second["nextCursor"]);
        Check(!(bool)last["truncated"] && !last.ContainsKey("nextCursor"), "last page must finish pagination");
    }

    private static void CheckDefSubclassKindsSearchTheirAncestor()
    {
        // Subclass defs live in DefDatabase<WorkTypeDef>; DefDatabase<ProbeWorkTypeDef> stays empty.
        // Adding after earlier searches also checks that cached def indexes pick up new defs.
        DefDatabase<WorkTypeDef>.Add(new ProbeWorkTypeDef { defName = "SubclassProbe", label = "Subclass probe" });
        var rows = Rows(Data(Call("DefReadService", "SearchDefs", "/v1/defs?kind=probeWorkType&limit=10"))["defs"]);
        Check(rows.Count == 1 && (string)((Dictionary<string, object>)rows[0])["defName"] == "SubclassProbe", "subclass kind must find its defs");
        Check(Rows(Data(Call("DefReadService", "SearchDefs", "/v1/defs?kind=workType&query=SubclassProbe"))["defs"]).Count == 1, "parent kind must include subclass defs");
        var everyKind = Rows(Data(Call("DefReadService", "SearchDefs", "/v1/defs?kind=all&query=SubclassProbe"))["defs"]);
        Check(everyKind.Count == 1 && (string)((Dictionary<string, object>)everyKind[0])["kind"] == "workType", "every kind together must list a subclass def once, under its parent's kind");
        Data(Call("DefReadService", "GetDef", "/v1/defs/SubclassProbe?kind=probeWorkType", "defName", "SubclassProbe"));
    }

    private static void CheckResearchMetadata(Dictionary<string, object> row)
    {
        Check(row.ContainsKey("defName") && row.ContainsKey("baseCost"), "definition metadata is missing");
        Check(!row.ContainsKey("finished") && !row.ContainsKey("progress"), "unavailable colony research state must be omitted");
    }
}

// A modded-style def subclass: its defs are stored in DefDatabase<WorkTypeDef>.
internal sealed class ProbeWorkTypeDef : WorkTypeDef
{
}
