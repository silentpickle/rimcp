using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using RimWorld;
using RimWorld.Planet;
using RiMCP.Bridge;
using RiMCP.Read;
using RiMCP.Shared;
using RiMCP.Util;
using UnityEngine;
using Verse;

namespace RiMCP.Command
{
    internal static class FollowRules
    {
        // How fast the camera closes on its target: about two thirds of the way each 1/6 second.
        private const float Rate = 6f;
        private const float LongestFrame = 0.1f;
        // The camera is put in place every frame, so any more than rounding is the player's.
        private const float MapTolerance = 0.02f;
        private const float GroupMargin = 6f;
        private const float Half = 0.5f;

        public static float Share(float frameSeconds)
        {
            return 1f - (float)Math.Exp(-Rate * Math.Min(frameSeconds, LongestFrame));
        }

        public static bool Disturbed(CameraView placed, CameraView now)
        {
            return placed.MapId != now.MapId
                || Math.Abs(placed.X - now.X) > MapTolerance
                || Math.Abs(placed.Z - now.Z) > MapTolerance
                || Math.Abs(placed.Size - now.Size) > MapTolerance;
        }

        // The zoom size that shows a group this wide and tall, with room around it.
        public static float FitSize(float width, float height, float aspect, float min, float max)
        {
            float size = Math.Max(height, width / aspect) * Half + GroupMargin;
            return Math.Max(min, Math.Min(max, size));
        }
    }

    // What the camera is following. Step moves it for this frame and gives why to stop, or null.
    internal abstract class FollowTarget
    {
        public const string Player = "player";
        public const string Gone = "gone";

        public string Label;

        public abstract string Step(float now);

        public abstract Dictionary<string, object> Describe();

        // A focus_camera on what is already followed moves the camera and lets the follow go on.
        public virtual bool Keeps(object target)
        {
            return false;
        }
    }

    internal sealed class MapFollow : FollowTarget
    {
        private readonly Map map;
        private readonly List<Thing> things;
        private readonly float started;
        private CameraView? placed;

        public MapFollow(Map map, List<Thing> things, float started)
        {
            this.map = map;
            this.things = things;
            this.started = started;
            Label = string.Join(", ", things.Select(thing => thing.LabelShortCap.StripTags()).ToArray());
        }

        public override string Step(float now)
        {
            CameraView? current = CameraWatch.Current();
            if (!current.HasValue || Find.CurrentMap != map || WorldRendererUtility.WorldSelected || CameraWatch.PlayerMovedSince(started))
            {
                return Player;
            }
            List<Vector3> spots = Spots(map, things);
            if (spots.Count == 0)
            {
                return Gone;
            }
            if (!CameraWatch.Settled(now))
            {
                return null;
            }
            if (placed.HasValue && FollowRules.Disturbed(placed.Value, current.Value))
            {
                return Player;
            }
            Place(current.Value, CameraCommandService.InsideEdge(Middle(spots), map.Size));
            return null;
        }

        private void Place(CameraView from, Vector3 target)
        {
            float share = FollowRules.Share(Time.unscaledDeltaTime);
            Vector3 next = new Vector3(from.X + (target.x - from.X) * share, 0f, from.Z + (target.z - from.Z) * share);
            // Not SetRootPosAndSize: that also throws away the player's drag, so they could never take over.
            Find.CameraDriver.JumpToCurrentMapLoc(next);
            placed = new CameraView(map.uniqueID, next.x, next.z, from.Size);
            CameraWatch.Track(placed.Value);
        }

        public override bool Keeps(object target)
        {
            if (things.Count != 1 || things[0] != target)
            {
                return false;
            }
            placed = null;
            return true;
        }

        public override Dictionary<string, object> Describe()
        {
            return Dto.Obj(Dto.Field("targetIds", things.Select(ReadUtil.ThingId).ToArray()), Dto.Field("label", Label));
        }

