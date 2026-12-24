using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using RimWorld;
using Verse;

// edit_setup_ideoligion on the custom ideoligion screen, with the screen, its ideoligion and the defs it names built
// in the test. Each case compares the whole reply (or refusal) and the ideoligion afterwards with today's, kept in
// Golden/IdeoligionEdit.txt (one "case<TAB>output" line each). RIMCP_RECORD_M1=1 rewrites that file from this build.
//
// Not reachable here: anything that runs IdeoUIUtility (its static constructor loads textures), so adding a precept
// the screen offers, replacing one with an offered option, randomizing, and the meme dialog's own checks; creating
// the first ideoligion (it needs the game's ideoligion generator); and Next after done (it needs a player faction).
internal static partial class Program
{
    private const int FirstPreceptId = 101;
    private const int MissingPreceptId = 7;
    private const int IssuePreceptId = 104;
    private const int SymbolLimit = 40;
    private const int PreceptNameLimit = 32;
    private const int PreceptEditLimit = 40;
    private const int GoldenLevelsUp = 3;
    private const string GoldenFile = "IdeoligionEdit.txt";
    private static bool ideoDefsMade;

    private static void RegisterIdeoligionEditChecks()
    {
        Test("M1_edit_refusals", () => CheckIdeoCases(IdeoRefusalCases()));
        Test("M1_edit_outcomes", () => CheckIdeoCases(IdeoOutcomeCases()));
        Test("M1_precept_edits", () => CheckIdeoCases(IdeoPreceptCases()));
    }

    // One call: the edit's fields, the ideoligion on the screen, and other windows open over it.
    private sealed class IdeoCase
    {
        public string Name;
        public string Fields;
        public Func<Ideo> Ideo = StandardIdeo;
        public Window[] Others = Array.Empty<Window>();
        public PreceptDef ExtraDef;
    }

    private static IdeoCase IdeoEdit(string name, string fields)
    {
        return new IdeoCase { Name = name, Fields = fields };
    }

