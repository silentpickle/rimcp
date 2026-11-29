using System;
using System.Collections.Generic;
using RimWorld;
using RiMCP.Read;
using Verse;
using Verse.AI;

namespace RiMCP.Command
{
    // preview_rescue's race between a downed pawn bleeding out and the rescuer walking to them and
    // carrying them to bed. Walking only: tending once in bed takes longer still.
    internal static class RescueRace
    {
        private const int HourDecimals = 2;

        // Ticks for the rescuer to walk to the patient and then carry them to the bed, by the
        // game's path costs, or null when either leg has no path.
        public static int? WalkTicks(Pawn rescuer, Pawn patient, Building_Bed bed)
        {
            if (bed == null || !rescuer.Spawned || !patient.Spawned || rescuer.Map != patient.Map)
            {
                return null;
            }
            TraverseParms traverse = TraverseParms.For(rescuer);
            int? toPatient = PathTicks(rescuer.Map, rescuer.Position, patient, traverse, PathEndMode.ClosestTouch);
            int? toBed = PathTicks(rescuer.Map, patient.Position, bed, traverse, PathEndMode.OnCell);
            return toPatient.HasValue && toBed.HasValue ? toPatient + toBed : null;
        }

        // bleedTicks null means the patient is not bleeding to death; walkTicks null means no
        // rescue path was found. beatsBleedOut is null when there is no race to decide.
        public static Dictionary<string, object> Describe(int? bleedTicks, int? walkTicks)
        {
            bool? beats = bleedTicks.HasValue && walkTicks.HasValue ? walkTicks.Value < bleedTicks.Value : (bool?)null;
            return Dto.Obj(
                Dto.Field("bleeding", bleedTicks.HasValue),
                Dto.Field("ticksToBleedOut", bleedTicks),
                Dto.Field("hoursToBleedOut", Hours(bleedTicks)),
                Dto.Field("rescueWalkTicks", walkTicks),
                Dto.Field("rescueWalkHours", Hours(walkTicks)),
                Dto.Field("rescueBeatsBleedOut", beats),
                Dto.Field("marginTicks", beats.HasValue ? bleedTicks - walkTicks : null));
        }

        private static double? Hours(int? ticks)
        {
            return ticks.HasValue ? Math.Round((double)ticks.Value / GenDate.TicksPerHour, HourDecimals) : (double?)null;
        }

        private static int? PathTicks(Map map, IntVec3 start, LocalTargetInfo target, TraverseParms traverse, PathEndMode mode)
        {
            using (PawnPath path = map.pathFinder.FindPathNow(start, target, traverse, null, mode))
            {
                return path.Found ? (int)Math.Ceiling(path.TotalCost) : (int?)null;
            }
        }
    }
}
