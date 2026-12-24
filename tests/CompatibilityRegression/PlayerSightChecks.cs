using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using RimWorld.Planet;
using Verse;

// A creature that has made itself invisible is found by no id, whichever tool asks. The map here has no fog: the fog
// grid keeps its cells in the engine's own memory, so fogged cells stay with the live checks in docs/verification.md.
internal static partial class Program
{
    private const string SightType = "RiMCP.Read.PlayerSight";
    private const string SightCamera = "RiMCP.Command.CameraCommandService";
    private const BindingFlags SightFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const int SightTick = 60000;
    private const int SightFadeTicks = 60;
    private const int SightStalkerId = 5101;
    private const int SightDeerId = 5102;
    private const int SightMapSide = 10;
    private const int SightNotFound = 404;
    private const int SightSketchSide = 50;

    private static void RegisterPlayerSightChecks()
    {
        Test("PS1_invisible_creature", CheckInvisibleCreature);
        Test("PS2_hidden_lookup", CheckHiddenLookup);
    }

    private static void CheckInvisibleCreature()
    {
        WithSightGame(sight =>
        {
            Func<Thing, bool> sees = thing => (bool)Invoke(SightType, "Sees", sight.Map, thing);
            Check(sees(sight.Deer), "a creature in the open");
            Check(!sees(sight.Stalker), "one that is invisible");
            SightGame.Show(sight.Stalker);
            Check(sees(sight.Stalker), "the same one once it shows itself");
            typeof(Thing).GetField("mapIndexOrState", SightFields).SetValue(sight.Deer, (sbyte)-1);
            Check(!sees(sight.Deer), "one that is on no map");
        });
    }

    // use_gizmo, get_info and every aim look a thing up through Targets, and focus_camera, follow_camera and
    // play_tour through the camera's own lookup, on one map or on all.
    private static void CheckHiddenLookup()
    {
        WithSightGame(sight =>
        {
            var lookups = new Dictionary<string, Func<string, bool>>
            {
                { "an aim", id => Invoke("RiMCP.Command.Targets", "FindVisibleThing", sight.Map, id) != null },
                { "the camera on a map", id => Invoke(SightCamera, "FindThing", sight.Map, id) != null },
                { "the camera on any map", id => Invoke(SightCamera, "FindThing", null, id) != null },
                { "a pawn read", id => Invoke(HealthService, "FindPawn", sight.Map, id) != null },
                { "preview_fight", id => Finds("RiMCP.Read.FightPlanService", "VisibleThing", sight.Map, id) },
                { "an attack order", id => Finds(OrderService, "ResolveTarget", OrderNamed("attack"), OrderOn(id), sight.Map, sight.Deer) }
            };
            foreach (KeyValuePair<string, Func<string, bool>> lookup in lookups)
            {
                Check(lookup.Value(sight.Deer.ThingID), lookup.Key + " finds no creature in the open");
                Check(!lookup.Value(sight.Stalker.ThingID), lookup.Key + " finds an invisible one");
            }
        });
    }

    // False when the lookup refuses the id as not found.
    private static bool Finds(string type, string method, params object[] args)
    {
        try
        {
            return Invoke(type, method, args) != null;
        }
        catch (Exception e) when (Equals(e.GetType().GetField("StatusCode")?.GetValue(e), SightNotFound))
        {
            return false;
        }
    }

    private static object OrderNamed(string name)
    {
        var orders = (Array)mod.GetType(OrderService, true).GetField("Orders", Static).GetValue(null);
        return orders.Cast<object>().First(order => (string)order.GetType().GetField("Name").GetValue(order) == name);
    }

    private static object OrderOn(string targetId)
    {
        return VisibleBody(OrderService + "+OrderPawnBody", "{\"targetId\":\"" + targetId + "\"}");
    }

    private static void WithSightGame(Action<SightGame> action)
    {
        var sight = new SightGame();
        Current.Game = sight.Game;
        try
        {
            action(sight);
        }
        finally
        {
            Current.Game = null;
        }
    }

    private static T Blank<T>()
    {
        return (T)FormatterServices.GetUninitializedObject(typeof(T));
    }

    private static void SetSightField(object target, string field, object value)
    {
        Type type = target.GetType();
        while (type.GetField(field, SightFields | BindingFlags.DeclaredOnly) == null)
        {
            type = type.BaseType;
        }
        type.GetField(field, SightFields | BindingFlags.DeclaredOnly).SetValue(target, value);
    }

