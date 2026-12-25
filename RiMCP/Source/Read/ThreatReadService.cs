using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Bridge;
using Verse;

namespace RiMCP.Read
{
    internal static class ThreatReadService
    {
        // What the rest of a list_threats reply needs with no threat listed.
        private const int OtherBytes = 700;

        public static BridgeResponse ListThreats(BridgeRequest request, RouteMatch route)
        {
            ReadContext context = ReadContext.FromMap(request);

            Pawn[] core = PawnReadService.PawnsForFilter(context.Map, "core").Select(role => role.Pawn).ToArray();
            FoodSummary food = context.Map.IsPlayerHome ? FoodSummary.Of(context.Map) : null;
            DangerSnapshot dangers = DangerSnapshot.Of(context.Map, core, food);
            Page<object> page = new Page<object>(Threats(context.Map, dangers.Threats.Sites), context.Request);
            return ReadEnvelope.Ok(context, Dto.Obj(
                Dto.Field("summary", dangers.Threats.ToDto()),
                Dto.Field("dangers", DangerSnapshot.Within(dangers.Rows(), ReadReplyBudget.MaxBytes(context.Request) - OtherBytes)),
                Dto.Field("threats", page.Items.Select(threat => Serialize(context.Map, threat, context.Request.Detail)).ToArray())),
                page.Truncated, page.NextCursor, "threats");
        }

        // Waking pawns, then hostile sites, then fires. A sleeping pawn is part of its site.
        private static IEnumerable<object> Threats(Map map, List<HostileSite> sites)
        {
            return map.mapPawns.AllPawnsSpawned
                .Where(pawn => ColonyDangers.IsThreatPawn(pawn) && !HostileSites.IsSleeping(pawn) && PawnReadService.Visible(map, pawn))
                .OrderBy(pawn => pawn.LabelShortCap)
                .Cast<object>()
                .Concat(sites)
                .Concat(HomeFires(map).OrderBy(fire => fire.Position.x).ThenBy(fire => fire.Position.z));
        }

        private static object Serialize(Map map, object threat, ReadDetail detail)
        {
            if (threat is HostileSite site)
            {
                return site.ToDto(map, detail == ReadDetail.Full);
            }
            return threat is Pawn pawn ? SerializeThreatPawn(map, pawn, detail) : SerializeFire(map, (Thing)threat);
        }

        // Visible threats by kind. A pawn can be both hostile and a manhunter; total counts it once.
        // Hostiles counts sleeping pawns too.
        // Fires are those in the home area, as the game's Fire in home area alert counts them;
        // FiresMapWide is every visible fire, such as a wildfire far from the base.
        internal sealed class ThreatCounts
        {
            public int Hostiles;
            public int Manhunters;
            public int Predators;
            // Waking hostile pawns, manhunters and hunting predators; sleeping ones are in Sites.
            public int ThreatPawns;
            public int Fires;
            public int FiresMapWide;
            public List<HostileSite> Sites = new List<HostileSite>();

            // As many as list_threats has rows.
            public int Total
            {
                get { return ThreatPawns + Sites.Count + Fires; }
            }

            public object ToDto()
            {
                return Dto.Obj(
                    Dto.Field("hostiles", Hostiles),
                    Dto.Field("manhunters", Manhunters),
                    Dto.Field("predators", Predators),
                    Dto.Field("hostileSites", Sites.Count),
                    Dto.Field("fires", Fires),
                    Dto.Field("firesMapWide", FiresMapWide),
                    Dto.Field("total", Total));
            }
        }

        internal static ThreatCounts CountThreats(Map map)
        {
            var counts = new ThreatCounts();
            foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned.Where(pawn => PawnReadService.Visible(map, pawn)))
            {
                bool hostile = pawn.HostileTo(Faction.OfPlayer);
                bool manhunter = ColonyDangers.IsManhunter(pawn);
                bool predator = ColonyDangers.IsPredator(pawn);
                counts.Hostiles += hostile ? 1 : 0;
                counts.Manhunters += manhunter ? 1 : 0;
                counts.Predators += predator ? 1 : 0;
                counts.ThreatPawns += (hostile || manhunter || predator) && !HostileSites.IsSleeping(pawn) ? 1 : 0;
            }
            counts.Sites = HostileSites.Of(map);
            List<Thing> fires = Fires(map).ToList();
            counts.FiresMapWide = fires.Count;
            counts.Fires = DangerousFires(fires.Select(fire => fire.Position), cell => InHomeArea(map, cell));
            return counts;
        }

