using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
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
    private const string BlankOnly = "Made with Blank, without its constructor.";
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
}
