using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using RimWorld;

// New-game setup: site filters, difficulty, revisions, confirmations and ideoligion rules.
internal static partial class Program
{
    private static void RegisterSetupRuleChecks()
    {
        Test("starting sites are filtered on the tile's own facts, longest growing period first", CheckSiteFilters);
        Test("settlement distances bound the nearest counted settlement, and a maximum needs one", CheckSettlementDistance);
        Test("custom difficulty settings read and write as the panel's controls show them", CheckDifficultySettings);
        Test("setup commands need an open setup and its current revision", CheckSetupOutsideSetup);
        Test("only unattended setup lets agents answer the game, and only the question asked", CheckAnswerConfirmation);
        Test("ideoligion names follow the dialogs' rules, and precepts sort into the screen's sections", CheckIdeoligionRules);
    }

    private static void CheckSiteFilters()
    {
        Type criteriaType = mod.GetType("RiMCP.Command.SiteCriteria", true);
        Type factsType = mod.GetType("RiMCP.Command.SiteFacts", true);
        Type search = mod.GetType("RiMCP.Command.SiteSearch", true);
        Func<object, string, object, object> set = (target, name, value) => { target.GetType().GetField(name).SetValue(target, value); return target; };
        Func<object> criteria = () => Activator.CreateInstance(criteriaType, true);
        Func<object> tile = () =>
        {
            object facts = Activator.CreateInstance(factsType, true);
            set(facts, "Biome", "TemperateForest");
            set(facts, "Hilliness", "SmallHills");
            set(facts, "Temperature", 14f);
            set(facts, "Rainfall", 1200f);
            set(facts, "River", true);
            return facts;
        };
        Func<object, object, bool> passes = (c, f) => (bool)search.GetMethod("PassesCheap", Static).Invoke(null, new[] { c, f });
        Func<object, float, int, double> score = (c, temperature, days) => (double)search.GetMethod("Score", Static).Invoke(null, new object[] { c, temperature, days });

        Check(passes(criteria(), tile()), "no filters accept any land tile");
        Check(!passes(criteria(), set(tile(), "WaterCovered", true)), "water is never a starting site");
        Check(passes(set(criteria(), "Biomes", new HashSet<string> { "TemperateForest", "BorealForest" }), tile()), "a listed biome passes");
        Check(!passes(set(criteria(), "Biomes", new HashSet<string> { "Desert" }), tile()), "an unlisted biome fails");
        Check(!passes(set(criteria(), "Hilliness", new HashSet<string> { "Flat" }), tile()), "hilliness filters");
        Check(passes(set(set(criteria(), "MinTemperature", (float?)14f), "MaxTemperature", (float?)14f), tile()), "temperature bounds include their ends");
        Check(!passes(set(criteria(), "MinTemperature", (float?)15f), tile()) && !passes(set(criteria(), "MaxRainfall", (float?)1000f), tile()), "temperature and rainfall bounds filter");
        Check(passes(set(criteria(), "River", (bool?)true), tile()) && !passes(set(criteria(), "River", (bool?)false), tile()) && !passes(set(criteria(), "Road", (bool?)true), tile()), "river and road can be wanted or refused");

        object any = criteria();
        Check(score(any, 30f, 60) > score(any, 20f, 55), "a longer growing period comes first");
        Check(score(any, 20f, 40) > score(any, 5f, 40), "with no temperature asked for, nearer 20 C comes first");
        object mild = set(set(criteria(), "MinTemperature", (float?)10f), "MaxTemperature", (float?)20f);
        Check(score(mild, 15f, 40) > score(mild, 19f, 40), "otherwise nearer the middle of the range asked for");
    }

    private static void CheckSettlementDistance()
    {
        Type criteriaType = mod.GetType("RiMCP.Command.SiteCriteria", true);
        MethodInfo passes = mod.GetType("RiMCP.Command.SiteSearch", true).GetMethod("PassesDistance", Static);
        Func<float?, float?, float?, bool> check = (min, max, nearest) =>
        {
            object criteria = Activator.CreateInstance(criteriaType, true);
            criteriaType.GetField("MinSettlementDistance").SetValue(criteria, min);
            criteriaType.GetField("MaxSettlementDistance").SetValue(criteria, max);
            return (bool)passes.Invoke(null, new object[] { criteria, nearest });
        };
        Check(check(null, null, null) && check(null, null, 3f), "no bounds accept any tile");
        Check(check(null, 10f, 10f) && !check(null, 10f, 10.5f), "the maximum includes its end");
        Check(!check(null, 10f, null), "a maximum needs a counted settlement within it");
        Check(check(5f, null, 5f) && !check(5f, null, 4.9f), "the minimum includes its end");
        Check(check(5f, null, null), "with no counted settlement, nothing is too near");
    }

