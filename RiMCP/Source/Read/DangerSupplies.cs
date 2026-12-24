using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace RiMCP.Read
{
    // How long the medicine on the map lasts, stored or loose. The game has no medicine use rate: tending uses one medicine
    // per tend while someone needs it. MedicinePerColonistPerDay is RimMCP's planning estimate of
    // one medicine per colonist every five days, averaged over raids, illness and accidents; it
    // only sets when the row warns, and is named so it can be tuned in one place.
    internal static class MedicineSupply
    {
        public const float MedicinePerColonistPerDay = 0.2f;
        // Fewer days of medicine than this is a Minor danger.
        public const float LowDays = 10f;

        public static float? Days(int medicine, int colonists)
        {
            if (colonists <= 0)
            {
                return null;
            }
            return medicine / (colonists * MedicinePerColonistPerDay);
        }

        // Major with none left while someone needs tending now; Minor when it runs short.
        public static DangerLevel Level(int medicine, int colonists, bool tendingNeeded)
        {
            float? days = Days(medicine, colonists);
            if (days == null)
            {
                return DangerLevel.None;
            }
            if (medicine == 0 && tendingNeeded)
            {
                return DangerLevel.Major;
            }
            return days < LowDays ? DangerLevel.Minor : DangerLevel.None;
        }
    }

    internal sealed class MedicineProbe : DangerProbe
    {
        public int Medicine;
        public int Colonists;
        public int NeedTending;

        public override void Read(Map map, IList<Pawn> core, FoodSummary food)
        {
            if (food == null)
            {
                return;
            }
            Medicine = food.Medicine;
            Colonists = food.Colonists;
            NeedTending = WorkGaps.NeedTending(map, food);
        }

        public override void AddRows(List<Dictionary<string, object>> rows)
        {
            DangerLevel level = MedicineSupply.Level(Medicine, Colonists, NeedTending > 0);
            if (level == DangerLevel.None)
            {
                return;
            }
            float days = MedicineSupply.Days(Medicine, Colonists) ?? 0f;
            string label = "All medicine on the map, stored or loose, lasts " + Math.Round(days, 1) + " days at " + MedicineSupply.MedicinePerColonistPerDay
                + " per colonist a day" + (NeedTending > 0 ? ", and " + NeedTending + " need tending now" : "")
                + ": make or buy medicine, or grow healroot.";
            rows.Add(DangerSnapshot.Row("resources", "medicineDays", level, label, Medicine, "list_resources", null));
        }
    }

    // Food in a prison cell is not for colonists: FoodUtility refuses food that is not socially
    // proper for the eater, and SocialProperness makes a prison cell improper for anyone free.
    internal static class PrisonCellFood
    {
        public static bool OnlyForPrisoners(Thing thing)
        {
            return !thing.IsSociallyProper(null, false);
        }

        public static DangerLevel Level(float colonistFood, float prisonFood)
        {
            return colonistFood <= 0f && prisonFood > 0f ? DangerLevel.Major : DangerLevel.None;
        }
    }

    internal sealed class PrisonFoodProbe : DangerProbe
    {
        public float ColonistFood;
        public float PrisonFood;

        public override void Read(Map map, IList<Pawn> core, FoodSummary food)
        {
            if (food == null)
            {
                return;
            }
            ColonistFood = food.Stored.Total;
            PrisonFood = food.InPrison.Total;
        }

        public override void AddRows(List<Dictionary<string, object>> rows)
        {
            if (PrisonCellFood.Level(ColonistFood, PrisonFood) == DangerLevel.None)
            {
                return;
            }
            rows.Add(DangerSnapshot.Row("resources", "foodOnlyInPrison", DangerLevel.Major,
                "The only stored food is in a prison cell, which colonists will not eat from: store food outside the prison.",
                (int)Math.Round(PrisonFood), "list_resources", null));
        }
    }
}