    // Refused before anything changes, in the order the fields are checked.
    private static IEnumerable<IdeoCase> IdeoRefusalCases()
    {
        Window absorbing = (Window)FormatterServices.GetUninitializedObject(typeof(Dialog_MessageBox));
        absorbing.absorbInputAroundWindow = true;
        Window menu = (Window)FormatterServices.GetUninitializedObject(typeof(FloatMenu));
        Window passive = (Window)FormatterServices.GetUninitializedObject(typeof(Dialog_MessageBox));
        yield return new IdeoCase { Name = "busy dialog", Fields = "{\"name\":\"Other\"}", Others = new[] { absorbing } };
        yield return new IdeoCase { Name = "busy menu", Fields = "{\"name\":\"Other\"}", Others = new[] { menu } };
        yield return new IdeoCase { Name = "passive dialog", Fields = "{\"name\":\"Other\"}", Others = new[] { passive } };
        yield return IdeoEdit("structure blank", "{\"structure\":\"  \"}");
        yield return IdeoEdit("structure unknown", "{\"structure\":\"M1Nothing\",\"culture\":\"M1Nothing\",\"styles\":[]}");
        yield return IdeoEdit("memes empty", "{\"memes\":[]}");
        yield return IdeoEdit("memes twice", "{\"memes\":[\"M1Normal\",\" M1Normal \"]}");
        yield return IdeoEdit("memes unknown", "{\"memes\":[\"M1Nothing\"],\"culture\":\"M1Nothing\"}");
        yield return IdeoEdit("culture unknown", "{\"culture\":\"M1Nothing\",\"styles\":[]}");
        yield return IdeoEdit("styles unknown", "{\"styles\":[\"M1Nothing\"]}");
        yield return IdeoEdit("styles fixed", "{\"styles\":[\"M1Fixed\"]}");
        yield return IdeoEdit("styles empty", "{\"styles\":[],\"name\":\"\"}");
        yield return IdeoEdit("styles four", "{\"styles\":[\"M1StyleA\",\"M1StyleB\",\"M1StyleC\",\"M1StyleD\"]}");
        yield return IdeoEdit("styles twice", "{\"styles\":[\"M1StyleA\",\" m1stylea\"]}");
        yield return IdeoEdit("name blank", "{\"name\":\"   \",\"randomize\":\"never\"}");
        yield return IdeoEdit("name symbol", "{\"name\":\"Bad!\"}");
        yield return IdeoEdit("name long", "{\"name\":\"" + new string('a', SymbolLimit + 1) + "\"}");
        yield return IdeoEdit("adjective symbol", "{\"adjective\":\"Bad!\"}");
        yield return IdeoEdit("member symbol", "{\"memberName\":\"Bad!\",\"randomize\":\"never\"}");
        yield return IdeoEdit("randomize unknown", "{\"randomize\":\"never\",\"precepts\":[null]}");
        // A valid randomize passes its check: the refusal comes from the precepts after it.
        yield return IdeoEdit("randomize accepted", "{\"randomize\":\" ALL \",\"precepts\":[null]}");
        yield return IdeoEdit("precepts many", "{\"precepts\":[" + string.Join(",", Enumerable.Repeat("{\"id\":7,\"rename\":\"x\"}", PreceptEditLimit + 1).ToArray()) + "]}");
        yield return IdeoEdit("edit nothing", "{\"precepts\":[{\"id\":101}]}");
        yield return IdeoEdit("edit unregenerated", "{\"precepts\":[{\"id\":101,\"regenerate\":false,\"remove\":false}]}");
        yield return IdeoEdit("edit two", "{\"precepts\":[{\"id\":101,\"remove\":true,\"regenerate\":true}]}");
        yield return IdeoEdit("edit noid", "{\"precepts\":[{\"remove\":true}]}");
        yield return IdeoEdit("add unknown", "{\"precepts\":[{\"add\":{\"precept\":\"M1Nothing\"}}]}");
        yield return IdeoEdit("add pattern", "{\"precepts\":[{\"add\":{\"precept\":\"M1AddMulti\",\"pattern\":\"M1Nothing\"}}]}");
        yield return IdeoEdit("add thing", "{\"precepts\":[{\"add\":{\"precept\":\"M1AddMulti\",\"thing\":\"M1Nothing\"}}]}");
        yield return IdeoEdit("add weapons", "{\"precepts\":[{\"add\":{\"precept\":\"M1AddMulti\",\"weapons\":\"M1Nothing\"}}]}");
        yield return IdeoEdit("add xenotype", "{\"precepts\":[{\"add\":{\"precept\":\"M1AddMulti\",\"xenotype\":\"M1Nothing\"}}]}");
        yield return IdeoEdit("replace unknown", "{\"precepts\":[{\"id\":101,\"replaceWith\":\"M1Nothing\"}]}");
        yield return IdeoEdit("rename blank", "{\"precepts\":[{\"id\":102,\"rename\":\" \"}]}");
        yield return IdeoEdit("rename symbol", "{\"precepts\":[{\"id\":102,\"rename\":\"Bad!\"}]}");
        yield return IdeoEdit("rename long", "{\"precepts\":[{\"id\":102,\"rename\":\"" + new string('a', PreceptNameLimit + 1) + "\"}]}");
        // Every edit is checked before any is made: the second refusal leaves the first rename undone.
        yield return IdeoEdit("later refusal", "{\"name\":\"Other\",\"precepts\":[{\"id\":102,\"rename\":\"Fine\"},{\"id\":102}]}");
        yield return new IdeoCase { Name = "none structure", Fields = "{\"memes\":[\"M1Normal\"]}", Ideo = () => null };
        yield return new IdeoCase { Name = "none memes", Fields = "{\"structure\":\"M1Structure\"}", Ideo = () => null };
        yield return new IdeoCase { Name = "none either", Fields = "{\"name\":\"Other\"}", Ideo = () => null };
    }