        // Where each one still in sight on this map is drawn. One being carried, or dead, is where
        // its carrier or corpse is.
        public static List<Vector3> Spots(Map map, List<Thing> things)
        {
            return things.Select(thing => thing.SpawnedParentOrMe).Where(shown => shown != null && InSight(shown, map)).Select(shown => shown.DrawPos).ToList();
        }

        private static bool InSight(Thing thing, Map map)
        {
            Pawn pawn = thing as Pawn;
            return thing.Map == map && !thing.Position.Fogged(map) && (pawn == null || !pawn.IsHiddenFromPlayer());
        }

        public static Vector3 Middle(List<Vector3> spots)
        {
            return new Vector3(spots.Average(spot => spot.x), 0f, spots.Average(spot => spot.z));
        }
    }

    internal sealed class WorldFollow : FollowTarget
    {
        // On a unit sphere: about 0.03 degrees, above rounding and below a frame of the player's turn.
        private const float TurnTolerance = 0.0005f;
        private const float AltitudeTolerance = 0.1f;

        private readonly WorldObject target;
        private Vector3? look;
        private float altitude;

        public WorldFollow(WorldObject target)
        {
            this.target = target;
            Label = target.LabelCap.StripTags();
        }

        public override string Step(float now)
        {
            WorldCameraDriver camera = Find.WorldCameraDriver;
            if (!WorldRendererUtility.WorldSelected || look.HasValue && Turned(camera))
            {
                return Player;
            }
            if (!Find.WorldObjects.AllWorldObjects.Contains(target))
            {
                return Gone;
            }
            camera.JumpTo(target.DrawPos);
            look = camera.CurrentlyLookingAtPointOnSphere;
            altitude = camera.altitude;
            return null;
        }

        private bool Turned(WorldCameraDriver camera)
        {
            return Vector3.Distance(look.Value, camera.CurrentlyLookingAtPointOnSphere) > TurnTolerance
                || Math.Abs(altitude - camera.altitude) > AltitudeTolerance;
        }

        public override bool Keeps(object focused)
        {
            look = null;
            return focused == target;
        }

        public override Dictionary<string, object> Describe()
        {
            return Dto.Obj(Dto.Field("worldObjectId", target.ID), Dto.Field("label", Label));
        }
    }

    // Keeps the camera on a target until it is stopped, the target is gone or the player takes over.
    internal static class CameraFollow
    {
        private const string Stopped = "stopped";
        private const string Refocused = "focusCamera";
        private const string Reloaded = "anotherGame";

        private static FollowTarget active;
        private static Game game;
        private static float startedAt;
        private static Dictionary<string, object> ended;
        private static float endedAt;

        public static void Update()
        {
            // While the game loads or saves it doesn't move its camera, so neither do we.
            if (active == null || LongEventHandler.ShouldWaitForEvent)
            {
                return;
            }
            float now = Time.realtimeSinceStartup;
            string reason = Current.Game != game || Current.ProgramState != ProgramState.Playing ? Reloaded : active.Step(now);
            if (reason == FollowTarget.Player)
            {
                CameraWatch.PlayerMoved(now);
            }
            if (reason != null)
            {
                End(reason, now);
            }
        }

        // focus_camera takes the camera elsewhere, unless it looks at the one already followed.
        public static void OnFocus(object target)
        {
            if (active != null && !active.Keeps(target))
            {
                End(Refocused, Time.realtimeSinceStartup);
            }
        }

        // Ends this follow if it is the one still going.
        public static void Release(FollowTarget target)
        {
            if (active != null && active == target)
            {
                End(Stopped, Time.realtimeSinceStartup);
            }
        }

        private static void End(string reason, float now)
        {
            ended = active.Describe();
            ended["reason"] = reason;
            endedAt = now;
            active = null;
            game = null;
        }

        // What is followed now, or how the last follow ended; null when there has been none.
        public static Dictionary<string, object> Describe(float now)
        {
            if (active != null)
            {
                Dictionary<string, object> following = active.Describe();
                following["following"] = true;
                following["seconds"] = (int)(now - startedAt);
                return following;
            }
            if (ended == null)
            {
                return null;
            }
            Dictionary<string, object> last = new Dictionary<string, object>(ended);
            last["following"] = false;
            last["endedSecondsAgo"] = (int)(now - endedAt);
            return last;
        }