        private static object SerializeThreatPawn(Map map, Pawn pawn, ReadDetail detail)
        {
            Dictionary<string, object> dto = SummaryDto.Pawn(pawn);
            dto["kind"] = "pawn";
            dto["threatKind"] = ThreatKind(pawn);
            dto["def"] = ReadUtil.Def(pawn.def);
            dto["faction"] = SummaryDto.FactionIdentity(pawn.Faction);
            dto["position"] = ReadUtil.Cell(pawn.Position);
            dto["downed"] = pawn.Downed;
            dto["mentalState"] = pawn.MentalStateDef == null ? null : pawn.MentalStateDef.defName;
            dto["combat"] = detail == ReadDetail.Summary ? null : Dto.Obj(
                Dto.Field("equipment", pawn.equipment == null ? new object[0] : pawn.equipment.AllEquipmentListForReading.Select(t => Dto.Obj(
                    Dto.Field("def", ReadUtil.Def(t.def)),
                    Dto.Field("label", t.LabelCap))).ToArray()),
                Dto.Field("currentJob", PawnReadService.SerializeCurrentJob(pawn)));
            return dto;
        }

        private static object SerializeFire(Map map, Thing fire)
        {
            return Dto.Obj(
                Dto.Field("kind", "fire"),
                Dto.Field("id", ReadUtil.StableSessionId("fire", map.uniqueID, fire.Position, fire.def.defName)),
                Dto.Field("def", ReadUtil.Def(fire.def)),
                Dto.Field("position", ReadUtil.Cell(fire.Position)));
        }

        private static string ThreatKind(Pawn pawn)
        {
            if (ColonyDangers.IsManhunter(pawn))
            {
                return "manhunter";
            }
            if (pawn.RaceProps != null && pawn.RaceProps.Animal)
            {
                return "animal";
            }
            if (pawn.RaceProps != null && pawn.RaceProps.Humanlike)
            {
                return "humanlike";
            }
            return "other";
        }

        // Fires the player can see; one under fog is hidden like anything else there.
        internal static IEnumerable<Thing> Fires(Map map)
        {
            if (map == null || map.listerThings == null)
            {
                return Enumerable.Empty<Thing>();
            }
            return map.listerThings.ThingsOfDef(ThingDefOf.Fire).Where(fire => !fire.Position.Fogged(map));
        }

        internal sealed class Kidnap
        {
            public Pawn Carrier;
            public Pawn Carried;
        }

        public static bool IsKidnap(bool carrierHostile, bool carriedIsColony)
        {
            return carrierHostile && carriedIsColony;
        }

        // Visible hostile pawns carrying one of the colony's people or animals off.
        internal static List<Kidnap> Kidnaps(Map map)
        {
            var found = new List<Kidnap>();
            foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned.Where(pawn => pawn.carryTracker != null && PawnReadService.Visible(map, pawn)))
            {
                Pawn carried = pawn.carryTracker.CarriedThing as Pawn;
                if (carried != null && IsKidnap(pawn.HostileTo(Faction.OfPlayer), carried.Faction == Faction.OfPlayer))
                {
                    found.Add(new Kidnap { Carrier = pawn, Carried = carried });
                }
            }
            return found;
        }

        // The visible fires the game treats as a danger: Alert_FireInHomeArea and the firefighting
        // work givers look only at fires in the home area.
        internal static IEnumerable<Thing> HomeFires(Map map)
        {
            return Fires(map).Where(fire => InHomeArea(map, fire.Position));
        }

        internal static int DangerousFires(IEnumerable<IntVec3> visibleFires, System.Func<IntVec3, bool> inHomeArea)
        {
            return visibleFires.Count(inHomeArea);
        }

        internal static bool InHomeArea(Map map, IntVec3 cell)
        {
            return map.areaManager?.Home != null && map.areaManager.Home[cell];
        }
    }
}
