using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Bridge;
using Verse;
using Verse.AI.Group;

namespace RiMCP.Read
{
    // preview_fire: what burns where, who is in the way of it, who can fight it and what keeps the rest
    // from it, and the ground to take into the home area. Changes nothing.
    // Why: docs/DESIGN.md#fire-stages
    internal static class FirePlanService
    {
        private const string Firebreak = "firebreak";
        private const int MaxBlazes = 5;
        private const int MaxPlants = 150;

        public static BridgeResponse PreviewFire(BridgeRequest request, RouteMatch route)
        {
            ReadContext read = ReadContext.FromMap(request);
            Map map = read.Map;
            List<Blaze> blazes = FireBlazes.Of(map);
            int fires = blazes.Sum(blaze => blaze.Cells.Count);
            List<IntVec3> toFight = blazes.SelectMany(blaze => blaze.Cells).Where(cell => FireStages.Of(map, cell) >= FireStage.AtBase).ToList();
            return ReadEnvelope.Ok(read, Dto.Obj(
                Dto.Field("stage", blazes.Count == 0 ? null : FireStages.Name(blazes[0].Stage)),
                Dto.Field("fires", fires),
                Dto.Field("firesToFight", toFight.Count),
                Dto.Field("change", FireHistory.Change(FireHistory.Earlier(map), Find.TickManager.TicksGame, fires)),
                Dto.Field("rain", Rain(map)),
                Dto.Field("burningRooms", BurningRooms(map, toFight)),
                Dto.Field("homeArea", HomeArea(map, toFight)),
                Dto.Field("firefighters", Firefighters(map, toFight)),
                Dto.Field("firebreak", read.Request.Wants(Firebreak) ? FirebreakPlants(map, blazes) : null),
                Dto.Field("blazes", blazes.Take(MaxBlazes).Select(blaze => blaze.Brief()).ToArray()),
                Dto.Field("moreBlazes", blazes.Count > MaxBlazes ? blazes.Count - MaxBlazes : (int?)null)));
        }

        // Past a certain size of fire the game itself makes rain far more likely.
        private static Dictionary<string, object> Rain(Map map)
        {
            return Dto.Obj(
                Dto.Field("falling", map.weatherManager.RainRate > 0f),
                Dto.Field("madeLikelyByFire", map.fireWatcher.LargeFireDangerPresent));
        }

        private static object[] BurningRooms(Map map, List<IntVec3> fires)
        {
            return fires.GroupBy(cell => cell.GetRoom(map))
                .Where(group => group.Key != null && !group.Key.PsychologicallyOutdoors)
                .OrderByDescending(group => group.Count())
                .Select(group => Dto.Obj(
                    Dto.Field("id", EnvironmentReadService.RoomId(map, group.Key, group.Key.Role)),
                    Dto.Field("role", group.Key.Role?.defName),
                    Dto.Field("fires", group.Count()),
                    Dto.Field("temperatureC", Math.Round(group.Key.Temperature)),
                    Dto.Field("people", People(map, group.Key))))
                .ToArray<object>();
        }

        private static object[] People(Map map, Room room)
        {
            return map.mapPawns.FreeColonistsAndPrisonersSpawned.Where(pawn => pawn.GetRoom() == room)
                .Select(pawn => DangerSnapshot.PawnExample(pawn,
                    Dto.Field("downed", pawn.Downed ? (object)true : null),
                    Dto.Field("inBed", pawn.InBed() ? (object)true : null)))
                .ToArray();
        }

        private static Dictionary<string, object> HomeArea(Map map, List<IntVec3> fires)
        {
            List<IntVec3> outside = fires.Where(cell => !ThreatReadService.InHomeArea(map, cell)).ToList();
            return Dto.Obj(
                Dto.Field("firesOutside", outside.Count),
                Dto.Field("add", outside.Count == 0 ? null : FirePlan.Patches(outside, map.Size.x, map.Size.z).Select(Rect).ToArray()));
        }

        private static Dictionary<string, object> Rect(CellRect rect)
        {
            return Dto.Obj(Dto.Field("x", rect.minX), Dto.Field("z", rect.minZ), Dto.Field("width", rect.Width), Dto.Field("height", rect.Height));
        }

        private static Dictionary<string, object> Firefighters(Map map, List<IntVec3> fires)
        {
            var rows = map.mapPawns.FreeColonistsSpawned
                .Select(pawn => new { Pawn = pawn, Why = Firefighting.WhyNot(pawn, fires), Cells = Away(pawn, fires) })
                .Where(entry => entry.Why != Firefighting.Incapable)
                .OrderBy(entry => entry.Cells)
                .ToList();
            return Dto.Obj(
                Dto.Field("ready", rows.Where(entry => entry.Why == null).Select(entry => DangerSnapshot.PawnExample(entry.Pawn, Dto.Field("cellsAway", entry.Cells), Dto.Field("now", Firefighting.Now(entry.Pawn)))).ToArray()),
                Dto.Field("notReady", rows.Where(entry => entry.Why != null).Select(entry => DangerSnapshot.PawnExample(entry.Pawn,
                    Dto.Field("why", entry.Why), Dto.Field("healthPercent", (int)Math.Round(FirePlan.Percent * entry.Pawn.health.summaryHealth.SummaryHealthPercent)),
                    Dto.Field("cellsAway", entry.Cells))).ToArray()));
        }

        private static int? Away(Pawn pawn, List<IntVec3> fires)
        {
            return fires.Count == 0 ? (int?)null : fires.Min(fire => FirePlan.Steps(fire, pawn.Position));
        }

