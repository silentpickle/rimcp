using System;
using System.IO;
using System.Reflection;

namespace RiMCP.GameRuntimeHost;

/// <summary>Runs the net472 compatibility harness on .NET against the assemblies of an installed RimWorld 1.7.</summary>
internal static class Program
{
    private const int SetupFailed = 2;
    private const int ArgumentCount = 3;

    private static int Main(string[] args)
    {
        if (args.Length != ArgumentCount)
        {
            Console.Error.WriteLine("Usage: GameRuntimeHost <RimWorld 1.7 folder> <CompatibilityRegression.exe> <RiMCP.dll>");
            return SetupFailed;
        }
        string game = Path.GetFullPath(args[0]);
        string harness = Path.GetFullPath(args[1]);
        string mod = Path.GetFullPath(args[2]);
        GameAssemblies assemblies = GameAssemblies.Of(game);
        AppDomain.CurrentDomain.AssemblyResolve += (_, request) => assemblies.Resolve(request.Name);
        return RunHarness(harness, game, mod);
    }

    private static int RunHarness(string harness, string game, string mod)
    {
        MethodInfo entry = Assembly.LoadFrom(harness).EntryPoint
            ?? throw new InvalidOperationException(harness + " has no entry point.");
        return (int)entry.Invoke(null, [new[] { game, mod }])!;
    }
}
