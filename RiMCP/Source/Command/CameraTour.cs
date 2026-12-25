using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;
using RimWorld;
using RimWorld.Planet;
using RiMCP.Bridge;
using RiMCP.Read;
using RiMCP.Shared;
using RiMCP.UI;
using UnityEngine;
using Verse;

namespace RiMCP.Command
{
    // play_tour: shows viewers a list of places one after another, each as focus_camera shows it, with a
    // caption and a hold. A pawn or world object is followed while it is held.
    // Why: docs/DESIGN.md#tours
    internal static class CameraTour
    {
        private const string Stopped = "stopped";
        private const string Replaced = "replaced";
        private const string Refocused = "focusCamera";

        private static Tour active;
        private static Dictionary<string, object> ended;
        private static float endedAt;

        public static void Update()
        {
            if (active == null || LongEventHandler.AnyEventNowOrWaiting)
            {
                return;
            }
            float now = Time.realtimeSinceStartup;
            string reason = active.Step(now);
            if (reason != null)
            {
                End(reason, now);
            }
        }

        // focus_camera or follow_camera has taken the camera for something else.
        public static void Interrupt()
        {
            if (active != null)
            {
                End(Refocused, Time.realtimeSinceStartup);
            }
        }

        private static void End(string reason, float now)
        {
            Tour over = active;
            active = null;
            ended = over.Close(reason, reason == Stopped, now);
            endedAt = now;
        }

        // The tour going on, or how the last one ended; null when there has been none.
        public static Dictionary<string, object> Describe(float now)
        {
            if (active != null)
            {
                return active.Describe(now);
            }
            if (ended == null)
            {
                return null;
            }
            return new Dictionary<string, object>(ended) { ["endedSecondsAgo"] = (int)(now - endedAt) };
        }

        public static BridgeResponse Play(BridgeRequest request, RouteMatch route)
        {
            TourBody body = CommandUtil.ReadBody<TourBody>(request);
            TourRules.Validate(body);
            CameraCommandService.RequireGame();
            float now = Time.realtimeSinceStartup;
            if (body.Stop && active != null)
            {
                End(Stopped, now);
            }
            if (body.Shots == null)
            {
                return CommandEnvelope.Ok(CommandUtil.ContextFor(null), false, Describe(now) ?? Dto.Obj(Dto.Field("playing", false)));
            }
            float? hold = CameraWatch.HoldRemaining(now);
            if (hold.HasValue)
            {
                return CommandEnvelope.Ok(CommandUtil.ContextFor(null), false, CameraCommandService.Held(hold.Value));
            }
            Start(body.Shots, request.Client ?? CaptionCommandService.Unnamed, now);
            Dictionary<string, object> reply = Describe(now);
            string silent = body.Shots.Any(shot => shot.Caption != null) ? CaptionCommandService.Refusal() : null;
            if (silent != null)
            {
                reply["captionsHidden"] = silent;
            }
            return CommandEnvelope.Ok(CommandUtil.ContextFor(null), false, reply);
        }

        // Every target is looked up first, so a wrong id is refused before the camera moves.
        private static void Start(ShotBody[] shots, string who, float now)
        {
            TourRules.PlaceCells(shots, Find.CurrentMap?.uniqueID.ToString(CultureInfo.InvariantCulture));
            TourRules.ForEach(shots, CameraCommandService.RequireTarget);
            if (active != null)
            {
                End(Replaced, now);
            }
            active = new Tour(shots, who);
            Update();
        }
    }

    internal static class TourRules
    {
        public static void Validate(TourBody body)
        {
            if (body.Shots != null && body.Stop)
            {
                throw new CommandException(HttpStatus.BadRequest, "Give shots, or stop: true, but not both.");
            }
            if (body.Shots == null)
            {
                return;
            }
            if (body.Shots.Length == 0 || body.Shots.Length > TourShape.MaxShots)
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'shots' takes from 1 to " + TourShape.MaxShots + ".");
            }
            ForEach(body.Shots, ValidateShot);
        }

