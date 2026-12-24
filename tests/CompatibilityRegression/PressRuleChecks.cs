using System;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

// What a press does around the button itself: the facing it places with, the tool it leaves the player,
// what it warns of first, and whose switch it goes by. The game's own classes stand in wherever they can
// be built without a game.
internal static partial class Program
{
    private const string InstallingType = "RiMCP.Command.Installing";

    private static void RegisterPressRuleChecks()
    {
        Test("PR1_install_turned", CheckInstallTurned);
    }

    // Made without its constructor, which for much of the game loads pictures or reads a map.
    private static T Bare<T>() where T : new()
    {
        return (T)FormatterServices.GetUninitializedObject(typeof(T));
    }

    private static ThingDef SouthFacing()
    {
        ThingDef def = Bare<ThingDef>();
        def.rotatable = true;
        def.defaultPlacingRot = Rot4.South;
        return def;
    }

    private static void CheckInstallTurned()
    {
        InstallTool tool = Bare<InstallTool>();
        tool.Placing = SouthFacing();
        Invoke(InstallingType, "PutDown", tool, IntVec3.Zero, Rot4.East);
        Check(tool.TurnedTo == Rot4.South, "the game's own Select turns the tool to the usual facing");
        Check(tool.PlacedFacing == Rot4.East, "the building is put down facing the way that was checked: " + tool.PlacedFacing);
    }
}

// The game's install tool without a map: it is taken up by the game's manager and notes how it was put
// down.
internal sealed class InstallTool : Designator_Install
{
    internal ThingDef Placing { get; set; }
    internal Rot4 TurnedTo { get; private set; }
    internal Rot4 PlacedFacing { get; private set; }

    public override BuildableDef PlacingDef
    {
        get { return Placing; }
    }

    public override void ProcessInput(UnityEngine.Event ev)
    {
        new DesignatorManager().Select(this);
        TurnedTo = placingRot;
    }

    public override void DesignateSingleCell(IntVec3 c)
    {
        PlacedFacing = placingRot;
    }
}
