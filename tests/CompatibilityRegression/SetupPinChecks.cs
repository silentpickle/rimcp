using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;
using RimWorld;
using RimWorld.Planet;
using Verse;

// New-game setup's branching functions, with the setup screen, the new game and its world built in the test. Each case
// compares the whole output with today's, kept in Golden/SetupPins.txt (one "case<TAB>output" line each).
// RIMCP_RECORD_SP=1 rewrites that file from this build.
//
// They read ModsConfig and native arrays, which on 1.6 need Unity's native runtime, so they run only on the installed
// 1.7. Register them before anything else reads ModsConfig: it loads once, from the empty mod list made here, and a
// first read without one fails it for the rest of the run.
internal static partial class Program
{
    private const string SetupGoldenFile = "SetupPins.txt";
    private const string SetupControllerType = "RiMCP.Command.SetupController";
    private static readonly char[] GoldenColumn = { '\t' };
    private const string SetupService = "RiMCP.Command.SetupCommandService";
    private static readonly string[] SettlementLists = { "worldObjects", "settlements", "settlementBases", "mapParents" };
    private const int SlowFrameMs = 20;
    private const int MostAlikeSites = 18;
    private const int MostSiteStops = 8;
    private const string SiteSearchType = "RiMCP.Command.SiteSearch";
    private const float SitePlanetRadius = 100f;
    private const float SiteWholeSphere = 180f;
    private const float SiteMildTemperature = 20f;
    private const string BlankOnly = "Made with Blank, without its constructor.";
    private const string AdaRerolled = "{\"slot\":0,\"minAge\":20}";
    private const string AdaNamed = "{\"slot\":0,\"first\":\"Ada\",\"last\":\"Setup\"}";
    private static readonly string[] SetupPawnNames = { "Ada", "Ben", "Cid", "Dot" };
    private static readonly string[] StartingPawnWork = { "order", "preferences", "rerolls", "names" };
    private static readonly string[] OneOrder = { "\"order\":[0]" };
    private const string PawnsRequest = "\"requestId\":\"sp-repeat\"";
    private const string Biotech = "biotechActive";
    private const string Anomaly = "anomalyActive";
    private const int SetupPlace = 7;
    private const int SetupMapSize = 275;
    private const int SetupFirstPawn = 9001;

    private static void RegisterSetupPinChecks()
    {
        string runtime = typeof(object).Assembly.GetName().Name;
        if (runtime != NetCoreLibrary)
        {
            Console.WriteLine("SKIP the SP checks: they need the installed RimWorld 1.7, not " + runtime);
            return;
        }
        Test("SP0_mod_list", LoadEmptyModList);
        Test("SP1_page_fingerprints", () => ComparePins("fingerprint ", FingerprintCases()));
        Test("SP2_custom_difficulty", () => ComparePins("difficulty ", WithDifficulties(DifficultyCases)));
        Test("SP3_starting_pawns", () => ComparePins("pawns ", StartingPawnCases()));
        Test("SP4_site_search", () => ComparePins("sites ", SiteCases()));
    }

    // ModsConfig and the mod list load from an empty folder with only the core mod, as if no expansion were installed.
    private static void LoadEmptyModList()
    {
        string root = Path.Combine(Path.GetTempPath(), "rimcp-setup-pins-" + Guid.NewGuid().ToString("N"));
        string core = Path.Combine(root, "Data", "Core", "About");
        Directory.CreateDirectory(core);
        Directory.CreateDirectory(Path.Combine(root, "Mods"));
        Directory.CreateDirectory(Path.Combine(root, "Save", "Config"));
        File.WriteAllText(Path.Combine(core, "About.xml"), "<ModMetaData><packageId>ludeon.rimworld</packageId><name>Core</name></ModMetaData>");
        var held = new List<Action>
        {
            Hold(typeof(GenFilePaths), "saveDataPath", Path.Combine(root, "Save")),
            Hold(typeof(GenFilePaths), "modsFolderPath", Path.Combine(root, "Mods")),
            Hold(typeof(GenFilePaths), "officialModsFolderPath", Path.Combine(root, "Data")),
            Hold(typeof(Prefs), "data", Blank<PrefsData>()),
            Hold(typeof(Log), "logDisablers", 1)
        };
        try
        {
            Check(!ModsConfig.BiotechActive && !ModsConfig.AnomalyActive, "no expansion is on until a case turns it on");
        }
        finally
        {
            held.ForEach(restore => restore());
            Directory.Delete(root, true);
        }
    }

    // Sets a static field, and returns what puts its old value back.
    private static Action Hold(Type type, string field, object value)
    {
        FieldInfo info = type.GetField(field, Static);
        object old = info.GetValue(null);
        info.SetValue(null, value);
        return () => info.SetValue(null, old);
    }

    private static T WithExpansion<T>(string expansion, Func<T> call)
    {
        Action restore = Hold(typeof(ModsConfig), expansion, true);
        try
        {
            return call();
        }
        finally
        {
            restore();
        }
    }

    private static string SetupGoldenPath()
    {
        return Path.Combine(Path.GetDirectoryName(IdeoGoldenPath()), SetupGoldenFile);
    }

