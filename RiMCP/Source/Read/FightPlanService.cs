using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Bridge;
using Verse;
using RiMCP.Util;

namespace RiMCP.Read
{
    // preview_fight: for each colonist, its weapon and, from where it stands and from candidate
    // cells, which targets it could hit, the hit chance, and what stops the rest; with each
    // target's own range, so who outranges whom is plain. Changes nothing.
    internal static class FightPlanService
    {
        private const string PawnsField = "pawns";

        public static BridgeResponse PreviewFight(BridgeRequest request, RouteMatch route)
        {
            ReadContext read = ReadContext.FromMap(request);
            Map map = read.Map;
            List<Pawn> fighters = Fighters(map, read.Request.List("pawnIds"));
            List<IntVec3> cells = Cells(map, read.Request.List("cells"));
            string[] targetIds = read.Request.List("targetIds");
            List<Thing> candidates = Targets(map, targetIds, fighters);
            List<Thing> targets = candidates.Take(targetIds.Length > 0 ? FightPlanRules.MaxTargets : FightPlanRules.DefaultTargets).ToList();
            Pawn[] shown = fighters.Skip(read.Request.Cursor).ToArray();
            return ReadEnvelope.Ok(read, Dto.Obj(
                Dto.Field(PawnsField, shown.Select(pawn => PawnRow(pawn, cells, targets)).ToArray()),
                Dto.Field("targets", targets.Select(target => TargetRow(target, fighters)).ToArray()),
                Dto.Field("targetsOmitted", candidates.Count > targets.Count ? candidates.Count - targets.Count : (int?)null)), pageField: PawnsField);
        }

        private static object PawnRow(Pawn pawn, List<IntVec3> cells, List<Thing> targets)
        {
            float range = FightShots.Range(pawn);
            return Dto.Obj(
                Dto.Field("id", ReadUtil.ThingId(pawn)),
                Dto.Field("name", pawn.LabelShortCap),
                Dto.Field("drafted", pawn.Drafted),
                Dto.Field("violent", !pawn.WorkTagIsDisabled(WorkTags.Violent)),
                Dto.Field("weapon", FightShots.Weapon(pawn)),
                Dto.Field("outrangedBy", targets.OfType<Pawn>().Where(enemy => FightPlanRules.Outranges(range, FightShots.Range(enemy)) == FightPlanRules.TheyOutrange)
                    .Select(enemy => ReadUtil.ThingId(enemy)).ToArray()),
                Dto.Field("melee", FightShots.Ranged(pawn) == null ? targets.Select(target => MeleeRow(pawn, target)).ToArray<object>() : null),
                Dto.Field("from", new[] { pawn.Position }.Concat(cells).Select(cell => PositionRow(pawn, cell, targets)).ToArray()));
        }

        // A blow's chance does not depend on where the pawn stands, so it is given once for each target.
        private static Dictionary<string, object> MeleeRow(Pawn pawn, Thing target)
        {
            return Dto.Obj(
                Dto.Field("id", ReadUtil.ThingId(target)),
                Dto.Field("hitPercent", FightPlanRules.HitPercent(FightLight.MeleeChance(pawn, target))));
        }

        private static object PositionRow(Pawn pawn, IntVec3 cell, List<Thing> targets)
        {
            bool here = cell == pawn.Position;
            if (cell.Fogged(pawn.Map))
            {
                return Dto.Obj(Dto.Field("x", cell.x), Dto.Field("z", cell.z), Dto.Field("fogged", true));
            }
            FightShots.Shot[] shots = targets.Select(target => FightShots.Assess(pawn, cell, target)).ToArray();
            return Dto.Obj(
                Dto.Field("x", cell.x),
                Dto.Field("z", cell.z),
                Dto.Field("here", here ? true : (bool?)null),
                Dto.Field("standable", here || cell.Standable(pawn.Map) ? (bool?)null : false),
                Dto.Field("canHit", shots.Count(shot => shot.Reason == null)),
                Dto.Field("shots", shots.Select(FightShots.Row).ToArray()));
        }

