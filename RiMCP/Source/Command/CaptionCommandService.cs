using System;
using System.Linq;
using System.Runtime.Serialization;
using RiMCP.Bridge;
using RiMCP.Read;
using RiMCP.Shared;
using RiMCP.UI;
using UnityEngine;
using Verse;

namespace RiMCP.Command
{
    // set_caption: an agent's current plan as a subtitle for viewers, apart from tell_player's notes.
    internal static class CaptionCommandService
    {
        internal const string Unnamed = "An agent";

        public static BridgeResponse SetCaption(BridgeRequest request, RouteMatch route)
        {
            CaptionBody body = CommandUtil.ReadBody<CaptionBody>(request);
            string text = Validate(body);
            CameraCommandService.RequireGame();
            string who = request.Client ?? Unnamed;
            float now = Time.realtimeSinceStartup;
            if (body.Clear)
            {
                return Reply(CaptionStrip.Clear(who), null);
            }
            string refusal = Refusal();
            if (refusal != null)
            {
                return Reply(false, refusal);
            }
            CaptionStrip.Set(who, text, body.Seconds ?? CaptionShape.DefaultSeconds, now);
            return Reply(true, null);
        }

        // Why captions can't be seen now, or null.
        internal static string Refusal()
        {
            if (RiMCPMod.Settings != null && RiMCPMod.Settings.AgentMessages == AgentActivity.MessagesOff)
            {
                return "The player turned agent messages off in RimMCP settings.";
            }
            return AgentOverlay.Showing ? null : "The RimMCP button is hidden, and captions are drawn with it.";
        }

        // The text to show, or null when clearing.
        internal static string Validate(CaptionBody body)
        {
            string text = body.Text == null ? "" : body.Text.Trim();
            if (body.Clear == text.Length > 0)
            {
                throw new CommandException(HttpStatus.BadRequest, "Give text, or clear: true, but not both.");
            }
            if (text.Length > CaptionShape.MaxLength)
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'text' is " + text.Length + " characters; at most " + CaptionShape.MaxLength + ".");
            }
            if (body.Seconds.HasValue && (body.Seconds.Value < 1 || body.Seconds.Value > CaptionShape.MaxSeconds))
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'seconds' must be from 1 to " + CaptionShape.MaxSeconds + ".");
            }
            return body.Clear ? null : text;
        }

        private static BridgeResponse Reply(bool done, string reason)
        {
            object[] shown = CaptionStrip.Shown(Time.realtimeSinceStartup)
                .Select(caption => (object)Dto.Obj(Dto.Field("who", caption.Who), Dto.Field("text", caption.Text))).ToArray();
            return CommandEnvelope.Ok(CommandUtil.ContextFor(null), false, Dto.Obj(
                Dto.Field("done", done), Dto.Field("reason", reason), Dto.Field("captions", shown)));
        }

        [DataContract]
        internal sealed class CaptionBody
        {
            [DataMember(Name = "text")]
            public string Text { get; set; }

            [DataMember(Name = "seconds")]
            public int? Seconds { get; set; }

            [DataMember(Name = "clear")]
            public bool Clear { get; set; }
        }
    }
}