        // Grass, bushes and trees in the strip along the base that faces a fire near it, closest to the fire first.
        private static Dictionary<string, object> FirebreakPlants(Map map, List<Blaze> blazes)
        {
            List<IntVec3> near = blazes.Where(blaze => blaze.Stage != FireStage.Far).SelectMany(blaze => blaze.Cells).ToList();
            List<Plant> plants = near.Count == 0 ? new List<Plant>() : map.listerThings.ThingsInGroup(ThingRequestGroup.Plant).OfType<Plant>()
                .Where(plant => InStrip(map, plant))
                .Select(plant => new { Plant = plant, Cells = near.Min(fire => FirePlan.Steps(fire, plant.Position)) })
                .Where(entry => entry.Cells > 0 && entry.Cells <= FireStages.NearCells)
                .OrderBy(entry => entry.Cells)
                .Select(entry => entry.Plant)
                .ToList();
            return Dto.Obj(
                Dto.Field("plants", plants.Count),
                Dto.Field("cut", Ids(plants.Where(plant => !IsGrownTree(plant)))),
                Dto.Field("chopWood", Ids(plants.Where(IsGrownTree))));
        }

        private static string[] Ids(IEnumerable<Plant> plants)
        {
            return plants.Take(MaxPlants).Select(plant => ReadUtil.ThingId(plant)).ToArray();
        }

        // Grown trees take a different order from other plants.
        private static bool IsGrownTree(Plant plant)
        {
            return plant.def.plant.IsTree && plant.HarvestableNow;
        }

        // Healroot, berries and the like, which are worth picking.
        private static bool IsWildHarvest(Plant plant)
        {
            return !plant.def.plant.IsTree && plant.def.plant.harvestedThingDef != null;
        }

        // Crops are left standing: cutting a field to save it is a decision, not a precaution.
        private static bool InStrip(Map map, Plant plant)
        {
            int distance = BaseDistance.At(map, plant.Position);
            return distance > 0 && distance <= FirePlan.StripCells && !plant.sown && !IsWildHarvest(plant) && !plant.Position.Fogged(map)
                && !(map.zoneManager.ZoneAt(plant.Position) is Zone_Growing);
        }
    }

    // What keeps a colonist from the fires, the first reason that holds.
    internal static class Firefighting
    {
        public const string Incapable = "incapable";

        private sealed class Reason
        {
            public string Code;
            public Func<Pawn, List<IntVec3>, bool> Holds;
        }

        private static readonly Reason[] Reasons =
        {
            new Reason { Code = Incapable, Holds = (pawn, fires) => pawn.WorkTypeIsDisabled(WorkTypeDefOf.Firefighter) },
            new Reason { Code = "downed", Holds = (pawn, fires) => pawn.Downed },
            new Reason { Code = "mentalBreak", Holds = (pawn, fires) => pawn.InMentalState },
            new Reason { Code = "drafted", Holds = (pawn, fires) => pawn.Drafted },
            new Reason { Code = "inCeremony", Holds = (pawn, fires) => HeldByCeremony(pawn) },
            new Reason { Code = "firefightingOff", Holds = (pawn, fires) => !ColonyDangers.WorkActive(pawn, WorkTypeDefOf.Firefighter) },
            new Reason { Code = "bedRest", Holds = (pawn, fires) => ColonyDangers.IsPatient(pawn) },
            new Reason { Code = "allowedArea", Holds = KeptAway }
        };

        public static string WhyNot(Pawn pawn, List<IntVec3> fires)
        {
            return Reasons.FirstOrDefault(reason => reason.Holds(pawn, fires))?.Code;
        }

        // What tells apart those at it, or on their way, from those who sleep through it.
        public static string Now(Pawn pawn)
        {
            if (pawn.CurJobDef == JobDefOf.BeatFire)
            {
                return "fighting";
            }
            return pawn.Awake() ? null : "asleep";
        }

        // A ritual keeps its people until it ends: they neither fight fires nor take orders.
        private static bool HeldByCeremony(Pawn pawn)
        {
            Lord lord = pawn.GetLord();
            return lord != null && !lord.AllowsDrafting(pawn).Accepted;
        }

        // Someone kept to the home area goes wherever it is widened to, so that is no reason.
        private static bool KeptAway(Pawn pawn, List<IntVec3> fires)
        {
            Area area = pawn.playerSettings?.EffectiveAreaRestrictionInPawnCurrentMap;
            return area != null && area != pawn.Map.areaManager.Home && fires.Count > 0 && !fires.Any(fire => area[fire]);
        }
    }

    // The parts of the plan that need no map.
    internal static class FirePlan
    {
        public const float Percent = 100f;
        // Bare ground this wide is more than a spark jumps.
        public const int StripCells = 3;
        // Fires are taken into the home area in patches of this size, so a long front doesn't take in
        // everything between its ends.
        private const int PatchCells = 16;
        // Room for the fire to spread before the next look.
        private const int PatchMargin = 2;

        public static int Steps(IntVec3 from, IntVec3 to)
        {
            return Math.Max(Math.Abs(from.x - to.x), Math.Abs(from.z - to.z));
        }

        public static List<CellRect> Patches(IEnumerable<IntVec3> fires, int width, int height)
        {
            var map = new CellRect(0, 0, width, height);
            return fires.GroupBy(cell => new IntVec3(cell.x / PatchCells, 0, cell.z / PatchCells))
                .OrderByDescending(group => group.Count())
                .Select(group => CellRect.FromLimits(group.Min(cell => cell.x), group.Min(cell => cell.z), group.Max(cell => cell.x), group.Max(cell => cell.z))
                    .ExpandedBy(PatchMargin).ClipInsideRect(map))
                .ToList();
        }
    }
}