        private static void ValidateShot(ShotBody shot)
        {
            if (shot == null)
            {
                throw new CommandException(HttpStatus.BadRequest, "Give one of targetId, x and z, or worldObjectId.");
            }
            if (CameraCommandService.IsCloseOnly(shot))
            {
                throw new CommandException(HttpStatus.BadRequest, "A tour closes the tabs it opens by itself, so leave out a shot that only closes one.");
            }
            CameraCommandService.Validate(shot);
            if (shot.Hold.HasValue && (shot.Hold.Value < TourShape.MinHold || shot.Hold.Value > TourShape.MaxHold))
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'hold' must be from " + TourShape.MinHold + " to " + TourShape.MaxHold + ".");
            }
            if (shot.Caption != null && (shot.Caption.Trim().Length == 0 || shot.Caption.Length > CaptionShape.MaxLength))
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'caption' must be from 1 to " + CaptionShape.MaxLength + " characters.");
            }
        }

        // A cell shot that names no map means the one shown now, not the one an earlier shot will leave open.
        public static void PlaceCells(ShotBody[] shots, string shownMapId)
        {
            foreach (ShotBody shot in shots.Where(shot => shot.X.HasValue && string.IsNullOrWhiteSpace(shot.MapId)))
            {
                shot.MapId = shownMapId;
            }
        }

        // Runs a check on every shot, and says which shot a refusal is about.
        public static void ForEach(ShotBody[] shots, Action<ShotBody> check)
        {
            for (int index = 0; index < shots.Length; index++)
            {
                InShot(index, shots[index], check);
            }
        }

        private static void InShot(int index, ShotBody shot, Action<ShotBody> check)
        {
            try
            {
                check(shot);
            }
            catch (BridgeException refusal)
            {
                throw new CommandException(refusal.StatusCode, "shots[" + index + "]: " + refusal.Message);
            }
        }

        public static float Hold(ShotBody shot)
        {
            return shot.Hold ?? TourShape.DefaultHold;
        }

        // The longest the shots from this one on can take: a short pan takes less than its seconds.
        public static float Longest(ShotBody[] shots, int from)
        {
            return shots.Skip(from).Sum(shot => Hold(shot) + (shot.Motion == CameraCommandService.Cut ? 0f : shot.Seconds ?? CameraCommandService.DefaultPanSeconds));
        }
    }

    // One tour as it plays.
    internal sealed class Tour
    {
        private const string Finished = "finished";
        private const string Reloaded = "anotherGame";

        private readonly Game game = Current.Game;
        private readonly ShotBody[] shots;
        private readonly string who;
        private readonly List<object> skipped = new List<object>();
        private int index = -1;
        private CameraCommandService.Sight sight;
        private FollowTarget follow;
        private float started;
        private float until;

        public Tour(ShotBody[] shots, string who)
        {
            this.shots = shots;
            this.who = who;
        }

        // Plays this frame, and gives why the tour is over, or null.
        public string Step(float now)
        {
            if (Current.Game != game || Current.ProgramState != ProgramState.Playing)
            {
                return Reloaded;
            }
            if (sight != null && Taken())
            {
                CameraWatch.PlayerMoved(now);
                return FollowTarget.Player;
            }
            return sight != null && now < until || Next(now) ? null : Finished;
        }

        // The player pans, zooms, or changes the map or view.
        private bool Taken()
        {
            bool elsewhere = sight.Map == null ? !WorldRendererUtility.WorldSelected : WorldRendererUtility.WorldSelected || Find.CurrentMap != sight.Map;
            return elsewhere || CameraTouch.Now() || CameraWatch.PlayerMovedSince(started);
        }

        // Shows the next shot that can still be shown; false when none is left.
        private bool Next(float now)
        {
            ClearPane();
            while (++index < shots.Length)
            {
                if (Shown(shots[index]))
                {
                    Hold(shots[index], now);
                    return true;
                }
            }
            return false;
        }

        // A target that died, left or went out of sight since the tour began is passed over, and so is a cell
        // on a map that has closed.
        private bool Shown(ShotBody shot)
        {
            try
            {
                sight = CameraCommandService.Look(shot);
                return true;
            }
            catch (BridgeException refusal)
            {
                skipped.Add(Dto.Obj(Dto.Field("shot", index + 1), Dto.Field("reason", refusal.Message)));
                return false;
            }
        }

        private void Hold(ShotBody shot, float now)
        {
            started = now;
            until = now + CameraWatch.ArrivesIn(now) + TourRules.Hold(shot);
            follow = Follow(now);
            if (follow != null)
            {
                CameraFollow.Begin(follow, now);
            }
            if (shot.Caption != null && CaptionCommandService.Refusal() == null)
            {
                CaptionStrip.Set(who, shot.Caption.Trim(), until - now, now);
            }
        }

        // Only what moves: a building or a cell stays where the camera was put.
        private FollowTarget Follow(float now)
        {
            WorldObject worldObject = sight.Target as WorldObject;
            if (worldObject != null)
            {
                return new WorldFollow(worldObject);
            }
            Pawn pawn = sight.Target as Pawn;
            return pawn == null ? null : new MapFollow(sight.Map, new List<Thing> { pawn }, now);
        }

        // Closes the inspect pane a shot opened, unless the player has since selected something else.
        private void ClearPane()
        {
            if (sight?.Target != null && shots[index].Inspect != null && CameraInspect.Showing(sight.Target))
            {
                CameraInspect.Close();
            }
        }

        // Lets go of the camera and says how the tour went. The pane is closed only when an agent stopped
        // the tour: what the player or another call has taken over is left as it is.
        public Dictionary<string, object> Close(string reason, bool closePane, float now)
        {
            Dictionary<string, object> dto = Progress();
            dto["playing"] = false;
            dto["reason"] = reason;
            CameraFollow.Release(follow);
            if (index < shots.Length)
            {
                ClearCaption(shots[index].Caption, now);
            }
            if (closePane)
            {
                ClearPane();
            }
            return dto;
        }

        // Unless the same agent has put up another since.
        private void ClearCaption(string caption, float now)
        {
            if (caption != null && CaptionStrip.Shown(now).Any(shown => shown.Who == who && shown.Text == caption.Trim()))
            {
                CaptionStrip.Clear(who);
            }
        }

        public Dictionary<string, object> Describe(float now)
        {
            Dictionary<string, object> dto = Progress();
            dto["playing"] = true;
            if (sight != null && sight.Reply.TryGetValue("label", out object label))
            {
                dto["label"] = label;
            }
            dto["shotSecondsLeft"] = (int)Math.Ceiling(Math.Max(0f, until - now));
            dto["tourSecondsLeftAtMost"] = (int)Math.Ceiling(Math.Max(0f, until - now) + TourRules.Longest(shots, index + 1));
            return dto;
        }

        private Dictionary<string, object> Progress()
        {
            return Dto.Obj(
                Dto.Field("shot", Math.Min(index + 1, shots.Length)),
                Dto.Field("of", shots.Length),
                Dto.Field("by", who),
                Dto.Field("skipped", skipped.Count == 0 ? null : skipped.ToArray()));
        }
    }

    // The player's hands on the camera controls, seen even while a pan would hide the movement.
    internal static class CameraTouch
    {
        private const int DragButton = 2;

        public static bool Now()
        {
            return Input.GetMouseButton(DragButton) || Keys().Any(key => key.IsDown) || Input.mouseScrollDelta.y != 0f && !OverWindow();
        }

        private static IEnumerable<KeyBindingDef> Keys()
        {
            yield return KeyBindingDefOf.MapDolly_Up;
            yield return KeyBindingDefOf.MapDolly_Down;
            yield return KeyBindingDefOf.MapDolly_Left;
            yield return KeyBindingDefOf.MapDolly_Right;
            yield return KeyBindingDefOf.MapZoom_In;
            yield return KeyBindingDefOf.MapZoom_Out;
        }

        // The wheel scrolls a list there, not the camera.
        private static bool OverWindow()
        {
            return Find.WindowStack.GetWindowAt(Verse.UI.MousePositionOnUIInverted) != null;
        }
    }

    [DataContract]
    internal sealed class TourBody
    {
        [DataMember(Name = "shots")]
        public ShotBody[] Shots { get; set; }

        [DataMember(Name = "stop")]
        public bool Stop { get; set; }
    }

    // What focus_camera takes, with how long to stay and what to say.
    [DataContract]
    [SuppressMessage("Performance", "CA1812", Justification = "The JSON reader creates the shots of a TourBody.")]
    internal sealed class ShotBody : CameraCommandService.FocusCameraBody
    {
        [DataMember(Name = "hold")]
        public float? Hold { get; set; }

        [DataMember(Name = "caption")]
        public string Caption { get; set; }
    }
}
