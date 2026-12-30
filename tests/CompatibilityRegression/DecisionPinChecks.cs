using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using RimWorld;
using RimWorld.Planet;
using Verse;

// What set_game_settings does with each body: the whole reply or refusal, its log entry, and the game afterwards.
// What respond_to_quest does when it accepts a quest, asks the game's question first, or refuses.
// What an operation waiting for the game's question offers, does with an answer, and leaves when it ends.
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
    private const string QuestService = "RiMCP.Command.DecisionCommandService";
    private const int PinQuestId = 31;
    private const int PinColonistId = 4101;
    private const int PinGuestId = 4102;
    private const int PinGoodwill = 12;

    private static void RegisterDecisionPinChecks()
    {
        Test("DP1_settings_refused", () => ComparePins("settings refused", SettingsPins(SettingsRefusals)));
        Test("DP2_settings_applied", () => ComparePins("settings applied", SettingsPins(SettingsChanges)));
        Test("DP3_settings_saved", CheckSettingsSaver);
        Test("DP4_questions_asked", () => ComparePins("question asked", QuestionPins(QuestionsAsked())));
        Test("DP5_questions_answered", () => ComparePins("question answered", QuestionPins(QuestionsAnswered())));
        Test("DP6_buttons_pressed", () => ComparePins("button pressed", QuestionPins(ButtonsPressed())));
        Test("DP7_waits_ended", () => ComparePins("wait ended", QuestionPins(WaitsEnded())));
        Test("DP8_questions_counted", CheckQuestionsCounted);
        Test("DP9_quest_refused", () => ComparePins("quest refused", QuestPins(QuestsRefused())));
        Test("DP10_quest_accepted", () => ComparePins("quest accepted", QuestPins(QuestsAccepted())));
        Test("DP11_favor_asked", () => ComparePins("favor asked", QuestPins(FavorsAsked())));
        Test("DP12_quest_rule", CheckQuestRule);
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

    // An operation waiting for the game's question, with the windows that ask it on the window stack.
    private sealed class PinQuestion
    {
        public readonly object Operation;
        public readonly Dialog_MessageBox Box = Blank<Dialog_MessageBox>();
        public readonly Dialog_MessageBox SecondBox = Blank<Dialog_MessageBox>();
        public readonly Dialog_ModMismatch Mods = Blank<Dialog_ModMismatch>();
        public readonly FloatMenu Menu = Blank<FloatMenu>();
        public readonly List<string> Log = new List<string>();
        public List<Window> Asking = new List<Window>();
        public string Message;
        public string StaleReason;
        public bool Proceeded;
        public bool Holds = true;
        public Dictionary<string, object> Details = new Dictionary<string, object>();
        private IEnumerator steps;

        public PinQuestion()
        {
            Operation = StartOperation("load_game", "gameSetup", null, null, _ => TwoSteps(new List<string>()));
            Box.text = "Load <b>anyway</b>?";
            Box.buttonAAction = () => Did("yes");
            Box.acceptAction = () => Did("enter");
            Box.buttonBAction = () => Did("no");
            SecondBox.text = "Sure?";
            SecondBox.buttonAAction = () => Did("second yes");
            SetSightField(Mods, "loadAction", (Action)(() => Did("load anyway")));
        }

        // What the game does, and which windows are open while it does it.
        private void Did(string what)
        {
            Log.Add(what + " with " + Windows());
        }

        public string Windows()
        {
            return "[" + string.Join(" ", Asking.Where(Find.WindowStack.IsOpen).Select(NameOf).ToArray()) + "]";
        }

        private string NameOf(Window window)
        {
            return window == SecondBox ? "secondBox" : window.GetType().Name;
        }

        public void Set(string field, object value)
        {
            SetSightField(Operation, field, value);
        }

        // One frame of the wait: the step it reports, that it is over, or how it broke off.
        public void Step()
        {
            if (steps == null) steps = Begin();
            try
            {
                Log.Add(steps.MoveNext() ? "step " + steps.Current : "over");
            }
            catch (Exception e) when (e.GetType().Name == "OperationEnded")
            {
                Log.Add("ended " + Field<string>(e, "State") + ": " + e.Message);
            }
        }

        private IEnumerator Begin()
        {
            Array details = Array.CreateInstance(NoDetails().GetType().GetElementType(), Details.Count);
            int next = 0;
            foreach (KeyValuePair<string, object> detail in Details)
            {
                details.SetValue(Invoke("RiMCP.Read.Dto", "Field", detail.Key, detail.Value), next++);
            }
            Action hold = () => Log.Add("held");
            return ((IEnumerable)Invoke("RiMCP.Command.Confirmations", "Await", Operation, Asking, "modMismatch", Message,
                (Func<bool>)(() => Proceeded), (Func<string>)(() => StaleReason), Holds ? hold : null, details)).GetEnumerator();
        }

        public void Answer(bool accept)
        {
            Log.Add((accept ? "accept" : "decline") + ": " + (AnswerOf(Operation)(accept) ?? "taken"));
        }

        public void Press(string button, Action action)
        {
            if (action == null)
            {
                Log.Add(button + " does nothing");
                return;
            }
            Log.Add("press " + button);
            action();
        }

        // As the runner does with an operation that stops or finishes.
        public void Stop()
        {
            ((IDisposable)steps).Dispose();
        }

        // The id counts every question of the process, so only its shape is kept. A field that is there but null isn't
        // written, so they are counted too.
        public override string ToString()
        {
            string confirmation = (string)Invoke("RiMCP.Util.Json", "Serialize", Asked(Operation)) + " of " + (Asked(Operation)?.Count ?? 0) + " fields";
            string id = (string)OperationField(Operation, "ConfirmationId");
            string text = OperationState(Operation) + " " + (id ?? "no id") + " " + confirmation + (AnswerOf(Operation) == null ? " unanswerable" : " answerable") + " " + Windows();
            return Regex.Replace(text, "confirm-[0-9]+", "confirm-#") + " || " + string.Join("; ", Log.ToArray());
        }
    }

    private sealed class QuestionCase
    {
        public string Name;
        public bool Attended;
        public Func<PinQuestion, Window[]> Ask = question => new Window[] { question.Box };
        public Action<PinQuestion> Arrange = _ => { };
        public Action<PinQuestion> Then = _ => { };
    }

    private static IEnumerable<QuestionCase> QuestionsAsked()
    {
        yield return new QuestionCase { Name = "a box" };
        yield return new QuestionCase { Name = "a box in the caller's words", Arrange = question => question.Message = "The caller's words." };
        yield return new QuestionCase { Name = "a box the player answers", Attended = true };
        yield return new QuestionCase { Name = "a mod list", Ask = question => new Window[] { question.Mods } };
        yield return new QuestionCase { Name = "a mod list in the caller's words", Ask = question => new Window[] { question.Mods }, Arrange = question => question.Message = "The caller's words." };
        yield return new QuestionCase { Name = "a mod list the player answers", Attended = true, Ask = question => new Window[] { question.Mods } };
        yield return new QuestionCase { Name = "another window", Ask = question => new Window[] { question.Menu } };
        yield return new QuestionCase { Name = "a mod list and a box", Ask = question => new Window[] { question.Mods, question.Box } };
        yield return new QuestionCase { Name = "details", Arrange = question => question.Details = new Dictionary<string, object> { { "save", "Colony" }, { "missing", null }, { "kind", "overruled" } } };
    }

    private static IEnumerable<QuestionCase> QuestionsAnswered()
    {
        Func<PinQuestion, Window[]> mods = question => new Window[] { question.Mods };
        Func<PinQuestion, Window[]> both = question => new Window[] { question.Mods, question.SecondBox, question.Box };
        yield return new QuestionCase { Name = "a box, yes", Then = question => question.Answer(true) };
        yield return new QuestionCase { Name = "a box, no", Then = question => question.Answer(false) };
        yield return new QuestionCase { Name = "a box, no with nothing to do", Arrange = question => question.Box.buttonBAction = null, Then = question => question.Answer(false) };
        yield return new QuestionCase { Name = "a mod list, yes", Ask = mods, Then = question => question.Answer(true) };
        yield return new QuestionCase { Name = "a mod list, no", Ask = mods, Then = question => question.Answer(false) };
        yield return new QuestionCase { Name = "the first box of several windows, yes", Ask = both, Then = question => question.Answer(true) };
        yield return new QuestionCase { Name = "the first box of several windows, no", Ask = both, Then = question => question.Answer(false) };
        foreach (KeyValuePair<string, Action<PinQuestion>> end in QuestionEnds())
        {
            yield return new QuestionCase { Name = "yes when " + end.Key, Then = end.Value + (question => question.Answer(true)) };
            yield return new QuestionCase { Name = "no when " + end.Key, Then = end.Value + (question => question.Answer(false)) };
        }
    }

    // Why a question no longer applies, each on its own, then together in the order they are given.
    private static Dictionary<string, Action<PinQuestion>> QuestionEnds()
    {
        Action<PinQuestion> stale = question => question.StaleReason = LoadRefused;
        Action<PinQuestion> cancelled = question => question.Set("CancelRequested", "by an agent");
        Action<PinQuestion> done = question => question.Set("State", "succeeded");
        return new Dictionary<string, Action<PinQuestion>>
        {
            { "stale", stale },
            { "cancelled", cancelled },
            { "revoked", question => question.Set("RevokeRequested", "by the player") },
            { "done", done },
            { "stale and cancelled", stale + cancelled },
            { "stale, cancelled and done", stale + cancelled + done },
        };
    }

    // The dialogs' own buttons and Enter key, which the player uses.
    private static IEnumerable<QuestionCase> ButtonsPressed()
    {
        Func<PinQuestion, Window[]> all = question => new Window[] { question.Box, question.SecondBox, question.Mods };
        Action<PinQuestion> press = question =>
        {
            question.Press("yes", question.Box.buttonAAction);
            question.Press("enter", question.Box.acceptAction);
            question.Press("no", question.Box.buttonBAction);
            question.Press("second yes", question.SecondBox.buttonAAction);
            question.Press("second enter", question.SecondBox.acceptAction);
            question.Press("load anyway", (Action)typeof(Dialog_ModMismatch).GetField("loadAction", Instance).GetValue(question.Mods));
        };
        yield return new QuestionCase { Name = "while it applies", Ask = all, Then = press };
        yield return new QuestionCase { Name = "while it applies, with the player", Attended = true, Ask = all, Then = press };
        foreach (KeyValuePair<string, Action<PinQuestion>> end in QuestionEnds())
        {
            yield return new QuestionCase { Name = "when " + end.Key, Ask = all, Then = end.Value + press };
        }
    }

    private static IEnumerable<QuestionCase> WaitsEnded()
    {
        Func<PinQuestion, Window[]> two = question => new Window[] { question.Box, question.Mods };
        Action<PinQuestion> step = question => question.Step();
        yield return new QuestionCase { Name = "not yet", Ask = two, Then = step + step };
        yield return new QuestionCase { Name = "not yet, with nothing to hold", Arrange = question => question.Holds = false, Then = step };
        yield return new QuestionCase { Name = "the game went on", Ask = two, Then = question => { question.Proceeded = true; question.Step(); } };
        yield return new QuestionCase { Name = "the game went on before the first frame", Arrange = question => question.Proceeded = true };
        yield return new QuestionCase { Name = "one of two windows closed", Ask = two, Then = question => { question.Box.Close(false); question.Step(); } };
        yield return new QuestionCase { Name = "every window closed", Then = question => { question.Box.Close(false); question.Step(); } };
        yield return new QuestionCase { Name = "no window at all", Ask = _ => Array.Empty<Window>() };
        yield return new QuestionCase { Name = "stale", Ask = two, Then = question => { question.StaleReason = LoadRefused; question.Step(); } };
        yield return new QuestionCase { Name = "stale before the first frame", Arrange = question => question.StaleReason = LoadRefused };
        yield return new QuestionCase { Name = "stale once the game went on", Then = question => { question.StaleReason = LoadRefused; question.Proceeded = true; question.Step(); } };
        yield return new QuestionCase { Name = "the operation stopped", Ask = two, Then = question => question.Stop() };
        yield return new QuestionCase { Name = "the operation is done", Ask = two, Then = question => { question.Set("State", "cancelled"); question.Stop(); } };
    }

    // Each question has the next number, taken when its operation first waits, and the operation and its reply agree.
    private static void CheckQuestionsCounted()
    {
        var ids = new List<int>();
        Action<PinQuestion> count = question =>
        {
            string id = (string)OperationField(question.Operation, "ConfirmationId");
            Check((string)Asked(question.Operation)["confirmationId"] == id, "the reply gives the id that answers it: " + id);
            ids.Add(int.Parse(id.Substring("confirm-".Length), CultureInfo.InvariantCulture));
        };
        QuestionPin(new QuestionCase { Name = "first", Then = count });
        QuestionPin(new QuestionCase { Name = "second", Then = count });
        Check(ids[1] == ids[0] + 1, "a question has the number after the last one's: " + string.Join(", ", ids));
    }

    private static Dictionary<string, string> QuestionPins(IEnumerable<QuestionCase> cases)
    {
        return cases.ToDictionary(each => each.Name, QuestionPin);
    }

    private static string QuestionPin(QuestionCase each)
    {
        MethodInfo configure = mod.GetType("RiMCP.Bridge.BridgeRuntime", true).GetMethod("Configure", Static);
        object settings = Activator.CreateInstance(mod.GetType("RiMCP.Settings.RiMCPSettings", true));
        settings.GetType().GetField("UnattendedSetup").SetValue(settings, !each.Attended);
        configure.Invoke(null, new[] { settings });
        try
        {
            var question = new PinQuestion();
            question.Asking = each.Ask(question).ToList();
            each.Arrange(question);
            return OnIdeoScreen(null, () => WithMessages(() =>
            {
                question.Step();
                each.Then(question);
                return question.ToString();
            }), question.Asking.ToArray());
        }
        finally
        {
            configure.Invoke(null, new object[] { null });
            Runner().GetMethod("Reset", Static).Invoke(null, null);
        }
    }

    // The call, and then the messages it put on the player's screen, which are taken off again.
    private static string WithMessages(Func<string> call)
    {
        var live = (List<Message>)typeof(Messages).GetField("liveMessages", Static).GetValue(null);
        MessageTypeDef rejected = MessageTypeDefOf.RejectInput;
        MessageTypeDef completed = MessageTypeDefOf.TaskCompletion;
        MessageTypeDefOf.RejectInput = new MessageTypeDef { defName = "RejectInput" };
        MessageTypeDefOf.TaskCompletion = new MessageTypeDef { defName = "TaskCompletion" };
        try
        {
            string result = call();
            return result + " || told [" + string.Join("; ", live.Select(message => message.def.defName + ": " + message.text).ToArray()) + "]";
        }
        finally
        {
            live.Clear();
            MessageTypeDefOf.RejectInput = rejected;
            MessageTypeDefOf.TaskCompletion = completed;
        }
    }

    // A requirement of the quest's own, which can change its mind.
    private sealed class PinRequirement : QuestPart_RequirementsToAccept
    {
        public Func<AcceptanceReport> Report = () => true;
        public Func<Pawn, bool> Takes = _ => true;

        public override AcceptanceReport CanAccept()
        {
            return Report();
        }

        public override bool CanPawnAccept(Pawn p)
        {
            return Takes(p);
        }
    }

    // A quest on offer in a colony with a colonist and a guest on the road. The colonist can do no
    // social work, which is what the game warns of before it gives them royal favor.
    private sealed class PinOffer
    {
        public readonly Quest Quest = Blank<Quest>();
        public readonly PinRequirement Requirement = new PinRequirement();
        public readonly QuestPart_GiveRoyalFavor Favor = new QuestPart_GiveRoyalFavor { giveToAccepter = true };
        public readonly Pawn Colonist;

        public PinOffer(SightGame sight)
        {
            Game game = sight.Game;
            game.signalManager = new SignalManager();
            game.uniqueIDsManager = new UniqueIDsManager();
            Colonist = Person(PinColonistId, "Ada", sight.Player);
            Favor.faction = Blank<Faction>();
            Favor.faction.Name = "Empire";
            var caravan = Blank<Caravan>();
            caravan.pawns = new ThingOwner<Pawn>();
            caravan.pawns.InnerListForReading.AddRange(new[] { Person(PinGuestId, "Bo", null), Colonist });
            World world = game.World;
            world.worldObjects = Blank<WorldObjectsHolder>();
            SetSightField(world.worldObjects, "caravans", new List<Caravan> { caravan });
            SetSightField(world.worldObjects, "travellingTransporters", new List<TravellingTransporters>());
            world.worldPawns = new WorldPawns();
            // What the window stack needs to open a dialog, and the world view, which hears of it.
            world.UI = Blank<WorldInterface>();
            world.UI.selector = new WorldSelector();
            SetSightField(Find.WindowStack, "removeWindowsOfTypeTmpList", new List<Window>());
            Quest.id = PinQuestId;
            Quest.name = "Lost Travelers";
            Quest.acceptanceTick = -1;
            Quest.acceptanceExpireTick = -1;
            Quest.dismissed = true;
            SetSightField(Quest, "parts", new List<QuestPart>());
            Add(Requirement);
            game.questManager.QuestsListForReading.Add(Quest);
        }

        private static Pawn Person(int id, string name, Faction faction)
        {
            Pawn person = HealthPawn();
            person.def.defName = "Human";
            person.def.race.intelligence = Intelligence.Humanlike;
            person.thingIDNumber = id;
            person.Name = new NameSingle(name);
            person.skills = Blank<Pawn_SkillTracker>();
            var social = Blank<SkillRecord>();
            SetSightField(social, "cachedTotallyDisabled", BoolUnknown.True);
            SetSightField(social, "cachedPermanentlyDisabled", BoolUnknown.False);
            person.skills.skills = new List<SkillRecord> { social };
            SetSightField(person, "factionInt", faction);
            return person;
        }

        public T Add<T>(T part) where T : QuestPart
        {
            return StayGame.Add(part, Quest);
        }

        // Three choices: goodwill, one with nothing in it, and goodwill with these parts of the quest.
        public void OfferRewards(params QuestPart[] withLast)
        {
            var choice = Add(new QuestPart_Choice());
            choice.choices.Add(new QuestPart_Choice.Choice { rewards = { new Reward_Goodwill { amount = PinGoodwill, faction = Favor.faction } } });
            choice.choices.Add(new QuestPart_Choice.Choice());
            choice.choices.Add(new QuestPart_Choice.Choice { rewards = { new Reward_Goodwill { amount = -PinGoodwill, faction = Favor.faction } }, questParts = withLast.ToList() });
            withLast.ToList().ForEach(part => Add(part));
        }

        public override string ToString()
        {
            string choices = string.Join(",", Quest.PartsListForReading.OfType<QuestPart_Choice>().Select(choice => choice.choices.Count.ToString(CultureInfo.InvariantCulture)).ToArray());
            return Quest.State + " by " + (Quest.AccepterPawn?.LabelShort ?? "nobody") + (Quest.dismissed ? " dismissed" : "") + " parts " + string.Join(",", Quest.PartsListForReading.Select(part => part.GetType().Name).ToArray()) + " choices [" + choices + "]"
                + " windows [" + string.Join(" ", Find.WindowStack.Windows.OfType<Dialog_MessageBox>().Select(box => box.text.ToString()).ToArray()) + "]";
        }
    }

    private sealed class QuestCase
    {
        public string Name;
        public string Body = "{}";
        public Action<PinOffer> Arrange = _ => { };
        // What comes between the game's question and the player's yes, or null when nobody answers.
        public Action<PinOffer> Confirm;
    }

    private static string AcceptedBy(int id)
    {
        return "{\"accepter\":\"Human" + id.ToString(CultureInfo.InvariantCulture) + "\"}";
    }

    private static IEnumerable<QuestCase> QuestsRefused()
    {
        Action<PinOffer> favor = offer => offer.Add(offer.Favor);
        Action<PinOffer> rewards = offer => offer.OfferRewards();
        yield return new QuestCase { Name = "under way", Arrange = offer => offer.Quest.acceptanceTick = 1 };
        yield return new QuestCase { Name = "expired", Arrange = offer => offer.Quest.acceptanceExpireTick = 1 };
        yield return new QuestCase { Name = "a requirement with a reason", Arrange = offer => offer.Requirement.Report = () => "Needs a <b>throne</b> room" };
        yield return new QuestCase { Name = "a requirement with no reason", Arrange = offer => offer.Requirement.Report = () => false };
        yield return new QuestCase { Name = "no reward chosen", Arrange = rewards };
        yield return new QuestCase { Name = "reward below the first", Body = "{\"reward\":-1}", Arrange = rewards };
        yield return new QuestCase { Name = "reward past the last", Body = "{\"reward\":3}", Arrange = rewards };
        yield return new QuestCase { Name = "reward with nothing in it", Body = "{\"reward\":1}", Arrange = rewards };
        yield return new QuestCase { Name = "reward for a quest without choices", Body = "{\"reward\":0}" };
        yield return new QuestCase { Name = "no accepter named", Arrange = favor };
        yield return new QuestCase { Name = "no accepter named for the reward", Body = "{\"reward\":2}", Arrange = offer => offer.OfferRewards(offer.Favor) };
        yield return new QuestCase { Name = "accepter unknown", Body = "{\"accepter\":\"Human1\"}", Arrange = favor };
        yield return new QuestCase { Name = "accepter no colonist", Body = AcceptedBy(PinGuestId), Arrange = favor };
        yield return new QuestCase { Name = "accepter not taken", Body = AcceptedBy(PinColonistId), Arrange = favor + (offer => offer.Requirement.Takes = pawn => pawn != offer.Colonist) };
        yield return new QuestCase { Name = "accepter not needed", Body = AcceptedBy(PinColonistId) };
        yield return new QuestCase { Name = "accepter not needed for the reward", Body = "{\"reward\":0,\"accepter\":\"Human4101\"}", Arrange = offer => offer.OfferRewards(offer.Favor) };
    }

    private static IEnumerable<QuestCase> QuestsAccepted()
    {
        Action<PinOffer> social = offer => SetSightField(offer.Colonist.skills.skills[0], "cachedTotallyDisabled", BoolUnknown.False);
        yield return new QuestCase { Name = "plainly" };
        yield return new QuestCase { Name = "for the first reward", Body = "{\"reward\":0}", Arrange = offer => offer.OfferRewards(offer.Favor) };
        yield return new QuestCase { Name = "for the last reward", Body = "{\"reward\":2}", Arrange = offer => offer.OfferRewards() };
        yield return new QuestCase { Name = "by a colonist", Body = AcceptedBy(PinColonistId), Arrange = social + (offer => offer.Add(offer.Favor)) };
        yield return new QuestCase { Name = "by a colonist's full id", Body = "{\"accepter\":\"Thing_Human4101\"}", Arrange = social + (offer => offer.Add(offer.Favor)) };
        yield return new QuestCase { Name = "by a colonist for the last reward", Body = "{\"reward\":2,\"accepter\":\"Human4101\"}", Arrange = social + (offer => offer.OfferRewards(offer.Favor)) };
        yield return new QuestCase { Name = "no more, once checked", Arrange = offer => offer.Requirement.Report = Once() };
    }

    // Yes the first time, and no from then on.
    private static Func<AcceptanceReport> Once()
    {
        int asked = 0;
        return () => asked++ == 0;
    }

    private static IEnumerable<QuestCase> FavorsAsked()
    {
        Action<PinOffer> favor = offer => offer.Add(offer.Favor);
        string ada = AcceptedBy(PinColonistId);
        yield return new QuestCase { Name = "not answered", Body = ada, Arrange = favor };
        yield return new QuestCase { Name = "for a reward, not answered", Body = "{\"reward\":2,\"accepter\":\"Human4101\"}", Arrange = offer => offer.OfferRewards(offer.Favor) };
        yield return new QuestCase { Name = "yes", Body = ada, Arrange = favor, Confirm = _ => { } };
        yield return new QuestCase { Name = "yes for a reward", Body = "{\"reward\":2,\"accepter\":\"Human4101\"}", Arrange = offer => offer.OfferRewards(offer.Favor), Confirm = _ => { } };
        yield return new QuestCase { Name = "yes once under way", Body = ada, Arrange = favor, Confirm = offer => offer.Quest.acceptanceTick = 1 };
        yield return new QuestCase { Name = "yes once it can't be accepted", Body = ada, Arrange = favor, Confirm = offer => offer.Requirement.Report = () => false };
        yield return new QuestCase { Name = "yes once the colonist isn't taken", Body = ada, Arrange = favor, Confirm = offer => offer.Requirement.Takes = _ => false };
    }

    private static Dictionary<string, string> QuestPins(IEnumerable<QuestCase> cases)
    {
        return cases.ToDictionary(each => each.Name, QuestPin);
    }

    private static string QuestPin(QuestCase each)
    {
        string result = null;
        FieldInfo check = mod.GetType(QuestService, true).GetField("CanAccept", Static);
        object game = check.GetValue(null);
        LoadedLanguage spoken = LanguageDatabase.activeLanguage;
        LanguageDatabase.activeLanguage = QuestLanguage();
        try
        {
            OnIdeoScreen<object>(null, () =>
            {
                WithSightGame(sight =>
                {
                    var offer = new PinOffer(sight);
                    check.SetValue(null, (Func<Quest, AcceptanceReport>)(_ => offer.Requirement.CanAccept()));
                    result = WithMessages(() => AcceptOffer(each, offer));
                });
                return null;
            });
        }
        finally
        {
            LanguageDatabase.activeLanguage = spoken;
            check.SetValue(null, game);
            Interactions().GetMethod("Reset", Static).Invoke(null, null);
        }
        // Dialogs and their pages are counted for the whole process.
        return Regex.Replace(Regex.Replace(result, "dialog-[0-9]+", "dialog-#"), "\"page\":[0-9]+", "\"page\":#");
    }

    // The game's words for what these cases make it say.
    private static LoadedLanguage QuestLanguage()
    {
        LoadedLanguage language = PlainLanguage();
        var words = new Dictionary<string, string>
        {
            { "MessageCannotAcceptQuest", "That quest can't be accepted." },
            { "MessageQuestAccepted", "{0} accepted {1}." },
            { "QuestGivesRoyalFavor", "The quest gives favor." },
            { "RoyalIncapableOfSocial", "They can't do social work." },
            { "WantToContinue", "Continue?" },
            { "Confirm", "Confirm" },
            { "GoBack", "Go back" },
        };
        foreach (KeyValuePair<string, string> word in words)
        {
            language.keyedReplacements.Add(word.Key, new LoadedLanguage.KeyedReplacement { key = word.Key, value = word.Value });
        }
        return language;
    }

    // The checks above answer for the game whether the quest can be accepted, so this one says that it is asked otherwise.
    private static void CheckQuestRule()
    {
        var rule = (Func<Quest, AcceptanceReport>)mod.GetType(QuestService, true).GetField("CanAccept", Static).GetValue(null);
        Check(rule.Method == typeof(QuestUtility).GetMethod("CanAcceptQuest", Static), "whether a quest can be accepted is the game's own QuestUtility.CanAcceptQuest");
    }

    private static Type Interactions()
    {
        return mod.GetType("RiMCP.Command.Interactions", true);
    }

    private static string AcceptOffer(QuestCase each, PinOffer offer)
    {
        each.Arrange(offer);
        object body = VisibleBody(QuestService + "+RespondToQuestBody", each.Body);
        MethodInfo respond = mod.GetType(QuestService, true).GetMethods(Static).Single(method => method.Name == "RespondToQuest" && method.GetParameters()[0].ParameterType == typeof(int));
        string reply = LoggedCall("respond_to_quest", () =>
        {
            object done = respond.Invoke(null, new[] { PinQuestId, "accept", body });
            return "changed=" + Field<bool>(done, "Changed") + " " + (string)Invoke("RiMCP.Util.Json", "Serialize", Field<object>(done, "Data"));
        }) + " || " + offer;
        if (each.Confirm == null)
        {
            return reply;
        }
        each.Confirm(offer);
        Find.WindowStack.Windows.OfType<Dialog_MessageBox>().Single().buttonAAction();
        return reply + " || confirmed: " + offer;
    }
}