        private static object TargetRow(Thing target, List<Pawn> fighters)
        {
            Pawn enemy = target as Pawn;
            return Dto.Obj(
                Dto.Field("id", ReadUtil.ThingId(target)),
                Dto.Field("label", target.LabelShortCap),
                Dto.Field("x", target.Position.x),
                Dto.Field("z", target.Position.z),
                Dto.Field("weapon", enemy == null ? null : FightShots.Weapon(enemy)),
                Dto.Field("outranges", enemy == null ? null : fighters.Where(pawn => FightPlanRules.Outranges(FightShots.Range(enemy), FightShots.Range(pawn)) == FightPlanRules.YouOutrange)
                    .Select(pawn => ReadUtil.ThingId(pawn)).ToArray()));
        }

        // The colonists asked for, or the drafted ones, or every core colonist able to fight now
        // (not downed or in a mental state).
        private static List<Pawn> Fighters(Map map, string[] ids)
        {
            Refuse(FightPlanRules.TooMany("pawnIds", ids.Length, FightPlanRules.MaxPawns));
            if (ids.Length > 0)
            {
                return ids.Select(id => PlayerPawn(map, id)).Distinct().ToList();
            }
            List<Pawn> drafted = map.mapPawns.FreeColonistsSpawned.Where(pawn => pawn.Drafted && PawnReadService.Visible(map, pawn)).ToList();
            IEnumerable<Pawn> fighters = drafted.Count > 0 ? drafted
                : PawnReadService.PawnsForFilter(map, "core").Select(role => role.Pawn)
                    .Where(pawn => FightPlanRules.CanFightNow(pawn.Downed, pawn.InMentalState, pawn.RaceProps.Humanlike, pawn.WorkTagIsDisabled(WorkTags.Violent)));
            return fighters.OrderBy(pawn => pawn.LabelShortCap.ToString()).Take(FightPlanRules.MaxPawns).ToList();
        }

        private static Pawn PlayerPawn(Map map, string id)
        {
            Pawn pawn = map.mapPawns.AllPawnsSpawned.FirstOrDefault(candidate => candidate.HasId(id) && PawnReadService.Visible(map, candidate));
            if (pawn == null)
            {
                throw new BridgeException(HttpStatus.NotFound, "No pawn '" + id + "' on this map.");
            }
            if (pawn.Faction != Faction.OfPlayer)
            {
                throw new BridgeException(HttpStatus.Conflict, pawn.LabelShortCap + " is not the colony's; preview_fight plans for the colony's pawns.");
            }
            return pawn;
        }

        private static List<IntVec3> Cells(Map map, string[] texts)
        {
            Refuse(FightPlanRules.TooMany("cells", texts.Length, FightPlanRules.MaxCells));
            return texts.Select(text => Cell(map, text)).Distinct().ToList();
        }

        private static IntVec3 Cell(Map map, string text)
        {
            int[] xz = FightPlanRules.ParseCell(text);
            if (xz == null)
            {
                throw new BridgeException(HttpStatus.BadRequest, "Cell '" + text + "' must be x:z, such as 120:85.");
            }
            IntVec3 cell = new IntVec3(xz[0], 0, xz[1]);
            if (!cell.InBounds(map))
            {
                throw new BridgeException(HttpStatus.BadRequest, "Cell '" + text + "' is outside the map.");
            }
            return cell;
        }

        // The targets asked for, or the visible hostiles still standing, nearest the first fighter first.
        private static List<Thing> Targets(Map map, string[] ids, List<Pawn> fighters)
        {
            Refuse(FightPlanRules.TooMany("targetIds", ids.Length, FightPlanRules.MaxTargets));
            if (ids.Length > 0)
            {
                return ids.Select(id => VisibleThing(map, id)).Distinct().ToList();
            }
            IntVec3 centre = fighters.Count > 0 ? fighters[0].Position : map.Center;
            return FightShots.Hostiles(map).OrderBy(pawn => pawn.Position.DistanceToSquared(centre)).Cast<Thing>().ToList();
        }

        private static Thing VisibleThing(Map map, string id)
        {
            Thing thing = map.mapPawns.AllPawnsSpawned.Cast<Thing>().Concat(map.listerThings.AllThings)
                .FirstOrDefault(candidate => candidate.Spawned && !candidate.Position.Fogged(map) && candidate.HasId(id));
            if (thing == null)
            {
                throw new BridgeException(HttpStatus.NotFound, "No visible target '" + id + "' on this map.");
            }
            return thing;
        }

        private static void Refuse(string reason)
        {
            if (reason != null)
            {
                throw new BridgeException(HttpStatus.BadRequest, reason);
            }
        }
    }
}
