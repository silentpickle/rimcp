using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using RiMCP.Bridge;
using RiMCP.Read;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using RiMCP.Util;

namespace RiMCP.Command
{
    // The game's zoom levels (CameraDriver.CurrentZoom). Each named level maps to the middle of the
    // band the game gives that name, so the camera reports the level asked for.
    internal static class CameraZoom
    {
        public const string Closest = "closest";
        public const string Close = "close";
        public const string Middle = "middle";
        public const string Far = "far";
        public const string Furthest = "furthest";
        public static readonly string[] Levels = { Closest, Close, Middle, Far, Furthest };

        // CameraDriver.CurrentZoom's band edges: min + 1, then fractions of the largest size.
        private const float ClosestMargin = 1f;
        private const float CloseUpTo = 0.23f;
        private const float MiddleUpTo = 0.7f;
        private const float FarUpTo = 0.95f;
        private const float Half = 0.5f;

        public static float Size(string level, float min, float max)
        {
            switch (level)
            {
                case Closest: return min;
                case Close: return Mid(min + ClosestMargin, max * CloseUpTo);
                case Middle: return Mid(max * CloseUpTo, max * MiddleUpTo);
                case Far: return Mid(max * MiddleUpTo, max * FarUpTo);
                case Furthest: return max;
                default: throw new CommandException(HttpStatus.BadRequest, "Field 'zoom' must be one of " + string.Join(", ", Levels) + ".");
            }
        }

        public static string Level(float size, float min, float max)
        {
            if (size < min + ClosestMargin)
            {
                return Closest;
            }
            if (size < max * CloseUpTo)
            {
                return Close;
            }
            if (size < max * MiddleUpTo)
            {
                return Middle;
            }
            return size < max * FarUpTo ? Far : Furthest;
        }

        private static float Mid(float low, float high)
        {
            return low + (high - low) * Half;
        }
    }

    // Where the camera is: map, centre and zoom size.
    internal struct CameraView
    {
        public readonly int MapId;
        public readonly float X;
        public readonly float Z;
        public readonly float Size;

        public CameraView(int mapId, float x, float z, float size)
        {
            MapId = mapId;
            X = x;
            Z = z;
            Size = size;
        }
    }

    // The player keeps the camera. A frame where the camera moved and no agent move was under way
    // counts as the player's, and agent moves wait a few seconds after it. Reading the camera's
    // position, instead of the mouse and keys, also catches edge scrolling and the game's own jumps.
    internal static class CameraWatch
    {
        public const float HoldSeconds = 5f;
        // Pans can end a little after their nominal duration, and the game nudges the camera
        // back inside the map edge.
        private const float PanGraceSeconds = 0.5f;
        private const float MoveTolerance = 0.5f;
        private const float SizeTolerance = 0.25f;

        private static CameraView? expected;
        private static float quietUntil = -1f;
        private static float? lastPlayerMove;

        public static void Sample()
        {
            CameraView? current = Current();
            if (!current.HasValue)
            {
                return;
            }
            Observe(current.Value, Time.realtimeSinceStartup);
        }

        // Records an agent move: the camera may travel until then and should end at the target.
        public static void Expect(CameraView target, float seconds, float now)
        {
            expected = target;
            quietUntil = now + seconds + PanGraceSeconds;
        }

        // Seconds until the last agent move reaches its target.
        public static float ArrivesIn(float now)
        {
            return Math.Max(0f, quietUntil - PanGraceSeconds - now);
        }

        // Whether the last agent move has had time to finish.
        public static bool Settled(float now)
        {
            return now >= quietUntil;
        }

        // An agent keeping the camera in place, frame by frame, with nothing to wait for.
        public static void Track(CameraView placed)
        {
            expected = placed;
        }

        public static void PlayerMoved(float now)
        {
            lastPlayerMove = now;
            expected = null;
        }

        public static bool PlayerMovedSince(float then)
        {
            return lastPlayerMove.HasValue && lastPlayerMove.Value > then;
        }

        public static float? HoldRemaining(float now)
        {
            if (!lastPlayerMove.HasValue)
            {
                return null;
            }
            float left = HoldSeconds - (now - lastPlayerMove.Value);
            return left > 0f ? left : (float?)null;
        }

