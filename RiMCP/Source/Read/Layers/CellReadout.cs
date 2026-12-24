using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace RiMCP.Read
{
    // The map layers for what the game says of the cell under the mouse: light, beauty, walking cost,
    // snow and gas.
    internal static class CellReadout
    {
        public const int ShareDigits = 2;
        public const int BeautyDigits = 1;

        private const char None = '-';
        // As much again as a colonist's step on clear ground takes, in ticks.
        private const int SlowCost = 13;
        private const string Impassable = "impassable";

        private static readonly GasType[] GasTypes = (GasType[])Enum.GetValues(typeof(GasType));

        public static readonly Dictionary<char, string> LightMeanings = new Dictionary<char, string>
        {
            { None, "dark" }, { 'l', "lit" }, { 'b', "brightly lit" }
        };

        public static readonly Dictionary<char, string> BeautyMeanings = new Dictionary<char, string>
        {
            { None, "plain" }, { 'u', "ugly (below 0)" }, { 'b', "beautiful (above 0)" }
        };

        public static readonly Dictionary<char, string> PathMeanings = new Dictionary<char, string>
        {
            { None, "nothing slows walking" }, { 's', "slower" }, { 'v', "half speed or worse" }, { '#', Impassable }
        };

        public static readonly Dictionary<char, string> SnowMeanings = new Dictionary<char, string>
        {
            { None, "no snow" }, { 'd', "dusting" }, { 't', "thin snow" }, { 'm', "medium snow" }, { 'k', "thick snow" }
        };

        public static char LightSymbol(IntVec3 cell, Map map)
        {
            PsychGlow glow = map.glowGrid.PsychGlowAt(cell);
            return glow == PsychGlow.Overlit ? 'b' : glow == PsychGlow.Lit ? 'l' : None;
        }

        public static char BeautySymbol(IntVec3 cell, Map map)
        {
            return BeautySymbol(BeautyUtility.CellBeauty(cell, map));
        }

        internal static char BeautySymbol(float beauty)
        {
            return beauty < 0f ? 'u' : beauty > 0f ? 'b' : None;
        }

        public static char PathSymbol(IntVec3 cell, Map map)
        {
            return PathSymbol(StepCost(cell, map));
        }

        internal static char PathSymbol(int cost)
        {
            if (cost >= PathGrid.ImpassableCost)
            {
                return '#';
            }
            return cost >= SlowCost ? 'v' : cost > 0 ? 's' : None;
        }

        public static object PathCost(IntVec3 cell, Map map)
        {
            int cost = StepCost(cell, map);
            return cost >= PathGrid.ImpassableCost ? (object)Impassable : cost;
        }

        // The ticks the cell adds to a step: terrain, snow and things in the way together. Not the grid's stored
        // cost, which adds what a path pays to keep clear of a fire here or in the next cell.
        private static int StepCost(IntVec3 cell, Map map)
        {
            return map.pathing.Normal.pathGrid.CalculatedCostAt(cell, perceivedStatic: false, IntVec3.Invalid);
        }

        public static char SnowSymbol(IntVec3 cell, Map map)
        {
            return SnowSymbol(WeatherBuildupUtility.GetBuildupCategory(map.snowGrid.GetDepth(cell)));
        }

        internal static char SnowSymbol(WeatherBuildupCategory category)
        {
            switch (category)
            {
                case WeatherBuildupCategory.Dusting: return 'd';
                case WeatherBuildupCategory.Thin: return 't';
                case WeatherBuildupCategory.Medium: return 'm';
                case WeatherBuildupCategory.Thick: return 'k';
                default: return None;
            }
        }

        // Each gas in the cell with its density from 0 to 1.
        public static object Gases(IntVec3 cell, Map map)
        {
            return GasTypes.Select(gas => new { gas, density = Math.Round(map.gasGrid.DensityAt(cell, gas) / (double)byte.MaxValue, ShareDigits) })
                .Where(found => found.density > 0).ToDictionary(found => found.gas.ToString(), found => (object)found.density);
        }
    }
}
