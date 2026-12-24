using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Read;
using RiMCP.Util;
using Verse;

namespace RiMCP.Command
{
    // The worker setting of a bill, offered and refused as Dialog_BillConfig's worker menu does.
    internal static class BillWorkerChoice
    {
        private static readonly Dictionary<string, Action<Bill>> Groups = new Dictionary<string, Action<Bill>>(StringComparer.OrdinalIgnoreCase)
        {
            { BillWorkers.Anyone, bill => bill.SetAnyPawnRestriction() },
            { BillWorkers.Slaves, bill => bill.SetAnySlaveRestriction() },
            { BillWorkers.Mechs, bill => bill.SetAnyMechRestriction() },
            { BillWorkers.NonMechs, bill => bill.SetAnyNonMechRestriction() },
        };

        // The change to make, or a refusal. The bill needs its billStack set, as the game's pawn list
        // is for the work its workbench gives.
        public static Action Resolve(Bill bill, string worker)
        {
            string name = worker.Trim();
            Action<Bill> group;
            if (!Groups.TryGetValue(name, out group))
            {
                return PawnChoice(bill, name);
            }
            bool mechs = ModsConfig.BiotechActive && MechWorkUtility.AnyWorkMechCouldDo(bill.recipe);
            string refusal = GroupRefusal(name, MechanitorOnly(bill), ModsConfig.IdeologyActive, mechs);
            if (refusal != null)
            {
                throw new CommandException(HttpStatus.Conflict, refusal);
            }
            return () => group(bill);
        }

        // Why the game's menu leaves this group out, or null when it offers it.
        internal static string GroupRefusal(string group, bool mechanitorOnly, bool ideology, bool mechsCouldDo)
        {
            if (string.Equals(group, BillWorkers.Anyone, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            if (mechanitorOnly)
            {
                return "Only a mechanitor can do this recipe, so 'worker' must be anyone or a mechanitor's pawn id.";
            }
            if (string.Equals(group, BillWorkers.Slaves, StringComparison.OrdinalIgnoreCase))
            {
                return ideology ? null : "Bills for slaves need the Ideology expansion.";
            }
            return mechsCouldDo ? null : "No work mech can do this recipe, so the game offers no mech or non-mech choice for it.";
        }

        private static Action PawnChoice(Bill bill, string id)
        {
            WorkGiverDef workGiver = bill.billStack.billGiver.GetWorkgiver();
            if (workGiver == null)
            {
                throw new CommandException(HttpStatus.Conflict, "The game has no list of workers for this workbench.");
            }
            Func<Pawn, bool> only = MechanitorOnly(bill) ? MechanitorUtility.IsMechanitor : (Func<Pawn, bool>)null;
            FloatMenuOption option = BillDialogUtility.GetPawnRestrictionOptionsForBill(bill, only)
                .Where(choice => choice.payload.HasId(id))
                .Select(choice => choice.option)
                .FirstOrDefault();
            if (option == null)
            {
                throw new CommandException(HttpStatus.NotFound, "'worker' must be anyone, slaves, mechs, nonMechs or the pawn id of a "
                    + (only == null ? "colonist" : "mechanitor") + "; nobody the bill can be given to has the id '" + id + "'.");
            }
            if (option.Disabled)
            {
                throw new CommandException(HttpStatus.Conflict, option.Label);
            }
            return option.action;
        }

        private static bool MechanitorOnly(Bill bill)
        {
            return ModsConfig.BiotechActive && bill.recipe.mechanitorOnlyRecipe;
        }
    }
}
