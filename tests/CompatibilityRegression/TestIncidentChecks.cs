using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

// spawn_test_incident: the dev-mode and setting gate, hiding the tool while the setting is off,
// argument checks before the game is touched, and every offered kind having a firer.
internal static partial class Program
{
    private const string SpawnTool = "spawn_test_incident";
    private const int Forbidden = 403;
    private const int TooManyRaidPoints = 10001;
    private const string IncidentService = "RiMCP.Command.TestIncidentService";
    private const string WandererJoinKind = "wandererJoin";

    private static void RegisterTestIncidentChecks()
    {
        Test("E1_dev_gate", CheckTestIncidentGate);
        Test("E1_setting_hides", CheckTestIncidentHidden);
        Test("E1_reads_only", CheckTestIncidentReadOnly);
        Test("E1_incident_arguments", CheckTestIncidentArguments);
        Test("E1_wanderer_join", CheckWandererJoinKind);
        Test("E1_fixture_kinds", CheckFixtureKinds);
        Test("E1_spawn_kinds", CheckSpawnKinds);
    }

    private static void CheckTestIncidentGate()
    {
        Func<bool, bool, string> refusal = (dev, allowed) => (string)Invoke("RiMCP.Settings.TestTools", "Refusal", dev, allowed);
        Check(refusal(true, true) == null, "dev mode and the setting allow it");
        Check(refusal(true, false).Contains("Test incidents"), "the setting off names the setting: " + refusal(true, false));
        Check(refusal(false, true).Contains("development mode"), "dev mode off names dev mode: " + refusal(false, true));
        Check(refusal(false, false).Contains("Test incidents"), "with both off the setting is named first");
        // No settings are configured in the harness, so the setting reads as off.
        ExpectCommandError(Forbidden, () => Invoke("RiMCP.Command.TestIncidentService", "Spawn",
            Request("/v1/debug/incident", "POST", "{\"kind\":\"raid\"}"), Route()));
    }

    private static void CheckTestIncidentHidden()
    {
        const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        Type settingsType = mod.GetType("RiMCP.Settings.RiMCPSettings", true);
        object settings = Activator.CreateInstance(settingsType);
        settingsType.GetMethod("EnsureAccess", Members).Invoke(settings, null);
        settingsType.GetMethod("SetPreset", Members).Invoke(settings, new object[] { "full" });
        Func<string[]> off = () => (string[])settingsType.GetProperty("AccessToolsOff", Members).GetValue(settings, null);
        Check(off().Contains(SpawnTool), "a new install keeps the test tool off");
        MethodInfo apply = mod.GetType("RiMCP.Bridge.BridgeRuntime", true).GetMethod("ApplyAccess", Static, null, new[] { typeof(string), typeof(IEnumerable<string>), typeof(IEnumerable<string>), typeof(IEnumerable<string>) }, null);
        try
        {
            apply.Invoke(null, new object[] { "full", AllGroups(), new string[0], off() });
            Check(!AdvertisedTools().Contains(SpawnTool), "the access list leaves the test tool out while its setting is off");
            Check(AdvertisedTools().Contains("get_game_log"), "the rest of Diagnostics stays on");
            settingsType.GetField("AllowTestIncidents").SetValue(settings, true);
            Check(!off().Contains(SpawnTool), "the setting on stops turning it off");
            apply.Invoke(null, new object[] { "full", AllGroups(), new string[0], off() });
            Check(AdvertisedTools().Contains(SpawnTool), "with the setting on the tool is advertised");
        }
        finally
        {
            SetAccess("full", AllGroups());
        }
    }

