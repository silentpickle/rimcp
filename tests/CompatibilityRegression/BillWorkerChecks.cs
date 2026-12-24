using System;
using System.Linq;
using RimWorld;

// The worker setting of a bill: which groups the game's menu offers for a recipe, and how a bill's restriction reads.
// Naming one colonist needs a map and a workbench's work, so docs/verification.md lists it as a live check.
internal static partial class Program
{
    private const string BillWorkerChoiceService = "RiMCP.Command.BillWorkerChoice";
    private const string BillWorkerRead = "RiMCP.Read.BillWorkers";

    private static void RegisterBillWorkerChecks()
    {
        Test("BW1_group_refusals", CheckBillWorkerGroups);
        Test("BW2_restriction_name", CheckBillWorkerNames);
    }

    private static void CheckBillWorkerGroups()
    {
        Func<string, bool, bool, bool, bool> offered = (group, mechanitorOnly, ideology, mechs) =>
            Invoke(BillWorkerChoiceService, "GroupRefusal", group, mechanitorOnly, ideology, mechs) == null;
        string[] groups = { "anyone", "slaves", "mechs", "nonMechs" };
        Func<bool, bool, bool, string> menu = (mechanitorOnly, ideology, mechs) =>
            string.Join(",", groups.Where(group => offered(group, mechanitorOnly, ideology, mechs)).ToArray());

        CheckGolden(menu(false, false, false), "anyone", "the workers with no expansion");
        CheckGolden(menu(false, true, false), "anyone,slaves", "the workers with Ideology");
        CheckGolden(menu(false, false, true), "anyone,mechs,nonMechs", "the workers for a recipe a mech can do");
        CheckGolden(menu(false, true, true), "anyone,slaves,mechs,nonMechs", "every group");
        CheckGolden(menu(true, true, true), "anyone", "the workers for a mechanitor's recipe");
        Check(offered("ANYONE", true, false, false), "a group's letter case does not matter");
    }

    private static void CheckBillWorkerNames()
    {
        Bill bill = BillWithProducts(true);
        Func<string> name = () => (string)Invoke(BillWorkerRead, "Of", bill);
        Check(name() == "anyone", "a new bill is for anyone");
        bill.SetAnySlaveRestriction();
        Check(name() == "slaves", "slaves");
        bill.SetAnyMechRestriction();
        Check(name() == "mechs", "mechs replace slaves");
        bill.SetAnyNonMechRestriction();
        Check(name() == "nonMechs", "non-mechs replace mechs");
        bill.SetAnyPawnRestriction();
        Check(name() == "anyone", "anyone clears the group");
    }
}
