using System;
using System.Linq;
using RimWorld;
using Verse;

// get_info (InfoCardReadService.GetInfo) where it runs without a game: every refusal it gives about its arguments and
// materials, and a def it cannot find. A found def's card builds its stat entries with Unity's native runtime, which
// Mono lacks, so every card (things, pawns, ThingDefs with and without a material, research, recipes, abilities) and
// the query, include and paging options are pinned live by tests/Replay/suites/info_cards.json. These checks run
// last because they add defs.
internal static partial class Program
{
    private const string InfoArguments = "throw 400 Give thingId or defName. Only defName accepts kind and stuff.";
    private const string InfoMaterial = "throw 400 Give a material allowed for this ThingDef.";
    private const string InfoMissing = "reply 404 {\"error\":\"Def or visible thing not found.\"}";

    private static readonly string[] InfoRefusalQueries =
    {
        "",
        "?thingId=Wall1&defName=X4InfoProject",
        "?thingId=%20&defName=%20",
        "?thingId=%20",
        "?thingId=Wall1&kind=thing",
        "?thingId=Wall1&stuff=X4InfoStuff",
        "?thingId=&defName=X4InfoProject&kind=research",
        "?thingId=&defName=X4InfoProject&stuff=X4InfoStuff",
        "?thingId=Wall1",
        "?defName=X4Missing",
        "?defName=X4InfoProject&kind=X4NoKind",
        "?defName=X4InfoProject&kind=thing",
    };
    private static readonly string[] InfoMaterialQueries =
    {
        "?defName=X4InfoProject&stuff=X4Missing",
        "?defName=X4InfoProject&stuff=X4InfoStuff",
        "?defName=X4InfoTable&stuff=X4InfoStuff",
        "?defName=X4Missing&stuff=X4InfoStuff",
        "?defName=X4Missing&stuff=%20",
    };

    // Today's reply to each query above, in the same order.
    private static readonly string[] InfoRefusalReplies =
    {
        InfoArguments, InfoArguments, InfoArguments, InfoArguments, InfoArguments, InfoArguments, InfoArguments, InfoArguments,
        "throw 409 No active map is loaded.",
        InfoMissing,
        "throw 400 Unknown def kind 'X4NoKind'. Use any loaded Def type name without the Def suffix, or one of: all, "
            + "thing, recipe, research, workType, stat, terrain, biome, pawnKind, designation, job, weather, ability.",
        InfoMissing,
    };
    private static readonly string[] InfoMaterialReplies = { InfoMaterial, InfoMaterial, InfoMaterial, InfoMaterial, InfoMissing };

    private static void RegisterInfoCardChecks()
    {
        ThingDef stuff = PlainDef("X4InfoStuff");
        stuff.category = ThingCategory.Item;
        DefDatabase<ThingDef>.Add(stuff);
        // A ThingDef with no stuff categories, so no material is allowed for it.
        ThingDef table = PlainDef("X4InfoTable");
        table.category = ThingCategory.Building;
        DefDatabase<ThingDef>.Add(table);
        DefDatabase<ResearchProjectDef>.Add(new ResearchProjectDef { defName = "X4InfoProject", label = "x4 info project" });
        Test("X4_argument_refusals", CheckInfoRefusals);
        Test("X4_material_refusals", CheckInfoMaterialRefusals);
    }

    // Exactly one of thingId and defName, blank counting as missing; kind and stuff only without thingId, even an
    // empty one; a thing needs a map; an unknown kind is refused and a def of another kind is not found.
    private static void CheckInfoRefusals()
    {
        string actual = string.Join(" || ", InfoRefusalQueries.Select(InfoOutcome).ToArray());
        string expected = string.Join(" || ", InfoRefusalReplies);
        CheckGolden(actual, expected, "get_info's argument refusals");
    }

    // A material must be a known ThingDef that the def, itself a ThingDef, can be made of; it is checked before the
    // def is found missing, and a blank one is no material.
    private static void CheckInfoMaterialRefusals()
    {
        string actual = string.Join(" || ", InfoMaterialQueries.Select(InfoOutcome).ToArray());
        string expected = string.Join(" || ", InfoMaterialReplies);
        CheckGolden(actual, expected, "get_info's material refusals");
    }

    // The reply's status and body, or the refusal it threw.
    private static string InfoOutcome(string query)
    {
        object response;
        try
        {
            response = Invoke("RiMCP.Read.InfoCardReadService", "GetInfo", Request("/v1/info" + query), Route());
        }
        catch (Exception e) when (e.GetType().FullName == "RiMCP.Bridge.BridgeException")
        {
            return "throw " + e.GetType().GetField("StatusCode").GetValue(e) + " " + e.Message;
        }
        return "reply " + response.GetType().GetField("StatusCode").GetValue(response) + " "
            + response.GetType().GetField("Body").GetValue(response);
    }
}
