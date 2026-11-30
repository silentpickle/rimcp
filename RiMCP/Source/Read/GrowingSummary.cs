using System;
using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using UnityEngine;
using Verse;

namespace RiMCP.Read
{
    // A growing zone's crop, kept as three separate questions: where it could be sown now
    // (sowableCells), where it is already planted (sown, harvestable, averageGrowth), and whether
    // those plants are growing (notGrowing, with the reasons the plant's inspect pane gives).
    // Blockers say what stops the zone: no cell to plant, the wrong season, or nobody to sow.
    internal static class GrowingSummary
    {
        // The game's own answers, which it keeps protected. GrowthPerTick is what a plant grows
        // now: nothing while it rests at night, even under a sun lamp, or while it is dark, too cold
        // or hot, blighted, or in a vacuum. Each falls back to the vanilla rule if a game update
        // renames it.
        private static readonly Func<Plant, bool> Resting = Getter<bool>("Resting")
            ?? (plant => GenLocalDate.DayPercent(plant) < 0.25f || GenLocalDate.DayPercent(plant) > 0.8f);
        private static readonly Func<Plant, bool> HasEnoughLight = Getter<bool>("HasEnoughLightToGrow")
            ?? (plant => plant.GrowthRateFactor_Light > 0.001f);
        private static readonly Func<Plant, float> GrowthPerTick = Getter<float>("GrowthPerTick")
            ?? (plant => plant.LifeStage != PlantLifeStage.Growing || Resting(plant) ? 0f : plant.GrowthRate);

        // averageGrowth is a share of full growth, to two decimal places.
        private const int AverageGrowthDigits = 2;

        // What the zone's cells hold, counted in one pass over them.
        private sealed class CropCount
        {
            public int Sowable;
            public int Sown;
            public int Harvestable;
            public int NotGrowing;
            public int Resting;
            public int TooDark;
            public int Temperature;
            public int Other;
            public float Growth;
            // The game's reason for the first cell that cannot be sown, for the noPlantableCells blocker.
            public string Unsowable;
        }

        public static Dictionary<string, object> Of(Zone_Growing zone)
        {
            Map map = zone.Map;
            ThingDef crop = zone.GetPlantDefToGrow();
            CropCount count = Count(zone, map, crop);
            List<object> blockers = BlockersOf(zone, map, crop, count);

            return Dto.Obj(
                Dto.Field("plant", ReadUtil.Def(crop)),
                Dto.Field("allowSow", zone.allowSow),
                Dto.Field("allowCut", zone.allowCut),
                Dto.Field("sowableCells", count.Sowable),
                Dto.Field("sown", count.Sown),
                Dto.Field("harvestable", count.Harvestable),
                Dto.Field("averageGrowth", count.Sown == 0 ? null : (object)Math.Round(count.Growth / count.Sown, AverageGrowthDigits)),
                Dto.Field("notGrowing", CountOrNull(count.NotGrowing)),
                Dto.Field("notGrowingReasons", NotGrowingReasons(count)),
                Dto.Field("blockers", Blockers.ToArray(blockers)));
        }

        // A cell holding the crop counts as sown; any other cell counts as sowable or not.
        private static CropCount Count(Zone_Growing zone, Map map, ThingDef crop)
        {
            CropCount count = new CropCount();
            foreach (IntVec3 cell in zone.Cells)
            {
                Plant plant = cell.GetPlant(map);
                if (plant != null && plant.def == crop)
                {
                    CountPlant(count, plant, cell, map, crop);
                    continue;
                }
                CountUnsown(count, CanSowAt(crop, cell, map));
            }
            return count;
        }

        private static void CountPlant(CropCount count, Plant plant, IntVec3 cell, Map map, ThingDef crop)
        {
            count.Sown++;
            count.Growth += plant.Growth;
            count.Harvestable += plant.HarvestableNow ? 1 : 0;
            if (plant.LifeStage == PlantLifeStage.Growing && GrowthPerTick(plant) <= 0f)
            {
                CountNotGrowing(count, plant, cell, map, crop);
            }
        }

        // A growing plant that grows nothing now, with every reason that applies; other when none does.
        private static void CountNotGrowing(CropCount count, Plant plant, IntVec3 cell, Map map, ThingDef crop)
        {
            count.NotGrowing++;
            bool isResting = Resting(plant);
            bool isDark = !HasEnoughLight(plant);
            bool badTemperature = Mathf.Approximately(plant.GrowthRateFactor_Temperature, 0f) || !PlantUtility.GrowthSeasonNow(cell, map, crop);
            count.Resting += isResting ? 1 : 0;
            count.TooDark += isDark ? 1 : 0;
            count.Temperature += badTemperature ? 1 : 0;
            count.Other += isResting || isDark || badTemperature ? 0 : 1;
        }

