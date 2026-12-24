using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

// drop_caravan_cargo before the game is touched: its arguments, the row each line names, and what the
// refusal without destroy says. The dropping itself is the game's and needs a caravan, so it can only
// be checked live (docs/verification.md, Caravan cargo).
internal static partial class Program
{
    private const string CargoType = "RiMCP.Command.CaravanCargo";
    private const int GoodSteel = 40;
    private const int WornSteel = 10;
    private const int GoodSteelId = 21;
    private const int SecondSteelId = 22;
    private const int WornSteelId = 23;
    private const int CargoJadeId = 24;
    private const int CargoJade = 5;
    private const int MostCargoLines = 50;
    private const float CargoCapacity = 100f;
    private const float HeavyLoad = 140f;

    private static void RegisterCaravanCargoChecks()
    {
        Test("CC1_cargo_arguments", CheckCargoArguments);
        Test("CC2_cargo_plan", CheckCargoPlan);
        Test("CC3_cargo_refusals", CheckCargoRefusals);
        Test("CC4_drop_warning", CheckDropWarning);
    }

    private static string ValidateCargo(Array lines)
    {
        return (string)Invoke(CargoType, "Validate", lines);
    }

    private static void CheckCargoArguments()
    {
        Check(ValidateCargo(Lines("Steel", 1)) == null, "one is the least that can be dropped");
        Check(ValidateCargo(null) != null && ValidateCargo(Lines()) != null, "no lines is refused");
        foreach (object count in new object[] { 0, -1, null })
        {
            Check(ValidateCargo(Lines("Steel", count)) != null, "a count of " + (count ?? "nothing") + " is refused");
        }
        Check(ValidateCargo(Lines(" ", 1)) != null, "a blank thing is refused");
        object[] most = Enumerable.Range(0, MostCargoLines).SelectMany(i => new object[] { "Thing" + i, 1 }).ToArray();
        Check(ValidateCargo(Lines(most)) == null, "the most lines is valid");
        Check(ValidateCargo(Lines(most.Concat(new object[] { "Extra", 1 }).ToArray())) != null, "one line more is refused");
    }

    // Two stacks of good steel in one row, worn steel in another, and jade.
    private static List<TransferableImmutable> CargoRows()
    {
        ThingDef steel = TradeDef("CargoSteel", "steel");
        ThingDef jade = TradeDef("CargoJade", "jade");
        return new List<TransferableImmutable>
        {
            CargoRow(TradeThing(steel, GoodSteel, GoodSteelId), TradeThing(steel, GoodSteel, SecondSteelId)),
            CargoRow(TradeThing(steel, WornSteel, WornSteelId)),
            CargoRow(TradeThing(jade, CargoJade, CargoJadeId))
        };
    }

    private static TransferableImmutable CargoRow(params Thing[] things)
    {
        var row = new TransferableImmutable();
        row.things.AddRange(things);
        return row;
    }

    private static IList PlanCargo(params object[] thingAndCount)
    {
        return (IList)Invoke(CargoType, "Plan", CargoRows(), Lines(thingAndCount));
    }

    private static void CheckCargoPlan()
    {
        IList drops = PlanCargo("CargoJade", CargoJade, "CargoSteel" + SecondSteelId, GoodSteel + GoodSteel);
        Check(drops.Count == 2, "one drop for each line");
        Check(Field<int>(drops[0], "Count") == CargoJade && Field<string>(drops[0], "Def") == "CargoJade", "a def names its only row, and all of it can go");
        Check(Field<int>(drops[1], "Count") == GoodSteel + GoodSteel, "the id of any stack names its whole row");
    }

    private static void CheckCargoRefusals()
    {
        ExpectCommandError(NotFound, () => PlanCargo("CargoGold", 1));
        ExpectCommandError(Conflict, () => PlanCargo("CargoSteel", 1));
        ExpectCommandError(Conflict, () => PlanCargo("CargoJade", CargoJade + 1));
        ExpectCommandError(BadRequest400, () => PlanCargo("CargoJade", 1, "CargoJade" + CargoJadeId, 1));
        ExpectCommandError(BadRequest400, () => Invoke(CargoType, "Drop",
            Request("/v1/caravans/1/drop", "POST", "{\"destroy\":true,\"lines\":[{\"thing\":\"Steel\",\"count\":1}]}"), Route()));
    }

    private static void CheckDropWarning()
    {
        Func<float, string> load = after => (string)Invoke(CargoType, "Load", HeavyLoad, after, CargoCapacity);
        Check(!load(CargoCapacity).Contains("too heavy"), "a full load still moves: " + load(CargoCapacity));
        Check(load(CargoCapacity + 1).Contains("too heavy"), "one kilogram more does not");
        Func<bool, bool, string> warnOf = (pollutes, angers) => (string)Invoke(CargoType, "Warning", new List<string> { "40 Steel" }, load(CargoCapacity), pollutes, angers);
        Func<bool, string> warn = pollutes => warnOf(pollutes, false);
        foreach (string part in new[] { "Nothing dropped yet", "destroys", "40 Steel", "destroy true" })
        {
            Check(warn(false).Contains(part), "the refusal says '" + part + "': " + warn(false));
        }
        Check(warn(true).Contains("pollutes") && !warn(false).Contains("pollutes"), "pollution is named only when it follows");
        Check(warnOf(true, true).Contains("goodwill") && warnOf(true, true).Contains("hostile") && !warn(true).Contains("goodwill"), "so is a faction's anger: " + warnOf(true, true));
    }
}
