using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Verse;

// Tool groups, presets and single-tool exceptions, and what turning them off stops.
internal static partial class Program
{
    private static void RegisterToolGroupChecks()
    {
        Test("every tool has an access group, and the groups match the plan", CheckEveryToolHasAnAccessGroup);
        Test("TM1_required_fields", CheckRequiredFieldsExist);
        Test("presets choose groups, and settings saved before presets migrate", CheckAccessPresets);
    }

    private static void RegisterToolAccessChecks()
    {
        Test("disabled groups are refused, and the access endpoint stays reachable", CheckAccessEnforcement);
        Test("single tools turn on or off as exceptions to their group, and settle back into presets", CheckToolAccess);
        Test("TM2_missing_lists", CheckSettingsWithoutLists);
    }

    private static void RegisterTimeRevocationChecks()
    {
        Test("turning off Time ends and pauses a running advance", CheckTimeRevocation);
    }

    private static void CheckEveryToolHasAnAccessGroup()
    {
        IEnumerable tools = (IEnumerable)mod.GetType("RiMCP.Shared.ToolManifest", true).GetProperty("McpTools", Static).GetValue(null);
        Dictionary<string, int> counts = tools.Cast<object>().GroupBy(tool => Field<string>(tool, "Group") ?? "(none)").ToDictionary(group => group.Key, group => group.Count());
        var expected = new Dictionary<string, int> { { "observe", 61 }, { "diagnostics", 6 }, { "time", 2 }, { "administration", 19 }, { "orders", 13 }, { "pawnControl", 7 }, { "decisions", 4 }, { "gameSettings", 1 }, { "gameSetup", 14 }, { "presentation", 6 } };
        int count;
        Check(counts.Count == expected.Count && expected.All(pair => counts.TryGetValue(pair.Key, out count) && count == pair.Value),
            "group sizes: " + string.Join(", ", counts.Select(pair => pair.Key + "=" + pair.Value).ToArray()));
    }

    // A list built from a static field declared after the manifest comes out null.
    private static void CheckRequiredFieldsExist()
    {
        IEnumerable tools = (IEnumerable)mod.GetType("RiMCP.Shared.ToolManifest", true).GetProperty("McpTools", Static).GetValue(null);
        foreach (object tool in tools)
        {
            var schema = Field<Dictionary<string, object>>(tool, "InputSchema");
            object required;
            if (!schema.TryGetValue("required", out required)) continue;
            var properties = (Dictionary<string, object>)schema["properties"];
            var names = required as string[];
            Check(names != null && names.All(properties.ContainsKey), Field<string>(tool, "Name") + " requires fields it does not list");
        }
    }

    private static int AccessRevision()
    {
        object access = mod.GetType("RiMCP.Bridge.BridgeRuntime", true).GetProperty("Access", Static).GetValue(null);
        return Field<int>(access, "Revision");
    }

