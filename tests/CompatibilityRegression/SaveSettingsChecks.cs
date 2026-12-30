using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;

// Golden pins for reading a save's header and a set_game_settings body, and applying game options.
internal static partial class Program
{
    private const string Unreadable = "000";
    private const string OwnerReadWrite = "600";
    private const BindingFlags AnyMember = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private static void RegisterSaveSettingsChecks()
    {
        Test("V1_header_golden", CheckSaveHeaderGolden);
        Test("K1_body_golden", CheckSettingsBodyGolden);
        Test("K2_preference_changes", CheckPreferenceChanges);
    }

    // Save headers: each file's whole parsed header against today's.
    private static readonly string[][] SaveHeaderCases =
    {
        new[] { "full", "<?xml version=\"1.0\" encoding=\"utf-8\"?><savegame><meta><gameVersion>1.6.4871 rev591</gameVersion><modIds><li>ludeon.rimworld</li><li>Rakanssh.RimCP</li></modIds><modNames><li>Core</li><li>RimMCP</li></modNames></meta><game><currentMapIndex>0</currentMapIndex><info><permadeathMode>True</permadeathMode></info><world>x</world></game></savegame>" },
        new[] { "notSave", "<other><meta><gameVersion>1</gameVersion></meta></other>" },
        new[] { "versionDepth", "<savegame><gameVersion>top</gameVersion><meta><x><gameVersion>deep</gameVersion></x><gameVersion> 1.6 </gameVersion></meta></savegame>" },
        new[] { "versionOutsideMeta", "<savegame><game><gameVersion>g</gameVersion></game></savegame>" },
        new[] { "modPlaces", "<savegame><meta><modIds><li> a </li><li/><x><li>deep</li></x></modIds><modNames><li>n</li></modNames><li>stray</li></meta><game><modIds><li>gm</li></modIds></game></savegame>" },
        new[] { "siblingPop", "<savegame><meta><modIds><li>a</li></modIds><other><li>b</li></other><modIds><li>c</li></modIds></meta></savegame>" },
        new[] { "commitTrue", "<savegame><game><info><permadeathMode> true </permadeathMode></info></game></savegame>" },
        new[] { "commitFalse", "<savegame><game><info><permadeathMode>False</permadeathMode></info></game></savegame>" },
        new[] { "commitYes", "<savegame><game><info><permadeathMode>yes</permadeathMode></info></game></savegame>" },
        new[] { "commitWrongParent", "<savegame><game><other><permadeathMode>True</permadeathMode></other><info/></game></savegame>" },
        new[] { "commitInMeta", "<savegame><meta><info><permadeathMode>True</permadeathMode></info><gameVersion>after</gameVersion></meta></savegame>" },
        new[] { "stopAfterInfo", "<savegame><game><info></info><info><permadeathMode>True</permadeathMode></info></game><meta><gameVersion>late</gameVersion></meta></savegame>" },
        new[] { "emptyInfoGoesOn", "<savegame><game><info/></game><meta><gameVersion>late</gameVersion></meta></savegame>" },
        new[] { "deepInfoGoesOn", "<savegame><game><x><info></info></x></game><meta><gameVersion>late</gameVersion></meta></savegame>" },
        new[] { "nestedInInfo", "<savegame><game><info><x><y/></x><permadeathMode>True</permadeathMode></info></game><meta><gameVersion>late</gameVersion></meta></savegame>" },
        new[] { "leadingComment", "<!-- c -->\n  <savegame><meta><gameVersion>1.6</gameVersion></meta></savegame>" },
        new[] { "emptyRoot", "<savegame/>" },
        new[] { "malformed", "not xml" },
        new[] { "truncated", "<savegame><meta><gameVersion>1.6</gameVersion><modIds><li>a</li><li>b" },
        new[] { "mixedContent", "<savegame><meta><gameVersion>1<b/>2</gameVersion></meta></savegame>" },
        new[] { "undeclaredEntity", "<!DOCTYPE savegame [<!ENTITY e 'x'>]><savegame><meta><gameVersion>&e;</gameVersion></meta></savegame>" },
    };