    // Read only promises that agents can't change anything, so the test tool stays off there, whatever its setting.
    private static void CheckTestIncidentReadOnly()
    {
        Type settingsType = mod.GetType("RiMCP.Settings.RiMCPSettings", true);
        object settings = Activator.CreateInstance(settingsType);
        settingsType.GetMethod("EnsureAccess", Instance).Invoke(settings, null);
        settingsType.GetField("AllowTestIncidents").SetValue(settings, true);
        Func<string, bool> off = preset =>
        {
            settingsType.GetMethod("SetPreset", Instance).Invoke(settings, new object[] { preset });
            return ((string[])settingsType.GetProperty("AccessToolsOff", Instance).GetValue(settings, null)).Contains(SpawnTool);
        };
        Check(off("readOnly") && !off("full"), "the test tool is off with Read only and on with Full control");
        Func<string[], bool> changes = toolsOff =>
        {
            object state = Activator.CreateInstance(mod.GetType("RiMCP.Settings.AccessState", true), Instance, null,
                new object[] { "custom", ReadOnlyGroups, Array.Empty<string>(), toolsOff, 1, true }, null);
            return (bool)state.GetType().GetProperty("AllowsChanges").GetValue(state, null);
        };
        Check(changes(Array.Empty<string>()) && !changes(new[] { SpawnTool }), "a choice of tools that can fire incidents is not read only");
    }

    private static IList AdvertisedTools()
    {
        object access = mod.GetType("RiMCP.Bridge.BridgeRuntime", true).GetProperty("Access", Static).GetValue(null);
        object response = Invoke("RiMCP.Read.ToolReadService", "GetAccess", access);
        var body = Json.Deserialize<Dictionary<string, object>>((string)response.GetType().GetField("Body").GetValue(response));
        return (IList)body["tools"];
    }

    private static Func<string, string> IncidentValidator()
    {
        Type bodyType = mod.GetType(IncidentService + "+IncidentBody", true);
        MethodInfo read = mod.GetType("RiMCP.Command.CommandUtil", true).GetMethod("ReadBody", Static).MakeGenericMethod(bodyType);
        return json =>
        {
            object body = read.Invoke(null, new[] { Request("/v1/debug/incident", "POST", json) });
            return (string)Invoke(IncidentService, "Validate", body);
        };
    }

    // wandererJoin is offered, valid on its own, takes none of the other kinds' options, and like
    // every kind the schema offers it has a firer.
    private static void CheckWandererJoinKind()
    {
        Type service = mod.GetType(IncidentService, true);
        string[] kinds = (string[])service.GetField("Kinds", Static).GetValue(null);
        IDictionary firers = (IDictionary)service.GetField("Firers", Static).GetValue(null);
        string[] offered = (string[])((Dictionary<string, object>)ToolProperties(Tool(SpawnTool))["kind"])["enum"];
        Check(kinds.Contains(WandererJoinKind), "the service lists wandererJoin");
        Check(offered.OrderBy(name => name, StringComparer.Ordinal).SequenceEqual(kinds.OrderBy(name => name, StringComparer.Ordinal)), "the schema offers " + string.Join(", ", offered) + " but the service has " + string.Join(", ", kinds));
        Check(kinds.All(kind => firers.Contains(kind)) && firers.Count == kinds.Length, "every kind has exactly one firer");
        Func<string, string> validate = IncidentValidator();
        Check(validate("{\"kind\":\"wandererJoin\"}") == null, "a plain wandererJoin is valid");
        Check(validate("{\"kind\":\"wandererJoin\",\"points\":50}") != null, "points apply only to raids");
        Check(validate("{\"kind\":\"wandererJoin\",\"traderKind\":\"Caravan_Outlander_BulkGoods\"}") != null, "traderKind applies only to traders");
        Check(validate("{\"kind\":\"wandererJoin\",\"x\":3,\"z\":4}") != null, "a cell applies only to fire");
    }

