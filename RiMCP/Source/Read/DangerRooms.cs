using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RiMCP.Read
{
    // The temperatures a pawn sleeps well in, as Toils_LayDown.ApplyBedThoughts judges them: its body
    // and genes count and its clothes don't.
    internal static class SleepComfort
    {
        public static FloatRange Of(Pawn pawn)
        {
            float min = pawn.def.GetStatValueAbstract(StatDefOf.ComfyTemperatureMin);
            float max = pawn.def.GetStatValueAbstract(StatDefOf.ComfyTemperatureMax);
            foreach (Gene gene in ActiveGenes(pawn))
            {
                min += gene.def.statOffsets.GetStatOffsetFromList(StatDefOf.ComfyTemperatureMin);
                max += gene.def.statOffsets.GetStatOffsetFromList(StatDefOf.ComfyTemperatureMax);
            }
            return new FloatRange(min, max);
        }

        private static IEnumerable<Gene> ActiveGenes(Pawn pawn)
        {
            return ModsConfig.BiotechActive && pawn.genes != null ? pawn.genes.GenesListForReading.Where(gene => gene.Active) : Enumerable.Empty<Gene>();
        }

        // How far outside the range a bed is, and 0 inside it.
        public static float Outside(float temperature, FloatRange comfortable)
        {
            return Math.Max(0f, Math.Max(comfortable.min - temperature, temperature - comfortable.max));
        }
    }

    // Beds too hot or too cold for whoever owns them, and the running coolers that blow their heat
    // into a closed room, which is a common reason for the hot ones.
    // Why: docs/DESIGN.md#what-a-player-sees-at-a-glance
    internal sealed class SleepTemperatureProbe : DangerProbe
    {
        private sealed class BadBed
        {
            public Pawn Sleeper;
            public float Temperature;
            public FloatRange Comfortable;
        }

        private sealed class IndoorCooler
        {
            public Thing Cooler;
            public float ExhaustTemperature;
        }

        private readonly List<BadBed> Found = new List<BadBed>();
        private readonly List<IndoorCooler> Coolers = new List<IndoorCooler>();

        public override void Read(Map map, IList<Pawn> core, FoodSummary food)
        {
            Found.AddRange(core.Select(pawn => Judge(map, pawn)).Where(bed => bed != null));
            if (Found.Any(TooHot))
            {
                Coolers.AddRange(map.listerBuildings.AllBuildingsColonistOfClass<Building_Cooler>().Where(HeatsRoom).Select(cooler =>
                    new IndoorCooler { Cooler = cooler, ExhaustTemperature = Exhaust(cooler).GetTemperature(map) }));
            }
        }

        private static BadBed Judge(Map map, Pawn pawn)
        {
            Building_Bed bed = pawn.ownership?.OwnedBed;
            if (bed == null || !bed.Spawned || bed.Map != map || pawn.needs?.mood == null)
            {
                return null;
            }
            float temperature = bed.Position.GetTemperature(map);
            FloatRange comfortable = SleepComfort.Of(pawn);
            return SleepComfort.Outside(temperature, comfortable) > 0f
                ? new BadBed { Sleeper = pawn, Temperature = temperature, Comfortable = comfortable }
                : null;
        }

        private static bool TooHot(BadBed bed)
        {
            return bed.Temperature > bed.Comfortable.max;
        }

        private static IntVec3 Exhaust(Building cooler)
        {
            return TemperatureControlRead.ExhaustCell(cooler.Position, cooler.Rotation);
        }

        private static bool HeatsRoom(Building_Cooler cooler)
        {
            Room room = Exhaust(cooler).GetRoom(cooler.Map);
            return cooler.compTempControl.operatingAtHighPower && room != null && !room.UsesOutdoorTemperature;
        }

        public override void AddRows(List<Dictionary<string, object>> rows)
        {
            if (Found.Count == 0)
            {
                return;
            }
            Dictionary<string, object> row = DangerSnapshot.Row("temperature", "uncomfortableBeds", DangerLevel.Minor,
                "Beds are hotter or colder than their owners sleep well in, so they lose mood every night. indoorCoolers are running coolers that blow their heat into a closed room.",
                Found.Count, "get_environment",
                Found.OrderByDescending(bed => SleepComfort.Outside(bed.Temperature, bed.Comfortable)).Take(MaxExamples).Select(Example));
            if (Coolers.Count > 0)
            {
                row["indoorCoolers"] = Coolers.OrderByDescending(cooler => cooler.ExhaustTemperature).Take(MaxExamples).Select(CoolerExample).ToArray();
            }
            rows.Add(row);
        }

        private static object Example(BadBed bed)
        {
            return DangerSnapshot.PawnExample(bed.Sleeper,
                Dto.Field("bedTemperatureC", Whole(bed.Temperature)),
                Dto.Field("comfortableC", Dto.Obj(Dto.Field("min", Whole(bed.Comfortable.min)), Dto.Field("max", Whole(bed.Comfortable.max)))));
        }

        private static object CoolerExample(IndoorCooler found)
        {
            return Dto.Obj(
                Dto.Field("id", ReadUtil.ThingId(found.Cooler)),
                Dto.Field("position", found.Cooler.Spawned ? ReadUtil.Cell(found.Cooler.Position) : null),
                Dto.Field("exhaustTemperatureC", Whole(found.ExhaustTemperature)));
        }

        private static int Whole(float temperature)
        {
            return (int)Math.Round(temperature);
        }
    }
}
