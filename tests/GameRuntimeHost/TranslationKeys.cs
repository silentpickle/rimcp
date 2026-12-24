using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Xml.Linq;

namespace RiMCP.GameRuntimeHost;

/// <summary>Texts of the game the mod asks for by key, as in <c>"Cancel".Translate()</c>; a lost one reads as its key.</summary>
internal static class TranslationKeys
{
    // Core and the expansions, seen from the folder with the assemblies: beside them, or outside macOS's app contents.
    private static readonly string[] DataFolders = ["Data", "../../Data"];
    // Texts of an expansion that may not be installed here, asked for only while it is active; the 1.6 source has them.
    private static readonly HashSet<string> OtherExpansions = ["TransportPodDestinationRequiresSignalJammer"];
    private static readonly string Texts = Path.Combine("Languages", "English", "Keyed");

    public static IEnumerable<string> Missing(IEnumerable<MethodBase> methods, string game)
    {
        string data = DataFolders.Select(each => Path.Combine(game, each)).First(Directory.Exists);
        HashSet<string> known = [.. Directory.EnumerateDirectories(data)
            .Select(content => Path.Combine(content, Texts)).Where(Directory.Exists)
            .SelectMany(folder => Directory.EnumerateFiles(folder, "*.xml", SearchOption.AllDirectories))
            .SelectMany(file => XDocument.Load(file).Root!.Elements()).Select(text => text.Name.LocalName)];
        return methods.SelectMany(method => UsedIn(method).Where(key => !known.Contains(key) && !OtherExpansions.Contains(key))
            .Select(key => key + " in " + method.DeclaringType + "." + method.Name));
    }

    private static IEnumerable<string> UsedIn(MethodBase method)
    {
        List<Instruction> code = IlReader.Read(method);
        return code.Zip(code.Skip(1))
            .Where(pair => pair.First.Code == OpCodes.Ldstr && pair.Second.Code == OpCodes.Call
                && IlReader.Called(method, pair.Second) == "Translate")
            .Select(pair => method.Module.ResolveString(pair.First.Operand));
    }
}