    // Kinds that take any incident or act on one pawn need their own argument and refuse the others'.
    private static void CheckFixtureKinds()
    {
        Func<string, string> validate = IncidentValidator();
        Check(validate("{\"kind\":\"incident\",\"incidentDef\":\"MechCluster\",\"points\":500}") == null, "any incident with points is valid");
        Check(validate("{\"kind\":\"incident\",\"incidentDef\":\"CaravanMeeting\",\"caravanId\":\"WorldObject_1\"}") == null, "an incident on a caravan is valid");
        Check(validate("{\"kind\":\"incident\"}").Contains("incidentDef"), "an incident without its def is refused");
        Check(validate("{\"kind\":\"raid\",\"incidentDef\":\"MechCluster\"}") != null, "incidentDef applies only to incident");
        Check(validate("{\"kind\":\"raid\",\"caravanId\":\"WorldObject_1\"}") != null, "caravanId applies only to incident");
        Check(validate("{\"kind\":\"wound\",\"pawnId\":\"Human1\"}") == null, "a wound on a pawn is valid");
        Check(validate("{\"kind\":\"wound\"}").Contains("pawnId"), "a wound without a pawn is refused");
        Check(validate("{\"kind\":\"mentalBreak\",\"pawnId\":\"Human1\",\"stateDef\":\"Berserk\"}") == null, "a named break is valid");
        Check(validate("{\"kind\":\"wound\",\"pawnId\":\"Human1\",\"stateDef\":\"Berserk\"}") != null, "stateDef applies only to mentalBreak");
        Check(validate("{\"kind\":\"fire\",\"pawnId\":\"Human1\"}") != null, "pawnId applies only to the pawn kinds");
    }

    // The kinds that put something into the game.
    private static void CheckSpawnKinds()
    {
        Func<string, string> validate = IncidentValidator();
        Check(validate("{\"kind\":\"thing\",\"def\":\"TransportPod\",\"x\":3,\"z\":4}") == null, "a thing at a cell is valid");
        Check(validate("{\"kind\":\"thing\"}").Contains("needs def"), "a thing without its def is refused");
        Check(validate("{\"kind\":\"pawn\",\"def\":\"Colonist\",\"age\":7}") == null, "a child is valid");
        Check(validate("{\"kind\":\"thing\",\"def\":\"Steel\",\"age\":7}").Contains("age applies only to pawn"), "age applies only to pawn");
        Check(validate("{\"kind\":\"favor\",\"pawnId\":\"Human1\"}").Contains("needs count"), "favor needs its count");
        Check(validate("{\"kind\":\"hediff\",\"pawnId\":\"Human1\"}").Contains("needs def"), "hediff needs its def");
        Check(validate("{\"kind\":\"hediff\",\"pawnId\":\"Human1\",\"def\":\"FoodPoisoning\"}") == null, "its severity may be left out");
        Check(validate("{\"kind\":\"need\",\"pawnId\":\"Mech1\",\"def\":\"MechEnergy\",\"count\":10}") == null, "a need at a percent is valid");
        Check(validate("{\"kind\":\"thing\",\"def\":\"Steel\",\"count\":1000}") == null && validate("{\"kind\":\"thing\",\"def\":\"Steel\",\"count\":1001}") != null, "count has its limit");
        Check(validate("{\"kind\":\"birthday\"}").Contains("pawnId"), "a birthday needs its pawn");
    }

    private static void CheckTestIncidentArguments()
    {
        Func<string, string> validate = IncidentValidator();
        Check(validate("{\"kind\":\"raid\"}") == null, "a plain raid is valid");
        Check(validate("{\"kind\":\"raid\",\"points\":10000}") == null, "the most raid points is valid");
        Check(validate("{\"kind\":\"raid\",\"points\":" + TooManyRaidPoints + "}") != null, "one point more is refused");
        Check(validate("{\"kind\":\"raid\",\"points\":0}") != null, "no points is refused");
        Check(validate("{\"kind\":\"meteor\"}").Contains("orbitalTrader"), "an unknown kind lists the kinds");
        Check(validate("{}") != null, "a missing kind is refused");
        Check(validate("{\"kind\":\"fire\",\"x\":3}") != null, "x without z is refused");
        Check(validate("{\"kind\":\"fire\",\"x\":3,\"z\":4}") == null, "a fire at a cell is valid");
        Check(validate("{\"kind\":\"raid\",\"x\":3,\"z\":4}") != null, "a cell applies only to fire");
        Check(validate("{\"kind\":\"solarFlare\",\"traderKind\":\"Orbital_BulkGoods\"}") != null, "traderKind applies only to traders");
        Check(validate("{\"kind\":\"orbitalTrader\",\"traderKind\":\"Orbital_BulkGoods\"}") == null, "an orbital trader may name its kind");
        Check(validate("{\"kind\":\"fire\",\"points\":50}") != null, "points apply only to raids");
    }
}
