using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Read;
using RiMCP.Settings;
using Verse;

namespace RiMCP.Command
{
    // spawn_test_incident: fires an incident with the game's own worker, forced, on one map, so a
    // test can make the trader, raid, fire or joiner it needs. Development mode and the Test incidents
    // setting gate it.
    internal static class TestIncidentService
    {
        public const string OrbitalTrader = "orbitalTrader";
        public const string TraderCaravan = "traderCaravan";
        public const string Raid = "raid";
        public const string KidnapRaid = "kidnapRaid";
        public const string Fire = "fire";
        public const string SolarFlare = "solarFlare";
        public const string WandererJoin = "wandererJoin";
        public const string Incident = "incident";
        public const string MentalBreak = "mentalBreak";
        public const string Wound = "wound";
        public const int MaxRaidPoints = 10000;
        public const float StartingFireSize = 0.5f;
        // Cells tried at random in the home area before a fire with no cell gives up.
        public const int FireCellTries = 50;

        public static readonly string[] Kinds = { OrbitalTrader, TraderCaravan, Raid, KidnapRaid, Fire, SolarFlare, WandererJoin, Incident, MentalBreak, Wound,
            TestSpawns.Thing, TestSpawns.Pawn, TestSpawns.Quest, TestSpawns.Birthday, TestSpawns.Favor, TestSpawns.Need, TestSpawns.Hediff, TestSpawns.Title };
        private static readonly string[] PawnKinds = { MentalBreak, Wound, TestSpawns.Birthday, TestSpawns.Favor, TestSpawns.Need, TestSpawns.Hediff, TestSpawns.Title };
        private static readonly string[] CellKinds = { Fire, TestSpawns.Thing, TestSpawns.Pawn };

        private static readonly Dictionary<string, Func<Map, IncidentBody, Dictionary<string, object>>> Firers =
            new Dictionary<string, Func<Map, IncidentBody, Dictionary<string, object>>>
            {
                { OrbitalTrader, FireOrbitalTrader },
                { TraderCaravan, FireTraderCaravan },
                { Raid, FireRaid },
                { KidnapRaid, FireKidnapRaid },
                { Fire, StartFire },
                { SolarFlare, FireSolarFlare },
                { WandererJoin, FireWandererJoin },
                { Incident, TestFixtures.FireAny },
                { MentalBreak, TestFixtures.BreakPawn },
                { Wound, TestFixtures.WoundPawn },
                { TestSpawns.Thing, TestSpawns.SpawnThing },
                { TestSpawns.Pawn, TestSpawns.SpawnPawn },
                { TestSpawns.Quest, TestSpawns.OfferQuest },
                { TestSpawns.Birthday, TestSpawns.HaveBirthday },
                { TestSpawns.Favor, TestSpawns.GiveFavor },
                { TestSpawns.Need, TestSpawns.SetNeed },
                { TestSpawns.Hediff, TestSpawns.GiveHediff },
                { TestSpawns.Title, TestSpawns.GiveTitle }
            };

        public static BridgeResponse Spawn(BridgeRequest request, RouteMatch route)
        {
            string refusal = TestTools.Refusal(Prefs.DevMode, BridgeRuntime.TestIncidentsAllowed);
            if (refusal != null)
            {
                throw new CommandException(HttpStatus.Forbidden, refusal);
            }
            IncidentBody body = CommandUtil.ReadBody<IncidentBody>(request);
            string invalid = Validate(body);
            if (invalid != null)
            {
                throw new CommandException(HttpStatus.BadRequest, invalid);
            }
            CommandContext context = CommandUtil.ContextFor(body.MapId);
            CommandUtil.RequireMap(context);
            string requestId = CommandUtil.ValidateRequestId(body.RequestId);
            RequestKey key = RequestKey.For(TestTools.SpawnTestIncident, requestId, context.Map, body.Kind, body.TraderKind, body.Points, body.X, body.Z, body.IncidentDef, body.CaravanId, body.PawnId, body.StateDef, body.Def, body.Stuff, body.Count, body.Age);
            return CommandReceipts.Once(context, key, () => Run(context.Map, body));
        }

        // Why the request cannot be fired as asked, or null. Checked before the game is touched.
        public static string Validate(IncidentBody body)
        {
            if (body == null || string.IsNullOrWhiteSpace(body.Kind) || !Kinds.Contains(body.Kind))
            {
                return "Pass kind: one of " + string.Join(", ", Kinds) + ".";
            }
            return PointsRefusal(body) ?? TraderKindRefusal(body) ?? CellRefusal(body) ?? IncidentRefusal(body) ?? PawnRefusal(body) ?? TestSpawns.Refusal(body);
        }

        private static string PointsRefusal(IncidentBody body)
        {
            if (!body.Points.HasValue)
            {
                return null;
            }
            if (body.Points < 1 || body.Points > MaxRaidPoints)
            {
                return "points must be 1 to " + MaxRaidPoints + ".";
            }
            return body.Kind == Raid || body.Kind == KidnapRaid || body.Kind == Incident ? null : "points applies only to raid, kidnapRaid and incident.";
        }

