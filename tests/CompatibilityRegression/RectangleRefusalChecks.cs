using System;
using System.Reflection;

// list_buildings' rectangle: a missing field and an out-of-range one are refused for what they are.
internal static partial class Program
{
    private const string MissingRectangle = "Supply x, z, width and height for the building rectangle.";
    private const string RectangleRange = "Give x and z from 0 to 1000, and width and height from 1 to 1001, for the building rectangle.";

    private static void RegisterRectangleRefusalChecks()
    {
        Test("E2_rectangle_range", CheckRectangleRange);
        Test("E2_rectangle_missing", CheckRectangleMissing);
    }

    // Every field given, one past its limit: the refusal names the limits, not missing fields.
    private static void CheckRectangleRange()
    {
        foreach (string query in new[] { "x=1001&z=90&width=4&height=4", "x=-1&z=90&width=4&height=4", "x=90&z=1001&width=4&height=4", "x=90&z=90&width=1002&height=4", "x=90&z=90&width=4&height=0" })
        {
            string refusal = RectangleRefusal(query);
            Check(refusal == RectangleRange, query + " should name the limits but was refused with: " + refusal);
        }
        foreach (string query in new[] { "x=1000&z=1000&width=1&height=1", "x=0&z=0&width=1001&height=1001" })
        {
            Check(RectangleRefusal(query) == null, query + " is at the limits and should be accepted");
        }
    }

    // A field left out: the refusal asks for the four fields, as before.
    private static void CheckRectangleMissing()
    {
        foreach (string query in new[] { "x=90&z=90&width=4", "x=90&width=4&height=4", "z=90" })
        {
            string refusal = RectangleRefusal(query);
            Check(refusal == MissingRectangle, query + " should ask for the missing fields but was refused with: " + refusal);
        }
    }

    // The BridgeException message a building rectangle read gives, or null when it is accepted.
    private static string RectangleRefusal(string query)
    {
        object request = Invoke("RiMCP.Read.ReadRequest", "FromUri", new Uri("http://localhost/v1/buildings?" + query));
        MethodInfo rectangle = mod.GetType("RiMCP.Read.ReadArea", true).GetMethod("RectangleArea", BindingFlags.Static | BindingFlags.NonPublic);
        try
        {
            rectangle.Invoke(null, new[] { request, (object)false });
            return null;
        }
        catch (TargetInvocationException e) when (e.InnerException != null && e.InnerException.GetType().Name == "BridgeException")
        {
            return e.InnerException.Message;
        }
    }
}