    // The ideoligion's own parts, each applied or already as asked, and a meme refusal stopping what follows.
    private static IEnumerable<IdeoCase> IdeoOutcomeCases()
    {
        yield return IdeoEdit("name same", "{\"name\":\" Probe \"}");
        yield return IdeoEdit("names applied", "{\"name\":\"Other\",\"adjective\":\"Otherish\",\"memberName\":\"Otherer\"}");
        yield return IdeoEdit("names mixed", "{\"adjective\":\"Probic\",\"memberName\":\"Seeker\"}");
        yield return IdeoEdit("name limit", "{\"name\":\"" + new string('a', SymbolLimit) + "\"}");
        yield return IdeoEdit("styles applied", "{\"styles\":[\"M1StyleB\",\"m1stylea\"]}");
        yield return IdeoEdit("styles three", "{\"styles\":[\"M1StyleC\",\"M1StyleB\",\"M1StyleA\"]}");
        yield return IdeoEdit("styles same", "{\"styles\":[\"M1StyleA\"]}");
        yield return IdeoEdit("culture applied", "{\"culture\":\"M1CultureB\"}");
        yield return IdeoEdit("culture same", "{\"culture\":\" M1Culture \"}");
        yield return IdeoEdit("memes same", "{\"structure\":\"M1Structure\",\"memes\":[\"M1Normal\"]}");
        yield return IdeoEdit("structure same", "{\"structure\":\"M1Structure\"}");
        yield return IdeoEdit("normal same", "{\"memes\":[\"M1Normal\"]}");
        yield return IdeoEdit("memes rejected", "{\"structure\":\"M1Normal\",\"culture\":\"M1CultureB\",\"styles\":[\"M1StyleB\"],\"precepts\":[{\"id\":102,\"rename\":\"Never\"}],\"name\":\"Skipped\",\"done\":true}");
        yield return IdeoEdit("memes structural", "{\"memes\":[\"M1Structure\"]}");
        yield return IdeoEdit("everything ordered", "{\"memberName\":\"Seeker\",\"name\":\"Other\",\"precepts\":[{\"id\":102,\"rename\":\"First\"}],\"styles\":[\"M1StyleB\"],\"culture\":\"M1CultureB\",\"structure\":\"M1Structure\"}");
        yield return new IdeoCase { Name = "done blocked", Fields = "{\"done\":true}", Ideo = UnnamedIdeo };
        yield return new IdeoCase { Name = "done false", Fields = "{\"done\":false}", Ideo = UnnamedIdeo };
        yield return IdeoEdit("nothing asked", "{}");
    }

    // Precept edits by id or by add, in order, with ids that change followed by later edits.
    private static IEnumerable<IdeoCase> IdeoPreceptCases()
    {
        yield return IdeoEdit("add unoffered", "{\"precepts\":[{\"add\":{\"precept\":\"M1AddMulti\"}},{\"add\":{\"precept\":\"M1AddMulti\",\"thing\":\"M1Thing\"}}]}");
        yield return IdeoEdit("add occupied", "{\"precepts\":[{\"add\":{\"precept\":\"M1IssueTwo\"}}]}");
        yield return IdeoEdit("replace unoffered", "{\"precepts\":[{\"id\":101,\"replaceWith\":\"M1IssueTwo\"}]}");
        yield return IdeoEdit("replace same", "{\"precepts\":[{\"id\":101,\"replaceWith\":\" M1IssueOne\"}]}");
        yield return IdeoEdit("id missing", "{\"precepts\":[{\"id\":" + MissingPreceptId + ",\"remove\":true}]}");
        yield return IdeoEdit("regenerate followed", "{\"precepts\":[{\"id\":102,\"regenerate\":true},{\"id\":102,\"regenerate\":true},{\"id\":102,\"rename\":\"Fresh name\"},{\"id\":102,\"rename\":\" Fresh name \"}]}");
        yield return IdeoEdit("regenerate refused", "{\"precepts\":[{\"id\":101,\"regenerate\":true}]}");
        yield return IdeoEdit("rename limit", "{\"precepts\":[{\"id\":102,\"rename\":\"" + new string('a', PreceptNameLimit) + "\"}]}");
        yield return IdeoEdit("remove refused", "{\"precepts\":[{\"id\":101,\"remove\":true}]}");
        yield return IdeoEdit("remove applied", "{\"precepts\":[{\"id\":102,\"remove\":true},{\"id\":102,\"remove\":true}]}");
        PreceptDef byIssue = IssuePreceptDef();
        yield return new IdeoCase { Name = "rename issue", Fields = "{\"precepts\":[{\"id\":104,\"rename\":\"Named\"}]}", Ideo = () => IdeoWithIssuePrecept(byIssue), ExtraDef = byIssue };
        yield return IdeoEdit("edits limit", "{\"precepts\":[" + string.Join(",", Enumerable.Repeat("{\"id\":7,\"rename\":\"x\"}", PreceptEditLimit).ToArray()) + "]}");
    }

