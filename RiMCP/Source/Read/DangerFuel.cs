using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace RiMCP.Read
{
    // Whether the map holds the fuel the colony's buildings need. The game shows an empty stove by an
    // icon over it, and says nothing about the stock behind it.
    internal static class FuelSupply
    {
        // Fewer days than this until the first steady burner goes out make a row.
        public const float LowDays = 3f;

        // Nothing while the stock could fill everything. Major with something empty and none left to put in it.
        public static DangerLevel Level(int stock, int toFill, int empty, float? days)
        {
            if (stock >= toFill)
            {
                return DangerLevel.None;
            }
            if (empty > 0 && stock == 0)
            {
                return DangerLevel.Major;
            }
            return empty > 0 || days < LowDays ? DangerLevel.Minor : DangerLevel.None;
        }

        // Days until the first steady burner goes out, the stock shared out as they need it: fuel already in one
        // is no use to another, so a full lamp doesn't hide a generator that is nearly out. Null with none.
        public static float? DaysToFirstOut(float stock, IList<float> fuel, IList<float> burnedPerDay)
        {
            List<int> soonest = Enumerable.Range(0, fuel.Count).Where(i => burnedPerDay[i] > 0f).OrderBy(i => fuel[i] / burnedPerDay[i]).ToList();
            float? days = null;
            float held = stock;
            float rate = 0f;
            foreach (int i in soonest)
            {
                if (days <= fuel[i] / burnedPerDay[i])
                {
                    return days;
                }
                held += fuel[i];
                rate += burnedPerDay[i];
                days = held / rate;
            }
            return days;
        }
    }

    // One row for each kind of fuel that is running short, with what goes out first named first.
    internal sealed class FuelProbe : DangerProbe
    {
        internal sealed class Burner
        {
            public Building Building;
            public float Fuel;
            public int ToFill;
            // Zero for a building that burns fuel only while someone works at it.
            public float BurnedPerDay;
            public bool Empty;

            // Null while it burns nothing unless someone works at it.
            public float? DaysLeft
            {
                get { return Empty ? 0f : BurnedPerDay > 0f ? Fuel / BurnedPerDay : (float?)null; }
            }
        }

        internal sealed class Group
        {
            public string Fuel;
            public int Stock;
            // How much fuel one item of the stock is worth.
            public float PerItem = 1f;
            public readonly List<Burner> Burners = new List<Burner>();
        }

        public readonly List<Group> Groups = new List<Group>();

        public override void Read(Map map, IList<Pawn> core, FoodSummary food)
        {
            if (map?.listerBuildings == null)
            {
                return;
            }
            var byFuel = new Dictionary<string, Group>();
            foreach (Building building in map.listerBuildings.allBuildingsColonist)
            {
                CompRefuelable fuel = building.TryGetComp<CompRefuelable>();
                if (fuel != null && NeedsFuel(building, fuel))
                {
                    GroupFor(map, byFuel, fuel).Burners.Add(BurnerOf(building, fuel));
                }
            }
            Groups.AddRange(byFuel.Values);
        }

        public override void AddRows(List<Dictionary<string, object>> rows)
        {
            foreach (Group group in Groups)
            {
                AddRow(rows, group);
            }
        }

        // Left on by the player, kept filled by colonists, and of no use without fuel. A launcher or a turret's
        // barrel is filled for one use, not kept burning.
        private static bool NeedsFuel(Building building, CompRefuelable fuel)
        {
            CompFlickable flick = building.TryGetComp<CompFlickable>();
            bool switchedOn = flick == null || flick.SwitchIsOn;
            return switchedOn && fuel.allowAutoRefuel && (BurnsSteadily(fuel) || building is IBillGiver);
        }

        private static bool BurnsSteadily(CompRefuelable fuel)
        {
            return fuel.Props.fuelConsumptionRate > 0f && !fuel.Props.consumeFuelOnlyWhenUsed;
        }

        private static Group GroupFor(Map map, Dictionary<string, Group> byFuel, CompRefuelable fuel)
        {
            List<ThingDef> kinds = fuel.Props.fuelFilter.AllowedThingDefs.OrderBy(def => def.defName).ToList();
            string key = string.Join(",", kinds.Select(def => def.defName));
            if (!byFuel.TryGetValue(key, out Group group))
            {
                group = new Group
                {
                    Fuel = string.Join(" or ", kinds.Take(MaxExamples).Select(def => def.label)),
                    Stock = kinds.Sum(def => Usable(map, def)),
                    PerItem = fuel.Props.FuelMultiplierCurrentDifficulty
                };
                byFuel[key] = group;
            }
            return group;
        }

        private static int Usable(Map map, ThingDef def)
        {
            return map.listerThings.ThingsOfDef(def)
                .Where(thing => thing.Spawned && !thing.Position.Fogged(map) && !thing.IsForbidden(Faction.OfPlayer))
                .Sum(thing => thing.stackCount);
        }

        private static Burner BurnerOf(Building building, CompRefuelable fuel)
        {
            return new Burner
            {
                Building = building,
                Fuel = fuel.Fuel,
                ToFill = fuel.GetFuelCountToFullyRefuel(),
                BurnedPerDay = BurnsSteadily(fuel) ? fuel.Props.fuelConsumptionRate : 0f,
                Empty = !fuel.HasFuel
            };
        }

        private static void AddRow(List<Dictionary<string, object>> rows, Group group)
        {
            int empty = group.Burners.Count(burner => burner.Empty);
            int toFill = group.Burners.Sum(burner => burner.ToFill);
            float? days = FuelSupply.DaysToFirstOut(group.Stock * group.PerItem, group.Burners.Select(burner => burner.Fuel).ToList(), group.Burners.Select(burner => burner.BurnedPerDay).ToList());
            DangerLevel level = FuelSupply.Level(group.Stock, toFill, empty, days);
            if (level == DangerLevel.None)
            {
                return;
            }
            IEnumerable<object> soonest = group.Burners.OrderBy(burner => burner.DaysLeft ?? float.MaxValue).ThenBy(burner => burner.Fuel).Take(MaxExamples).Select(Example);
            rows.Add(DangerSnapshot.Row("resources", "fuelShort", level, Label(group, empty, toFill, days), group.Burners.Count, "list_buildings?detail=normal", soonest));
        }

        private static string Label(Group group, int empty, int toFill, float? days)
        {
            string steady = days == null ? "" : " The first that burns all day goes out in about " + Math.Round(days.Value, 1) + " days, the stock included.";
            return "The buildings that burn " + group.Fuel + " need " + toFill + " to be full and the map has " + group.Stock
                + " allowed. " + empty + " of them stand empty and do nothing." + steady + " Get more, or switch off what can wait.";
        }

        private static object Example(Burner burner)
        {
            return Dto.Obj(
                Dto.Field("id", ReadUtil.ThingId(burner.Building)),
                Dto.Field("def", burner.Building.def?.defName),
                Dto.Field("fuel", Math.Round(burner.Fuel, 1)),
                Dto.Field("daysLeft", burner.DaysLeft == null ? null : (object)Math.Round(burner.DaysLeft.Value, 1)),
                Dto.Field("position", burner.Building.Spawned ? ReadUtil.Cell(burner.Building.Position) : null));
        }
    }
}