    private static readonly Dictionary<string, string> SaveHeaderGolden = new Dictionary<string, string>
    {
        { "full", "version='1.6.4871 rev591' mods=['ludeon.rimworld','Rakanssh.RimCP'] commit=True problem=null" },
        { "notSave", "version=null mods=[] commit=False problem='Not a savegame file.'" },
        { "versionDepth", "version='1.6' mods=[] commit=False problem=null" },
        { "versionOutsideMeta", "version=null mods=[] commit=False problem=null" },
        { "modPlaces", "version=null mods=['a',''] commit=False problem=null" },
        { "siblingPop", "version=null mods=['a','c'] commit=False problem=null" },
        { "commitTrue", "version=null mods=[] commit=True problem=null" },
        { "commitFalse", "version=null mods=[] commit=False problem=null" },
        { "commitYes", "version=null mods=[] commit=False problem=null" },
        { "commitWrongParent", "version=null mods=[] commit=False problem=null" },
        { "commitInMeta", "version='after' mods=[] commit=False problem=null" },
        { "stopAfterInfo", "version=null mods=[] commit=False problem=null" },
        { "emptyInfoGoesOn", "version='late' mods=[] commit=False problem=null" },
        { "deepInfoGoesOn", "version='late' mods=[] commit=False problem=null" },
        { "nestedInInfo", "version=null mods=[] commit=True problem=null" },
        { "leadingComment", "version='1.6' mods=[] commit=False problem=null" },
        { "emptyRoot", "version=null mods=[] commit=False problem=null" },
        { "malformed", "version=null mods=[] commit=False problem='The header could not be read: Data at the root level is invalid. Line 1, position 1.'" },
        { "truncated", "version='1.6' mods=['a'] commit=False problem='The header could not be read: Unexpected end of file has occurred. The following elements are not closed: li, modIds, meta, savegame. Line 1, position 70.'" },
        { "mixedContent", "version=null mods=[] commit=False problem='The header could not be read: 'Element' is an invalid XmlNodeType.'" },
        { "undeclaredEntity", "version=null mods=[] commit=False problem='The header could not be read: Reference to undeclared entity 'e'. Line 1, position 68.'" },
        { "bom", "version='1.6.4871 rev591' mods=['ludeon.rimworld','Rakanssh.RimCP'] commit=True problem=null" },
        { "missing", "version=null mods=[] commit=False problem='The header could not be read: Could not find file \"<dir>/missing.rws\"'" },
        { "directory", "version=null mods=[] commit=False problem='The header could not be read: Access to the path '<dir>' is denied.'" },
        { "unreadable", "version=null mods=[] commit=False problem='The header could not be read: Access to the path \"<dir>/locked.rws\" is denied.'" },
        { "emptyPath", "version=null mods=[] commit=False problem='The header could not be read: The string was not recognized as a valid Uri.\nParameter name: inputUri'" },
        { "nullPath", "version=null mods=[] commit=False problem='The header could not be read: Value cannot be null.\nParameter name: inputUri'" },
    };

