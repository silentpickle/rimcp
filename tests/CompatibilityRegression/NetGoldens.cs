using System.Collections.Generic;
using System.Linq;

// The golden values that differ when the harness runs on the installed RimWorld 1.7 (tests/GameRuntimeHost): .NET
// words its file errors differently from .NET Framework, and 1.7's options apply without Unity.
internal static partial class Program
{
    private const string NetCoreLibrary = "System.Private.CoreLib";

    private static readonly Dictionary<string, string> SaveHeaderOnNet = new Dictionary<string, string>
    {
        { "missing", "version=null mods=[] commit=False problem='The header could not be read: Could not find file '<dir>/missing.rws'.'" },
        { "unreadable", "version=null mods=[] commit=False problem='The header could not be read: Access to the path '<dir>/locked.rws' is denied.'" },
        { "emptyPath", "version=null mods=[] commit=False problem='The header could not be read: The value cannot be an empty string. (Parameter 'inputUri')'" },
        { "nullPath", "version=null mods=[] commit=False problem='The header could not be read: Value cannot be null. (Parameter 'inputUri')'" },
    };

    private static readonly Dictionary<string, string> PreferencesOnNet = new Dictionary<string, string>
    {
        { "runInBackground", "changed=True runInBackground=True pauseOnLoad=False automaticPauseMode=MajorThreat autosaveIntervalDays=1 volumeMaster=0.8 volumeMusic=0.4" },
        { "autosave", "changed=True runInBackground=False pauseOnLoad=False automaticPauseMode=MajorThreat autosaveIntervalDays=7 volumeMaster=0.8 volumeMusic=0.4" },
        { "volumeMaster", "changed=True runInBackground=False pauseOnLoad=False automaticPauseMode=MajorThreat autosaveIntervalDays=1 volumeMaster=0.5 volumeMusic=0.4" },
        { "volumeMusic", "changed=True runInBackground=False pauseOnLoad=False automaticPauseMode=MajorThreat autosaveIntervalDays=1 volumeMaster=0.8 volumeMusic=0.1" },
        { "oneOfMany", "changed=True runInBackground=False pauseOnLoad=False automaticPauseMode=MajorThreat autosaveIntervalDays=1 volumeMaster=0.8 volumeMusic=0.9" },
        { "pausesBeforeVolume", "changed=True runInBackground=False pauseOnLoad=True automaticPauseMode=AnyThreat autosaveIntervalDays=1 volumeMaster=0.8 volumeMusic=0.9" },
        { "autosaveBeforeVolume", "changed=True runInBackground=False pauseOnLoad=False automaticPauseMode=MajorThreat autosaveIntervalDays=3 volumeMaster=0.2 volumeMusic=0.4" },
        { "everything", "changed=True runInBackground=True pauseOnLoad=True automaticPauseMode=Never autosaveIntervalDays=14 volumeMaster=0 volumeMusic=1" },
    };

    // The golden, with the entries that differ on .NET replaced when that is what runs the harness.
    private static Dictionary<string, string> OnThisRuntime(Dictionary<string, string> golden, Dictionary<string, string> onNet)
    {
        bool net = typeof(object).Assembly.GetName().Name == NetCoreLibrary;
        return net ? golden.ToDictionary(pair => pair.Key, pair => onNet.TryGetValue(pair.Key, out string other) ? other : pair.Value) : golden;
    }
}