        private static void CountUnsown(CropCount count, AcceptanceReport report)
        {
            if (report.Accepted)
            {
                count.Sowable++;
                return;
            }
            if (count.Unsowable == null)
            {
                count.Unsowable = string.IsNullOrWhiteSpace(report.Reason) ? "The crop cannot be sown here." : report.Reason.StripTags();
            }
        }

        private static Dictionary<string, object> NotGrowingReasons(CropCount count)
        {
            return count.NotGrowing == 0 ? null : Dto.Obj(
                Dto.Field("resting", CountOrNull(count.Resting)),
                Dto.Field("tooDark", CountOrNull(count.TooDark)),
                Dto.Field("temperature", CountOrNull(count.Temperature)),
                Dto.Field("other", CountOrNull(count.Other)));
        }

        // Counts of nothing are left out of the reply.
        private static int? CountOrNull(int count)
        {
            return count > 0 ? count : (int?)null;
        }

        // Each blocker in the order the reply lists them; a check gives null when its blocker does not apply.
        private static List<object> BlockersOf(Zone_Growing zone, Map map, ThingDef crop, CropCount count)
        {
            Dictionary<string, object>[] found =
            {
                NoPlantableCells(zone, crop, count),
                OutOfSeason(zone, map, crop),
                NoGrower(zone, map, crop),
            };
            List<object> blockers = new List<object>();
            foreach (Dictionary<string, object> blocker in found)
            {
                if (blocker != null)
                {
                    blockers.Add(blocker);
                }
            }
            return blockers;
        }

        private static Dictionary<string, object> NoPlantableCells(Zone_Growing zone, ThingDef crop, CropCount count)
        {
            bool applies = zone.Cells.Count > 0 && count.Sown == 0 && count.Sowable == 0;
            return applies ? Blockers.Of("noPlantableCells", "No cell in the zone can be sown with " + crop.label + ": " + count.Unsowable) : null;
        }

        // The season is read at the zone's first cell, as the game does.
        private static Dictionary<string, object> OutOfSeason(Zone_Growing zone, Map map, ThingDef crop)
        {
            bool applies = zone.Cells.Count > 0 && !PlantUtility.GrowthSeasonNow(zone.Cells[0], map, crop);
            return applies ? Blockers.Of("outOfSeason", "It is too cold or too hot for " + crop.label + " to grow here now.") : null;
        }

        // The crop's skill is read even with sowing off, as it always was.
        private static Dictionary<string, object> NoGrower(Zone_Growing zone, Map map, ThingDef crop)
        {
            int minSkill = crop.plant.sowMinSkill;
            bool applies = zone.allowSow && !Blockers.AnyWorker(map, WorkTypeDefOf.Growing, SkillDefOf.Plants, minSkill);
            if (!applies)
            {
                return null;
            }
            string skill = minSkill > 0 ? " with Plants skill " + minSkill + " or more" : "";
            return Blockers.Of("noGrower", "No colonist has Growing on" + skill + ", so nothing will be sown.", Dto.Field("minSkill", minSkill));
        }

        private static Func<Plant, T> Getter<T>(string name)
        {
            PropertyInfo property = typeof(Plant).GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            MethodInfo getter = property == null || property.PropertyType != typeof(T) ? null : property.GetGetMethod(true);
            return getter == null ? null : (Func<Plant, T>)Delegate.CreateDelegate(typeof(Func<Plant, T>), getter);
        }

        // The least fertility a growing zone takes, as Designator_ZoneAdd_Growing checks: half with
        // Biotech, otherwise what potatoes need, and lower when the colony can build fungal gravel.
        public static float ZoneMinFertility()
        {
            float min = ModsConfig.BiotechActive ? 0.5f : ThingDefOf.Plant_Potato.plant.fertilityMin;
            if (ModsConfig.IdeologyActive && BuildCopyCommandUtility.FindAllowedDesignator(TerrainDefOf.FungalGravel) != null)
            {
                min = Math.Min(min, ThingDefOf.Plant_Nutrifungus.plant.fertilityMin);
            }
            return min;
        }

        // Whether the crop could be sown in a cell without it: fertility, pollution, terrain, and
        // what is in the way (PlantUtility.CanEverPlantAt), and roofs over crops that cannot grow
        // under one. Wild plants in the way do not count, because growers cut them. The map's yearly
        // temperatures do not count either: the season blocker uses the zone's own temperature, so a
        // heated greenhouse on a cold map can still grow.
        private static AcceptanceReport CanSowAt(ThingDef crop, IntVec3 cell, Map map)
        {
            Thing blocking;
            AcceptanceReport report = crop.CanEverPlantAt(cell, map, out blocking, canWipePlantsExceptTree: true, checkMapTemperature: false);
            if (report.Accepted && crop.plant.interferesWithRoof && cell.Roofed(map))
            {
                return "Roofed: " + crop.label + " cannot grow under a roof.";
            }
            return report;
        }
    }
}