    // Every golden line of this group has its case, and every case its line.
    private static void ComparePins(string group, Dictionary<string, string> cases)
    {
        string path = SetupGoldenPath();
        Dictionary<string, string> all = !File.Exists(path) ? new Dictionary<string, string>() : File.ReadAllLines(path)
            .Select(line => line.Split(GoldenColumn, 2)).ToDictionary(parts => parts[0], parts => parts[1]);
        Dictionary<string, string> actual = cases.ToDictionary(pair => group + pair.Key, pair => pair.Value.Replace("\n", "\\n"));
        Dictionary<string, string> golden = all.Where(pair => pair.Key.StartsWith(group, StringComparison.Ordinal)).ToDictionary(pair => pair.Key, pair => pair.Value);
        if (Environment.GetEnvironmentVariable("RIMCP_RECORD_SP") != "1")
        {
            CompareGolden(group + "pins", golden, actual);
            return;
        }
        IEnumerable<KeyValuePair<string, string>> kept = all.Where(pair => !golden.ContainsKey(pair.Key)).Concat(actual);
        File.WriteAllLines(path, kept.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key + "\t" + pair.Value).ToArray());
    }

    // The call with this screen in front, in a new game with this setup data (none when null).
    private static T OnSetupPage<T>(Page page, GameInitData init, Func<T> call, params Window[] others)
    {
        return OnIdeoScreen(null, () =>
        {
            SetSightField(Current.Game, "initData", init);
            return call();
        }, new Window[] { page }.Concat(others).ToArray());
    }

    // ---- SetupController.Fingerprint ----

    // A mod's own version of a screen, which is still that screen.
    [SuppressMessage("Performance", "CA1812", Justification = BlankOnly)]
    private sealed class ModdedStorytellerPage : Page_SelectStoryteller
    {
    }

    [SuppressMessage("Performance", "CA1812", Justification = BlankOnly)]
    private sealed class ModdedWorldPage : Page_CreateWorldParams
    {
    }

    [SuppressMessage("Performance", "CA1812", Justification = BlankOnly)]
    private sealed class ModdedPage : Page
    {
        public override void DoWindowContents(UnityEngine.Rect inRect)
        {
        }
    }

    private static Dictionary<string, string> FingerprintCases()
    {
        var cases = new Dictionary<string, string> { { "no page", (string)Invoke(SetupControllerType, "Fingerprint") } };
        cases["scenario page"] = PageFingerprint(Blank<Page_SelectScenario>(), new GameInitData());
        cases["other page"] = PageFingerprint(Blank<ModdedPage>(), new GameInitData());
        AddStorytellerPrints(cases);
        AddWorldPrints(cases);
        AddSitePrints(cases);
        AddIdeoligionPrints(cases);
        AddPawnPrints(cases);
        return cases;
    }

    // The fingerprint, with the screen's identity, which differs per run, checked and left out.
    private static string PageFingerprint(Page page, GameInitData init, params Window[] others)
    {
        string print = OnSetupPage(page, init, () => (string)Invoke(SetupControllerType, "Fingerprint"), others);
        return WithoutIdentity(print, 1, page);
    }

    private static string WithoutIdentity(string print, int part, object identified)
    {
        string[] parts = print.Split('|');
        Check(parts[part] == RuntimeHelpers.GetHashCode(identified).ToString(CultureInfo.InvariantCulture), "part " + part + " identifies the " + identified.GetType().Name + ": " + print);
        parts[part] = "#";
        return string.Join("|", parts);
    }

    private static T StorytellerPage<T>(Difficulty values) where T : Page_SelectStoryteller
    {
        T page = Blank<T>();
        SetSightField(page, "storyteller", new StorytellerDef { defName = "SPTeller" });
        SetSightField(page, "difficulty", new DifficultyDef { defName = "SPDifficulty" });
        SetSightField(page, "difficultyValues", values);
        return page;
    }

    private static void AddStorytellerPrints(Dictionary<string, string> cases)
    {
        var chosen = new GameInitData { permadeathChosen = true };
        var values = new Difficulty { threatScale = 1.25f, allowBigThreats = false, colonistMoodOffset = -5f };
        cases["storyteller unset"] = PageFingerprint(Blank<Page_SelectStoryteller>(), null);
        cases["storyteller set"] = PageFingerprint(StorytellerPage<Page_SelectStoryteller>(null), chosen);
        Page_SelectStoryteller alone = StorytellerPage<Page_SelectStoryteller>(null);
        cases["storyteller no game"] = WithoutIdentity(OnSetupPage(alone, chosen, () =>
        {
            Current.Game = null;
            return (string)Invoke(SetupControllerType, "Fingerprint");
        }), 1, alone);
        cases["storyteller values"] = PageFingerprint(StorytellerPage<Page_SelectStoryteller>(values), new GameInitData());
        cases["storyteller modded"] = PageFingerprint(StorytellerPage<ModdedStorytellerPage>(values), new GameInitData { permadeathChosen = true, permadeath = true });
        cases["storyteller anomaly unset"] = WithExpansion(Anomaly, () => PageFingerprint(StorytellerPage<Page_SelectStoryteller>(values), chosen));
        values.AnomalyPlaystyleDef = new AnomalyPlaystyleDef { defName = "SPPlaystyle" };
        cases["storyteller anomaly set"] = WithExpansion(Anomaly, () => PageFingerprint(StorytellerPage<Page_SelectStoryteller>(values), chosen));
        cases["storyteller anomaly off"] = PageFingerprint(StorytellerPage<Page_SelectStoryteller>(values), chosen);
    }

    // Whole numbers, which every culture writes alike.
    private static T WorldPage<T>(List<FactionDef> factions) where T : Page_CreateWorldParams
    {
        T page = Blank<T>();
        SetSightField(page, "seedString", "sp seed");
        SetSightField(page, "planetCoverage", 1f);
        SetSightField(page, "rainfall", OverallRainfall.High);
        SetSightField(page, "temperature", OverallTemperature.LittleBitColder);
        SetSightField(page, "population", OverallPopulation.AlmostNone);
        SetSightField(page, "landmarkDensity", LandmarkDensity.Sparse);
        SetSightField(page, "pollution", 0f);
        SetSightField(page, "factions", factions);
        return page;
    }

    private static void AddWorldPrints(Dictionary<string, string> cases)
    {
        FactionDef first = Blank<FactionDef>();
        FactionDef second = Blank<FactionDef>();
        first.defName = "SPFirst";
        second.defName = "SPSecond";
        cases["world set"] = PageFingerprint(WorldPage<Page_CreateWorldParams>(new List<FactionDef> { second, first, second }), null);
        cases["world no factions"] = PageFingerprint(WorldPage<Page_CreateWorldParams>(new List<FactionDef>()), null);
        cases["world unset factions"] = PageFingerprint(WorldPage<Page_CreateWorldParams>(null), null);
        // A game version without the screen's temperature field: what came before it still counts.
        var known = (Dictionary<string, FieldInfo>)mod.GetType(SetupControllerType, true).GetField("fieldCache", Static).GetValue(null);
        known[typeof(ModdedWorldPage).FullName + ".temperature"] = null;
        cases["world unreadable"] = PageFingerprint(WorldPage<ModdedWorldPage>(null), null);
    }

    private static string SiteFingerprint(GameInitData init, WorldInterface view)
    {
        Page page = Blank<Page_SelectStartingSite>();
        return WithoutIdentity(OnSetupPage(page, init, () =>
        {
            World world = Blank<World>();
            world.UI = view;
            SetSightField(Current.Game, "worldInt", world);
            return (string)Invoke(SetupControllerType, "Fingerprint");
        }), 1, page);
    }

    private static void AddSitePrints(Dictionary<string, string> cases)
    {
        WorldInterface view = Blank<WorldInterface>();
        view.selector = Blank<WorldSelector>();
        SetSightField(view.selector, "selectedTile", new PlanetTile(SetupPlace, NoLayer));
        cases["site unset"] = SiteFingerprint(null, null);
        cases["site set"] = SiteFingerprint(new GameInitData { mapSize = SetupMapSize, startingSeason = Season.Spring }, view);
    }

    private static void AddIdeoligionPrints(Dictionary<string, string> cases)
    {
        MakeIdeoDefs();
        Page_ChooseIdeoPreset presets = Blank<Page_ChooseIdeoPreset>();
        cases["preset unset"] = PageFingerprint(presets, null);
        FieldInfo selection = typeof(Page_ChooseIdeoPreset).GetField("presetSelection", Instance);
        selection.SetValue(presets, Enum.Parse(selection.FieldType, "CustomFluid"));
        SetSightField(presets, "selectedIdeo", new IdeoPresetDef { defName = "SPPreset" });
        SetSightField(presets, "selectedStructure", DefDatabase<MemeDef>.GetNamed("M1Structure"));
        cases["preset set"] = PageFingerprint(presets, null);

        Page_ConfigureIdeo custom = Blank<Page_ConfigureIdeo>();
        cases["custom unset"] = PageFingerprint(custom, null);
        custom.ideo = StandardIdeo();
        cases["custom set"] = WithoutIdentity(PageFingerprint(custom, null), 2, custom.ideo);
        cases["custom memes open"] = WithoutIdentity(PageFingerprint(custom, null, Blank<Dialog_ChooseMemes>()), 2, custom.ideo);
    }

    private static Pawn SetupPawn(int number, string first)
    {
        Pawn pawn = Blank<Pawn>();
        pawn.def = Blank<ThingDef>();
        pawn.def.defName = "SPHuman";
        pawn.def.category = ThingCategory.Pawn;
        pawn.thingIDNumber = number;
        SetSightField(pawn, "nameInt", first == null ? null : new NameTriple(first, first, "Setup"));
        return pawn;
    }

    private static PawnGenerationRequest SlotRequest(DevelopmentalStage stages, XenotypeDef forced, List<XenotypeDef> allowed)
    {
        return new PawnGenerationRequest { AllowedDevelopmentalStages = stages, ForcedXenotype = forced, AllowedXenotypes = allowed };
    }

    private static void AddPawnPrints(Dictionary<string, string> cases)
    {
        var xenotype = new XenotypeDef { defName = "SPXenotype" };
        var init = new GameInitData { startingPawnCount = 2 };
        cases["pawns no setup"] = PageFingerprint(Blank<Page_ConfigureStartingPawns>(), null);
        cases["pawns none"] = WithExpansion(Biotech, () => PageFingerprint(Blank<Page_ConfigureStartingPawns>(), init));
        init.startingAndOptionalPawns.AddRange(new[] { SetupPawn(SetupFirstPawn, "Ada"), null, SetupPawn(SetupFirstPawn + 1, null) });
        cases["pawns core"] = PageFingerprint(Blank<Page_ConfigureStartingPawns>(), init);
        Action restore = Hold(typeof(StartingPawnUtility), "StartingAndOptionalPawnGenerationRequests", new List<PawnGenerationRequest>
        {
            SlotRequest(DevelopmentalStage.Adult, xenotype, null),
            SlotRequest(DevelopmentalStage.Child, null, new List<XenotypeDef> { xenotype, xenotype }),
            SlotRequest(DevelopmentalStage.Baby | DevelopmentalStage.Child, null, null)
        });
        try
        {
            cases["pawns biotech"] = WithExpansion(Biotech, () => PageFingerprint(Blank<Page_ConfigureStartingPawns>(), init));
        }
        finally
        {
            restore();
        }
    }

    // ---- SetupCommandService.CustomDifficulty ----

    // The difficulties the screen lists: two presets and the custom one, with a value each that shows which was copied.
    private static Dictionary<string, string> WithDifficulties(Func<Dictionary<string, string>> run)
    {
        var rough = new DifficultyDef { defName = "SPRough", tradePriceFactorLoss = 0.25f };
        var defs = new[] { rough, new DifficultyDef { defName = "SPPeaceful", threatScale = 0.5f, allowBigThreats = false }, new DifficultyDef { defName = "SPCustom", isCustom = true, threatScale = 4f } };
        Action restore = Hold(typeof(DifficultyDefOf), "Rough", rough);
        defs.ToList().ForEach(DefDatabase<DifficultyDef>.Add);
        try
        {
            return run();
        }
        finally
        {
            MethodInfo remove = typeof(DefDatabase<DifficultyDef>).GetMethod("Remove", Static);
            defs.ToList().ForEach(def => remove.Invoke(null, new object[] { def }));
            restore();
        }
    }

    // What the values are set to beyond the game's defaults, or the refusal.
    private static string Difficulty(string custom, string shown = null, Difficulty values = null)
    {
        Page_SelectStoryteller page = Blank<Page_SelectStoryteller>();
        SetSightField(page, "difficulty", shown == null ? null : DefDatabase<DifficultyDef>.GetNamed(shown));
        SetSightField(page, "difficultyValues", values);
        object body = custom == null ? null : VisibleBody(SetupService + "+CustomBody", custom);
        return Outcome(() =>
        {
            var given = (Difficulty)Invoke(SetupService, "CustomDifficulty", page, body);
            Check(!ReferenceEquals(given, values), "the screen's own values are copied, not changed");
            return DifficultyDump(given);
        });
    }

    private static string DifficultyDump(Difficulty values)
    {
        var plain = new Difficulty();
        return string.Join(" ", typeof(Difficulty).GetFields(Instance)
            .Where(field => field.FieldType == typeof(bool) || field.FieldType == typeof(float) || field.FieldType == typeof(float?))
            .Where(field => !Equals(field.GetValue(values), field.GetValue(plain)))
            .Select(field => field.Name + "=" + Convert.ToString(field.GetValue(values), CultureInfo.InvariantCulture)).ToArray());
    }

    private static string DifficultySet(string entries)
    {
        return Difficulty("{\"base\":\"SPRough\",\"settings\":[" + entries + "]}");
    }

    private static Dictionary<string, string> DifficultyCases()
    {
        var shown = new Difficulty { threatScale = 3f, classicMortars = true };
        var cases = new Dictionary<string, string>
        {
            // Where the values start: the base asked for, else what the custom panel shows, else Rough.
            { "nothing given", Difficulty(null) },
            { "preset shown", Difficulty(null, "SPPeaceful", shown) },
            { "custom shown", Difficulty(null, "SPCustom", shown) },
            { "custom changed", Difficulty("{\"settings\":[{\"setting\":\"threatScale\",\"value\":2}]}", "SPCustom", shown) },
            { "custom shown untouched", DifficultyDump(shown) },
            { "base given", Difficulty("{\"base\":\" sppeaceful \"}", "SPCustom", shown) },
            { "base blank", Difficulty("{\"base\":\"  \"}", "SPCustom", shown) },
            { "base unknown", Difficulty("{\"base\":\"SPNothing\",\"settings\":[null]}") },
            { "base custom", Difficulty("{\"base\":\"SPCustom\"}") },
            { "settings none", DifficultySet("") },
            { "settings null", DifficultySet("null,{\"setting\":\"SPNothing\"}") },
            { "settings twice", DifficultySet("{\"setting\":\"threatScale\",\"value\":1},{\"setting\":\" THREATSCALE \",\"value\":2}") },
            { "settings unnamed twice", DifficultySet("{\"value\":1},{\"setting\":\" \"}") },
            { "settings unnamed", DifficultySet("{\"value\":1}") },
            { "settings unknown", DifficultySet("{\"setting\":\"threatScale\",\"value\":99},{\"setting\":\"SPNothing\"}") }
        };
        AddDifficultyValues(cases);
        return cases;
    }

    private static void AddDifficultyValues(Dictionary<string, string> cases)
    {
        cases["value lowest"] = DifficultySet("{\"setting\":\" MaintenanceCostFactor \",\"value\":0.01}");
        cases["value below"] = DifficultySet("{\"setting\":\"maintenanceCostFactor\",\"value\":0.0099}");
        cases["value highest"] = DifficultySet("{\"setting\":\"threatScale\",\"value\":5}");
        cases["value above"] = DifficultySet("{\"setting\":\"threatScale\",\"value\":5.001}");
        cases["value missing"] = DifficultySet("{\"setting\":\"threatScale\"}");
        cases["value nan"] = DifficultySet("{\"setting\":\"threatScale\",\"value\":\"NaN\"}");
        cases["value and enabled"] = DifficultySet("{\"setting\":\"threatScale\",\"value\":1,\"enabled\":true}");
        cases["toggle set"] = DifficultySet("{\"setting\":\"allowTraps\",\"enabled\":false}");
        cases["toggle missing"] = DifficultySet("{\"setting\":\"allowTraps\"}");
        cases["toggle and value"] = DifficultySet("{\"setting\":\"allowTraps\",\"enabled\":true,\"value\":1}");
        cases["unavailable"] = DifficultySet("{\"setting\":\"wastepackInfestationChanceFactor\",\"value\":99}");
        cases["unavailable off"] = DifficultySet("{\"setting\":\"fixedWealthTimeFactor\",\"value\":6}");
        // In the panel's order, whatever order they were given in: one can make another available, and refusals follow it.
        cases["ordered"] = DifficultySet("{\"setting\":\"fixedWealthTimeFactor\",\"value\":6},{\"setting\":\"fixedWealthMode\",\"enabled\":true},{\"setting\":\"cropYieldFactor\",\"value\":2}");
        cases["ordered refusals"] = DifficultySet("{\"setting\":\"allowTraps\",\"value\":1},{\"setting\":\"threatScale\",\"value\":-1}");
    }

    // ---- SetupCommandService.SetStartingPawns ----

    // Calls in turn on the colonist screen, with four colonists of whom two start: each reply or refusal, and the work
    // handed to the operation it started.
    private static string StartingPawns(bool biotech, params string[] calls)
    {
        var init = new GameInitData { startingPawnCount = 2 };
        init.startingAndOptionalPawns.AddRange(SetupPawnNames.Select((name, slot) => SetupPawn(SetupFirstPawn + slot, name)));
        return OnPawnScreen(Blank<Page_ConfigureStartingPawns>(), biotech, init, calls);
    }

    private static string OnPawnScreen(Page page, bool biotech, GameInitData init, string[] calls)
    {
        PawnGenerationRequest request = SlotRequest(DevelopmentalStage.Adult, null, null);
        Action[] held =
        {
            Hold(typeof(StartingPawnUtility), "StartingAndOptionalPawnGenerationRequests", init.startingAndOptionalPawns.Select(pawn => request).ToList()),
            Hold(typeof(ModsConfig), Biotech, biotech)
        };
        Runner().GetMethod("Reset", Static).Invoke(null, null);
        try
        {
            return OnSetupPage(page, init, () => string.Join(" || ", calls.Select(StartingPawnsCall).ToArray()));
        }
        finally
        {
            Runner().GetMethod("Reset", Static).Invoke(null, null);
            held.ToList().ForEach(restore => restore());
        }
    }

    // The setup's revision, the load id, operation numbers and times differ per run, so none is compared. "stale" and
    // "unread" stand for a call at an old revision and one that gives none.
    private static string StartingPawnsCall(string fields)
    {
        int revision = SetupRevision();
        string expected = fields == "unread" ? "" : "\"expectedRevision\":" + (fields == "stale" ? revision + 1 : revision);
        string rest = fields == "unread" || fields == "stale" ? "" : fields;
        string body = "{" + expected + (expected.Length > 0 && rest.Length > 0 ? "," : "") + rest + "}";
        string reply = Outcome(() =>
        {
            object response = Invoke(SetupService, "SetStartingPawns", Request("/v1/setup/pawns", "POST", body), Route());
            return Field<int>(response, "StatusCode") + " " + Field<string>(response, "Body") + " " + StartedWork(revision);
        });
        reply = Regex.Replace(reply, "op-[0-9]+", "op-#");
        reply = Regex.Replace(reply, "\"elapsedSeconds\":[0-9.]+", "\"elapsedSeconds\":#");
        reply = Regex.Replace(reply, "revision [0-9]+", "revision #");
        reply = Regex.Replace(reply, "current revision \\([0-9]+\\)", "current revision (#)");
        return Regex.Replace(reply, "\"loadId\":\"[^\"]*\"", "\"loadId\":#");
    }

    // The arguments the operation's steps were made with.
    private static string StartedWork(int revision)
    {
        object operation = Runner().GetProperty("Active", Static).GetValue(null);
        object steps = operation.GetType().GetField("Steps", Instance).GetValue(operation);
        Func<string, object> argument = name => steps.GetType().GetField(name, Instance).GetValue(steps);
        Check((int)argument("own") == revision, "the operation goes on from the revision the call was checked at");
        return string.Join(" ", StartingPawnWork.Select(name => name + "=" + Dump(argument(name))).ToArray());
    }

    // A value's public fields and properties, and theirs.
    private static string Dump(object value)
    {
        if (value == null)
        {
            return "-";
        }
        if (value is Def def)
        {
            return def.defName;
        }
        if (value is IConvertible)
        {
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }
        if (value is IEnumerable items)
        {
            return "[" + string.Join(",", items.Cast<object>().Select(Dump).ToArray()) + "]";
        }
        const BindingFlags Shown = BindingFlags.Instance | BindingFlags.Public;
        IEnumerable<string> fields = value.GetType().GetFields(Shown).Select(field => field.Name + ":" + Dump(field.GetValue(value)));
        IEnumerable<string> properties = value.GetType().GetProperties(Shown).Select(property => property.Name + ":" + Dump(property.GetValue(value)));
        return "{" + string.Join(" ", fields.Concat(properties).ToArray()) + "}";
    }

    private static string Rerolling(string entries)
    {
        return StartingPawns(false, "\"rerolls\":[" + entries + "]");
    }

    private static string Naming(string entries)
    {
        return StartingPawns(false, "\"names\":[" + entries + "]");
    }

    private static Dictionary<string, string> StartingPawnCases()
    {
        var cases = new Dictionary<string, string>
        {
            { "other screen", OnPawnScreen(Blank<Page_SelectScenario>(), false, new GameInitData(), OneOrder) },
            { "revision missing", StartingPawns(false, "unread") },
            { "revision stale", StartingPawns(false, "stale") },
            { "nothing", StartingPawns(false, "") },
            { "nothing listed", StartingPawns(false, "\"names\":[],\"rerolls\":[],\"preferences\":[]") },
            { "repeated", StartingPawns(false, PawnsRequest + ",\"order\":[1,0,2,3]", PawnsRequest + ",\"order\":[1,0,2,3]", PawnsRequest + ",\"order\":[0,1,2,3]") },
            { "while busy", StartingPawns(false, "\"names\":[" + AdaNamed + "]", "\"names\":[" + AdaNamed + "]") },
            // Rerolls are checked first, then names, the order and preferences.
            { "checked first", StartingPawns(false, "\"rerolls\":[null],\"names\":[null],\"order\":[],\"preferences\":[null]") },
            { "checked second", StartingPawns(false, "\"names\":[null],\"order\":[],\"preferences\":[null]") },
            { "checked third", StartingPawns(false, "\"order\":[],\"preferences\":[null]") },
            { "everything", StartingPawns(true, "\"order\":[3,2,1,0],\"preferences\":[{\"slot\":1,\"stage\":\"adult\"}],\"rerolls\":[" + AdaRerolled + "],\"names\":[" + AdaNamed + "]") }
        };
        AddRerollCases(cases);
        AddNameCases(cases);
        AddOrderCases(cases);
        return cases;
    }

    private static void AddRerollCases(Dictionary<string, string> cases)
    {
        cases["reroll null"] = Rerolling(AdaRerolled + ",null");
        cases["reroll no slot"] = Rerolling("{\"minAge\":20}");
        cases["reroll slot below"] = Rerolling("{\"slot\":-1,\"minAge\":20}");
        cases["reroll slot above"] = Rerolling("{\"slot\":4,\"minAge\":20}");
        cases["reroll slot edges"] = Rerolling(AdaRerolled + ",{\"slot\":3,\"maxAge\":30}");
        cases["reroll no criteria"] = Rerolling("{\"slot\":0}");
        cases["reroll attempts low"] = Rerolling("{\"slot\":0,\"minAge\":20,\"maxAttempts\":0},{\"slot\":0,\"minAge\":20,\"maxAttempts\":1},{\"slot\":0,\"minAge\":20,\"maxAttempts\":2}");
        cases["reroll attempts high"] = Rerolling("{\"slot\":0,\"minAge\":20,\"maxAttempts\":499},{\"slot\":0,\"minAge\":20,\"maxAttempts\":500},{\"slot\":0,\"minAge\":20,\"maxAttempts\":501}");
    }

    private static void AddNameCases(Dictionary<string, string> cases)
    {
        cases["name no slot"] = Naming("{\"first\":\"Ada\",\"last\":\"Setup\"}");
        cases["name slot below"] = Naming("{\"slot\":-1,\"first\":\"Ada\",\"last\":\"Setup\"}");
        cases["name slot above"] = Naming(AdaNamed + ",{\"slot\":4,\"first\":\"Ada\",\"last\":\"Setup\"}");
        cases["name slot edges"] = Naming(AdaNamed + ",{\"slot\":3,\"first\":\" Dee \",\"nick\":\"D\",\"last\":\"Setup\"}");
        cases["name no first"] = Naming("{\"slot\":0,\"first\":\" \",\"last\":\"Setup\"}");
        cases["name no last"] = Naming("{\"slot\":0,\"first\":\"Ada\"}");
    }

    private static void AddOrderCases(Dictionary<string, string> cases)
    {
        cases["order set"] = StartingPawns(false, "\"order\":[3,0,1,2]");
        cases["order short"] = StartingPawns(false, "\"order\":[0,1,2]");
        cases["order long"] = StartingPawns(false, "\"order\":[0,1,2,3,3]");
        cases["order twice"] = StartingPawns(false, "\"order\":[0,1,2,2]");
        cases["order below"] = StartingPawns(false, "\"order\":[0,1,2,-1]");
        cases["order above"] = StartingPawns(false, "\"order\":[0,1,2,4]");
        cases["preference refused"] = StartingPawns(false, "\"preferences\":[{\"slot\":0,\"stage\":\"Adult\"}]");
        cases["preference slot above"] = StartingPawns(true, "\"preferences\":[{\"slot\":4,\"stage\":\"Adult\"}]");
        cases["preferences set"] = StartingPawns(true, "\"preferences\":[{\"slot\":3,\"stage\":\"Adult\"},{\"slot\":0,\"xenotype\":\"anyNonArchite\"}]");
    }

    // ---- SiteSearch.Run ----

    // A planet of 32 tiles, all lake until a case makes some land, in a new game with no expansions.
    private sealed class SitePlanet
    {
        private readonly BiomeDef lake = SiteBiome("SPLake");
        private readonly BiomeDef land = SiteBiome("SPLand");
        private readonly BiomeDef ocean = SiteBiome("SPOcean");
        private readonly WorldGrid grid = Blank<WorldGrid>();
        private readonly Faction player = TestFaction("Colony", true);

        public World World { get; } = Blank<World>();

        public SitePlanet()
        {
            SurfaceLayer surface = Layer(0);
            SetSightField(grid, "planetLayers", new Dictionary<int, PlanetLayer> { { 0, surface }, { 1, Layer(1) } });
            SetSightField(grid, "surface", surface);
            surface.MarkRootSurface();
            World.info = new WorldInfo { seedString = "sp-world" };
            World.grid = grid;
            World.factionManager = Blank<FactionManager>();
            SetSightField(World.factionManager, "ofPlayer", player);
        }

        public Game Open()
        {
            Game game = Blank<Game>();
            SetSightField(game, "worldInt", World);
            SetSightField(game, "maps", new List<Map>());
            Current.Game = game;
            foreach (PlanetLayer layer in grid.PlanetLayers.Values)
            {
                layer.InitializeLayer();
                layer.Tiles.AddRange(Enumerable.Range(0, layer.TilesCount).Select(id => new SurfaceTile(new PlanetTile(id, layer)) { PrimaryBiome = lake, elevation = 0f, hilliness = Hilliness.Flat }));
            }
            World.pathGrid = Blank<WorldPathGrid>();
            SetSightField(World.pathGrid, "layerMovementDifficulty", grid.PlanetLayers.Values.ToDictionary(layer => layer, layer => new float[layer.TilesCount]));
            World.reachability = new WorldReachability();
            World.worldObjects = new WorldObjectsHolder();
            return game;
        }

        public SurfaceTile Land(int id, float temperature)
        {
            SurfaceTile tile = grid[id];
            tile.PrimaryBiome = land;
            tile.elevation = 1f;
            tile.temperature = temperature;
            return tile;
        }

        public BiomeDef Sea(int id)
        {
            grid[id].PrimaryBiome = ocean;
            return ocean;
        }

        public void Wall(int id)
        {
            World.pathGrid.layerMovementDifficulty[grid.Surface][id] = float.MaxValue;
            World.reachability.ClearCache();
        }

        public Faction Neighbor(string name, FactionRelationKind kind, bool forever)
        {
            Faction faction = TestFaction(name, false);
            faction.def.permanentEnemy = forever;
            ((List<FactionRelation>)typeof(Faction).GetField("relations", Instance).GetValue(faction)).Add(new FactionRelation(player, kind));
            return faction;
        }

        public void Settle(string name, PlanetTile tile, Faction faction)
        {
            Settlement settlement = Blank<Settlement>();
            settlement.def = new WorldObjectDef { defName = "SPSettlement", canHaveMap = true };
            settlement.Name = name;
            SetSightField(settlement, "tile", tile);
            SetSightField(settlement, "factionInt", faction);
            foreach (string list in SettlementLists)
            {
                ((IList)typeof(WorldObjectsHolder).GetField(list, Instance).GetValue(World.worldObjects)).Add(settlement);
            }
        }

        public void SettleHome(string name, int tile)
        {
            Settle(name, tile, player);
        }

        private static SurfaceLayer Layer(int id)
        {
            var def = new PlanetLayerDef { defName = "SPLayer" + id, worldDrawLayers = new List<Type>(), rangeDistanceFactor = 1f };
            return (SurfaceLayer)Activator.CreateInstance(typeof(SurfaceLayer), id, def, SitePlanetRadius, UnityEngine.Vector3.zero, UnityEngine.Vector3.forward, SiteWholeSphere, 1, 0f, 0f, 0f);
        }

        private static BiomeDef SiteBiome(string name)
        {
            BiomeDef biome = Blank<BiomeDef>();
            biome.defName = name;
            biome.label = name;
            biome.canBuildBase = true;
            biome.implemented = true;
            biome.allowRoads = true;
            biome.allowRivers = true;
            return biome;
        }
    }

    // Six tiles of land: 18, 20 and 30 alike on the equator, 27 there but warmer and with a river and a road, 12 by the
    // sea, and 0 far north.
    private static void SixSites(SitePlanet planet)
    {
        planet.Land(18, SiteMildTemperature);
        planet.Land(20, SiteMildTemperature);
        planet.Land(30, SiteMildTemperature);
        SurfaceTile river = planet.Land(27, 25f);
        river.potentialRivers = new List<SurfaceTile.RiverLink> { default };
        river.potentialRoads = new List<SurfaceTile.RoadLink> { default };
        SurfaceTile hills = planet.Land(12, 15f);
        hills.hilliness = Hilliness.SmallHills;
        hills.rainfall = 800f;
        planet.Land(0, 5f);
        BiomeDefOf.Ocean = planet.Sea(16);
    }

    // More equal sites than fit, and more than the sort keeps in order: one that only ties is never put in.
    // Five too many: the sort swaps ties back every second time, so an even number would hide it.
    private static void AlikeSites(SitePlanet planet)
    {
        foreach (int id in Enumerable.Range(4, 9).Concat(Enumerable.Range(15, 8)).Concat(Enumerable.Range(25, 6)))
        {
            planet.Land(id, 24f);
        }
    }

    private static string SiteIds(string result)
    {
        return string.Join(",", Regex.Matches(result, "\"tileId\":([0-9]+)").Cast<Match>().Select(match => match.Groups[1].Value).ToArray());
    }

    // Two towns share tile 8, so every tile is as near one as the other. Raiders at 11 never lose goodwill. The colony's
    // own town at 19, the ruin of no faction at 3 and the town in orbit are not counted. Nothing can travel to or from
    // tile 0, so no town is encroached on from there.
    private static void Towns(SitePlanet planet)
    {
        SixSites(planet);
        planet.Settle("Rivertown", 8, planet.Neighbor("River folk", FactionRelationKind.Neutral, false));
        planet.Settle("Alliance", 8, planet.Neighbor("Friends", FactionRelationKind.Ally, false));
        planet.Settle("Raider camp", 11, planet.Neighbor("Raiders", FactionRelationKind.Hostile, true));
        planet.SettleHome("Home", 19);
        planet.Settle("Ruin", 3, null);
        planet.Settle("Station", new PlanetTile(20, 1), planet.Neighbor("Orbiters", FactionRelationKind.Neutral, false));
        planet.Wall(0);
    }

    // The search's last result on a planet arranged this way.
    private static string Sites(Action<SitePlanet> arrange, Action<Dictionary<string, object>> criteria)
    {
        return OnSitePlanet(arrange, planet =>
        {
            object operation = SiteOperation();
            Check(SiteSteps(operation, SiteCriteria(criteria)).All(step => step == "searching"), "each stop is a step of the search");
            return SiteResult(operation);
        });
    }

    private static string OnSitePlanet(Action<SitePlanet> arrange, Func<SitePlanet, string> run)
    {
        Action[] held =
        {
            Hold(typeof(BiomeDefOf), "Ocean", null),
            Hold(typeof(Log), "logDisablers", 1)
        };
        var planet = new SitePlanet();
        try
        {
            planet.Open();
            arrange(planet);
            return run(planet).Replace("#" + RuntimeHelpers.GetHashCode(planet.World), "#world");
        }
        finally
        {
            Current.Game = null;
            held.ToList().ForEach(restore => restore());
        }
    }

    private static object SiteOperation()
    {
        return Activator.CreateInstance(mod.GetType("RiMCP.Command.Operation", true), "op-sp", "find_starting_sites", "observe", null);
    }

    private static object SiteCriteria(Action<Dictionary<string, object>> fill)
    {
        var fields = new Dictionary<string, object>();
        fill(fields);
        object criteria = Activator.CreateInstance(mod.GetType("RiMCP.Command.SiteCriteria", true), true);
        fields.ToList().ForEach(pair => criteria.GetType().GetField(pair.Key).SetValue(criteria, pair.Value));
        return criteria;
    }

    private static IEnumerable<string> SiteSteps(object operation, object criteria)
    {
        return (IEnumerable<string>)Invoke(SiteSearchType, "Run", operation, criteria, Invoke(SiteSearchType, "WorldId"));
    }

    private static string SiteResult(object operation)
    {
        return (string)Invoke("RiMCP.Util.Json", "Serialize", Field<object>(operation, "Result"));
    }

    private static Dictionary<string, string> SiteCases()
    {
        var cases = new Dictionary<string, string>
        {
            { "no land", Sites(planet => { }, fields => { }) },
            { "any", Sites(SixSites, fields => { }) },
            { "one best", Sites(SixSites, fields => fields["Limit"] = 1) },
            { "four best", Sites(SixSites, fields => fields["Limit"] = 4) },
            { "warmest best", Sites(SixSites, fields => { fields["Limit"] = 1; fields["MinTemperature"] = 20f; fields["MaxTemperature"] = 30f; }) },
            { "dry", Sites(SixSites, fields => fields["MaxRainfall"] = 100f) },
            { "coastal", Sites(SixSites, fields => fields["Coastal"] = true) },
            { "inland", Sites(SixSites, fields => fields["Coastal"] = false) },
            { "alike", SiteIds(Sites(AlikeSites, fields => fields["Limit"] = MostAlikeSites)) },
            { "growing edge", Sites(SixSites, fields => fields["MinGrowingDays"] = 40) },
            { "growing longer", Sites(SixSites, fields => fields["MinGrowingDays"] = 41) },
            { "towns", Sites(Towns, fields => { }) },
            { "towns near", Sites(Towns, fields => fields["MaxSettlementDistance"] = 2f) },
            { "towns far", Sites(Towns, fields => fields["MinSettlementDistance"] = 2f) },
            { "towns allied", Sites(Towns, fields => fields["SettlementRelations"] = new HashSet<FactionRelationKind> { FactionRelationKind.Ally }) },
            { "towns avoided", Sites(Towns, fields => fields["AvoidEncroaching"] = true) },
            { "no towns near", Sites(SixSites, fields => fields["MaxSettlementDistance"] = 2f) },
            { "no towns far", Sites(SixSites, fields => fields["MinSettlementDistance"] = 2f) },
            { "paused", OnSitePlanet(SixSites, PausedSites) },
            { "world changed", OnSitePlanet(SixSites, ChangedWorld) }
        };
        return cases;
    }

    // Stands in for a slow frame: the listed lookups, counted from 0, take longer than a frame's budget.
    private sealed class SlowBiomes : IEqualityComparer<string>
    {
        private readonly int[] slow;
        private int lookups;

        public SlowBiomes(params int[] slow)
        {
            this.slow = slow;
        }

        public bool Equals(string x, string y)
        {
            return x == y;
        }

        public int GetHashCode(string obj)
        {
            if (slow.Contains(lookups++))
            {
                Thread.Sleep(SlowFrameMs);
            }
            return StringComparer.Ordinal.GetHashCode(obj);
        }
    }

    // The set's own making is lookup 0, then the land tiles 0, 12, 18, 20, 27 and 30.
    private static object SlowCriteria(params int[] slow)
    {
        return SiteCriteria(fields => fields["Biomes"] = new HashSet<string>(new SlowBiomes(slow)) { "SPLand" });
    }

    // The search stops for the frame before the tile after each slow one, and goes on from there on a fresh budget. A
    // busy machine may add a stop, so only those two are compared, and the rest are few.
    private static string PausedSites(SitePlanet planet)
    {
        object operation = SiteOperation();
        var stops = new List<string>();
        foreach (string step in SiteSteps(operation, SlowCriteria(2, 4)))
        {
            stops.Add(step + " " + SiteResult(operation));
        }
        Check(stops.Count < MostSiteStops, "a frame's budget starts again after each stop, but the search stopped " + stops.Count + " times");
        IEnumerable<string> expected = stops.Where(stop => stop.Contains("\"scanned\":13,") || stop.Contains("\"scanned\":21,"));
        return string.Join(" || ", expected.Concat(new[] { SiteResult(operation) }).ToArray());
    }

    private static string ChangedWorld(SitePlanet planet)
    {
        object operation = SiteOperation();
        IEnumerator<string> steps = SiteSteps(operation, SlowCriteria(1)).GetEnumerator();
        Check(steps.MoveNext(), "the search stops for the frame");
        planet.World.info.seedString = "sp-other";
        try
        {
            steps.MoveNext();
            return "went on";
        }
        catch (Exception e) when (e.GetType().Name == "OperationEnded")
        {
            return Field<string>(e, "State") + ": " + e.Message;
        }
    }
}
