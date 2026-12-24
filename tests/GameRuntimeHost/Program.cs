using System;
using System.IO;
using System.Reflection;

namespace RiMCP.GameRuntimeHost;

/// <summary>Checks the mod's 1.6 build on .NET against the assemblies of an installed RimWorld 1.7.</summary>
internal static class Program
{
    private const int SetupFailed = 2;
    private const string Usage = """
        Usage: GameRuntimeHost checks <RimWorld 1.7 folder> <RiMCP.dll> <CompatibilityRegression.exe>
               GameRuntimeHost members <RimWorld 1.7 folder> <RiMCP.dll> <RimWorld 1.6 managed folder>
        """;

    private static int Main(string[] args) => args switch
    {
        ["checks", string game, string mod, string harness] => RunHarness(Prepare(game), LoadPath(mod), LoadPath(harness)),
        ["members", string game, string mod, string old] => RunScan(Prepare(game), LoadPath(mod), LoadPath(old)),
        _ => Refuse(),
    };

    private static int Refuse()
    {
        Console.Error.WriteLine(Usage);
        return SetupFailed;
    }

    private static string LoadPath(string path) => Path.GetFullPath(path);

    /// <summary>Finds the game's assemblies from here on, and returns its folder.</summary>
    private static string Prepare(string game)
    {
        string folder = Path.GetFullPath(game);
        GameAssemblies assemblies = GameAssemblies.Of(folder);
        AppDomain.CurrentDomain.AssemblyResolve += (_, request) => assemblies.Resolve(request.Name);
        return folder;
    }

    private static int RunHarness(string game, string mod, string harness)
    {
        MethodInfo entry = Assembly.LoadFrom(harness).EntryPoint
            ?? throw new InvalidOperationException(harness + " has no entry point.");
        return (int)entry.Invoke(null, [new[] { game, mod }])!;
    }

    private static int RunScan(string game, string mod, string old)
    {
        Console.WriteLine("Scanning " + mod + " against " + game);
        return new MemberScan(Assembly.LoadFrom(mod), game, old).Run();
    }
}
