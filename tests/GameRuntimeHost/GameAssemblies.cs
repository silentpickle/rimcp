using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;

namespace RiMCP.GameRuntimeHost;

/// <summary>Finds the assemblies the mod and the harness ask for by the names RimWorld 1.6 gave them.</summary>
internal sealed class GameAssemblies
{
    private const string RuntimeConfig = "RimWorld.runtimeconfig.json";
    private const string RedirectSetting = "WaylithClr.AssemblyNameRedirects";
    private const string HarnessJson = "System.Web.Extensions";

    private readonly string folder;
    private readonly List<KeyValuePair<string, string>> redirects;

    private GameAssemblies(string folder, List<KeyValuePair<string, string>> redirects)
    {
        this.folder = folder;
        this.redirects = redirects;
    }

    public static GameAssemblies Of(string folder)
    {
        using JsonDocument config = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, RuntimeConfig)));
        string setting = config.RootElement.GetProperty("runtimeOptions").GetProperty("configProperties")
            .GetProperty(RedirectSetting).GetString() ?? "";
        return new GameAssemblies(folder, ParseRedirects(setting));
    }

    public Assembly? Resolve(string fullName)
    {
        string name = new AssemblyName(fullName).Name ?? "";
        if (name == HarnessJson) return typeof(GameAssemblies).Assembly;
        string path = Path.Combine(folder, Redirect(name) + ".dll");
        return File.Exists(path) ? Assembly.LoadFrom(path) : null;
    }

    /// <summary>The game's runtime sends an old assembly name to its replacement; the first matching rule wins.</summary>
    internal string Redirect(string name)
    {
        foreach (KeyValuePair<string, string> rule in redirects)
            if (Matches(rule.Key, name)) return rule.Value.Length == 0 ? name : rule.Value;
        return name;
    }

    private static bool Matches(string pattern, string name) => pattern.EndsWith('*')
        ? name.StartsWith(pattern[..^1], StringComparison.Ordinal)
        : name == pattern;

    private static List<KeyValuePair<string, string>> ParseRedirects(string setting)
    {
        var rules = new List<KeyValuePair<string, string>>();
        foreach (string rule in setting.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int equals = rule.IndexOf('=');
            if (equals > 0) rules.Add(new KeyValuePair<string, string>(rule[..equals], rule[(equals + 1)..]));
        }
        return rules;
    }
}
