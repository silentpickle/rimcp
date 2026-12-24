using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Command;
using RiMCP.Util;
using Verse;

namespace RiMCP.Read
{
    // list_operations: what is booked on a patient, and what the Health tab offers on them now.
    internal static class SurgeryReadService
    {
        public static BridgeResponse List(BridgeRequest request, RouteMatch route)
        {
            ReadContext context = ReadContext.FromMap(request);
            string pawnId = context.Request.Get("pawnId");
            return pawnId == null ? ListBooked(context) : ListFor(context, CommandUtil.ResolveSpawnedPawn(new CommandContext(context.Request.MapId), pawnId));
        }

        private static BridgeResponse ListBooked(ReadContext context)
        {
            IEnumerable<Pawn> patients = context.Map.mapPawns.AllPawnsSpawned
                .Where(pawn => PawnReadService.Visible(context.Map, pawn) && Bills(pawn).Count > 0);
            Page<Pawn> page = new Page<Pawn>(patients, context.Request);
            return ReadEnvelope.Ok(context, Dto.Obj(
                Dto.Field("patients", page.Items.Select(pawn => Dto.Obj(
                    Dto.Field("patient", Patient(pawn)),
                    Dto.Field("booked", BookedRows(pawn)))).ToArray())),
                page.Truncated, page.NextCursor, "patients");
        }

        private static BridgeResponse ListFor(ReadContext context, Pawn pawn)
        {
            string refusal = SurgeryOptions.TabRefusal(pawn);
            SurgeryDoctors doctors = new SurgeryDoctors(pawn);
            Page<List<SurgeryOption>> page = new Page<List<SurgeryOption>>(refusal == null ? Grouped(SurgeryOptions.For(pawn)) : new List<List<SurgeryOption>>(), context.Request);
            return ReadEnvelope.Ok(context, Dto.Obj(
                Dto.Field("patient", Patient(pawn)),
                Dto.Field("booked", BookedRows(pawn)),
                Dto.Field("noOperations", refusal),
                Dto.Field("offered", page.Items.Select(group => OfferedRow(pawn, group, doctors)).ToArray())),
                page.Truncated, page.NextCursor, "offered");
        }

        // The same operation on several parts, such as each kidney, is one row.
        internal static List<List<SurgeryOption>> Grouped(IEnumerable<SurgeryOption> options)
        {
            return options.GroupBy(option => option.Recipe.defName + "|" + option.Label + "|" + option.Disabled).Select(group => group.ToList()).ToList();
        }

        private static Dictionary<string, object> OfferedRow(Pawn pawn, List<SurgeryOption> group, SurgeryDoctors doctors)
        {
            SurgeryOption first = group[0];
            SurgeryDoctor best = first.Disabled == null ? doctors.Best(first.Recipe, first.Part) : null;
            return Dto.Obj(
                Dto.Field("recipe", first.Recipe.defName),
                Dto.Field("label", first.Label),
                Dto.Field("parts", first.Part == null ? null : group.Select(option => SurgeryOptions.PartRow(pawn, option.Part)).ToArray()),
                Dto.Field("disabledReason", first.Disabled),
                Dto.Field("noDoctor", first.Disabled == null && best == null ? (object)true : null),
                Dto.Field("successPercent", best == null ? null : best.SuccessPercent));
        }

        public static object Patient(Pawn pawn)
        {
            Building_Bed bed = pawn.CurrentBed();
            return Dto.Obj(
                Dto.Field("id", ReadUtil.ThingId(pawn)),
                Dto.Field("name", GameText.Clean(pawn.LabelShortCap)),
                Dto.Field("medicalCare", pawn.playerSettings == null ? null : pawn.playerSettings.medCare.ToString()),
                Dto.Field("inBed", bed != null),
                Dto.Field("inMedicalBed", bed != null && bed.Medical),
                Dto.Field("bedProblem", OperationWarnings.BedProblem(pawn)?.Text));
        }

        public static List<Bill_Medical> Bills(Pawn pawn)
        {
            return pawn.BillStack == null ? new List<Bill_Medical>() : pawn.BillStack.Bills.OfType<Bill_Medical>().ToList();
        }

        public static object[] BookedRows(Pawn pawn)
        {
            List<Bill_Medical> bills = Bills(pawn);
            if (bills.Count == 0)
            {
                return Array.Empty<object>();
            }
            SurgeryDoctors doctors = new SurgeryDoctors(pawn);
            MedicalCareCategory care = WorkGiver_DoBill.GetMedicalCareCategory(pawn);
            BillInputs inputs = new BillInputs(pawn.Map, thing => !thing.def.IsMedicine || care.AllowsMedicine(thing.def));
            return bills.Select((bill, index) => BookedRow(pawn, bill, index + 1, doctors, inputs)).ToArray();
        }

        private static Dictionary<string, object> BookedRow(Pawn pawn, Bill_Medical bill, int position, SurgeryDoctors doctors, BillInputs inputs)
        {
            object[] missing = BillStatus.Needs(bill, pawn, inputs, true).Where(need => !need.Enough).Select(need => need.ToDto()).ToArray();
            SurgeryDoctor best = doctors.Best(bill.recipe, bill.Part, bill.xenogerm);
            return Dto.Obj(
                Dto.Field("position", position),
                Dto.Field("id", bill.GetUniqueLoadID()),
                Dto.Field("recipe", bill.recipe.defName),
                Dto.Field("label", GameText.Clean(bill.LabelCap)),
                Dto.Field("part", bill.Part == null ? null : (object)pawn.RaceProps.body.GetIndexOfPart(bill.Part)),
                Dto.Field("suspended", bill.suspended ? (object)true : null),
                Dto.Field("missingIngredients", missing.Length == 0 ? null : missing),
                Dto.Field("doctor", best == null ? null : best.Row()),
                Dto.Field("noDoctor", best == null ? (object)true : null));
        }
    }
}
