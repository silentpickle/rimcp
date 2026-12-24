using System;
using System.Collections.Generic;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Read;
using Verse;

namespace RiMCP.Command
{
    // The spawn_test_incident kinds that take any def or act on one pawn, so a test can set up a
    // situation that has no kind of its own.
    internal static class TestFixtures
    {
        // Two cuts of this size bleed without downing a healthy adult.
        private const float WoundDamage = 6f;
        private const int WoundCuts = 2;
        // Goes through any armour, so the wound always lands.
        private const float WoundPenetration = 10f;

        // Any IncidentDef, on the map or on a caravan: a mech cluster, or a caravan met on the road.
        public static Dictionary<string, object> FireAny(Map map, TestIncidentService.IncidentBody body)
        {
            IncidentDef def = Named<IncidentDef>(body.IncidentDef);
            IIncidentTarget target = body.CaravanId == null ? (IIncidentTarget)map : CaravanService.RequireCaravan(body.CaravanId);
            IncidentParms parms = TestIncidentService.Parms(def, target);
            parms.points = body.Points ?? parms.points;
            return TestIncidentService.Execute(def, parms);
        }

        public static Dictionary<string, object> BreakPawn(Map map, TestIncidentService.IncidentBody body)
        {
            Pawn pawn = RequirePawn(map, body.PawnId);
            MentalStateDef state = body.StateDef == null ? MentalStateDefOf.Wander_Sad : Named<MentalStateDef>(body.StateDef);
            bool started = pawn.mindState.mentalStateHandler.TryStartMentalState(state, null, true, true);
            return PawnResult(pawn, started, "The game did not start " + state.defName + " on this pawn.");
        }

        public static Dictionary<string, object> WoundPawn(Map map, TestIncidentService.IncidentBody body)
        {
            Pawn pawn = RequirePawn(map, body.PawnId);
            for (int cut = 0; cut < WoundCuts && !pawn.Dead; cut++)
            {
                pawn.TakeDamage(new DamageInfo(DamageDefOf.Cut, WoundDamage, WoundPenetration));
            }
            return PawnResult(pawn, pawn.health.hediffSet.BleedRateTotal > 0f, "The cuts left no bleeding wound.");
        }

        private static Dictionary<string, object> PawnResult(Pawn pawn, bool worked, string declined)
        {
            return Dto.Obj(Dto.Field("fired", worked), Dto.Field("incident", null), Dto.Field("pawnId", ReadUtil.ThingId(pawn)),
                Dto.Field("mentalState", pawn.MentalStateDef?.defName), Dto.Field("downed", pawn.Downed),
                Dto.Field("declined", worked ? null : declined));
        }

        private static Pawn RequirePawn(Map map, string id)
        {
            return PawnReadService.FindPawn(map, id) ?? throw new CommandException(HttpStatus.NotFound, "No pawn '" + id + "' on this map.");
        }

        private static T Named<T>(string defName) where T : Def
        {
            return DefDatabase<T>.GetNamedSilentFail(defName)
                ?? throw new CommandException(HttpStatus.NotFound, "No " + typeof(T).Name + " '" + defName + "'.");
        }
    }
}
