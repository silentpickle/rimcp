using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RiMCP.Read
{
    // Bills whose workbench does the work itself once it is loaded, such as a mech gestator's: how far
    // one has got, and what holds it up that other bills don't have.
    internal static class AutonomousBills
    {
        private static readonly Dictionary<FormingState, string> Stages = new Dictionary<FormingState, string>
        {
            { FormingState.Gathering, "gathering" },
            { FormingState.Preparing, "preparing" },
            { FormingState.Forming, "forming" },
            { FormingState.Formed, "formed" },
        };

        // Whether the bill still has to be loaded. Any other bill always does.
        public static bool NeedsIngredients(Bill bill)
        {
            Bill_Autonomous autonomous = bill as Bill_Autonomous;
            return autonomous == null || autonomous.State == FormingState.Gathering;
        }

        // Whether a colonist has the next step. While it forms, only the workbench works.
        public static bool NeedsWorker(Bill bill)
        {
            Bill_Autonomous autonomous = bill as Bill_Autonomous;
            return autonomous == null || (autonomous.State != FormingState.Forming && HeldBy(autonomous) == null);
        }

        // The stage, cycles and time left, or null for a bill that has not been started.
        public static object Describe(Bill bill)
        {
            Bill_Autonomous autonomous = bill as Bill_Autonomous;
            if (autonomous == null || (autonomous.State == FormingState.Gathering && Table(autonomous)?.ActiveBill != autonomous))
            {
                return null;
            }
            Bill_Mech mech = autonomous as Bill_Mech;
            Dictionary<string, object> dto = Dto.Obj(Dto.Field("stage", Stages[autonomous.State]));
            if (autonomous.State == FormingState.Forming || autonomous.State == FormingState.Preparing)
            {
                int ticks = TicksLeft(autonomous.formingTicks, mech?.BoundPawn == null ? 1f : mech.WorkSpeedMultiplier);
                dto["cycleTicksLeft"] = ticks;
                dto["cycleHoursLeft"] = Math.Round((float)ticks / GenDate.TicksPerHour, 1);
            }
            if (mech != null)
            {
                dto["cyclesDone"] = mech.GestationCyclesCompleted;
                dto["cycles"] = mech.recipe.gestationCycles;
                dto["mechanitor"] = mech.BoundPawn == null ? null : ReadUtil.PawnName(mech.BoundPawn);
                dto["mechanitorId"] = mech.BoundPawn == null ? null : ReadUtil.ThingId(mech.BoundPawn);
            }
            return dto;
        }

        public static void AddBlockers(List<object> blockers, Bill bill, Building workbench)
        {
            Bill_Autonomous autonomous = bill as Bill_Autonomous;
            if (autonomous == null)
            {
                return;
            }
            Bill_Autonomous holder = HeldBy(autonomous);
            if (holder != null)
            {
                blockers.Add(Blockers.Of("workbenchBusy",
                    workbench.LabelCap + " is taken by " + holder.LabelCap + " (" + Stages[holder.State] + "). " + WaitsFor(MechInside(holder) != null),
                    Dto.Field("workbenchId", ReadUtil.ThingId(workbench)),
                    Dto.Field("billId", holder.GetUniqueLoadID())));
            }
            AddMechBlockers(blockers, autonomous as Bill_Mech, workbench);
        }

        internal static string WaitsFor(bool holdsMech)
        {
            return holdsMech ? "This bill waits until the mechanitor finishes that one. Deleting that one destroys the mech inside."
                : "This bill waits until that one is finished or deleted.";
        }

        // The living mech in the gestator that this bill is working on, or null. Building_MechGestator.EjectContents
        // destroys it when the bill is deleted; a corpse waiting to be resurrected only drops out.
        public static Pawn MechInside(Bill bill)
        {
            Building_MechGestator gestator = Table(bill) as Building_MechGestator;
            return gestator != null && gestator.ActiveBill == bill ? gestator.innerContainer.OfType<Pawn>().FirstOrDefault() : null;
        }

        private static void AddMechBlockers(List<object> blockers, Bill_Mech bill, Building workbench)
        {
            Building_MechGestator gestator = workbench as Building_MechGestator;
            if (bill == null || gestator == null)
            {
                return;
            }
            // WorkGiver_DoBill skips a mech bill while the last one's waste is still inside.
            if (gestator.WasteProducer?.Waste != null && gestator.GestatingMech == null)
            {
                blockers.Add(Blockers.Of("wasteContainerFull", workbench.LabelCap + " still holds wastepacks. Someone has to haul them out first.",
                    Dto.Field("workbenchId", ReadUtil.ThingId(workbench))));
            }
            if (bill.State == FormingState.Forming && gestator.ActiveMechBill == bill && !gestator.BoundPawnStateAllowsForming)
            {
                blockers.Add(Blockers.Of("mechanitorAway", "The gestation stands still while its mechanitor is dead or in suspended animation.",
                    Dto.Field("pawnId", bill.BoundPawn == null ? null : ReadUtil.ThingId(bill.BoundPawn))));
            }
        }

        // The other bill that has the workbench, or null.
        private static Bill_Autonomous HeldBy(Bill_Autonomous bill)
        {
            Building_WorkTableAutonomous table = Table(bill);
            Bill_Autonomous active = table?.ActiveBill;
            return active != null && active != bill && KeepsTable(active.suspended, active.State, table.innerContainer.Count) ? active : null;
        }

        // The rule in Bill_Autonomous.PawnAllowedToStartAnew: only a suspended bill that has loaded
        // nothing gives the workbench up.
        internal static bool KeepsTable(bool suspended, FormingState stage, int held)
        {
            return !suspended || stage != FormingState.Gathering || held > 0;
        }

        // The inspector's time: the ticks left at the mechanitor's own speed.
        internal static int TicksLeft(float formingTicks, float speed)
        {
            return speed > 0f ? (int)Math.Ceiling(formingTicks / speed) : (int)Math.Ceiling(formingTicks);
        }

        private static Building_WorkTableAutonomous Table(Bill bill)
        {
            return bill.billStack?.billGiver as Building_WorkTableAutonomous;
        }
    }
}
