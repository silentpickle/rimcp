using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using RimWorld;
using Verse;

// What set_game_settings does with each body: the whole reply or refusal, its log entry, and the game afterwards.
// Golden/DecisionPins.txt keeps today's output, one "case<TAB>output" line each; RIMCP_RECORD_DP=1 rewrites it.
internal static partial class Program
{
    private const string PinGoldenFile = "DecisionPins.txt";
    private const string PinRecordVariable = "RIMCP_RECORD_DP";
    private const int HttpDone = 200;
    private static readonly char[] PinColumns = { '\t' };
    private const string SettingsService = "RiMCP.Command.GameSettingsCommandService";
    private const string PinTellerNow = "DPTellerNow";
    private const string PinTellerNext = "DPTellerNext";
    private const string PinLevelNow = "DPLevelNow";
    private const string PinLevelNext = "DPLevelNext";
    private const float PinThreatNow = 1.5f;
    private const float PinThreatNext = 2.5f;
    private const float PinOddFraction = 0.77f;

    private static void RegisterDecisionPinChecks()
    {
        Test("DP1_settings_refused", () => ComparePins("settings refused", SettingsPins(SettingsRefusals)));
        Test("DP2_settings_applied", () => ComparePins("settings applied", SettingsPins(SettingsChanges)));
        Test("DP3_settings_saved", CheckSettingsSaver);
    }