    private static void CheckSaveHeaderGolden()
    {
        MethodInfo read = mod.GetType("RiMCP.Command.SaveHeader", true).GetMethod("Read", Static);
        string dir = Path.Combine(Path.GetTempPath(), "rimmcp-header-golden-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var actual = new Dictionary<string, string>();
        try
        {
            foreach (string[] entry in SaveHeaderCases)
            {
                string path = Path.Combine(dir, entry[0] + ".rws");
                File.WriteAllText(path, entry[1], new UTF8Encoding(false));
                actual[entry[0]] = HeaderText(read, path, dir);
            }
            string bom = Path.Combine(dir, "bom.rws");
            File.WriteAllText(bom, SaveHeaderCases[0][1], new UTF8Encoding(true));
            actual["bom"] = HeaderText(read, bom, dir);
            actual["missing"] = HeaderText(read, Path.Combine(dir, "missing.rws"), dir);
            actual["directory"] = HeaderText(read, dir, dir);
            string locked = Path.Combine(dir, "locked.rws");
            File.WriteAllText(locked, SaveHeaderCases[0][1]);
            Chmod(locked, Unreadable);
            actual["unreadable"] = HeaderText(read, locked, dir);
            Chmod(locked, OwnerReadWrite);
            actual["emptyPath"] = HeaderText(read, "", dir);
            actual["nullPath"] = HeaderText(read, null, dir);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
        CompareGolden("save header", OnThisRuntime(SaveHeaderGolden, SaveHeaderOnNet), actual);
    }

    private static string HeaderText(MethodInfo read, string path, string dir)
    {
        object header = read.Invoke(null, new object[] { path });
        var mods = (IList)header.GetType().GetField("ModIds").GetValue(header);
        string text = "version=" + Shown(Field<string>(header, "GameVersion"))
            + " mods=[" + string.Join(",", mods.Cast<string>().Select(Shown).ToArray()) + "]"
            + " commit=" + Field<bool>(header, "CommitmentMode")
            + " problem=" + Shown(Field<string>(header, "Problem"));
        return text.Replace(dir, "<dir>");
    }

    private static string Shown(string value)
    {
        return value == null ? "null" : "'" + value + "'";
    }

    private static void Chmod(string path, string mode)
    {
        using (var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("chmod", mode + " \"" + path + "\"") { UseShellExecute = false }))
        {
            process.WaitForExit();
        }
    }

    // set_game_settings bodies: each body's whole parse, or its refusal, against today's.
    private static readonly string[][] SettingsBodyCases =
    {
        new[] { "empty", "" },
        new[] { "nullBody", null },
        new[] { "notJson", "not json" },
        new[] { "array", "[1]" },
        new[] { "jsonNull", "null" },
        new[] { "noFields", "{}" },
        new[] { "everyField", "{\"storytellerDefName\":\"Cassandra\",\"difficultyDefName\":\"Rough\",\"runInBackground\":true,\"pauseOnLoad\":false,\"automaticPauseMode\":\"anythreat\",\"autosaveIntervalDays\":0.5,\"volumeMaster\":0,\"volumeMusic\":1}" },
        new[] { "duplicate", "{\"pauseOnLoad\":true,\"pauseOnLoad\":false}" },
        new[] { "unknown", "{\"speed\":1}" },
        new[] { "loadGuard", "{\"expectedLoadId\":\"a\",\"pauseOnLoad\":true}" },
        new[] { "loadGuardOnly", "{\"expectedLoadId\":\"a\"}" },
        new[] { "blankString", "{\"storytellerDefName\":\"  \"}" },
        new[] { "stringNotString", "{\"difficultyDefName\":5}" },
        new[] { "boolAsString", "{\"runInBackground\":\"true\"}" },
        new[] { "boolAsObject", "{\"pauseOnLoad\":{\"a\":1}}" },
        new[] { "boolFalse", "{\"runInBackground\":false,\"pauseOnLoad\":true}" },
        new[] { "pauseNever", "{\"automaticPauseMode\":\"Never\"}" },
        new[] { "pauseMajor", "{\"automaticPauseMode\":\"MAJORTHREAT\"}" },
        new[] { "pauseLetter", "{\"automaticPauseMode\":\"AnyLetter\"}" },
        new[] { "pauseBad", "{\"automaticPauseMode\":\"Sometimes\"}" },
        new[] { "pauseNotString", "{\"automaticPauseMode\":1}" },
        new[] { "autosaveOne", "{\"autosaveIntervalDays\":1}" },
        new[] { "autosaveThree", "{\"autosaveIntervalDays\":3}" },
        new[] { "autosaveSeven", "{\"autosaveIntervalDays\":7}" },
        new[] { "autosaveFourteen", "{\"autosaveIntervalDays\":14}" },
        new[] { "autosaveTwo", "{\"autosaveIntervalDays\":2}" },
        new[] { "autosaveZero", "{\"autosaveIntervalDays\":0}" },
        new[] { "autosaveString", "{\"autosaveIntervalDays\":\"1\"}" },
        new[] { "volumeHalf", "{\"volumeMaster\":0.5,\"volumeMusic\":0.25}" },
        new[] { "volumeBelow", "{\"volumeMaster\":-0.0001}" },
        new[] { "volumeAbove", "{\"volumeMusic\":1.0001}" },
        new[] { "volumeHuge", "{\"volumeMaster\":1e999}" },
        new[] { "volumeString", "{\"volumeMaster\":\"1\"}" },
    };

    private static readonly Dictionary<string, string> SettingsBodyGolden = new Dictionary<string, string>
    {
        { "empty", "refused 400: Invalid JSON body." },
        { "nullBody", "refused 400: Invalid JSON body." },
        { "notJson", "refused 400: Invalid JSON body." },
        { "array", "refused 400: Provide an object containing at least one supported setting." },
        { "jsonNull", "refused 400: Provide an object containing at least one supported setting." },
        { "noFields", "refused 400: Provide an object containing at least one supported setting." },
        { "everyField", "StorytellerDefName=Cassandra DifficultyDefName=Rough RunInBackground=True PauseOnLoad=False AutomaticPauseMode=AnyThreat AutosaveIntervalDays=0.5 VolumeMaster=0 VolumeMusic=1" },
        { "duplicate", "refused 400: Duplicate setting 'pauseOnLoad'." },
        { "unknown", "refused 400: Unknown setting 'speed'." },
        { "loadGuard", "StorytellerDefName=null DifficultyDefName=null RunInBackground=null PauseOnLoad=True AutomaticPauseMode=null AutosaveIntervalDays=null VolumeMaster=null VolumeMusic=null" },
        { "loadGuardOnly", "refused 400: Provide an object containing at least one supported setting." },
        { "blankString", "refused 400: storytellerDefName must not be empty." },
        { "stringNotString", "refused 400: difficultyDefName must be a JSON string." },
        { "boolAsString", "refused 400: runInBackground must be a JSON boolean." },
        { "boolAsObject", "refused 400: pauseOnLoad must be a JSON boolean." },
        { "boolFalse", "StorytellerDefName=null DifficultyDefName=null RunInBackground=False PauseOnLoad=True AutomaticPauseMode=null AutosaveIntervalDays=null VolumeMaster=null VolumeMusic=null" },
        { "pauseNever", "StorytellerDefName=null DifficultyDefName=null RunInBackground=null PauseOnLoad=null AutomaticPauseMode=Never AutosaveIntervalDays=null VolumeMaster=null VolumeMusic=null" },
        { "pauseMajor", "StorytellerDefName=null DifficultyDefName=null RunInBackground=null PauseOnLoad=null AutomaticPauseMode=MajorThreat AutosaveIntervalDays=null VolumeMaster=null VolumeMusic=null" },
        { "pauseLetter", "StorytellerDefName=null DifficultyDefName=null RunInBackground=null PauseOnLoad=null AutomaticPauseMode=AnyLetter AutosaveIntervalDays=null VolumeMaster=null VolumeMusic=null" },
        { "pauseBad", "refused 400: automaticPauseMode must be Never, MajorThreat, AnyThreat, or AnyLetter." },
        { "pauseNotString", "refused 400: automaticPauseMode must be a JSON string." },
        { "autosaveOne", "StorytellerDefName=null DifficultyDefName=null RunInBackground=null PauseOnLoad=null AutomaticPauseMode=null AutosaveIntervalDays=1 VolumeMaster=null VolumeMusic=null" },
        { "autosaveThree", "StorytellerDefName=null DifficultyDefName=null RunInBackground=null PauseOnLoad=null AutomaticPauseMode=null AutosaveIntervalDays=3 VolumeMaster=null VolumeMusic=null" },
        { "autosaveSeven", "StorytellerDefName=null DifficultyDefName=null RunInBackground=null PauseOnLoad=null AutomaticPauseMode=null AutosaveIntervalDays=7 VolumeMaster=null VolumeMusic=null" },
        { "autosaveFourteen", "StorytellerDefName=null DifficultyDefName=null RunInBackground=null PauseOnLoad=null AutomaticPauseMode=null AutosaveIntervalDays=14 VolumeMaster=null VolumeMusic=null" },
        { "autosaveTwo", "refused 400: autosaveIntervalDays must be 0.5, 1, 3, 7, or 14." },
        { "autosaveZero", "refused 400: autosaveIntervalDays must be 0.5, 1, 3, 7, or 14." },
        { "autosaveString", "refused 400: autosaveIntervalDays must be a JSON number." },
        { "volumeHalf", "StorytellerDefName=null DifficultyDefName=null RunInBackground=null PauseOnLoad=null AutomaticPauseMode=null AutosaveIntervalDays=null VolumeMaster=0.5 VolumeMusic=0.25" },
        { "volumeBelow", "refused 400: volumeMaster must be between 0 and 1." },
        { "volumeAbove", "refused 400: volumeMusic must be between 0 and 1." },
        { "volumeHuge", "refused 400: volumeMaster must be a finite number." },
        { "volumeString", "refused 400: volumeMaster must be a JSON number." },
    };

    private static void CheckSettingsBodyGolden()
    {
        Type service = mod.GetType("RiMCP.Command.GameSettingsCommandService", true);
        MethodInfo readBody = service.GetMethod("ReadBody", Static);
        var actual = new Dictionary<string, string>();
        foreach (string[] entry in SettingsBodyCases)
        {
            actual[entry[0]] = Outcome(() => BodyText(readBody.Invoke(null, new[] { Request("/v1/settings", "PUT", entry[1]) })));
        }
        CompareGolden("settings body", SettingsBodyGolden, actual);
    }

    private static string BodyText(object body)
    {
        return string.Join(" ", body.GetType().GetFields(AnyMember).Select(field => field.Name + "=" + Value(field.GetValue(body))).ToArray());
    }

    private static string Value(object value)
    {
        if (value == null) return "null";
        if (value is float) return ((float)value).ToString("R", CultureInfo.InvariantCulture);
        return Convert.ToString(value, CultureInfo.InvariantCulture);
    }

    // The action's text, or "refused <status>: <message>" when it throws a CommandException.
    private static string Outcome(Func<string> action)
    {
        try
        {
            return action();
        }
        catch (Exception e) when (Unwrap(e).GetType().Name == "CommandException")
        {
            Exception inner = Unwrap(e);
            return "refused " + inner.GetType().GetField("StatusCode").GetValue(inner) + ": " + inner.Message;
        }
    }

    // ApplyPreferences against fresh game options: which bodies change them, and to what. It runs off
    // the main thread, where the game applies options to Unity only on its own main thread.
    private static readonly string[][] PreferenceCases =
    {
        new[] { "nothing" },
        new[] { "sameValues", "RunInBackground=False", "PauseOnLoad=False", "AutomaticPauseMode=MajorThreat", "AutosaveIntervalDays=1", "VolumeMaster=0.8", "VolumeMusic=0.4" },
        new[] { "runInBackground", "RunInBackground=True" },
        new[] { "pauseOnLoad", "PauseOnLoad=True" },
        new[] { "pauseMode", "AutomaticPauseMode=AnyLetter" },
        new[] { "autosave", "AutosaveIntervalDays=7" },
        new[] { "volumeMaster", "VolumeMaster=0.5" },
        new[] { "volumeMusic", "VolumeMusic=0.1" },
        new[] { "oneOfMany", "RunInBackground=False", "VolumeMusic=0.9" },
        new[] { "bothPauses", "PauseOnLoad=True", "AutomaticPauseMode=Never" },
        new[] { "pausesBeforeVolume", "PauseOnLoad=True", "AutomaticPauseMode=AnyThreat", "VolumeMusic=0.9" },
        new[] { "autosaveBeforeVolume", "AutosaveIntervalDays=3", "VolumeMaster=0.2" },
        new[] { "everything", "RunInBackground=True", "PauseOnLoad=True", "AutomaticPauseMode=Never", "AutosaveIntervalDays=14", "VolumeMaster=0", "VolumeMusic=1" },
    };

    private static readonly Dictionary<string, string> PreferenceGolden = new Dictionary<string, string>
    {
        { "nothing", "changed=False runInBackground=False pauseOnLoad=False automaticPauseMode=MajorThreat autosaveIntervalDays=1 volumeMaster=0.8 volumeMusic=0.4" },
        { "sameValues", "changed=False runInBackground=False pauseOnLoad=False automaticPauseMode=MajorThreat autosaveIntervalDays=1 volumeMaster=0.8 volumeMusic=0.4" },
        { "runInBackground", "stopped at Unity runInBackground=True pauseOnLoad=False automaticPauseMode=MajorThreat autosaveIntervalDays=1 volumeMaster=0.8 volumeMusic=0.4" },
        { "pauseOnLoad", "changed=True runInBackground=False pauseOnLoad=True automaticPauseMode=MajorThreat autosaveIntervalDays=1 volumeMaster=0.8 volumeMusic=0.4" },
        { "pauseMode", "changed=True runInBackground=False pauseOnLoad=False automaticPauseMode=AnyLetter autosaveIntervalDays=1 volumeMaster=0.8 volumeMusic=0.4" },
        { "autosave", "stopped at Unity runInBackground=False pauseOnLoad=False automaticPauseMode=MajorThreat autosaveIntervalDays=7 volumeMaster=0.8 volumeMusic=0.4" },
        { "volumeMaster", "stopped at Unity runInBackground=False pauseOnLoad=False automaticPauseMode=MajorThreat autosaveIntervalDays=1 volumeMaster=0.5 volumeMusic=0.4" },
        { "volumeMusic", "stopped at Unity runInBackground=False pauseOnLoad=False automaticPauseMode=MajorThreat autosaveIntervalDays=1 volumeMaster=0.8 volumeMusic=0.1" },
        { "oneOfMany", "stopped at Unity runInBackground=False pauseOnLoad=False automaticPauseMode=MajorThreat autosaveIntervalDays=1 volumeMaster=0.8 volumeMusic=0.9" },
        { "bothPauses", "changed=True runInBackground=False pauseOnLoad=True automaticPauseMode=Never autosaveIntervalDays=1 volumeMaster=0.8 volumeMusic=0.4" },
        { "pausesBeforeVolume", "stopped at Unity runInBackground=False pauseOnLoad=True automaticPauseMode=AnyThreat autosaveIntervalDays=1 volumeMaster=0.8 volumeMusic=0.9" },
        { "autosaveBeforeVolume", "stopped at Unity runInBackground=False pauseOnLoad=False automaticPauseMode=MajorThreat autosaveIntervalDays=3 volumeMaster=0.8 volumeMusic=0.4" },
        { "everything", "stopped at Unity runInBackground=True pauseOnLoad=False automaticPauseMode=MajorThreat autosaveIntervalDays=1 volumeMaster=0.8 volumeMusic=0.4" },
    };

    private static void CheckPreferenceChanges()
    {
        Type service = mod.GetType("RiMCP.Command.GameSettingsCommandService", true);
        Type bodyType = service.GetNestedType("SettingsBody", BindingFlags.NonPublic);
        MethodInfo apply = service.GetMethod("ApplyPreferences", Static);
        Type prefs = typeof(Verse.Prefs);
        FieldInfo data = prefs.GetField("data", Static);
        object saved = data.GetValue(null);
        var actual = new Dictionary<string, string>();
        try
        {
            foreach (string[] entry in PreferenceCases)
            {
                data.SetValue(null, new Verse.PrefsData());
                object body = PreferenceBody(bodyType, entry.Skip(1));
                actual[entry[0]] = OffMainThread(() => "changed=" + apply.Invoke(null, new[] { body })) + " " + PrefsText();
            }
        }
        finally
        {
            data.SetValue(null, saved);
        }
        CompareGolden("preferences", OnThisRuntime(PreferenceGolden, PreferencesOnNet), actual);
    }

    private static object PreferenceBody(Type bodyType, IEnumerable<string> assignments)
    {
        object body = Activator.CreateInstance(bodyType, true);
        foreach (string assignment in assignments)
        {
            SetBodyField(body, assignment);
        }
        return body;
    }

    private static void SetBodyField(object body, string assignment)
    {
        string[] parts = assignment.Split('=');
        FieldInfo field = body.GetType().GetField(parts[0], AnyMember);
        Type type = Nullable.GetUnderlyingType(field.FieldType) ?? field.FieldType;
        object value = type.IsEnum ? Enum.Parse(type, parts[1]) : Convert.ChangeType(parts[1], type, CultureInfo.InvariantCulture);
        field.SetValue(body, value);
    }

    private static string PrefsText()
    {
        return "runInBackground=" + Verse.Prefs.RunInBackground
            + " pauseOnLoad=" + Verse.Prefs.PauseOnLoad
            + " automaticPauseMode=" + Verse.Prefs.AutomaticPauseMode
            + " autosaveIntervalDays=" + Value(Verse.Prefs.AutosaveIntervalDays)
            + " volumeMaster=" + Value(Verse.Prefs.VolumeMaster)
            + " volumeMusic=" + Value(Verse.Prefs.VolumeMusic);
    }

    // The action's text, run on a worker thread. Under standalone Mono an option whose setter applies
    // options to Unity stops there, since UnityData cannot initialize; the setter has already stored
    // its value, so the options still show which setters ran, in order.
    private static string OffMainThread(Func<string> action)
    {
        string result = null;
        Exception failure = null;
        var worker = new Thread(() =>
        {
            try
            {
                result = action();
            }
            // The action calls the mod by reflection, which wraps whatever it throws.
            catch (TargetInvocationException e)
            {
                failure = Unwrap(e);
            }
        });
        worker.Start();
        worker.Join();
        if (failure is TypeInitializationException && failure.Message.Contains("Verse.UnityData"))
        {
            return "stopped at Unity";
        }
        if (failure != null)
        {
            throw failure;
        }
        return result;
    }

    private static readonly char[] PinColumn = { '\t' };
    private const int PinColumns = 2;

    // Every line of a pin file that starts so has its case, and every case its line ("case<TAB>output"). With the record
    // variable at 1, the cases replace those lines instead.
    private static void ComparePins(string path, string recordVariable, string start, Dictionary<string, string> cases)
    {
        Dictionary<string, string> all = File.Exists(path)
            ? File.ReadAllLines(path).Select(line => line.Split(PinColumn, PinColumns)).ToDictionary(parts => parts[0], parts => parts[1])
            : new Dictionary<string, string>();
        Dictionary<string, string> golden = all.Where(pair => pair.Key.StartsWith(start, StringComparison.Ordinal)).ToDictionary(pair => pair.Key, pair => pair.Value);
        Dictionary<string, string> actual = cases.ToDictionary(pair => start + pair.Key, pair => pair.Value.Replace("\n", "\\n"));
        if (Environment.GetEnvironmentVariable(recordVariable) != "1")
        {
            CompareGolden(start + "pins", golden, actual);
            return;
        }
        IEnumerable<KeyValuePair<string, string>> kept = all.Where(pair => !golden.ContainsKey(pair.Key)).Concat(actual);
        File.WriteAllLines(path, kept.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key + "\t" + pair.Value).ToArray());
    }

    // Every case's text must equal today's; a missing or different one fails, listing all of them.
    private static void CompareGolden(string what, Dictionary<string, string> golden, Dictionary<string, string> actual)
    {
        string[] differences = actual.Where(pair => !golden.ContainsKey(pair.Key) || golden[pair.Key] != pair.Value)
            .Select(pair => "{ \"" + pair.Key + "\", \"" + pair.Value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\" },")
            .Concat(golden.Keys.Where(key => !actual.ContainsKey(key)).Select(key => "missing case " + key))
            .ToArray();
        Check(differences.Length == 0, what + " differs from its golden:\n" + string.Join("\n", differences));
    }
}
