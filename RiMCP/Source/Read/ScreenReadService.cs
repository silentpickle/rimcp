using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using RiMCP.Bridge;
using RiMCP.Command;
using RiMCP.Util;
using UnityEngine;
using Verse;

namespace RiMCP.Read
{
    // get_screen: what the player and any viewers see right now. Changes nothing.
    internal static class ScreenReadService
    {
        private const string MenuView = "menu";
        private const string MapView = "map";
        private const string WorldView = "world";
        private const int MaxPawns = 30;
        private const int MaxNotable = 10;
        // Room in the reply for everything but the pawns or world objects, which give way first.
        private const int OtherBytes = 1800;
        private const int MaxSelected = 10;
        private const float Half = 0.5f;

        // Who a viewer looks at first, when more pawns are in view than the reply lists.
        private static readonly string[] RoleOrder = { "colonist", "slave", "prisoner", "hostile", "guest", "colonyAnimal", "other", "wildAnimal" };

        public static BridgeResponse GetScreen(BridgeRequest request, RouteMatch route)
        {
            ReadContext context = ReadContext.From(request);
            string view = View();
            Dictionary<string, object> data = Dto.Obj(Dto.Field("view", view), Dto.Field("windows", Windows()));
            if (view == MenuView)
            {
                return ReadEnvelope.Ok(context, data);
            }
            int budget = ReadReplyBudget.MaxBytes(context.Request) - OtherBytes;
            data["paused"] = Find.TickManager.Paused;
            data[view] = view == WorldView ? World(budget) : MapNow(context.Request.Detail != ReadDetail.Summary, budget);
            AddInterface(data);
            AddPlayer(data);
            return ReadEnvelope.Ok(context, data);
        }

        private static string View()
        {
            if (Current.Game == null || Current.ProgramState != ProgramState.Playing || Find.CurrentMap == null && !WorldRendererUtility.WorldSelected)
            {
                return MenuView;
            }
            return WorldRendererUtility.WorldSelected ? WorldView : MapView;
        }

        private static Dictionary<string, object> MapNow(bool full, int budget)
        {
            Map map = Find.CurrentMap;
            CameraDriver camera = Find.CameraDriver;
            CellRect rect = camera.CurrentViewRect.ClipInsideMap(map);
            IntVec3 center = camera.MapPosition.ClampInsideMap(map);
            bool fogged = center.Fogged(map);
            List<PawnReadService.PawnRole> pawns = PawnReadService.PawnsForFilter(map, "all")
                .Where(role => rect.Contains(role.Pawn.Position))
                .OrderBy(role => Rank(role.Role)).ToList();
            return Dto.Obj(
                Dto.Field("mapId", map.uniqueID.ToString(CultureInfo.InvariantCulture)),
                Dto.Field("center", Point(center)),
                Dto.Field("centerFogged", fogged ? (object)true : null),
                Dto.Field("room", fogged ? null : RoomLabel(center, map)),
                Dto.Field("roomStats", full && !fogged ? RoomStats(center, map) : null),
                Dto.Field("zoom", CameraZoom.Level(camera.RootSize, camera.config.sizeRange.min, camera.config.sizeRange.max)),
                Dto.Field("visible", Dto.Obj(Dto.Field("x", rect.minX), Dto.Field("z", rect.minZ), Dto.Field("width", rect.Width), Dto.Field("height", rect.Height))),
                Dto.Field("counts", pawns.GroupBy(role => role.Role).ToDictionary(group => group.Key, group => (object)group.Count())),
                Dto.Field("pawns", LogRules.Fill(pawns.Select(role => PawnRow(role, full)), MaxPawns, budget, ColonyLogReadService.Bytes)),
                Dto.Field("fires", FiresIn(map, rect)),
                Dto.Field("corpses", CorpsesIn(map, rect)));
        }

        internal static int Rank(string role)
        {
            int rank = Array.IndexOf(RoleOrder, role);
            return rank < 0 ? RoleOrder.Length : rank;
        }

