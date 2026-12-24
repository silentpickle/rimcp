using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RiMCP.Read
{
    // An animal's row in the Animals or Wildlife tab, but for what get_pawn already says of any pawn.
    internal static class AnimalTab
    {
        private const int Digits = 2;

        // Null for anything but an animal.
        public static Dictionary<string, object> Describe(Pawn pawn)
        {
            if (!pawn.IsAnimal)
            {
                return null;
            }
            Dictionary<string, object> dto = Dto.Obj(
                Dto.Field("lifeStage", ReadUtil.DefLabel(pawn.ageTracker.CurLifeStage)),
                Dto.Field("pregnancy", Pregnancy(pawn)),
                Dto.Field("sterile", pawn.Sterile() ? (object)true : null),
                Dto.Field("order", Order(pawn)));
            foreach (KeyValuePair<string, object> field in pawn.Faction == Faction.OfPlayer ? Owned(pawn) : Wild(pawn))
            {
                dto[field.Key] = field.Value;
            }
            return dto;
        }

        // How far along, from 0 to 1, once the game shows it.
        private static double? Pregnancy(Pawn pawn)
        {
            Hediff_Pregnant pregnant = pawn.health.hediffSet.GetFirstHediffOfDef(HediffDefOf.Pregnant, true) as Hediff_Pregnant;
            return pregnant == null ? (double?)null : Math.Round(pregnant.GestationProgress, Digits);
        }

        private static string Order(Pawn pawn)
        {
            DesignationDef[] orders = { DesignationDefOf.Slaughter, DesignationDefOf.ReleaseAnimalToWild, DesignationDefOf.Hunt, DesignationDefOf.Tame };
            return pawn.MapHeld == null ? null : orders.FirstOrDefault(order => pawn.MapHeld.designationManager.DesignationOn(pawn, order) != null)?.defName;
        }

        // An animal takes a master, and follows one, once it has learned obedience.
        private static Dictionary<string, object> Owned(Pawn pawn)
        {
            bool obeys = pawn.training != null && pawn.training.HasLearned(TrainableDefOf.Obedience);
            string[] bonds = TrainableUtility.GetAllColonistBondsFor(pawn).Select(ReadUtil.PawnName).ToArray();
            return Dto.Obj(
                Dto.Field("bondedTo", bonds.Length == 0 ? null : bonds),
                Dto.Field("takesMaster", obeys),
                Dto.Field("master", obeys ? ReadUtil.PawnName(pawn.playerSettings.Master) : null),
                Dto.Field("followDrafted", obeys ? (object)pawn.playerSettings.followDrafted : null),
                Dto.Field("followFieldwork", obeys ? (object)pawn.playerSettings.followFieldwork : null));
        }

        private static Dictionary<string, object> Wild(Pawn pawn)
        {
            return Dto.Obj(
                Dto.Field("predator", pawn.RaceProps.predator),
                Dto.Field("minHandlingSkill", (int)pawn.GetStatValue(StatDefOf.MinimumHandlingSkill)),
                Dto.Field("revengeChanceWhenHurt", Math.Round(PawnUtility.GetManhunterOnDamageChance(pawn), Digits)),
                Dto.Field("revengeChanceWhenTamingFails", Math.Round(PawnUtility.GetManhunterOnTameFailChance(pawn), Digits)));
        }
    }
}
