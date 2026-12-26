using System;
using System.Reflection;

// designate's refusals before it needs a map: the kind, then thingIds or rects. With no game loaded, a request that
// passes both is refused for the missing map, which shows it got that far.
internal static partial class Program
{
    private const int DesignateBadRequest = 400;
    private const int DesignateConflict = 409;
    private const string DesignateKindRefusal = "Field 'kind' is required: forbid, unforbid, haul, cut, harvest, chopWood, mine, deconstruct, uninstall, cancel, or an order of the Architect menu such as RemoveFloor. search_defs with architect lists each page's.";
    private const string DesignateTargetRefusal = "Give either thingIds or rects.";
    private const string DesignateNoMap = "No active map is loaded.";
    private const string DesignateIds = "\"thingIds\":[\"Steel1\"]";
    private const string DesignateRects = "\"rects\":[{\"x\":1,\"z\":1}]";

    private static void RegisterDesignationRefusalChecks()
    {
        Test("M6_kind_refused", CheckDesignateKindRefused);
        Test("M6_kind_accepted", CheckDesignateKindAccepted);
        Test("M6_target_choice", CheckDesignateTargetChoice);
        Test("M6_empty_lists", CheckDesignateEmptyLists);
        Test("M6_color_refused", CheckDesignateColorRefused);
    }

    // A missing or empty kind is refused before the targets are looked at. One designate has no rules of its own for may
    // be on the game's menu, so it takes a map to tell, and its targets are still looked at first.
    private static void CheckDesignateKindRefused()
    {
        foreach (string kind in new[] { null, "\"\"", "\"  \"", "\"Designator_\"" })
        {
            string body = "{" + (kind == null ? "" : "\"kind\":" + kind + ",") + DesignateIds + "}";
            ExpectDesignateRefusal(body, DesignateBadRequest, DesignateKindRefusal);
        }
        ExpectDesignateRefusal("{}", DesignateBadRequest, DesignateKindRefusal);
        foreach (string kind in new[] { "dig", "hunt", "chop wood", "RemoveFloor" })
        {
            ExpectDesignateRefusal("{\"kind\":\"" + kind + "\"}", DesignateBadRequest, DesignateTargetRefusal);
            ExpectDesignateRefusal("{\"kind\":\"" + kind + "\"," + DesignateIds + "}", DesignateConflict, DesignateNoMap);
        }
    }

    // Every kind is matched trimmed and ignoring case, so it gets as far as the map.
    private static void CheckDesignateKindAccepted()
    {
        foreach (string kind in new[] { "forbid", "unforbid", "haul", "cut", "harvest", "chopWood", "mine", "deconstruct", "uninstall", "cancel", " FORBID ", "ChopWood", "\\tcancel\\n", "PlantsHarvestWood", "designator_mine" })
        {
            ExpectDesignateRefusal("{\"kind\":\"" + kind + "\"," + DesignateIds + "}", DesignateConflict, DesignateNoMap);
            ExpectDesignateRefusal("{\"kind\":\"" + kind + "\"," + DesignateRects + "}", DesignateConflict, DesignateNoMap);
        }
    }

    // Exactly one of thingIds and rects: neither or both is refused.
    private static void CheckDesignateTargetChoice()
    {
        ExpectDesignateRefusal("{\"kind\":\"cut\"}", DesignateBadRequest, DesignateTargetRefusal);
        ExpectDesignateRefusal("{\"kind\":\"cut\",\"thingIds\":null,\"rects\":null}", DesignateBadRequest, DesignateTargetRefusal);
        ExpectDesignateRefusal("{\"kind\":\"cut\"," + DesignateIds + "," + DesignateRects + "}", DesignateBadRequest, DesignateTargetRefusal);
        ExpectDesignateRefusal("{\"kind\":\"cut\",\"defName\":\"Plant_Grass\"}", DesignateBadRequest, DesignateTargetRefusal);
    }

    // An empty list counts as not given, on each side: one item is the least that counts.
    private static void CheckDesignateEmptyLists()
    {
        ExpectDesignateRefusal("{\"kind\":\"mine\",\"thingIds\":[],\"rects\":[]}", DesignateBadRequest, DesignateTargetRefusal);
        ExpectDesignateRefusal("{\"kind\":\"mine\",\"thingIds\":[]," + DesignateRects + "}", DesignateConflict, DesignateNoMap);
        ExpectDesignateRefusal("{\"kind\":\"mine\"," + DesignateIds + ",\"rects\":[]}", DesignateConflict, DesignateNoMap);
        ExpectDesignateRefusal("{\"kind\":\"mine\",\"thingIds\":[\"\"]," + DesignateRects + "}", DesignateBadRequest, DesignateTargetRefusal);
    }

    // The short kinds have no color, and say so before a map is needed.
    private static void CheckDesignateColorRefused()
    {
        const string color = ",\"color\":\"Structure_Red\"}";
        ExpectDesignateRefusal("{\"kind\":\"cut\"," + DesignateIds + color, DesignateBadRequest, "Only the paint orders, PaintFloor and PaintBuilding, take a color.");
        ExpectDesignateRefusal("{\"kind\":\"cut\"" + color, DesignateBadRequest, DesignateTargetRefusal);
        ExpectDesignateRefusal("{\"kind\":\"PaintFloor\"," + DesignateRects + color, DesignateConflict, DesignateNoMap);
        ExpectDesignateRefusal("{\"kind\":\"cut\"," + DesignateIds + ",\"color\":\" \"}", DesignateConflict, DesignateNoMap);
    }

    private static void ExpectDesignateRefusal(string body, int status, string message)
    {
        string refusal = DesignateRefusal(body);
        string expected = status + ": " + message;
        Check(refusal == expected, body + " should be refused with \"" + expected + "\" but got \"" + refusal + "\"");
    }

    // "status: message" of the CommandException designate throws for this body, or null when it returns.
    private static string DesignateRefusal(string body)
    {
        MethodInfo designate = mod.GetType("RiMCP.Command.DesignationCommandService", true).GetMethod("Designate", Static);
        try
        {
            designate.Invoke(null, new[] { Request("/v1/designations", "PUT", body), Route() });
            return null;
        }
        catch (TargetInvocationException e) when (e.InnerException != null && e.InnerException.GetType().Name == "CommandException")
        {
            Exception refusal = e.InnerException;
            return refusal.GetType().GetField("StatusCode").GetValue(refusal) + ": " + refusal.Message;
        }
    }
}
