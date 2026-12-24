using System;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

internal static partial class Program
{
    private const int FamilyFirstId = 91001;
    private const int FamilySecondId = 91002;
    private const string ColoredLabel = "Soot<color=#999999FF>, Joywirer</color> (male, 70)";

    private static void RegisterFamilyChecks()
    {
        Test("FM1_seen_family", CheckSeenFamily);
        Test("FM2_plain_label", CheckPlainTradeLabel);
    }

    private static Pawn FamilyPawn(int number)
    {
        Pawn pawn = PinPawn("Ana", number);
        pawn.def.race = new RaceProperties { intelligence = Intelligence.Humanlike };
        pawn.relations = (Pawn_RelationsTracker)FormatterServices.GetUninitializedObject(typeof(Pawn_RelationsTracker));
        pawn.relations.everSeenByPlayer = true;
        return pawn;
    }

    // Who the Social tab lists: people the player has met and nobody hides, and nothing without a real name.
    private static void CheckSeenFamily()
    {
        Pawn pawn = FamilyPawn(FamilyFirstId);
        Pawn other = FamilyPawn(FamilySecondId);
        Func<bool> shown = () => (bool)Invoke("RiMCP.Read.PawnRelations", "Shown", other, pawn);
        Check(shown(), "someone the player has met is listed");
        other.relations.everSeenByPlayer = false;
        Check(!shown(), "someone never met is not");
        other.relations.everSeenByPlayer = true;
        other.relations.hidePawnRelations = true;
        Check(!shown(), "nor someone whose ties are hidden");
        other.relations.hidePawnRelations = false;
        pawn.relations.hidePawnRelations = true;
        Check(!shown(), "nor anyone when this pawn's ties are hidden");
        pawn.relations.hidePawnRelations = false;
        other.Name = new NameSingle("Militor 4", true);
        Check(!shown(), "nor a mech known by a number");
        other.Name = null;
        Check(!shown(), "nor a pawn without a name");
    }

    private static void CheckPlainTradeLabel()
    {
        FieldInfo label = CommandType("TradeDeals").GetField("LabelOf", Static);
        object before = label.GetValue(null);
        label.SetValue(null, (Func<Tradeable, string>)(row => ColoredLabel));
        try
        {
            Check((string)Invoke("RiMCP.Command.TradeDeals", "PlainLabel", new object[] { null }) == "Soot, Joywirer (male, 70)", "the game's color tags are left out");
        }
        finally
        {
            label.SetValue(null, before);
        }
    }
}