        // Seconds since the player last moved the map camera, or null if not seen to in this game.
        public static float? SincePlayerMove(float now)
        {
            return lastPlayerMove.HasValue ? now - lastPlayerMove.Value : (float?)null;
        }

        internal static void Observe(CameraView current, float now)
        {
            if (now < quietUntil)
            {
                return;
            }
            if (!expected.HasValue)
            {
                expected = current;
                return;
            }
            // Compared with where the camera last rested, not the last frame: a slow pan moves less
            // than the tolerance each frame.
            if (Moved(expected.Value, current))
            {
                lastPlayerMove = now;
                expected = current;
            }
        }

        internal static bool Moved(CameraView before, CameraView after)
        {
            return before.MapId != after.MapId
                || Math.Abs(before.X - after.X) > MoveTolerance
                || Math.Abs(before.Z - after.Z) > MoveTolerance
                || Math.Abs(before.Size - after.Size) > SizeTolerance;
        }

        internal static void Reset()
        {
            expected = null;
            quietUntil = -1f;
            lastPlayerMove = null;
        }

        public static CameraView? Current()
        {
            Map map = Find.CurrentMap;
            if (Verse.Current.ProgramState != ProgramState.Playing || map == null || map.rememberedCameraPos == null)
            {
                return null;
            }
            RememberedCameraPos pos = map.rememberedCameraPos;
            return new CameraView(map.uniqueID, pos.rootPos.x, pos.rootPos.z, pos.rootSize);
        }
    }

    internal static class CameraCommandService
    {
        public const string Pan = "pan";
        public const string Cut = "cut";
        public const float DefaultPanSeconds = 1f;
        public const float MaxPanSeconds = 5f;
        // CameraDriver.PanToMapLocAndSize takes the full duration only for this distance or more.
        private const float FullPanCells = 70f;
        // CameraDriver.Update keeps the camera this far inside the map's edge.
        private const float MapEdgeMargin = 2f;

        public static BridgeResponse FocusCamera(BridgeRequest request, RouteMatch route)
        {
            FocusCameraBody body = CommandUtil.ReadBody<FocusCameraBody>(request);
            Validate(body);
            RequireGame();
            if (IsCloseOnly(body))
            {
                return CommandEnvelope.Ok(CommandUtil.ContextFor(null), false, CloseOnly());
            }
            float? hold = CameraWatch.HoldRemaining(Time.realtimeSinceStartup);
            if (hold.HasValue)
            {
                return CommandEnvelope.Ok(CommandUtil.ContextFor(null), false, Held(hold.Value));
            }
            Sight sight = Look(body);
            CameraTour.Interrupt();
            return CommandEnvelope.Ok(CommandUtil.ContextFor(sight.Map?.uniqueID.ToString()), false, sight.Reply);
        }

        // Moves the camera to what the body names and opens its inspect tab, whoever had the camera last.
        internal static Sight Look(FocusCameraBody body)
        {
            if (body.WorldObjectId.HasValue)
            {
                WorldObject target = WorldTarget(body.WorldObjectId.Value);
                return new Sight(null, target, FocusWorld(target, body.Inspect));
            }
            Focus focus = Resolve(body);
            CameraView? previous = CameraWatch.Current();
            float size = Move(focus, body);
            Dictionary<string, object> reply = Reply(focus, body.Motion, size, previous);
            if (body.Inspect != null)
            {
                CameraInspect.Show(focus.Target, body.Inspect, reply);
            }
            return new Sight(focus.Map, focus.Target, reply);
        }

        // Refuses a body whose target can't be seen now, without moving the camera.
        internal static void RequireTarget(FocusCameraBody body)
        {
            if (body.WorldObjectId.HasValue)
            {
                WorldTarget(body.WorldObjectId.Value);
                return;
            }
            Resolve(body);
        }

        internal static void RequireGame()
        {
            if (Current.Game == null || Current.ProgramState != ProgramState.Playing || Find.CameraDriver == null)
            {
                throw new CommandException(HttpStatus.Conflict, "No game is loaded; the camera moves on a map in game.");
            }
        }

