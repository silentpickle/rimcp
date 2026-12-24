using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Util;
using UnityEngine;
using Verse;

namespace RiMCP.Read
{
    // Who could do an operation, and the game's own estimate of how likely the best of them is to succeed.
    // Why: docs/DESIGN.md#operations
    internal sealed class SurgeryDoctors
    {
        private const float PercentPerUnit = 100f;

        private readonly Pawn patient;
        private readonly List<Pawn> staff;
        private readonly List<ThingDef> medicines;

        public SurgeryDoctors(Pawn patient)
        {
            this.patient = patient;
            Map map = patient.MapHeld;
            staff = map.mapPawns.FreeColonistsSpawned.Concat(map.mapPawns.SpawnedColonyMechs).Where(pawn => pawn != patient).ToList();
            medicines = AllowedMedicines(patient, map);
        }

        // Best first, as the game uses them. Forbidden medicine and kinds the patient's care setting bars are left out.
        private static List<ThingDef> AllowedMedicines(Pawn patient, Map map)
        {
            MedicalCareCategory care = WorkGiver_DoBill.GetMedicalCareCategory(patient);
            return map.listerThings.ThingsInGroup(ThingRequestGroup.Medicine)
                .Where(thing => !thing.Position.Fogged(map) && !thing.IsForbidden(Faction.OfPlayer) && care.AllowsMedicine(thing.def))
                .Select(thing => thing.def).Distinct()
                .OrderByDescending(def => def.GetStatValueAbstract(StatDefOf.MedicalPotency)).ToList();
        }

        // Null when nobody can do it.
        public SurgeryDoctor Best(RecipeDef recipe, BodyPartRecord part, Xenogerm xenogerm = null)
        {
            Bill_Medical bill = StandIn(recipe, part, xenogerm);
            return staff.Where(doctor => CanOperate(doctor, bill))
                .Select(doctor => new SurgeryDoctor(doctor, SuccessPercent(doctor, bill)))
                .OrderByDescending(doctor => doctor.SuccessPercent).FirstOrDefault();
        }

        // The game's doctor and chance checks take a bill. This one is never added to the patient's list.
        private Bill_Medical StandIn(RecipeDef recipe, BodyPartRecord part, Xenogerm xenogerm)
        {
            Bill_Medical bill = new Bill_Medical { recipe = recipe, billStack = patient.BillStack, xenogerm = xenogerm };
            bill.Part = part;
            ThingDef medicine = medicines.FirstOrDefault(def => recipe.ingredients.Any(each => each.filter.Allows(def)));
            if (medicine != null)
            {
                bill.consumedMedicine[medicine] = 1;
            }
            return bill;
        }

        private static bool CanOperate(Pawn doctor, Bill_Medical bill)
        {
            return ColonyDangers.WorkActive(doctor, bill.recipe.requiredGiverWorkType ?? WorkTypeDefOf.Doctor)
                && bill.recipe.PawnSatisfiesSkillRequirements(doctor)
                && bill.PawnAllowedToStartAnew(doctor)
                && !bill.IsSurgeryViolationOnExtraFactionMember(doctor);
        }

        // Null when the operation cannot fail.
        private int? SuccessPercent(Pawn doctor, Bill_Medical bill)
        {
            SurgeryOutcomeEffectDef effect = bill.recipe.surgeryOutcomeEffect;
            if (effect == null)
            {
                return null;
            }
            return Percent(effect.GetQuality(bill.recipe, doctor, patient, new List<Thing>(), bill.Part, bill));
        }

        // The recipe's own chance that a failed try kills, which spares the Deathless. Null when the operation cannot fail.
        public static int? DeathIfFailsPercent(Pawn patient, RecipeDef recipe)
        {
            if (recipe.surgeryOutcomeEffect == null)
            {
                return null;
            }
            return PawnReadService.IsDeathless(patient) ? 0 : Percent(recipe.deathOnFailedSurgeryChance);
        }

        internal static int Percent(float chance)
        {
            return Mathf.RoundToInt(Mathf.Clamp01(chance) * PercentPerUnit);
        }
    }

    internal sealed class SurgeryDoctor
    {
        public readonly Pawn Pawn;
        public readonly int? SuccessPercent;

        public SurgeryDoctor(Pawn pawn, int? successPercent)
        {
            Pawn = pawn;
            SuccessPercent = successPercent;
        }

        public object Row()
        {
            return Dto.Obj(
                Dto.Field("id", ReadUtil.ThingId(Pawn)),
                Dto.Field("name", GameText.Clean(Pawn.LabelShortCap)),
                Dto.Field("successPercent", SuccessPercent));
        }
    }
}