        private static string IncidentRefusal(IncidentBody body)
        {
            bool any = body.Kind == Incident;
            if (any && string.IsNullOrWhiteSpace(body.IncidentDef))
            {
                return "incident needs incidentDef, an IncidentDef defName such as MechCluster.";
            }
            return any || (body.IncidentDef == null && body.CaravanId == null) ? null : "incidentDef and caravanId apply only to incident.";
        }

        private static string PawnRefusal(IncidentBody body)
        {
            bool onPawn = PawnKinds.Contains(body.Kind);
            if (onPawn != !string.IsNullOrWhiteSpace(body.PawnId))
            {
                return onPawn ? body.Kind + " needs pawnId." : "pawnId applies only to " + string.Join(", ", PawnKinds) + ".";
            }
            return body.StateDef == null || body.Kind == MentalBreak ? null : "stateDef applies only to mentalBreak.";
        }

        private static string TraderKindRefusal(IncidentBody body)
        {
            bool trader = body.Kind == OrbitalTrader || body.Kind == TraderCaravan;
            return body.TraderKind == null || trader ? null : "traderKind applies only to orbitalTrader and traderCaravan.";
        }

        private static string CellRefusal(IncidentBody body)
        {
            if (body.X.HasValue != body.Z.HasValue)
            {
                return "Pass both x and z, or neither.";
            }
            return !body.X.HasValue || CellKinds.Contains(body.Kind) ? null : "x and z apply only to " + string.Join(", ", CellKinds) + ".";
        }

        private static CommandResult Run(Map map, IncidentBody body)
        {
            HashSet<int> lettersBefore = LetterIds();
            Dictionary<string, object> fired = Firers[body.Kind](map, body);
            fired["kind"] = body.Kind;
            fired["letterIds"] = LetterIds().Where(id => !lettersBefore.Contains(id)).OrderBy(id => id).ToArray();
            bool changed = (bool)fired["fired"];
            if (changed)
            {
                AgentLog.Done("Fired a test incident: " + body.Kind);
            }
            return new CommandResult(changed, fired);
        }

        private static HashSet<int> LetterIds()
        {
            return new HashSet<int>(Find.LetterStack.LettersListForReading.Select(letter => letter.ID));
        }

        private static Dictionary<string, object> FireOrbitalTrader(Map map, IncidentBody body)
        {
            IncidentParms parms = Parms(IncidentDefOf.OrbitalTraderArrival, map);
            parms.traderKind = OptionalTraderKind(body.TraderKind, true);
            HashSet<string> shipsBefore = ShipIds(map);
            Dictionary<string, object> result = Execute(IncidentDefOf.OrbitalTraderArrival, parms);
            TradeShip ship = map.passingShipManager.passingShips.OfType<TradeShip>().FirstOrDefault(each => !shipsBefore.Contains(each.GetUniqueLoadID()));
            result["traderId"] = ship?.GetUniqueLoadID();
            result["traderName"] = ship?.name;
            result["traderKind"] = ship?.def.defName;
            return result;
        }

        private static HashSet<string> ShipIds(Map map)
        {
            return new HashSet<string>(map.passingShipManager.passingShips.Select(ship => ship.GetUniqueLoadID()));
        }

        private static Dictionary<string, object> FireTraderCaravan(Map map, IncidentBody body)
        {
            IncidentParms parms = Parms(IncidentDefOf.TraderCaravanArrival, map);
            parms.traderKind = OptionalTraderKind(body.TraderKind, false);
            // A kind only one faction sends, such as the Empire's tribute collector, comes from that faction.
            parms.faction = parms.traderKind?.faction == null ? null : Find.FactionManager.FirstFactionOfDef(parms.traderKind.faction);
            return Execute(IncidentDefOf.TraderCaravanArrival, parms);
        }

        private static Dictionary<string, object> FireRaid(Map map, IncidentBody body)
        {
            IncidentParms parms = RaidParms(map, body);
            Dictionary<string, object> result = Execute(IncidentDefOf.RaidEnemy, parms);
            result["points"] = parms.points;
            return result;
        }

        // Raiders kidnap a colonist they down when the raid allows it, so this is a raid by a
        // humanlike enemy faction with kidnapping on; whether anyone is taken depends on the fight.
        private static Dictionary<string, object> FireKidnapRaid(Map map, IncidentBody body)
        {
            IncidentParms parms = RaidParms(map, body);
            parms.canKidnap = true;
            parms.faction = Find.FactionManager.AllFactions
                .Where(faction => faction.def.humanlikeFaction && !faction.temporary && faction.HostileTo(Faction.OfPlayer))
                .RandomElementWithFallback();
            if (parms.faction == null)
            {
                throw new CommandException(HttpStatus.Conflict, "No humanlike faction is hostile to the colony, so no raid can kidnap.");
            }
            Dictionary<string, object> result = Execute(IncidentDefOf.RaidEnemy, parms);
            result["points"] = parms.points;
            result["faction"] = parms.faction.Name;
            result["note"] = "A raid by a humanlike enemy that may kidnap a colonist it downs; the game has no separate kidnap incident.";
            return result;
        }