    // A game with a player faction and one map, on which a deer and an invisible stalker stand.
    private sealed class SightGame
    {
        public readonly Game Game = Blank<Game>();
        public readonly Map Map = Blank<Map>();
        public readonly Faction Player = Blank<Faction>();
        public readonly Pawn Deer;
        public readonly Pawn Stalker;

        public SightGame()
        {
            Player.def = new FactionDef { isPlayer = true };
            var factions = Blank<FactionManager>();
            SetSightField(factions, "ofPlayer", Player);
            SetSightField(factions, "allFactions", new List<Faction> { Player });
            factions.goodwillSituationManager = new GoodwillSituationManager();
            var world = Blank<World>();
            world.factionManager = factions;
            SetSightField(Game, "worldInt", world);
            Game.tickManager = Blank<TickManager>();
            SetSightField(Game.tickManager, "ticksGameInt", SightTick);
            SetSightField(Game, "maps", new List<Map> { Map });
            Game.questManager = new QuestManager();
            Map.info = new MapInfo { Size = new IntVec3(SightMapSide, 1, SightMapSide) };
            Map.cellIndices = new CellIndices(Map);
            Map.fogGrid = Blank<FogGrid>();
            SetSightField(Map.fogGrid, "map", Map);
            Deer = Standing(SightDeerId, new IntVec3(1, 0, 1));
            Stalker = Standing(SightStalkerId, new IntVec3(SightMapSide - 1, 0, 1));
            Hide(Stalker);
            var lists = new List<Thing>[ThingListGroupHelper.AllGroups.Length];
            lists[(int)ThingRequestGroup.Everything] = new List<Thing> { Deer, Stalker };
            Map.listerThings = Blank<ListerThings>();
            SetSightField(Map.listerThings, "listsByGroup", lists);
            Map.mapPawns = Blank<MapPawns>();
            SetSightField(Map.mapPawns, "pawnsSpawned", new List<Pawn> { Deer, Stalker });
        }

        private static Pawn Standing(int id, IntVec3 cell)
        {
            Pawn pawn = HealthPawn();
            pawn.def.defName = "RegressionCreature";
            pawn.def.size = IntVec2.One;
            pawn.thingIDNumber = id;
            pawn.mindState = Blank<Verse.AI.Pawn_MindState>();
            SetSightField(pawn, "mapIndexOrState", (sbyte)0);
            SetSightField(pawn, "positionInt", cell);
            return pawn;
        }

        // The hediff a stalker carries, long past fading out.
        private static void Hide(Pawn pawn)
        {
            HediffWithComps hediff = Wound(false, 1f);
            var comp = Blank<HediffComp_Invisibility>();
            comp.props = new HediffCompProperties_Invisibility { visibleToPlayer = false, fadeDurationTicks = SightFadeTicks };
            comp.parent = hediff;
            SetSightField(comp, "lastDisrupted", -SightTick);
            hediff.comps.Add(comp);
            AddHediffs(pawn, hediff);
            pawn.mindState.lastBecameInvisibleTick = SightFadeTicks;
        }

        // A quest under way that keeps the pawn's home faction while it stays with the colony.
        public void Lodge(Pawn pawn)
        {
            var quest = Blank<Quest>();
            quest.acceptanceTick = 1;
            var stay = Blank<QuestPart_ExtraFaction>();
            stay.quest = quest;
            stay.affectedPawns = new List<Pawn> { pawn };
            stay.extraFaction = new ExtraFaction(Blank<Faction>(), ExtraFactionType.HomeFaction);
            Game.questManager.ExtraFactionQuestParts.Add(stay);
        }

        // What the game needs to keep plans, on a map wide enough for them.
        public void Sketch()
        {
            Map.info.Size = new IntVec3(SightSketchSide, 1, SightSketchSide);
            Map.cellIndices = new CellIndices(Map);
            Map.planManager = new PlanManager(Map);
            Map.floodFiller = new FloodFiller(Map);
            Map.mapDrawer = Blank<MapDrawer>();
            Game.uniqueIDsManager = new UniqueIDsManager();
        }

        // Another faction, hostile to the player's.
        public Faction Meet(FactionDef def, bool temporary)
        {
            var faction = Blank<Faction>();
            faction.def = def;
            faction.temporary = temporary;
            SetSightField(faction, "relations", new List<FactionRelation> { new FactionRelation(Player, FactionRelationKind.Hostile) });
            return faction;
        }

        public static void Show(Pawn pawn)
        {
            pawn.mindState.lastBecameVisibleTick = SightTick - SightFadeTicks;
        }
    }
}
