using System;
using System.Runtime.Serialization;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Read;
using RiMCP.Shared;
using UnityEngine;
using Verse;

namespace RiMCP.Command
{
    // Hides the game's interface for viewers for a short while, with the game's own screenshot mode,
    // and always brings it back: when the time is up, at the player's first key or click, when a
    // window stops the clock, and when another game is loaded.
    internal static class CleanShot
    {
        private static float? until;
        private static Game game;

        public static void Update()
        {
            if (!until.HasValue)
            {
                return;
            }
            // The player's own key for it flips the mode right after this, and a gravship's cutscene ends
            // it itself, so from here it is theirs.
            if (KeyBindingDefOf.ToggleScreenshotMode.JustPressed || WorldComponent_GravshipController.CutsceneInProgress)
            {
                Forget();
                return;
            }
            bool sameGame = Current.Game == game && Current.ProgramState == ProgramState.Playing;
            bool needed = Input.anyKeyDown || sameGame && Find.WindowStack.WindowsForcePause;
            if (Over(until.Value - Time.realtimeSinceStartup, sameGame, needed))
            {
                Restore();
            }
        }

        internal static bool Over(float secondsLeft, bool sameGame, bool interfaceNeeded)
        {
            return secondsLeft <= 0f || !sameGame || interfaceNeeded;
        }

        private static void Forget()
        {
            until = null;
            game = null;
        }

        private static void Restore()
        {
            Forget();
            if (Find.UIRoot != null)
            {
                Find.ScreenshotModeHandler.Active = false;
            }
        }

        public static BridgeResponse HideInterface(BridgeRequest request, RouteMatch route)
        {
            HideInterfaceBody body = CommandUtil.ReadBody<HideInterfaceBody>(request);
            Validate(body);
            CameraCommandService.RequireGame();
            if (body.Show)
            {
                return ShowNow();
            }
            string reason = Refusal(Find.ScreenshotModeHandler.Active && !until.HasValue, Find.WindowStack.WindowsForcePause);
            if (reason != null)
            {
                return Reply(reason);
            }
            game = Current.Game;
            until = Time.realtimeSinceStartup + (body.Seconds ?? CleanShotShape.DefaultSeconds);
            Find.ScreenshotModeHandler.Active = true;
            return Reply(null);
        }

        // The player's own screenshot mode is theirs to end.
        internal static string Refusal(bool playersOwn, bool windowWaiting)
        {
            if (playersOwn)
            {
                return "The player has already hidden the interface.";
            }
            return windowWaiting ? "A window is waiting for an answer, and hiding the interface would hide it." : null;
        }

        private static BridgeResponse ShowNow()
        {
            if (!until.HasValue)
            {
                return Reply(Find.ScreenshotModeHandler.Active ? "The player hid the interface, so it is theirs to bring back." : null);
            }
            Restore();
            return Reply(null);
        }

        private static BridgeResponse Reply(string reason)
        {
            float? left = until.HasValue ? until.Value - Time.realtimeSinceStartup : (float?)null;
            return CommandEnvelope.Ok(CommandUtil.ContextFor(null), false, Dto.Obj(
                Dto.Field("hidden", Find.ScreenshotModeHandler.Active),
                Dto.Field("backInSeconds", left.HasValue ? (object)(int)Math.Ceiling(left.Value) : null),
                Dto.Field("reason", reason)));
        }

        internal static void Validate(HideInterfaceBody body)
        {
            if (body.Seconds.HasValue && (body.Show || body.Seconds.Value < 1 || body.Seconds.Value > CleanShotShape.MaxSeconds))
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'seconds' must be from 1 to " + CleanShotShape.MaxSeconds + ", and is not given with show: true.");
            }
        }

        [DataContract]
        internal sealed class HideInterfaceBody
        {
            [DataMember(Name = "seconds")]
            public int? Seconds { get; set; }

            [DataMember(Name = "show")]
            public bool Show { get; set; }
        }
    }
}
