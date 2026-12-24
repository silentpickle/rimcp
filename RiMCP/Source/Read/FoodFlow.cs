using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RiMCP.Read
{
    // What colonists, prisoners and colony mechs ate, cooked and harvested, from the running totals
    // the game keeps for each pawn. Someone who joins, or comes back, counts from then on.
    internal sealed class FoodFlow
    {
        // One pawn's totals, or a map's: nutrition eaten, meals cooked, plants harvested.
        internal struct Totals
        {
            public float Eaten;
            public float Cooked;
            public float Harvested;

            public Totals(float eaten, float cooked, float harvested)
            {
                Eaten = eaten;
                Cooked = cooked;
                Harvested = harvested;
            }

            public Totals Plus(Totals other)
            {
                return new Totals(Eaten + other.Eaten, Cooked + other.Cooked, Harvested + other.Harvested);
            }

            public Totals Less(Totals other)
            {
                return new Totals(Eaten - other.Eaten, Cooked - other.Cooked, Harvested - other.Harvested);
            }
        }

        private readonly List<KeyValuePair<int, Totals>> samples = new List<KeyValuePair<int, Totals>>();
        private Dictionary<int, Totals> last = new Dictionary<int, Totals>();
        private Totals sum;

        public void Add(int tick, Dictionary<int, Totals> pawns)
        {
            foreach (KeyValuePair<int, Totals> pawn in pawns)
            {
                Totals before;
                if (last.TryGetValue(pawn.Key, out before))
                {
                    sum = sum.Plus(pawn.Value.Less(before));
                }
            }
            last = pawns;
            samples.Add(new KeyValuePair<int, Totals>(tick, sum));
            if (samples.Count > FoodHistory.MaxSamples)
            {
                samples.RemoveAt(0);
            }
        }

        // Per day over the same stretch as the stock trend; nothing until six hours have been sampled.
        public object PerDay()
        {
            if (samples.Count == 0)
            {
                return null;
            }
            KeyValuePair<int, Totals> to = samples[samples.Count - 1];
            KeyValuePair<int, Totals> from = samples.First(sample => sample.Key >= to.Key - FoodHistory.Window);
            int ticks = to.Key - from.Key;
            if (ticks < FoodHistory.MinSpan)
            {
                return null;
            }
            Totals change = to.Value.Less(from.Value);
            float days = ticks / (float)GenDate.TicksPerDay;
            return Dto.Obj(
                Dto.Field("overHours", ticks / GenDate.TicksPerHour),
                Dto.Field("nutritionEatenPerDay", Math.Round(change.Eaten / days, 1)),
                Dto.Field("mealsCookedPerDay", Math.Round(change.Cooked / days, 1)),
                Dto.Field("plantsHarvestedPerDay", Math.Round(change.Harvested / days, 1)));
        }

        public static Dictionary<int, Totals> Read(Map map)
        {
            return map.mapPawns.FreeColonistsSpawned.Concat(map.mapPawns.PrisonersOfColonySpawned).Concat(map.mapPawns.SpawnedColonyMechs)
                .Where(pawn => pawn.records != null)
                .Distinct()
                .ToDictionary(pawn => pawn.thingIDNumber, pawn => new Totals(
                    pawn.records.GetValue(RecordDefOf.NutritionEaten),
                    pawn.records.GetValue(RecordDefOf.MealsCooked),
                    pawn.records.GetValue(RecordDefOf.PlantsHarvested)));
        }
    }

    // The food crops people have sown on a map, and the nutrition they give when full grown.
    internal static class StandingCrops
    {
        // A plant grows from a quarter to four fifths of the day (Plant.Resting).
        private const float GrowingShareOfDay = 0.55f;
        // Rows at most, so that a colony with many small fields doesn't push the food out of the status.
        private const int MaxCrops = 4;

        public static object Of(Map map)
        {
            object[] crops = map.listerThings.ThingsInGroup(ThingRequestGroup.Plant)
                .OfType<Plant>()
                .Where(plant => plant.sown && plant.Spawned && !plant.Position.Fogged(map) && GivesFood(plant.def.plant.harvestedThingDef))
                .GroupBy(plant => plant.def)
                .Select(Row)
                .OrderByDescending(row => (double)row["nutritionWhenGrown"])
                .Take(MaxCrops)
                .ToArray();
            return crops.Length == 0 ? null : crops;
        }

        private static bool GivesFood(ThingDef harvested)
        {
            return harvested != null && harvested.IsNutritionGivingIngestible && harvested.ingestible.HumanEdible;
        }

        private static Dictionary<string, object> Row(IGrouping<ThingDef, Plant> crop)
        {
            PlantProperties plant = crop.Key.plant;
            float yield = plant.harvestYield * (plant.harvestYieldAffectedByDifficulty ? Find.Storyteller.difficulty.cropYieldFactor : 1f);
            float nutrition = yield * plant.harvestedThingDef.GetStatValueAbstract(StatDefOf.Nutrition);
            int ripe = crop.Count(standing => standing.HarvestableNow);
            float[] days = crop.Select(standing => DaysToGrow(standing.Growth, plant.growDays, standing.GrowthRateFactor_Fertility)).ToArray();
            return Dto.Obj(
                Dto.Field("crop", crop.Key.defName),
                Dto.Field("plants", days.Length),
                Dto.Field("ripe", ripe),
                Dto.Field("nutritionWhenGrown", Math.Round(nutrition * days.Length, 1)),
                Dto.Field("firstGrownInDays", Days(days.Min())),
                Dto.Field("allGrownInDays", Days(days.Max())));
        }

        // Days to full growth with enough light and warmth, on this soil. Soil it can't grow in
        // gives infinity.
        internal static float DaysToGrow(float growth, float growDays, float fertilityFactor)
        {
            float left = Math.Max(0f, 1f - growth);
            return left <= 0f ? 0f : left * growDays / (fertilityFactor * GrowingShareOfDay);
        }

        private static double? Days(float days)
        {
            return float.IsInfinity(days) || float.IsNaN(days) ? (double?)null : Math.Round(days, 1);
        }
    }
}