        private static Dictionary<string, object> PawnRow(PawnReadService.PawnRole role, bool full)
        {
            Pawn pawn = role.Pawn;
            return Dto.Obj(
                Dto.Field("id", ReadUtil.ThingId(pawn)),
                Dto.Field("name", pawn.LabelShortCap.StripTags()),
                Dto.Field("role", role.Role),
                Dto.Field("x", pawn.Position.x),
                Dto.Field("z", pawn.Position.z),
                Dto.Field("downed", pawn.Downed ? (object)true : null),
                Dto.Field("drafted", pawn.Drafted ? (object)true : null),
                Dto.Field("mentalState", pawn.MentalStateDef == null ? null : pawn.MentalStateDef.defName),
                Dto.Field("currentJob", full ? PawnReadService.SerializeCurrentJob(pawn) : null));
        }

        // The room's role as the game labels it, such as kitchen; null outdoors.
        private static string RoomLabel(IntVec3 cell, Map map)
        {
            Room room = cell.GetRoom(map);
            return room == null || room.PsychologicallyOutdoors ? null : room.GetRoomRoleLabel();
        }

        // What the game's room overlay says of it: impressiveness, beauty, cleanliness and so on, each
        // as the game words the score.
        private static Dictionary<string, string> RoomStats(IntVec3 cell, Map map)
        {
            Room room = cell.GetRoom(map);
            if (room == null || room.PsychologicallyOutdoors || room.Fogged)
            {
                return null;
            }
            return DefDatabase<RoomStatDef>.AllDefsListForReading.Where(def => !def.isHidden)
                .Select(def => new { def.defName, stage = def.GetScoreStage(room.GetStat(def)) })
                .Where(stat => stat.stage != null).ToDictionary(stat => stat.defName, stat => stat.stage.label);
        }

        private static int? FiresIn(Map map, CellRect rect)
        {
            int fires = map.listerThings.ThingsOfDef(ThingDefOf.Fire).Count(fire => Seen(fire, map, rect));
            return fires == 0 ? (int?)null : fires;
        }

        // People only: an animal carcass is an item like any other.
        private static object[] CorpsesIn(Map map, CellRect rect)
        {
            object[] corpses = map.listerThings.ThingsInGroup(ThingRequestGroup.Corpse).OfType<Corpse>()
                .Where(corpse => corpse.InnerPawn != null && corpse.InnerPawn.RaceProps.Humanlike && Seen(corpse, map, rect))
                .Take(MaxNotable).Select(ThingRow).ToArray();
            return corpses.Length == 0 ? null : corpses;
        }

        private static bool Seen(Thing thing, Map map, CellRect rect)
        {
            return thing.Spawned && rect.Contains(thing.Position) && !thing.Position.Fogged(map);
        }

        private static Dictionary<string, object> World(int budget)
        {
            PlanetTile center = GenWorld.TileAt(ScreenMiddle());
            List<WorldObject> shown = Find.WorldObjects.AllWorldObjects.Where(OnScreen).ToList();
            return Dto.Obj(
                Dto.Field("centerTile", center.Valid ? ReadUtil.TileId(center) : null),
                Dto.Field("zoom", Find.WorldCameraDriver.CurrentZoom.ToString()),
                Dto.Field("objectCount", shown.Count),
                Dto.Field("objects", LogRules.Fill(shown.OrderBy(WorldRank).Select(WorldRow), MaxPawns, budget, ColonyLogReadService.Bytes)));
        }

        // The colony's own caravans and maps first, then the nearest to the middle of the screen.
        private static float WorldRank(WorldObject worldObject)
        {
            if (worldObject.Faction == Faction.OfPlayer)
            {
                return -1f;
            }
            return Vector2.Distance(GenWorldUI.WorldToUIPosition(worldObject.DrawPos), ScreenMiddle());
        }

        private static bool OnScreen(WorldObject worldObject)
        {
            if (!worldObject.SelectableNow || worldObject.Tile.Layer != PlanetLayer.Selected || worldObject.HiddenBehindTerrainNow())
            {
                return false;
            }
            Vector2 at = GenWorldUI.WorldToUIPosition(worldObject.DrawPos);
            return Within(at.x, Verse.UI.screenWidth) && Within(at.y, Verse.UI.screenHeight);
        }

        private static Vector2 ScreenMiddle()
        {
            return new Vector2(Verse.UI.screenWidth * Half, Verse.UI.screenHeight * Half);
        }

        private static bool Within(float value, int size)
        {
            return value >= 0f && value <= size;
        }

        private static object WorldRow(WorldObject worldObject)
        {
            return Dto.Obj(
                Dto.Field("worldObjectId", worldObject.ID),
                Dto.Field("label", worldObject.LabelCap.StripTags()),
                Dto.Field("tile", ReadUtil.TileId(worldObject.Tile)));
        }

