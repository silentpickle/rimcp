using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using RiMCP.Util;
using UnityEngine;
using Verse;

namespace RiMCP.Read
{
    // The readouts at the edge of the map screen, in the game's own words: date, season, weather,
    // temperature, conditions, a raid countdown and the alerts.
    internal static class ScreenReadouts
    {
        public static Dictionary<string, object> Describe(Map map)
        {
            Vector2 place = Find.WorldGrid.LongLatOf(map.Tile);
            long now = Find.TickManager.TicksAbs;
            return Dto.Obj(
                Dto.Field("date", GenDate.DateReadoutStringAt(now, place)),
                Dto.Field("hour", GenDate.HourOfDay(now, place.x)),
                Dto.Field("season", GameText.Clean(GenDate.Season(now, place).LabelCap())),
                Dto.Field("weather", map.IsPocketMap ? null : GameText.Clean(map.weatherManager.CurWeatherPerceived.LabelCap.Resolve())),
                Dto.Field("outdoorTemperature", map.mapTemperature.OutdoorTemp.ToStringTemperature()),
                Dto.Field("conditions", Conditions(map)),
                Dto.Field("raidArrivesIn", RaidCountdown(map)),
                Dto.Field("alerts", EventReadService.AlertLabels()));
        }

        // Those the readout shows: a condition can hide another, and some show nothing.
        internal static string[] Conditions(Map map)
        {
            List<GameCondition> conditions = new List<GameCondition>();
            map.gameConditionManager.GetAllGameConditionsAffectingMap(map, conditions);
            return conditions.Where(condition => condition.def.displayOnUI && !condition.HiddenByOtherCondition(map))
                .Select(condition => GameText.Clean(condition.LabelCap)).ToArray();
        }

        private static string RaidCountdown(Map map)
        {
            TimedDetectionRaids raids = map.Parent?.GetComponent<TimedDetectionRaids>();
            return raids == null || !raids.NextRaidCountdownActiveAndVisible ? null : raids.DetectionCountdownTimeLeftString;
        }
    }
}
