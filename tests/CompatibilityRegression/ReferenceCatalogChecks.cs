using System.Collections.Generic;
using System.Linq;
using RimWorld;

// The trait rows of export_reference, on a hand-made trait: degrees in order, with their stats. The other catalogs read
// loaded defs, so docs/verification.md lists the export as a live check.
internal static partial class Program
{
    private const int LowDegree = -2;
    private const int HighDegree = 1;
    private const float SpeedBonus = 0.35f;

    private static void RegisterReferenceCatalogChecks()
    {
        Test("RC1_trait_degrees", CheckTraitDegrees);
    }

    private static void CheckTraitDegrees()
    {
        var stat = new StatDef { defName = "RegressionSpeed" };
        var trait = new TraitDef { defName = "RegressionTrait" };
        trait.conflictingTraits.Add(new TraitDef { defName = "RegressionRival" });
        trait.degreeDatas.Add(new TraitDegreeData { degree = HighDegree, label = "quick", statOffsets = new List<StatModifier> { new StatModifier { stat = stat, value = SpeedBonus } } });
        trait.degreeDatas.Add(new TraitDegreeData { degree = LowDegree, label = "slow" });

        var row = (Dictionary<string, object>)Invoke("RiMCP.Read.ReferenceCatalogs", "Trait", trait);
        var degrees = ((object[])row["degrees"]).Cast<Dictionary<string, object>>().ToArray();
        Check(degrees.Select(degree => (int)degree["degree"]).SequenceEqual(new[] { LowDegree, HighDegree }), "every degree, lowest first");
        Check(degrees[0]["statOffsets"] == null, "a degree without stats says so");
        var offsets = (Dictionary<string, object>[])degrees[1]["statOffsets"];
        Check((string)offsets[0]["stat"] == "RegressionSpeed" && (float)offsets[0]["value"] == SpeedBonus, "a degree's stats are its own");
        Check(((string[])row["conflicts"]).Single() == "RegressionRival", "the traits it rules out");
    }
}
