using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Verse;

// The orders order_pawn offers and queues, and placement rotations.
internal static partial class Program
{
    private static void RegisterOrderRuleChecks()
    {
        Test("order_pawn offers exactly the orders it handles, and queue reaches the handler", CheckOrderPawnOffersExactly);
        Test("orders that cannot be queued are refused before anything changes", CheckOrdersThatCannotBeQueuedAre);
        Test("placement rotations parse by name, and blockers keep kind first and drop empty fields", CheckPlacementRotationsParseByNameAnd);
    }

    private static void CheckOrderPawnOffersExactly()
    {
        CheckOfferedKinds("order_pawn", "order", "RiMCP.Command.PawnOrderCommandService", "Orders");
        object spec = Tool("order_pawn");
        Check(ToolProperties(spec).ContainsKey("queue") && Field<string[]>(spec, "BodyKeys").Contains("queue"), "queue must be in the schema and sent in the body");
        Check(new[] { "x", "z" }.All(Field<string[]>(spec, "BodyKeys").Contains), "move's cell must be sent in the body");
    }

    private static void CheckOrdersThatCannotBeQueuedAre()
    {
        foreach (string order in new[] { "move", "attack", "rescue", "tend" })
        {
            ExpectCommandError(400, () => Invoke("RiMCP.Command.PawnOrderCommandService", "OrderPawn",
                Request("/v1/pawns/Human1/orders", "POST", "{\"order\":\"" + order + "\",\"queue\":true,\"x\":1,\"z\":1,\"targetId\":\"Human2\"}"), Route("pawnId", "Human1")));
        }
    }

    private static void CheckPlacementRotationsParseByNameAnd()
    {
        Type placement = mod.GetType("RiMCP.Command.BuildPlacement", true);
        MethodInfo parse = placement.GetMethod("ParseRotation", Static);
        Check((Rot4?)parse.Invoke(null, new object[] { " East " }) == Rot4.East, "rotation names are trimmed and case-insensitive");
        Check(parse.Invoke(null, new object[] { "up" }) == null, "an unknown rotation must not parse");
        Check((string)placement.GetMethod("RotationName", Static).Invoke(null, new object[] { Rot4.West }) == "west", "rotations are named as the tools take them");

        Type dto = mod.GetType("RiMCP.Read.Dto", true);
        MethodInfo field = dto.GetMethod("Field", Static);
        Array fields = Array.CreateInstance(field.ReturnType, 2);
        fields.SetValue(field.Invoke(null, new object[] { "defName", "Steel" }), 0);
        fields.SetValue(field.Invoke(null, new object[] { "forbidden", null }), 1);
        var blocker = (Dictionary<string, object>)mod.GetType("RiMCP.Read.Blockers", true).GetMethod("Of", Static).Invoke(null, new object[] { "missingMaterial", "Needs steel.", fields });
        Check(blocker.Keys.SequenceEqual(new[] { "kind", "defName", "message" }), "blocker fields: " + string.Join(", ", blocker.Keys));
    }

    // A tool's enum of kinds must match the table its handler dispatches on.
    private static void CheckOfferedKinds(string tool, string property, string handler, string table)
    {
        string[] offered = (string[])((Dictionary<string, object>)ToolProperties(Tool(tool))[property])["enum"];
        string[] handled = ((Array)mod.GetType(handler, true).GetField(table, Static).GetValue(null)).Cast<object>().Select(kind => Field<string>(kind, "Name")).ToArray();
        Check(offered.OrderBy(name => name, StringComparer.Ordinal).SequenceEqual(handled.OrderBy(name => name, StringComparer.Ordinal)), tool + " offers " + string.Join(", ", offered) + " but handles " + string.Join(", ", handled));
    }
}