    private static void CheckAccessPresets()
    {
        Type presets = mod.GetType("RiMCP.Settings.AccessPresets", true);
        Func<string, string[]> groups = preset => (string[])presets.GetMethod("Groups").Invoke(null, new object[] { preset });
        Func<string, bool, string> migrate = (saved, legacy) => (string)presets.GetMethod("Migrate").Invoke(null, new object[] { saved, legacy });
        Check(groups("full").SequenceEqual(AllGroups()), "Full control must enable every group");
        Check(groups("control").SequenceEqual(AllGroups().Where(group => group != "gameSettings" && group != "gameSetup")), "Control must leave out game settings and game setup");
        Check(groups("administration").SequenceEqual(new[] { "observe", "diagnostics", "time", "administration" }), "Administration must include time control");
        Check(groups("readOnly").SequenceEqual(new[] { "observe", "diagnostics" }), "Read only must allow reads only");
        Check(migrate(null, true) == "full" && migrate(null, false) == "readOnly", "Allow changes on or off must become Full control or Read only");
        Check(migrate("administration", false) == "administration", "a saved preset must win over the old setting");
        Check(migrate("bogus", true) == "readOnly", "an unrecognised preset must fail closed");

        // Changing one group switches to Custom, unless the result is a named preset.
        Type settingsType = mod.GetType("RiMCP.Settings.RiMCPSettings", true);
        object settings = Activator.CreateInstance(settingsType);
        settingsType.GetField("AccessPreset").SetValue(settings, "full");
        MethodInfo setGroup = settingsType.GetMethod("SetGroup", BindingFlags.Instance | BindingFlags.NonPublic);
        setGroup.Invoke(settings, new object[] { "gameSettings", false });
        setGroup.Invoke(settings, new object[] { "gameSetup", false });
        Check((string)settingsType.GetField("AccessPreset").GetValue(settings) == "control", "turning off game settings and game setup from Full control is the Control preset");
        setGroup.Invoke(settings, new object[] { "orders", false });
        string[] enabled = (string[])settingsType.GetProperty("EnabledGroups", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(settings);
        Check((string)settingsType.GetField("AccessPreset").GetValue(settings) == "custom" && !enabled.Contains("orders") && enabled.Contains("time"), "a hand-picked set must be Custom: " + string.Join(", ", enabled));
    }

    private static void CheckAccessEnforcement()
    {
        MethodInfo handle = mod.GetType("RiMCP.Bridge.BridgeRouter", true).GetMethod("Handle", Static);
        Func<string, string, object> send = (method, path) => handle.Invoke(null, new[] { Request(path, method, method == "GET" ? null : "{\"speed\":\"Paused\"}") });
        Func<object, int> status = response => (int)response.GetType().GetField("StatusCode").GetValue(response);
        Func<object, string> body = response => (string)response.GetType().GetField("Body").GetValue(response);
        try
        {
            int revision = AccessRevision();
            SetAccess("full", AllGroups());
            Check(AccessRevision() == revision, "re-applying the same access must keep the revision");

            SetAccess("readOnly", new[] { "observe", "diagnostics" });
            Check(AccessRevision() == revision + 1, "changing access must change the revision");
            object speed = send("PUT", "/v1/time/speed");
            Check(status(speed) == 403 && body(speed).Contains("set_game_speed is disabled: the Time group is off") && body(speed).Contains("Read only"), "a disabled tool must say which setting enables it: " + body(speed));
            Check(status(send("GET", "/v1/research")) == 200, "enabled groups must keep working");

            SetAccess("custom", Array.Empty<string>());
            Check(status(send("GET", "/v1/research")) == 403, "reads are gated too");
            object tools = send("GET", "/v1/tools");
            Check(status(tools) == 200, "the access endpoint must stay reachable with every group off");
            Dictionary<string, object> manifest = Json.Deserialize<Dictionary<string, object>>(body(tools));
            Dictionary<string, object> access = (Dictionary<string, object>)manifest["access"];
            Check((string)access["preset"] == "custom" && Rows(access["groups"]).Count == 0 && access.ContainsKey("instance"), "the access summary must describe the settings");
            Check(Rows(manifest["tools"]).Cast<Dictionary<string, object>>().Where(tool => tool.ContainsKey("group")).All(tool => !(bool)tool["enabled"]), "every grouped tool must report itself disabled");

            // Disabling RimMCP refuses what is still waiting for the main thread, whatever its
            // group, and enabling it again restores the saved access.
            SetAccess("full", AllGroups());
            revision = AccessRevision();
            mod.GetType("RiMCP.Bridge.BridgeRuntime", true).GetMethod("Disable", Static).Invoke(null, null);
            Check(AccessRevision() == revision + 1, "disabling must change the revision");
            foreach (object waiting in new[] { send("PUT", "/v1/time/speed"), send("GET", "/v1/research"), send("GET", "/v1/tools") })
            {
                Check(status(waiting) == 403 && body(waiting).Contains("RimMCP is disabled"), "a request reaching the router after disabling must be refused: " + body(waiting));
            }
            SetAccess("full", AllGroups());
            Check(status(send("GET", "/v1/research")) == 200 && AccessRevision() == revision + 2, "enabling again must restore access with a new revision");
        }
        finally
        {
            SetAccess("full", AllGroups());
        }
    }

    // Settings saved before there were tool exceptions have no node for either list.
    private static void CheckSettingsWithoutLists()
    {
        const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        Type settingsType = mod.GetType("RiMCP.Settings.RiMCPSettings", true);
        ModSettings settings = (ModSettings)Activator.CreateInstance(settingsType);
        LoadSettings(settings, "<accessPreset>custom</accessPreset><customGroups><li>observe</li></customGroups>");
        settingsType.GetMethod("EnsureAccess", Members).Invoke(settings, null);
        Func<string, List<string>> list = field => (List<string>)settingsType.GetField(field).GetValue(settings);
        Check(list("CustomGroups").Single() == "observe", "the saved groups are kept: " + string.Join(", ", list("CustomGroups")));
        Check(list("ToolsOn").Count == 0 && list("ToolsOff").Count == 0, "tool exceptions that were never saved are none");
        LoadSettings(settings, "<allowColonyChanges>False</allowColonyChanges>");
        settingsType.GetMethod("EnsureAccess", Members).Invoke(settings, null);
        Check((string)settingsType.GetField("AccessPreset").GetValue(settings) == "readOnly" && list("CustomGroups").Count == 0, "settings from before presets migrate, with no groups of their own");
    }

    private static void LoadSettings(ModSettings settings, string nodes)
    {
        string path = Path.GetTempFileName();
        File.WriteAllText(path, "<SettingsBlock>" + nodes + "</SettingsBlock>");
        try
        {
            Scribe.loader.InitLoading(path);
            settings.ExposeData();
        }
        finally
        {
            Scribe.loader.ForceStop();
            File.Delete(path);
        }
    }

    private static void CheckToolAccess()
    {
        const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        Type settingsType = mod.GetType("RiMCP.Settings.RiMCPSettings", true);
        object settings = Activator.CreateInstance(settingsType);
        settingsType.GetMethod("EnsureAccess", Members).Invoke(settings, null);
        IEnumerable tools = (IEnumerable)mod.GetType("RiMCP.Shared.ToolManifest", true).GetProperty("McpTools", Static).GetValue(null);
        Func<string, object> spec = name => tools.Cast<object>().First(tool => Field<string>(tool, "Name") == name);
        Action<string> preset = name => settingsType.GetMethod("SetPreset", Members).Invoke(settings, new object[] { name });
        Action<string, bool> group = (name, on) => settingsType.GetMethod("SetGroup", Members).Invoke(settings, new object[] { name, on });
        Action<string, bool> tool = (name, on) => settingsType.GetMethod("SetTool", Members).Invoke(settings, new object[] { spec(name), on });
        Func<string, bool> isOn = name => (bool)settingsType.GetMethod("IsToolOn", Members).Invoke(settings, new object[] { spec(name) });
        Func<string> current = () => (string)settingsType.GetField("AccessPreset").GetValue(settings);
        Func<string, IList> list = field => (IList)settingsType.GetField(field).GetValue(settings);

        preset("control");
        tool("designate", false);
        Check(current() == "custom" && !isOn("designate") && isOn("place_blueprint") && list("ToolsOff").Contains("designate"), "turning one tool off leaves the rest of its group on, under Custom");
        tool("designate", true);
        Check(current() == "control" && list("ToolsOff").Count == 0, "turning it back on returns to the preset, with no exceptions left");
        tool("save_game", true);
        Check(current() == "custom" && isOn("save_game") && !isOn("load_game"), "a tool can be on while its group is off");
        group("gameSetup", true);
        Check(isOn("load_game") && list("ToolsOn").Count == 0, "turning its group on drops the group's exceptions");
        group("gameSettings", true);
        Check(current() == "full", "choices that amount to a preset are that preset");
        // Every tool the manifest puts in Orders, so the check keeps up as tools are added.
        foreach (string name in tools.Cast<object>().Where(each => Field<string>(each, "Group") == "orders").Select(each => Field<string>(each, "Name")).ToList())
        {
            tool(name, false);
        }
        IEnumerable<string> groups = ((IEnumerable)settingsType.GetProperty("EnabledGroups", Members).GetValue(settings, null)).Cast<string>();
        Check(!groups.Contains("orders") && list("ToolsOff").Count == 0, "a group whose every tool is off is the group off, not a list of exceptions");
        preset("readOnly");
        Check(list("ToolsOn").Count == 0 && list("ToolsOff").Count == 0 && !isOn("designate"), "choosing a preset clears every exception");

        MethodInfo apply = mod.GetType("RiMCP.Bridge.BridgeRuntime", true).GetMethod("ApplyAccess", Static, null, new[] { typeof(string), typeof(IEnumerable<string>), typeof(IEnumerable<string>), typeof(IEnumerable<string>) }, null);
        try
        {
            apply.Invoke(null, new object[] { "custom", AllGroups(), Array.Empty<string>(), new[] { "designate" } });
            object access = mod.GetType("RiMCP.Bridge.BridgeRuntime", true).GetProperty("Access", Static).GetValue(null);
            object response = Invoke("RiMCP.Read.ToolReadService", "GetAccess", access);
            var data = Json.Deserialize<Dictionary<string, object>>((string)response.GetType().GetField("Body").GetValue(response));
            var on = ((ArrayList)data["tools"]).Cast<string>().ToList();
            Check(!on.Contains("designate") && on.Contains("place_blueprint") && data.ContainsKey("revision") && data.ContainsKey("instance"), "the access endpoint lists only the tools that are on, with its version");
            object refused = Invoke("RiMCP.Bridge.BridgeRouter", "Handle", Request("/v1/designations", "PUT", "{\"kind\":\"forbid\"}"));
            Check((int)refused.GetType().GetField("StatusCode").GetValue(refused) == 403 && ((string)refused.GetType().GetField("Body").GetValue(refused)).Contains("designate is turned off"), "the router refuses a tool turned off on its own, by name");
        }
        finally
        {
            SetAccess("full", AllGroups());
        }
    }

    private static void CheckTimeRevocation()
    {
        FieldInfo latest = mod.GetType("RiMCP.Command.AdvanceRunner", true).GetField("latest", Static);
        object run = AdvanceRun(null, Observation(null, 100, TimeSpeed.Superfast));
        latest.SetValue(null, run);
        try
        {
            SetAccess("administration", new[] { "observe", "diagnostics", "time", "administration" });
            Check(Field<string>(run, "Status") == "running", "keeping Time must leave the run alone");
            SetAccess("readOnly", new[] { "observe", "diagnostics" });
            Check(Field<string>(run, "Status") == "interrupted" && Field<string>(run, "EndReason").Contains("Time access was turned off"), "removing Time must end the run with the reason");
            Check((bool)run.GetType().GetProperty("PausesGameAtEnd").GetValue(run), "the run owned time, so revoking it must pause");
            Check(Field<System.Threading.ManualResetEventSlim>(run, "Ended").IsSet, "waiting requests must be released");
        }
        finally
        {
            latest.SetValue(null, null);
            SetAccess("full", AllGroups());
        }
    }
}