        private static void AddInterface(Dictionary<string, object> data)
        {
            IInspectPane pane = InspectTabs.Pane();
            List<object> selected = Selected();
            string[] tabs = InspectTabs.Names(pane);
            MainButtonDef mainTab = Find.MainTabsRoot.OpenTab;
            Designator placing = Find.DesignatorManager.SelectedDesignator;
            data["selected"] = selected.Take(MaxSelected).ToArray();
            data["selectedCount"] = selected.Count;
            data["inspectTab"] = InspectTabs.Open(pane) ?? InspectTabs.None;
            data["inspectTabs"] = tabs;
            // The inspect pane is a main tab too, and says so by having something selected.
            data["mainTab"] = mainTab == null || mainTab == MainButtonDefOf.Inspect ? null : mainTab.defName;
            data["placing"] = placing == null ? null : placing.LabelCap.StripTags();
            data["interfaceHidden"] = Find.ScreenshotModeHandler.Active;
        }

        private static List<object> Selected()
        {
            if (!WorldRendererUtility.WorldSelected)
            {
                return Find.Selector.SelectedObjects.Select(SelectedRow).ToList();
            }
            WorldSelector selector = Find.WorldSelector;
            if (selector.NumSelectedObjects == 0 && selector.SelectedTile.Valid)
            {
                return new List<object> { Dto.Obj(Dto.Field("tile", ReadUtil.TileId(selector.SelectedTile))) };
            }
            return selector.SelectedObjects.Select(WorldRow).ToList();
        }

        private static object SelectedRow(object selected)
        {
            Thing thing = selected as Thing;
            if (thing != null)
            {
                return ThingRow(thing);
            }
            Zone zone = selected as Zone;
            if (zone != null)
            {
                return Dto.Obj(Dto.Field("zoneId", ZoneReadService.ZoneId(zone.Map, zone)), Dto.Field("label", zone.label));
            }
            Plan plan = selected as Plan;
            return Dto.Obj(Dto.Field("kind", selected.GetType().Name), Dto.Field("label", plan == null ? null : plan.label));
        }

        private static object ThingRow(Thing thing)
        {
            return Dto.Obj(
                Dto.Field("id", ReadUtil.ThingId(thing)),
                Dto.Field("label", thing.LabelShortCap.StripTags()),
                Dto.Field("x", thing.PositionHeld.x),
                Dto.Field("z", thing.PositionHeld.z));
        }

        // Windows over the game, front one last. The tabs along the bottom and the inspect pane are
        // reported on their own.
        private static object[] Windows()
        {
            WindowStack stack = Find.WindowStack;
            if (stack == null)
            {
                return Array.Empty<object>();
            }
            return stack.Windows.Where(window => !(window is MainTabWindow) && !(window is ImmediateWindow) && !(window is WorldInspectPane))
                .Select(window => (object)Dto.Obj(
                    Dto.Field("window", window.GetType().Name),
                    Dto.Field("title", string.IsNullOrEmpty(window.optionalTitle) ? null : GameText.Clean(window.optionalTitle)),
                    Dto.Field("stopsClock", window.forcePause ? (object)true : null)))
                .ToArray();
        }

        // How long ago the player last moved the map camera, and how long agent moves still wait.
        private static void AddPlayer(Dictionary<string, object> data)
        {
            float now = Time.realtimeSinceStartup;
            data["follow"] = CameraFollow.Describe(now);
            data["captions"] = RiMCP.UI.CaptionStrip.Shown(now).Select(caption => caption.Who + ": " + caption.Text).ToArray();
            data["player"] = Player(CameraWatch.SincePlayerMove(now), CameraWatch.HoldRemaining(now));
        }

        internal static Dictionary<string, object> Player(float? since, float? hold)
        {
            return Dto.Obj(
                Dto.Field("movedCameraSecondsAgo", since.HasValue ? (object)(int)since.Value : null),
                Dto.Field("cameraHeldForSeconds", hold.HasValue ? (object)(int)Math.Ceiling(hold.Value) : null));
        }

        private static Dictionary<string, object> Point(IntVec3 cell)
        {
            return Dto.Obj(Dto.Field("x", cell.x), Dto.Field("z", cell.z));
        }
    }
}
