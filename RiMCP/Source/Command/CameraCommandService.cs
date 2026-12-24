using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using RiMCP.Bridge;
using RiMCP.Read;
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
            if (expected.HasValue && Moved(expected.Value, current))
            {
                lastPlayerMove = now;
            }
            expected = current;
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
            if (Current.Game == null || Current.ProgramState != ProgramState.Playing || Find.CameraDriver == null)
            {
                throw new CommandException(HttpStatus.Conflict, "No game is loaded; the camera moves on a map in game.");
            }
            if (IsCloseOnly(body))
            {
                return CommandEnvelope.Ok(CommandUtil.ContextFor(null), false, CloseOnly());
            }
            float? hold = CameraWatch.HoldRemaining(Time.realtimeSinceStartup);
            if (hold.HasValue)
            {
                return CommandEnvelope.Ok(CommandUtil.ContextFor(null), false, Held(hold.Value));
            }
            Focus focus = Resolve(body);
            CameraView? previous = CameraWatch.Current();
            float size = Move(focus, body);
            Dictionary<string, object> reply = Reply(focus, body.Motion, size, previous);
            if (body.Inspect != null)
            {
                reply["inspect"] = CameraInspect.Show(focus.Thing, body.Inspect);
            }
            return CommandEnvelope.Ok(CommandUtil.ContextFor(focus.Map.uniqueID.ToString()), false, reply);
        }

        // inspect none with nothing to look at: close the pane, camera untouched.
        // It ignores the player's hold, since the camera does not move.
        internal static bool IsCloseOnly(FocusCameraBody body)
        {
            return body.Inspect == CameraInspect.None && string.IsNullOrEmpty(body.TargetId)
                && !body.X.HasValue && !body.Z.HasValue;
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
            bool hasCell = body.X.HasValue || body.Z.HasValue;
            if (body.X.HasValue != body.Z.HasValue)
            {
                throw new CommandException(HttpStatus.BadRequest, "Give both x and z for a cell.");
            }
            if (hasCell == !string.IsNullOrEmpty(body.TargetId))
            {
                throw new CommandException(HttpStatus.BadRequest, "Give targetId, or x and z, but not both.");
            }
            if (body.Motion != null && body.Motion != Pan && body.Motion != Cut)
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'motion' must be pan or cut.");
            }
            if (body.Zoom != null && !CameraZoom.Levels.Contains(body.Zoom))
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'zoom' must be one of " + string.Join(", ", CameraZoom.Levels) + ".");
            }
            CameraInspect.Validate(body.Inspect, body.TargetId);
            if (body.Seconds.HasValue && (body.Seconds.Value < 0f || body.Seconds.Value > MaxPanSeconds))
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'seconds' must be from 0 to " + MaxPanSeconds + ".");
            }
        }

        // The pan's duration as the game scales it: shorter for short distances.
        internal static float PanSeconds(float seconds, float distance)
        {
            return GenMath.LerpDoubleClamped(0f, FullPanCells, 0f, seconds, distance);
        }

        private static Dictionary<string, object> Held(float remaining)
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
            return new Focus(thing.Map, thing.Position, thing);
        }

        private static Focus Cell(Map map, int x, int z)
        {
            IntVec3 cell = new IntVec3(x, 0, z);
            if (map == null || !cell.InBounds(map))
            {
                throw new CommandException(HttpStatus.BadRequest, "That cell is off the map.");
            }
            return new Focus(map, cell, null);
        }

        // On the map given, else the map shown first and then the others.
        private static Thing FindThing(Map map, string id)
        {
            IEnumerable<Map> maps = map != null ? new[] { map } : new[] { Find.CurrentMap }.Concat(Find.Maps.Where(each => each != Find.CurrentMap));
            Thing thing = maps.Where(each => each != null).Select(each => Visible(each, id)).FirstOrDefault(found => found != null);
            if (thing == null)
            {
                throw new CommandException(HttpStatus.NotFound, "No visible thing '" + id + "'" + (map == null ? " on any map." : " on map " + map.uniqueID + "."));
            }
            return thing;
        }

        private static Thing Visible(Map map, string id)
        {
            return map.listerThings.AllThings.FirstOrDefault(each => each.Spawned && !each.Position.Fogged(map) && each.HasId(id));
        }

        // Returns the zoom size the camera goes to.
        private static float Move(Focus focus, FocusCameraBody body)
        {
            bool switched = Show(focus.Map);
            CameraMapConfig config = Find.CameraDriver.config;
            float size = body.Zoom == null ? Find.CameraDriver.RootSize : CameraZoom.Size(body.Zoom, config.sizeRange.min, config.sizeRange.max);
            Vector3 target = InsideEdge(focus.Cell.ToVector3Shifted(), focus.Map.Size);
            float seconds = switched || body.Motion == Cut ? 0f : PanSeconds(body.Seconds ?? DefaultPanSeconds, Distance(target));
            CameraWatch.Expect(new CameraView(focus.Map.uniqueID, target.x, target.z, size), seconds, Time.realtimeSinceStartup);
            if (seconds > 0f)
            {
                // The duration passed is the full-distance one; the game scales it the same way.
                Find.CameraDriver.PanToMapLocAndSize(target, size, body.Seconds ?? DefaultPanSeconds);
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
            if (focus.Thing != null)
            {
                data["targetId"] = ReadUtil.ThingId(focus.Thing);
                data["label"] = focus.Thing.LabelShortCap.StripTags();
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

        private sealed class Focus
        {
            public readonly Map Map;
            public readonly IntVec3 Cell;
            public readonly Thing Thing;

            public Focus(Map map, IntVec3 cell, Thing thing)
            {
                Map = map;
                Cell = cell;
                Thing = thing;
            }
        }

        [DataContract]
        internal sealed class FocusCameraBody
        {
            [DataMember(Name = "mapId")]
            public string MapId { get; set; }

            [DataMember(Name = "targetId")]
            public string TargetId { get; set; }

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