        // inspect none with nothing to look at: close the pane, camera untouched.
        // It ignores the player's hold, since the camera does not move.
        internal static bool IsCloseOnly(FocusCameraBody body)
        {
            return body.Inspect == InspectTabs.None && !HasTarget(body) && !body.X.HasValue && !body.Z.HasValue;
        }

        private static bool HasTarget(FocusCameraBody body)
        {
            return !string.IsNullOrEmpty(body.TargetId) || body.WorldObjectId.HasValue;
        }

        // The world view, turned to a caravan, settlement or site. It always cuts, as the game does.
        private static Dictionary<string, object> FocusWorld(WorldObject target, string inspect)
        {
            CameraView? previous = CameraWatch.Current();
            CameraFollow.OnFocus(target);
            ShowWorld(target);
            Dictionary<string, object> reply = Dto.Obj(
                Dto.Field("moved", true),
                Dto.Field("view", "world"),
                Dto.Field("worldObjectId", target.ID),
                Dto.Field("label", target.LabelCap.StripTags()),
                Dto.Field("tile", ReadUtil.TileId(target.Tile)));
            if (previous.HasValue)
            {
                reply["previous"] = View(previous.Value, Find.CameraDriver.config);
            }
            if (inspect != null)
            {
                CameraInspect.Show(target, inspect, reply);
            }
            return reply;
        }

        internal static void ShowWorld(WorldObject target)
        {
            CameraJumper.TryShowWorld();
            Find.WorldCameraDriver.JumpTo(target.Tile);
        }

        internal static WorldObject WorldTarget(int id)
        {
            WorldObject target = Find.WorldObjects.AllWorldObjects.FirstOrDefault(each => each.ID == id && each.SelectableNow);
            if (target == null)
            {
                throw new CommandException(HttpStatus.NotFound, "No world object '" + id + "' on the world map.");
            }
            return target;
        }

        private static Dictionary<string, object> CloseOnly()
        {
            return Dto.Obj(Dto.Field("moved", false), Dto.Field("inspect", CameraInspect.Close()));
        }