    private static void CheckDifficultySettings()
    {
        Type settings = mod.GetType("RiMCP.Command.DifficultySettings", true);
        IList all = (IList)settings.GetProperty("All", Static).GetValue(null, null);
        Func<string, object> named = name => settings.GetMethod("Named", Static).Invoke(null, new object[] { name });
        Check(all.Count > 40 && named("threatScale") != null && named("THREATSCALE") != null && named("noSuchSetting") == null, "the panel's settings are listed and found by name");
        Func<object, string, Delegate> member = (setting, field) => (Delegate)setting.GetType().GetField(field).GetValue(setting);
        Action<string, Difficulty, float> write = (name, values, value) => member(named(name), "Write").DynamicInvoke(values, value);
        Func<string, Difficulty, float> read = (name, values) => (float)member(named(name), "Read").DynamicInvoke(values);
        Action<string, Difficulty, bool> toggle = (name, values, shown) => member(named(name), "WriteToggle").DynamicInvoke(values, shown);

        Difficulty difficulty = new Difficulty();
        write("threatScale", difficulty, 1.234f);
        Check(Math.Abs(difficulty.threatScale - 1.23f) < 0.0001f, "sliders round to their steps");
        write("colonistMoodOffset", difficulty, 5.6f);
        Check(difficulty.colonistMoodOffset == 6f, "whole-number sliders round to whole numbers");
        write("diseaseIntervalFactor", difficulty, 2f);
        Check(Math.Abs(difficulty.diseaseIntervalFactor - 0.5f) < 0.0001f && Math.Abs(read("diseaseIntervalFactor", difficulty) - 2f) < 0.0001f, "the disease slider shows the reciprocal of the stored interval, as the panel does");
        write("fixedWealthTimeFactor", difficulty, 6f);
        Check(Math.Abs(difficulty.fixedWealthTimeFactor - 2f) < 0.0001f && read("fixedWealthTimeFactor", difficulty) == 6f, "fixed wealth time is shown in twelfths");
        difficulty.peacefulTemples = false;
        toggle("peacefulTemples", difficulty, false);
        Check(difficulty.peacefulTemples, "an inverted checkbox stores the opposite of what it shows");
        Difficulty copy = (Difficulty)settings.GetMethod("Copy", Static).Invoke(null, new object[] { difficulty });
        write("threatScale", copy, 3f);
        Check(Math.Abs(difficulty.threatScale - 1.23f) < 0.0001f && copy.threatScale == 3f, "a request is checked on a copy, so a refusal leaves the screen's values alone");
    }

    private static Dictionary<string, object> SetupCall(string method, string path, string body)
    {
        object response = Invoke("RiMCP.Command.SetupCommandService", method, Request(path, "POST", body), Route());
        return Json.Deserialize<Dictionary<string, object>>((string)response.GetType().GetField("Body").GetValue(response));
    }

    private static void CheckSetupOutsideSetup()
    {
        Dictionary<string, object> state = Data(Call("SetupCommandService", "GetSetup", "/v1/setup", ns: "RiMCP.Command."));
        Check(!(bool)state["active"] && (string)state["mode"] == "visible", "at the main menu nothing is set up, and setup is visible unless the player chose otherwise");
        int revision = (int)state["revision"];
        ExpectCommandError(400, () => SetupCall("SetupBack", "/v1/setup/back", "{}"));
        ExpectCommandError(409, () => SetupCall("SetupBack", "/v1/setup/back", "{\"expectedRevision\":" + (revision + 5) + "}"));
        ExpectCommandError(409, () => SetupCall("SetupBack", "/v1/setup/back", "{\"expectedRevision\":" + revision + "}"));
        ExpectCommandError(409, () => SetupCall("SetStoryteller", "/v1/setup/storyteller", "{\"storyteller\":\"Cassandra\",\"difficulty\":\"Rough\",\"commitmentMode\":false,\"expectedRevision\":" + revision + "}"));
        ExpectCommandError(409, () => SetupCall("SetIdeoligion", "/v1/setup/ideoligion", "{\"mode\":\"classic\",\"expectedRevision\":" + revision + "}"));
        Check((int)Data(Call("SetupCommandService", "GetSetup", "/v1/setup", ns: "RiMCP.Command."))["revision"] == revision, "refused commands change nothing");
    }