    // Each case of a family must read as its line of the golden does, and the golden has no other line of that family.
    private static void ComparePins(string family, Dictionary<string, string> cases)
    {
        string path = Path.Combine(Path.GetDirectoryName(IdeoGoldenPath()), PinGoldenFile);
        Dictionary<string, string> golden = File.Exists(path)
            ? File.ReadAllLines(path).Select(line => line.Split(PinColumns, 2)).ToDictionary(parts => parts[0], parts => parts[1])
            : new Dictionary<string, string>();
        string start = family + ": ";
        Dictionary<string, string> actual = cases.ToDictionary(pair => start + pair.Key, pair => pair.Value.Replace("\n", "\\n"));
        if (Environment.GetEnvironmentVariable(PinRecordVariable) == "1")
        {
            IEnumerable<KeyValuePair<string, string>> kept = golden.Where(pair => !pair.Key.StartsWith(start, StringComparison.Ordinal)).Concat(actual);
            File.WriteAllLines(path, kept.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key + "\t" + pair.Value));
            return;
        }
        CompareGolden(family, golden.Where(pair => pair.Key.StartsWith(start, StringComparison.Ordinal)).ToDictionary(pair => pair.Key, pair => pair.Value), actual);
    }

    // The call's reply without the load's own id, or its refusal, then its entry in the agents' log.
    private static string LoggedCall(string tool, Func<string> call)
    {
        LogCall("Reset");
        try
        {
            LogCall("Begin", tool, null);
            string reply = Regex.Replace(Outcome(call), "\"loadId\":\"[^\"]*\"", "\"loadId\":#");
            Match refusal = Regex.Match(reply, "^refused ([0-9]+): (.*)$", RegexOptions.Singleline);
            if (refusal.Success)
            {
                LogCall("End", int.Parse(refusal.Groups[1].Value, CultureInfo.InvariantCulture), refusal.Groups[refusal.Groups.Count - 1].Value, null);
            }
            else
            {
                LogCall("End", HttpDone, null, (bool?)null);
            }
            object entry = LogEntries().Last();
            string targets = string.Join(" ", ((IEnumerable)entry.GetType().GetField("Targets").GetValue(entry)).Cast<object>().Select(target => Field<string>(target, "ThingId")).ToArray());
            return reply + " || " + Describe(entry) + (Field<bool>(entry, "Decision") ? " decision" : "") + " at [" + targets + "]";
        }
        finally
        {
            LogCall("Reset");
        }
    }

    // One body for set_game_settings, and what its game has that an ordinary one has not.
    private sealed class SettingsCase
    {
        public string Name;
        public string Body;
        public Action<Storyteller> Arrange = _ => { };
        public bool NoGame;
        public bool NoTeller;
    }

    private static readonly SettingsCase[] SettingsRefusals =
    {
        new SettingsCase { Name = "storyteller without a game", Body = "{\"storytellerDefName\":\"DPTellerNext\"}", NoGame = true },
        new SettingsCase { Name = "difficulty without a game", Body = "{\"difficultyDefName\":\"DPLevelNext\"}", NoGame = true },
        new SettingsCase { Name = "storyteller before one is chosen", Body = "{\"storytellerDefName\":\"DPTellerNext\",\"pauseOnLoad\":true}", NoTeller = true },
        new SettingsCase { Name = "storyteller unknown", Body = "{\"storytellerDefName\":\"DPNothing\",\"difficultyDefName\":\"DPLevelNext\",\"pauseOnLoad\":true}" },
        new SettingsCase { Name = "storyteller not listed", Body = "{\"storytellerDefName\":\"DPTellerHidden\"}" },
        new SettingsCase { Name = "difficulty unknown", Body = "{\"storytellerDefName\":\"DPTellerNext\",\"difficultyDefName\":\"DPNothing\",\"pauseOnLoad\":true}" },
        new SettingsCase { Name = "difficulty custom", Body = "{\"difficultyDefName\":\"DPLevelCustom\"}" },
        new SettingsCase { Name = "both unknown", Body = "{\"storytellerDefName\":\"DPNothing\",\"difficultyDefName\":\"DPNothing\"}" },
        new SettingsCase { Name = "nothing asked", Body = "{}" },
    };

    private static readonly SettingsCase[] SettingsChanges =
    {
        new SettingsCase { Name = "storyteller", Body = "{\"storytellerDefName\":\"DPTellerNext\"}" },
        new SettingsCase { Name = "storyteller as it is", Body = "{\"storytellerDefName\":\"DPTellerNow\"}" },
        new SettingsCase { Name = "difficulty", Body = "{\"difficultyDefName\":\"DPLevelNext\"}" },
        new SettingsCase { Name = "difficulty as it is", Body = "{\"difficultyDefName\":\"DPLevelNow\"}" },
        new SettingsCase { Name = "difficulty with no values yet", Body = "{\"difficultyDefName\":\"DPLevelNow\"}", Arrange = teller => teller.difficulty = null },
        new SettingsCase { Name = "difficulty with its own inactive threats", Body = "{\"difficultyDefName\":\"DPLevelNow\"}", Arrange = teller => teller.difficulty.anomalyThreatsInactiveFraction = PinOddFraction },
        new SettingsCase { Name = "difficulty with its own active threats", Body = "{\"difficultyDefName\":\"DPLevelNow\"}", Arrange = teller => teller.difficulty.anomalyThreatsActiveFraction = PinOddFraction },
        new SettingsCase { Name = "difficulty with its own study speed", Body = "{\"difficultyDefName\":\"DPLevelNow\"}", Arrange = teller => teller.difficulty.studyEfficiencyFactor = PinOddFraction },
        new SettingsCase { Name = "difficulty with another value of its own", Body = "{\"difficultyDefName\":\"DPLevelNow\"}", Arrange = teller => teller.difficulty.threatScale = PinOddFraction },
        new SettingsCase { Name = "options", Body = "{\"pauseOnLoad\":true,\"automaticPauseMode\":\"never\"}" },
        new SettingsCase { Name = "options as they are", Body = "{\"pauseOnLoad\":false}" },
        new SettingsCase { Name = "options without a game", Body = "{\"pauseOnLoad\":true}", NoGame = true },
        new SettingsCase { Name = "options before a storyteller is chosen", Body = "{\"pauseOnLoad\":true}", NoTeller = true },
        new SettingsCase { Name = "storyteller and options", Body = "{\"storytellerDefName\":\"DPTellerNext\",\"pauseOnLoad\":true}" },
        new SettingsCase { Name = "everything", Body = "{\"storytellerDefName\":\"DPTellerNext\",\"difficultyDefName\":\"DPLevelNext\",\"pauseOnLoad\":true}" },
        new SettingsCase { Name = "everything as it is", Body = "{\"storytellerDefName\":\"DPTellerNow\",\"difficultyDefName\":\"DPLevelNow\",\"pauseOnLoad\":false}" },
    };

    private static Dictionary<string, string> SettingsPins(SettingsCase[] cases)
    {
        return cases.ToDictionary(each => each.Name, SettingsPin);
    }

    // The defs the cases name, for one call: two storytellers and one that is not listed, two presets and the custom
    // one, a thing whose cost follows the difficulty, and a recipe made again when that changes.
    private sealed class SettingsDefs : IDisposable
    {
        public readonly ThingDef Mortar = new ThingDef
        {
            defName = "DPMortar",
            costListForDifficulty = new CostListForDifficulty { difficultyVar = "classicMortars", costList = new List<ThingDefCountClass> { new ThingDefCountClass(new ThingDef { defName = "DPSteel" }, 1) } },
        };
        public readonly RecipeDef Recipe = new RecipeDef { defName = "DPRecipe", regenerateOnDifficultyChange = true };
        private readonly List<Action> removals = new List<Action>();

        public SettingsDefs()
        {
            Add(new StorytellerDef { defName = PinTellerNow, label = "teller now", listVisible = true });
            Add(new StorytellerDef { defName = PinTellerNext, label = "teller next", listVisible = true, comps = { new StorytellerCompProperties { compClass = typeof(StorytellerComp_Disease) } } });
            Add(new StorytellerDef { defName = "DPTellerHidden", label = "teller hidden", listVisible = false });
            Add(new DifficultyDef { defName = PinLevelNow, label = "level now", threatScale = PinThreatNow });
            Add(new DifficultyDef { defName = PinLevelNext, label = "level next", threatScale = PinThreatNext, classicMortars = true });
            Add(new DifficultyDef { defName = "DPLevelCustom", label = "level custom", isCustom = true });
            Add(Mortar);
            Recipe.products.Add(new ThingDefCountClass(Mortar, 1));
            // Two until the recipe is made again; then one with the classic mortar's cost, and none without.
            Recipe.ingredients.Add(new IngredientCount());
            Recipe.ingredients.Add(new IngredientCount());
            Add(Recipe);
        }

        private void Add<T>(T def) where T : Def
        {
            DefDatabase<T>.Add(def);
            removals.Add(() => typeof(DefDatabase<T>).GetMethod("Remove", Static).Invoke(null, new object[] { def }));
        }

        public void Dispose()
        {
            removals.ForEach(remove => remove());
        }
    }

    private static string ReplyBody(object response)
    {
        return Field<string>(response, "Body");
    }

    // What a change can touch: the storyteller and its parts, the difficulty's values, the cost and the recipe that
    // follow it, and the options.
    private static string SettingsState(Storyteller teller, SettingsDefs defs)
    {
        object costly = typeof(CostListForDifficulty).GetField("cachedApplies", Instance).GetValue(defs.Mortar.costListForDifficulty);
        string colony = teller == null ? "no storyteller" : teller.def.defName + " with " + teller.storytellerComps.Count + " parts, " + teller.difficultyDef.defName + " " + DifficultyText(teller.difficulty);
        return colony + ", cost follows=" + costly + ", ingredients=" + defs.Recipe.ingredients.Count + ", " + PrefsText();
    }

    private static string DifficultyText(Difficulty values)
    {
        return values == null ? "no values" : string.Join("/", new[] { values.threatScale, values.anomalyThreatsInactiveFraction, values.anomalyThreatsActiveFraction, values.studyEfficiencyFactor }.Select(value => Value(value)).ToArray());
    }

    // The checks above keep their own saver in place, so this one says that the game's is there otherwise.
    private static void CheckSettingsSaver()
    {
        var saver = (Action)mod.GetType(SettingsService, true).GetField("SavePreferences", Static).GetValue(null);
        Check(saver.Method == typeof(Prefs).GetMethod("Save", Static), "a changed option is saved by the game's own Prefs.Save");
    }

    private static string SettingsPin(SettingsCase each)
    {
        FieldInfo data = typeof(Prefs).GetField("data", Static);
        FieldInfo saver = mod.GetType(SettingsService, true).GetField("SavePreferences", Static);
        object options = data.GetValue(null);
        object save = saver.GetValue(null);
        string result = null;
        using (var defs = new SettingsDefs())
        {
            WithSightGame(sight =>
            {
                Storyteller teller = each.NoTeller ? null : new Storyteller(DefDatabase<StorytellerDef>.GetNamed(PinTellerNow), DefDatabase<DifficultyDef>.GetNamed(PinLevelNow));
                sight.Game.storyteller = teller;
                if (teller != null)
                {
                    // As in play, where the cost was already worked out at the present difficulty.
                    defs.Mortar.costListForDifficulty.RecacheApplies();
                    each.Arrange(teller);
                }
                Current.Game = each.NoGame ? null : sight.Game;
                data.SetValue(null, new PrefsData());
                var saves = new List<string>();
                saver.SetValue(null, (Action)(() => saves.Add(" || saved with " + SettingsState(teller, defs))));
                Difficulty before = teller?.difficulty;
                try
                {
                    result = LoggedCall("set_game_settings", () => ReplyBody(Invoke(SettingsService, "SetSettings", Request("/v1/settings", "PUT", each.Body), Route())));
                    result += string.Concat(saves) + " || then " + SettingsState(teller, defs) + (ReferenceEquals(before, teller?.difficulty) ? "" : " in new values");
                }
                finally
                {
                    saver.SetValue(null, save);
                    data.SetValue(null, options);
                }
            });
        }
        return result;
    }
}