    private static void CheckIdeoCases(IEnumerable<IdeoCase> cases)
    {
        MakeIdeoDefs();
        Dictionary<string, string> golden = ReadIdeoGolden();
        bool recording = Environment.GetEnvironmentVariable("RIMCP_RECORD_M1") == "1";
        foreach (IdeoCase each in cases)
        {
            string output = RunIdeoCase(each);
            if (recording)
            {
                golden[each.Name] = output;
                continue;
            }
            string expected;
            Check(golden.TryGetValue(each.Name, out expected), "no golden output for '" + each.Name + "'");
            Check(output == expected, "'" + each.Name + "' changed.\nexpected: " + expected + "\nactual:   " + output);
        }
        if (recording)
        {
            File.WriteAllLines(IdeoGoldenPath(), golden.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key + "\t" + pair.Value).ToArray());
        }
    }

    private static string RunIdeoCase(IdeoCase each)
    {
        if (each.ExtraDef == null)
        {
            return EditIdeo(each.Ideo(), each.Fields, each.Others);
        }
        // A precept by issue is listed in the screen's precepts section; it is in the database only for this call,
        // so the Add cases above list no section at all.
        DefDatabase<PreceptDef>.Add(each.ExtraDef);
        try
        {
            return EditIdeo(each.Ideo(), each.Fields, each.Others);
        }
        finally
        {
            typeof(DefDatabase<PreceptDef>).GetMethod("Remove", Static).Invoke(null, new object[] { each.ExtraDef });
        }
    }

    private static string IdeoGoldenPath()
    {
        string harness = Path.GetDirectoryName(typeof(Program).Assembly.Location);
        for (int level = 0; level < GoldenLevelsUp; level++)
        {
            harness = Path.GetDirectoryName(harness.TrimEnd(Path.DirectorySeparatorChar));
        }
        return Path.Combine(harness, "Golden", GoldenFile);
    }

    private static Dictionary<string, string> ReadIdeoGolden()
    {
        Dictionary<string, string> golden = new Dictionary<string, string>();
        string path = IdeoGoldenPath();
        if (!File.Exists(path))
        {
            return golden;
        }
        foreach (string line in File.ReadAllLines(path))
        {
            int tab = line.IndexOf('\t');
            golden[line.Substring(0, tab)] = line.Substring(tab + 1);
        }
        return golden;
    }

    private static Ideo UnnamedIdeo()
    {
        Ideo ideo = StandardIdeo();
        ideo.name = "";
        return ideo;
    }

    // Not visible, so the reply's description leaves it out instead of listing its replacements.
    private static PreceptDef IssuePreceptDef()
    {
        return new PreceptDef { defName = "M1ByIssue", label = "m1 by issue", preceptClass = typeof(Precept), issue = new IssueDef { defName = "M1ByIssueIssue", label = "m1 by issue issue" }, visible = false };
    }

    private static Ideo IdeoWithIssuePrecept(PreceptDef def)
    {
        Ideo ideo = StandardIdeo();
        Precept precept = new RegressionPlainPrecept { def = def };
        typeof(Precept).GetField("ID", Instance).SetValue(precept, IssuePreceptId);
        typeof(Precept).GetField("name", Instance).SetValue(precept, "by issue");
        ideo.AddPrecept(precept);
        return ideo;
    }

    // The defs the cases name, added once; their names start with M1 so no other check sees them. No precept def
    // has a class the screen lists in a section: listing one runs IdeoUIUtility, whose textures cannot load here.
    private static void MakeIdeoDefs()
    {
        if (ideoDefsMade)
        {
            return;
        }
        ideoDefsMade = true;
        IssueDef single = new IssueDef { defName = "M1Issue", label = "m1 issue" };
        IssueDef multiple = new IssueDef { defName = "M1MultiIssue", label = "m1 multi issue", allowMultiplePrecepts = true };
        DefDatabase<IssueDef>.Add(single);
        DefDatabase<IssueDef>.Add(multiple);
        AddPreceptDef("M1IssueOne", typeof(RegressionPlainPrecept), single, def => def.canRemoveInUI = false);
        AddPreceptDef("M1IssueTwo", typeof(RegressionPlainPrecept), single, null);
        AddPreceptDef("M1Custom", typeof(RegressionPrecept), multiple, null);
        AddPreceptDef("M1Required", typeof(RegressionPlainPrecept), multiple, null);
        AddPreceptDef("M1AddMulti", typeof(RegressionPlainPrecept), multiple, null);
        // Hidden from the meme dialog, so the reply's meme catalog opens none.
        DefDatabase<MemeDef>.Add(new MemeDef { defName = "M1Structure", label = "m1 structure", category = MemeCategory.Structure, hiddenInChooseMemes = true });
        DefDatabase<MemeDef>.Add(new MemeDef
        {
            defName = "M1Normal", label = "m1 normal", category = MemeCategory.Normal, hiddenInChooseMemes = true,
            requireOne = new List<List<PreceptDef>> { new List<PreceptDef> { DefDatabase<PreceptDef>.GetNamed("M1Required") } }
        });
        DefDatabase<MemeDef>.Add(new MemeDef { defName = "M1Other", label = "m1 other", category = MemeCategory.Normal, hiddenInChooseMemes = true });
        DefDatabase<CultureDef>.Add(new CultureDef { defName = "M1Culture", label = "m1 culture" });
        DefDatabase<CultureDef>.Add(new CultureDef { defName = "M1CultureB", label = "m1 culture b" });
        foreach (string style in new[] { "M1StyleA", "M1StyleB", "M1StyleC", "M1StyleD" })
        {
            DefDatabase<StyleCategoryDef>.Add(new StyleCategoryDef { defName = style, label = style });
        }
        DefDatabase<StyleCategoryDef>.Add(new StyleCategoryDef { defName = "M1Fixed", label = "m1 fixed", fixedIdeoOnly = true });
        // A culture or style change recalculates the style items, which needs one of each kind, indexed as loading would.
        DefDatabase<HairDef>.Add(new HairDef { defName = "M1Hair", label = "m1 hair", index = (ushort)DefDatabase<HairDef>.DefCount });
        DefDatabase<BeardDef>.Add(new BeardDef { defName = "M1Beard", label = "m1 beard", index = (ushort)DefDatabase<BeardDef>.DefCount });
        DefDatabase<TattooDef>.Add(new TattooDef { defName = "M1Tattoo", label = "m1 tattoo", index = (ushort)DefDatabase<TattooDef>.DefCount });
        // The style items an ideoligion always allows when it allows nothing else.
        HairDefOf.Bald = DefDatabase<HairDef>.GetNamed("M1Hair");
        BeardDefOf.NoBeard = DefDatabase<BeardDef>.GetNamed("M1Beard");
        TattooDefOf.NoTattoo_Face = DefDatabase<TattooDef>.GetNamed("M1Tattoo");
        TattooDefOf.NoTattoo_Body = TattooDefOf.NoTattoo_Face;
        // A thing def's constructor loads shaders, which cannot load here.
        ThingDef thing = (ThingDef)FormatterServices.GetUninitializedObject(typeof(ThingDef));
        thing.defName = "M1Thing";
        DefDatabase<ThingDef>.Add(thing);
    }

    private static void AddPreceptDef(string name, Type kind, IssueDef issue, Action<PreceptDef> adjust)
    {
        PreceptDef def = new PreceptDef { defName = name, label = name, preceptClass = kind, issue = issue };
        if (adjust != null)
        {
            adjust(def);
        }
        DefDatabase<PreceptDef>.Add(def);
    }

    // An ideoligion as the custom screen holds one: a structure and a normal meme, a culture, one style, a precept for
    // a single-precept issue (id 101) and a named one that can regenerate (id 102).
    private static Ideo StandardIdeo()
    {
        Ideo ideo = new Ideo { name = "Probe", adjective = "Probic", memberName = "Prober" };
        RegressionFoundation foundation = new RegressionFoundation { ideo = ideo };
        ideo.foundation = foundation;
        // A locked description is kept on a culture change; writing a new one reads the mod list, which needs Unity.
        ideo.description = "M1 description";
        ideo.descriptionLocked = true;
        ideo.culture = DefDatabase<CultureDef>.GetNamed("M1Culture");
        ideo.memes.Add(DefDatabase<MemeDef>.GetNamed("M1Structure"));
        ideo.memes.Add(DefDatabase<MemeDef>.GetNamed("M1Normal"));
        ideo.thingStyleCategories.Add(new ThingStyleCategoryWithPriority(DefDatabase<StyleCategoryDef>.GetNamed("M1StyleA"), 3));
        AddTestPrecept(ideo, "M1IssueOne", FirstPreceptId, null);
        AddTestPrecept(ideo, "M1Custom", FirstPreceptId + 1, "Old name");
        AddTestPrecept(ideo, "M1Required", FirstPreceptId + 2, null);
        return ideo;
    }

    private static void AddTestPrecept(Ideo ideo, string def, int id, string name)
    {
        Precept precept = PreceptMaker.MakePrecept(DefDatabase<PreceptDef>.GetNamed(def));
        typeof(Precept).GetField("ID", Instance).SetValue(precept, id);
        typeof(Precept).GetField("name", Instance).SetValue(precept, name ?? precept.def.issue.label);
        ideo.AddPrecept(precept);
    }

    // The custom ideoligion screen and any other windows as the game's window stack holds them, and a game with a
    // scenario and a fresh id counter, for the duration of one call.
    private static T OnIdeoScreen<T>(Ideo ideo, Func<T> call, params Window[] others)
    {
        Page_ConfigureIdeo page = (Page_ConfigureIdeo)FormatterServices.GetUninitializedObject(typeof(Page_ConfigureIdeo));
        page.ideo = ideo;
        Root root = (Root)FormatterServices.GetUninitializedObject(typeof(Root_Entry));
        // A Unity object counts as alive only with a native pointer; any non-zero value will do here. 1.7's has none.
        typeof(UnityEngine.Object).GetField("m_CachedPtr", Instance)?.SetValue(root, new IntPtr(1));
        UIRoot ui = (UIRoot)FormatterServices.GetUninitializedObject(typeof(UIRoot_Entry));
        WindowStack stack = (WindowStack)FormatterServices.GetUninitializedObject(typeof(WindowStack));
        typeof(WindowStack).GetField("windows", Instance).SetValue(stack, new List<Window> { page }.Concat(others).ToList());
        ui.windows = stack;
        root.uiRoot = ui;
        Game game = (Game)FormatterServices.GetUninitializedObject(typeof(Game));
        game.uniqueIDsManager = new UniqueIDsManager();
        Scenario scenario = new Scenario { name = "M1 scenario" };
        game.Scenario = scenario;
        FieldInfo rootField = typeof(Current).GetField("rootInt", Static);
        FieldInfo gameField = typeof(Current).GetField("gameInt", Static);
        FieldInfo disablers = typeof(Log).GetField("logDisablers", Static);
        FieldInfo dates = typeof(ColoredText).GetField("DateTimeRegexes", Static);
        FieldInfo colonists = typeof(ColoredText).GetField("ColonistCountRegex", Static);
        // Translations are missing in the test and the game logs that through Unity, which cannot run here.
        disablers.SetValue(null, 1);
        // Resolving a message colors dates and colonist counts; with no language loaded there are none to color.
        dates.SetValue(null, new List<Regex>());
        colonists.SetValue(null, new Regex("(?!)"));
        rootField.SetValue(null, root);
        gameField.SetValue(null, game);
        try
        {
            return call();
        }
        finally
        {
            gameField.SetValue(null, null);
            rootField.SetValue(null, null);
            colonists.SetValue(null, null);
            dates.SetValue(null, null);
            disablers.SetValue(null, 0);
        }
    }

    // The reply's status and body, or the refusal's status and message, then the ideoligion as it is afterwards. The
    // revision counts every setup change in the process and the load id is per process, so neither is compared.
    private static string EditIdeo(Ideo ideo, string fields, params Window[] others)
    {
        string reply = OnIdeoScreen(ideo, () => EditIdeoReply(fields), others);
        reply = Regex.Replace(reply, "\"revision\":[0-9]+", "\"revision\":#");
        reply = Regex.Replace(reply, "\"loadId\":\"[^\"]*\"", "\"loadId\":#");
        return reply + " || " + IdeoDump(ideo);
    }

    private static string EditIdeoReply(string fields)
    {
        string body = "{\"expectedRevision\":" + SetupRevision() + (fields.Length > 2 ? "," + fields.Substring(1) : "}");
        MethodInfo edit = mod.GetType("RiMCP.Command.SetupCommandService", true).GetMethod("EditIdeoligion", Static);
        try
        {
            object response = edit.Invoke(null, new[] { Request("/v1/setup/ideoligion/edit", "POST", body), Route() });
            return response.GetType().GetField("StatusCode").GetValue(response) + " " + response.GetType().GetField("Body").GetValue(response);
        }
        catch (TargetInvocationException e) when (e.InnerException != null && e.InnerException.GetType().FullName == "RiMCP.Command.CommandException")
        {
            return e.InnerException.GetType().GetField("StatusCode").GetValue(e.InnerException) + " " + e.InnerException.Message;
        }
    }

    private static int SetupRevision()
    {
        Type controller = mod.GetType("RiMCP.Command.SetupController", true);
        controller.GetMethod("Observe", Static).Invoke(null, null);
        return (int)controller.GetProperty("Revision", Static).GetValue(null, null);
    }

    // What an edit can change, including what the reply's description leaves out (precepts of no screen section).
    private static string IdeoDump(Ideo ideo)
    {
        if (ideo == null)
        {
            return "no ideoligion";
        }
        return string.Join("|", new[]
        {
            ideo.name, ideo.adjective, ideo.memberName,
            ideo.culture == null ? "-" : ideo.culture.defName,
            string.Join(",", ideo.memes.Select(meme => meme.defName).ToArray()),
            string.Join(",", ideo.thingStyleCategories.Select(style => style.category.defName + "@" + style.priority).ToArray()),
            string.Join(",", ideo.PreceptsListForReading.Select(PreceptDump).ToArray()),
            "edited=" + ideo.anyPreceptEdited,
            ((RegressionFoundation)ideo.foundation).Calls
        });
    }

    private static string PreceptDump(Precept precept)
    {
        return precept.Id + ":" + precept.def.defName + ":" + precept.LabelCap;
    }

    // A foundation that records what a culture change asks of it (new styles), instead of generating anything.
    private sealed class RegressionFoundation : IdeoFoundation
    {
        public string Calls { get; private set; } = "";

        public override void Init(IdeoGenerationParms parms)
        {
            Calls += "init;";
        }

        public override void DoInfo(ref float curY, float width, IdeoEditMode editMode)
        {
        }

        public override void GenerateTextSymbols()
        {
        }

        public override void RandomizeStyles()
        {
            Calls += "styles;";
        }
    }

    // A precept of no screen section that the screen's box cannot regenerate.
    private sealed class RegressionPlainPrecept : Precept
    {
    }

    // A named precept of no screen section that the screen's box can regenerate and rename; a new id comes from the
    // test, not a game's id counter.
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812", Justification = "The game's PreceptMaker makes it from its def's preceptClass.")]
    private sealed class RegressionPrecept : Precept
    {
        private const int RegeneratedIdOffset = 1000;

        public override bool CanRegenerate => true;

        public override void Regenerate(Ideo ideo, FactionDef generatingFor = null)
        {
            typeof(Precept).GetField("ID", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(this, Id + RegeneratedIdOffset);
            name = "regenerated";
            labelCapCache = null;
        }
    }
}