        public static BridgeResponse Follow(BridgeRequest request, RouteMatch route)
        {
            FollowCameraBody body = CommandUtil.ReadBody<FollowCameraBody>(request);
            Validate(body);
            CameraCommandService.RequireGame();
            float now = Time.realtimeSinceStartup;
            if (body.Stop)
            {
                return Stop(now);
            }
            float? hold = CameraWatch.HoldRemaining(now);
            if (hold.HasValue)
            {
                return CommandEnvelope.Ok(CommandUtil.ContextFor(null), false, CameraCommandService.Held(hold.Value));
            }
            FollowTarget target = body.WorldObjectId.HasValue ? (FollowTarget)StartWorld(body.WorldObjectId.Value) : StartMap(body, now);
            CameraTour.Interrupt();
            Begin(target, now);
            return CommandEnvelope.Ok(CommandUtil.ContextFor(null), false, Describe(now));
        }

        private static BridgeResponse Stop(float now)
        {
            if (active != null)
            {
                End(Stopped, now);
            }
            return CommandEnvelope.Ok(CommandUtil.ContextFor(null), false, Describe(now) ?? Dto.Obj(Dto.Field("following", false)));
        }

        internal static void Begin(FollowTarget target, float now)
        {
            active = target;
            game = Current.Game;
            startedAt = now;
        }

        internal static void Validate(FollowCameraBody body)
        {
            bool things = body.TargetIds != null && body.TargetIds.Length > 0;
            int given = new[] { things, body.WorldObjectId.HasValue, body.Stop }.Count(each => each);
            if (given != 1)
            {
                throw new CommandException(HttpStatus.BadRequest, "Give one of targetIds, worldObjectId, or stop: true.");
            }
            if (things && body.TargetIds.Length > FollowShape.MaxTargets)
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'targetIds' takes up to " + FollowShape.MaxTargets + ".");
            }
            CameraCommandService.ValidateZoom(body.Zoom);
        }

        private static WorldFollow StartWorld(int id)
        {
            WorldObject target = CameraCommandService.WorldTarget(id);
            CameraCommandService.ShowWorld(target);
            return new WorldFollow(target);
        }

        private static MapFollow StartMap(FollowCameraBody body, float now)
        {
            List<Thing> things = body.TargetIds.Distinct().Select(CameraCommandService.RequireThing).ToList();
            Map map = things[0].Map;
            Thing elsewhere = things.FirstOrDefault(thing => thing.Map != map);
            if (elsewhere != null)
            {
                throw new CommandException(HttpStatus.BadRequest, elsewhere.LabelShortCap.StripTags() + " is on another map; a group must be on one map.");
            }
            List<Vector3> spots = things.Select(thing => thing.DrawPos).ToList();
            CameraCommandService.Travel(map, MapFollow.Middle(spots), StartSize(body.Zoom, spots), null, null);
            return new MapFollow(map, things, now);
        }

        // A group with no zoom given is shown whole.
        private static float? StartSize(string zoom, List<Vector3> spots)
        {
            if (zoom != null || spots.Count == 1)
            {
                return CameraCommandService.SizeFor(zoom);
            }
            FloatRange range = Find.CameraDriver.config.sizeRange;
            float width = spots.Max(spot => spot.x) - spots.Min(spot => spot.x);
            float height = spots.Max(spot => spot.z) - spots.Min(spot => spot.z);
            return FollowRules.FitSize(width, height, (float)Verse.UI.screenWidth / Verse.UI.screenHeight, range.min, range.max);
        }

        [DataContract]
        internal sealed class FollowCameraBody
        {
            [DataMember(Name = "targetIds")]
            public string[] TargetIds { get; set; }

            [DataMember(Name = "worldObjectId")]
            public int? WorldObjectId { get; set; }

            [DataMember(Name = "zoom")]
            public string Zoom { get; set; }

            [DataMember(Name = "stop")]
            public bool Stop { get; set; }
        }
    }
}