    private static void CheckIdeoligionRules()
    {
        Type editor = mod.GetType("RiMCP.Command.IdeoEditor", true);
        Func<string, int, bool> valid = (text, max) => (bool)editor.GetMethod("ValidSymbol", Static).Invoke(null, new object[] { text, max });
        Check(valid("Rimmcp Testgrove", 40) && valid("Tree-folk's Way", 40) && valid("Árbol 2", 40), "letters (of any script), digits, spaces, apostrophes and hyphens are allowed");
        Check(!valid("Bad/Name", 40) && !valid("Semi;colon", 40) && !valid(null, 40), "other characters are refused, as the dialogs' text fields refuse them");
        Check(valid(new string('a', 40), 40) && !valid(new string('a', 41), 40) && !valid(new string('a', 33), 32), "names are limited to the dialogs' lengths");
        Func<Type, string> section = type => (string)editor.GetMethod("SectionOf", Static).Invoke(null, new object[] { new PreceptDef { defName = "Regression" + type.Name, preceptClass = type } });
        Check(section(typeof(Precept)) == "precepts" && section(typeof(Precept_Ritual)) == "rituals" && section(typeof(Precept_RoleMulti)) == "roles"
            && section(typeof(Precept_Building)) == "buildings" && section(typeof(Precept_RitualSeat)) == "buildings" && section(typeof(Precept_Relic)) == "relics"
            && section(typeof(Precept_Weapon)) == "weapons" && section(typeof(Precept_Animal)) == "animals" && section(typeof(Precept_Apparel)) == "apparel",
            "each precept class sorts into the section whose Add button offers it");
        Check(section(typeof(Precept_ThingStyle)) == null, "precepts the screen does not list under a section are left out");
    }

    private static void CheckAnswerConfirmation()
    {
        Runner().GetMethod("Reset", Static).Invoke(null, null);
        Type runtime = mod.GetType("RiMCP.Bridge.BridgeRuntime", true);
        object settings = Activator.CreateInstance(mod.GetType("RiMCP.Settings.RiMCPSettings", true));
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        try
        {
            List<string> log = new List<string>();
            object operation = StartOperation("choose_starting_site", "gameSetup", null, null, _ => TwoSteps(log));
            string id = OperationId(operation);
            Func<string, bool, object> answer = (confirmation, accept) => Invoke("RiMCP.Command.SetupCommandService", "AnswerConfirmation",
                Request("/v1/operations/" + id + "/answer", "POST", "{\"confirmationId\":\"" + confirmation + "\",\"accept\":" + (accept ? "true" : "false") + "}"), Route("operationId", id));
            bool? answered = null;
            operation.GetType().GetField("ConfirmationId", Any).SetValue(operation, "confirm-1");
            operation.GetType().GetField("Answer", Any).SetValue(operation, (Func<bool, string>)(accept => { answered = accept; return null; }));

            ExpectCommandError(404, () => Invoke("RiMCP.Command.SetupCommandService", "AnswerConfirmation", Request("/v1/operations/op-none/answer", "POST", "{}"), Route("operationId", "op-none")));
            ExpectCommandError(409, () => answer("confirm-1", true));
            Check(answered == null, "in visible setup the player answers, so an agent's answer does nothing");

            settings.GetType().GetField("UnattendedSetup").SetValue(settings, true);
            runtime.GetMethod("Configure", Static).Invoke(null, new[] { settings });
            ExpectCommandError(409, () => answer("confirm-2", true));
            Check(answered == null, "an answer to another question does nothing");
            Runner().GetMethod("Update", Static).Invoke(null, null);
            Runner().GetMethod("Cancel", Static).Invoke(null, new object[] { operation, "Cancelled with cancel_operation." });
            operation.GetType().GetField("ConfirmationId", Any).SetValue(operation, "confirm-1");
            ExpectCommandError(409, () => answer("confirm-1", true));
            Check(answered == null, "an answer sent after a cancel, before the operation's next step, does nothing");
            operation.GetType().GetField("CancelRequested", Any).SetValue(operation, null);
            answer("confirm-1", false);
            Check(answered == false, "in unattended setup the answer reaches the question asked");
            Check(OperationState(operation) == "running", "an answered operation goes on");
            ExpectCommandError(409, () => answer("confirm-1", true));
            Check(answered == false, "a question is answered once, so a repeat cannot press the button again");
        }
        finally
        {
            runtime.GetMethod("Configure", Static).Invoke(null, new object[] { null });
            Runner().GetMethod("Reset", Static).Invoke(null, null);
        }
    }
}