        internal static void Validate(FocusCameraBody body)
        {
            if (IsCloseOnly(body))
            {
                return;
            }
            RequireOneTarget(body);
            if (body.Motion != null && body.Motion != Pan && body.Motion != Cut)
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'motion' must be pan or cut.");
            }
            ValidateZoom(body.Zoom);
            CameraInspect.Validate(body.Inspect, HasTarget(body));
            if (body.Seconds.HasValue && (body.Seconds.Value < 0f || body.Seconds.Value > MaxPanSeconds))
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'seconds' must be from 0 to " + MaxPanSeconds + ".");
            }
        }

        internal static void ValidateZoom(string zoom)
        {
            if (zoom != null && !CameraZoom.Levels.Contains(zoom))
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'zoom' must be one of " + string.Join(", ", CameraZoom.Levels) + ".");
            }
        }

        private static void RequireOneTarget(FocusCameraBody body)
        {
            if (body.X.HasValue != body.Z.HasValue)
            {
                throw new CommandException(HttpStatus.BadRequest, "Give both x and z for a cell.");
            }
            int given = new[] { body.X.HasValue, !string.IsNullOrEmpty(body.TargetId), body.WorldObjectId.HasValue }.Count(each => each);
            if (given != 1)
            {
                throw new CommandException(HttpStatus.BadRequest, "Give one of targetId, x and z, or worldObjectId.");
            }
        }

        // The pan's duration as the game scales it: shorter for short distances.
        internal static float PanSeconds(float seconds, float distance)
        {
            return GenMath.LerpDoubleClamped(0f, FullPanCells, 0f, seconds, distance);
        }

        internal static Dictionary<string, object> Held(float remaining)
        {
            return Dto.Obj(
                Dto.Field("moved", false),
                Dto.Field("held", true),
                Dto.Field("retryAfterSeconds", (int)Math.Ceiling(remaining)),
                Dto.Field("reason", "The player moved the camera in the last " + (int)CameraWatch.HoldSeconds + " seconds, so it stays where they put it."));
        }

        private static Focus Resolve(FocusCameraBody body)
        {
            Map map = body.MapId == null ? null : GameContext.ResolveMap(body.MapId);
            if (string.IsNullOrEmpty(body.TargetId))
            {
                return Cell(map ?? Find.CurrentMap, body.X.Value, body.Z.Value);
            }
            Thing thing = FindThing(map, body.TargetId);
            if (thing != null)
            {
                return new Focus(thing.Map, thing.Position, thing, thing.LabelShortCap.StripTags());
            }
            Zone zone = FindZone(map, body.TargetId);
            if (zone != null)
            {
                return new Focus(zone.Map, MiddleOf(zone.Cells), zone, zone.label);
            }
            throw new CommandException(HttpStatus.NotFound, "No visible thing or zone '" + body.TargetId + "'" + (map == null ? " on any map." : " on map " + map.uniqueID + "."));
        }

        // The zone's own cell nearest its middle, so a ring or an L is not shown by its hole.
        internal static IntVec3 MiddleOf(List<IntVec3> cells)
        {
            IntVec3 middle = new IntVec3((int)cells.Average(cell => cell.x), 0, (int)cells.Average(cell => cell.z));
            return cells.OrderBy(cell => cell.DistanceToSquared(middle)).First();
        }

        private static Focus Cell(Map map, int x, int z)
        {
            IntVec3 cell = new IntVec3(x, 0, z);
            if (map == null || !cell.InBounds(map))
            {
                throw new CommandException(HttpStatus.BadRequest, "That cell is off the map.");
            }
            return new Focus(map, cell, null, null);
        }

        internal static Thing RequireThing(string id)
        {
            Thing thing = FindThing(null, id);
            if (thing == null)
            {
                throw new CommandException(HttpStatus.NotFound, "No visible thing '" + id + "' on any map.");
            }
            return thing;
        }

        // On the map given, else on any.
        internal static Zone FindZone(Map map, string id)
        {
            return Maps(map).Select(each => ZoneReadService.FindZone(each, id)).FirstOrDefault(found => found != null && found.Cells.Count > 0);
        }

        // On the map given, else the map shown first and then the others.
        internal static Thing FindThing(Map map, string id)
        {
            return Maps(map).Select(each => Visible(each, id)).FirstOrDefault(found => found != null);
        }

        private static IEnumerable<Map> Maps(Map map)
        {
            IEnumerable<Map> maps = map != null ? new[] { map } : new[] { Find.CurrentMap }.Concat(Find.Maps.Where(each => each != Find.CurrentMap));
            return maps.Where(each => each != null);
        }

        private static Thing Visible(Map map, string id)
        {
            return map.listerThings.AllThings.FirstOrDefault(each => each.Spawned && !each.Position.Fogged(map) && each.HasId(id));
        }

        // Returns the zoom size the camera goes to.
        private static float Move(Focus focus, FocusCameraBody body)
        {
            CameraFollow.OnFocus(focus.Target);
            return Travel(focus.Map, focus.Cell.ToVector3Shifted(), SizeFor(body.Zoom), body.Motion, body.Seconds);
        }

        // The size for a zoom level, or null when none is asked for.
        internal static float? SizeFor(string zoom)
        {
            CameraMapConfig config = Find.CameraDriver.config;
            return zoom == null ? (float?)null : CameraZoom.Size(zoom, config.sizeRange.min, config.sizeRange.max);
        }

        // Returns the zoom size the camera goes to: the one asked for, or the one it has once the map is shown.
        internal static float Travel(Map map, Vector3 to, float? asked, string motion, float? longest)
        {
            bool switched = Show(map);
            float size = asked ?? Find.CameraDriver.RootSize;
            Vector3 target = InsideEdge(to, map.Size);
            float seconds = switched || motion == Cut ? 0f : PanSeconds(longest ?? DefaultPanSeconds, Distance(target));
            CameraWatch.Expect(new CameraView(map.uniqueID, target.x, target.z, size), seconds, Time.realtimeSinceStartup);
            if (seconds > 0f)
            {
                // The duration passed is the full-distance one; the game scales it the same way.
                Find.CameraDriver.PanToMapLocAndSize(target, size, longest ?? DefaultPanSeconds);
                return size;
            }
            Find.CameraDriver.SetRootPosAndSize(target, size);
            return size;
        }

        // Where the game will keep the camera, so an edge cell does not look like the player's move.
        internal static Vector3 InsideEdge(Vector3 target, IntVec3 mapSize)
        {
            target.x = Mathf.Clamp(target.x, MapEdgeMargin, mapSize.x - MapEdgeMargin);
            target.z = Mathf.Clamp(target.z, MapEdgeMargin, mapSize.z - MapEdgeMargin);
            return target;
        }

        // Shows the map from the world view or another map, as the game's jumps do.
        private static bool Show(Map map)
        {
            bool fromWorld = CameraJumper.TryHideWorld();
            if (Find.CurrentMap == map)
            {
                return fromWorld;
            }
            Current.Game.CurrentMap = map;
            return true;
        }

        private static float Distance(Vector3 target)
        {
            CameraView? view = CameraWatch.Current();
            return view.HasValue ? Vector2.Distance(new Vector2(view.Value.X, view.Value.Z), new Vector2(target.x, target.z)) : FullPanCells;
        }

        private static Dictionary<string, object> Reply(Focus focus, string motion, float size, CameraView? previous)
        {
            CameraMapConfig config = Find.CameraDriver.config;
            Dictionary<string, object> data = Dto.Obj(
                Dto.Field("moved", true),
                Dto.Field("mapId", focus.Map.uniqueID.ToString()),
                Dto.Field("x", focus.Cell.x),
                Dto.Field("z", focus.Cell.z),
                Dto.Field("zoom", CameraZoom.Level(size, config.sizeRange.min, config.sizeRange.max)),
                Dto.Field("motion", motion == Cut ? Cut : Pan));
            if (focus.Target != null)
            {
                Thing thing = focus.Target as Thing;
                data["targetId"] = thing == null ? ZoneReadService.ZoneId(focus.Map, (Zone)focus.Target) : ReadUtil.ThingId(thing);
                data["label"] = focus.Label;
            }
            if (previous.HasValue)
            {
                data["previous"] = View(previous.Value, config);
            }
            return data;
        }

        private static Dictionary<string, object> View(CameraView view, CameraMapConfig config)
        {
            return Dto.Obj(
                Dto.Field("mapId", view.MapId.ToString()),
                Dto.Field("x", (int)view.X),
                Dto.Field("z", (int)view.Z),
                Dto.Field("zoom", CameraZoom.Level(view.Size, config.sizeRange.min, config.sizeRange.max)));
        }

        // What the camera was turned to: the map it is on, null in the world view, and the thing, zone or
        // world object, null for a bare cell.
        internal sealed class Sight
        {
            public readonly Map Map;
            public readonly object Target;
            public readonly Dictionary<string, object> Reply;

            public Sight(Map map, object target, Dictionary<string, object> reply)
            {
                Map = map;
                Target = target;
                Reply = reply;
            }
        }

        private sealed class Focus
        {
            public readonly Map Map;
            public readonly IntVec3 Cell;
            // The thing or zone looked at; null for a bare cell.
            public readonly object Target;
            public readonly string Label;

            public Focus(Map map, IntVec3 cell, object target, string label)
            {
                Map = map;
                Cell = cell;
                Target = target;
                Label = label;
            }
        }

        [DataContract]
        internal class FocusCameraBody
        {
            [DataMember(Name = "mapId")]
            public string MapId { get; set; }

            [DataMember(Name = "targetId")]
            public string TargetId { get; set; }

            [DataMember(Name = "worldObjectId")]
            public int? WorldObjectId { get; set; }

            [DataMember(Name = "x")]
            public int? X { get; set; }

            [DataMember(Name = "z")]
            public int? Z { get; set; }

            [DataMember(Name = "zoom")]
            public string Zoom { get; set; }

            [DataMember(Name = "motion")]
            public string Motion { get; set; }

            [DataMember(Name = "seconds")]
            public float? Seconds { get; set; }

            [DataMember(Name = "inspect")]
            public string Inspect { get; set; }
        }
    }
}