        private static IncidentParms RaidParms(Map map, IncidentBody body)
        {
            IncidentParms parms = Parms(IncidentDefOf.RaidEnemy, map);
            if (body.Points.HasValue)
            {
                parms.points = body.Points.Value;
            }
            return parms;
        }

        private static Dictionary<string, object> FireSolarFlare(Map map, IncidentBody body)
        {
            return Execute(IncidentDefOf.SolarFlare, Parms(IncidentDefOf.SolarFlare, map));
        }

        // The game's WandererJoin worker gives a quest that sends a joiner's choice letter (accept or
        // reject, timing out after a day), so this is the fixture for advance_time's choiceLetter stop.
        // The quest picks the player home map itself.
        private static Dictionary<string, object> FireWandererJoin(Map map, IncidentBody body)
        {
            Dictionary<string, object> result = Execute(IncidentDefOf.WandererJoin, Parms(IncidentDefOf.WandererJoin, map));
            result["note"] = "The joiner waits for an answer in a choice letter: answer_letter with its letterId.";
            return result;
        }

        // Fires have no incident of their own, so this starts one as the game's fire code does.
        private static Dictionary<string, object> StartFire(Map map, IncidentBody body)
        {
            IntVec3 cell = body.X.HasValue ? new IntVec3(body.X.Value, 0, body.Z.Value) : HomeFireCell(map);
            if (!cell.IsValid || !cell.InBounds(map))
            {
                throw new CommandException(HttpStatus.Conflict, body.X.HasValue ? "That cell is outside the map." : "No cell in the home area can catch fire.");
            }
            bool started = FireUtility.TryStartFireIn(cell, map, StartingFireSize, null);
            return Dto.Obj(Dto.Field("fired", started), Dto.Field("incident", null), Dto.Field("cell", ReadUtil.Cell(cell)),
                Dto.Field("declined", started ? null : "Nothing at that cell can burn."));
        }

        private static IntVec3 HomeFireCell(Map map)
        {
            List<IntVec3> home = map.areaManager.Home.ActiveCells.ToList();
            for (int attempt = 0; attempt < FireCellTries && home.Count > 0; attempt++)
            {
                IntVec3 cell = home.RandomElement();
                if (FireUtility.ChanceToStartFireIn(cell, map) > 0f)
                {
                    return cell;
                }
            }
            return IntVec3.Invalid;
        }

        public static IncidentParms Parms(IncidentDef def, IIncidentTarget target)
        {
            IncidentParms parms = StorytellerUtility.DefaultParmsNow(def.category, target);
            parms.target = target;
            parms.forced = true;
            return parms;
        }

        public static Dictionary<string, object> Execute(IncidentDef def, IncidentParms parms)
        {
            bool fired = def.Worker.TryExecute(parms);
            return Dto.Obj(Dto.Field("fired", fired), Dto.Field("incident", def.defName),
                Dto.Field("declined", fired ? null : "The game's " + def.defName + " worker declined to fire now."));
        }

        private static TraderKindDef OptionalTraderKind(string defName, bool orbital)
        {
            if (defName == null)
            {
                return null;
            }
            TraderKindDef kind = DefDatabase<TraderKindDef>.GetNamedSilentFail(defName);
            if (kind == null || kind.orbital != orbital)
            {
                throw new CommandException(HttpStatus.NotFound, "No " + (orbital ? "orbital" : "caravan") + " TraderKindDef '" + defName + "'. Find one with search_defs kind=TraderKind.");
            }
            return kind;
        }

        [DataContract]
        internal sealed class IncidentBody
        {
            [DataMember(Name = "mapId")] public string MapId { get; set; }
            [DataMember(Name = "kind")] public string Kind { get; set; }
            [DataMember(Name = "traderKind")] public string TraderKind { get; set; }
            [DataMember(Name = "points")] public int? Points { get; set; }
            [DataMember(Name = "x")] public int? X { get; set; }
            [DataMember(Name = "z")] public int? Z { get; set; }
            [DataMember(Name = "incidentDef")] public string IncidentDef { get; set; }
            [DataMember(Name = "caravanId")] public string CaravanId { get; set; }
            [DataMember(Name = "pawnId")] public string PawnId { get; set; }
            [DataMember(Name = "stateDef")] public string StateDef { get; set; }
            [DataMember(Name = "def")] public string Def { get; set; }
            [DataMember(Name = "stuff")] public string Stuff { get; set; }
            [DataMember(Name = "count")] public int? Count { get; set; }
            [DataMember(Name = "age")] public int? Age { get; set; }
            [DataMember(Name = "requestId")] public string RequestId { get; set; }
        }
    }
}
