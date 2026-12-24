using System.Runtime.Serialization;
using RiMCP.Bridge;
using RiMCP.Read;
using RiMCP.Shared;
using RiMCP.UI;
using Verse;

namespace RiMCP.Command
{
    // show_pawn_card: a small card about one person for viewers.
    internal static class PawnCardCommandService
    {
        public static BridgeResponse Show(BridgeRequest request, RouteMatch route)
        {
            PawnCardBody body = CommandUtil.ReadBody<PawnCardBody>(request);
            Validate(body);
            CameraCommandService.RequireGame();
            if (body.Hide)
            {
                return Reply(Dto.Obj(Dto.Field("shown", false), Dto.Field("wasShown", Window_PawnCard.Hide())));
            }
            Pawn pawn = CameraCommandService.RequireThing(body.PawnId) as Pawn;
            if (pawn == null || !pawn.RaceProps.Humanlike)
            {
                throw new CommandException(HttpStatus.BadRequest, "'" + body.PawnId + "' is not a person.");
            }
            Window_PawnCard.Show(pawn, body.Seconds ?? PawnCardShape.DefaultSeconds);
            return Reply(Dto.Obj(Dto.Field("shown", true), Dto.Field("lines", Window_PawnCard.Lines(pawn))));
        }

        internal static void Validate(PawnCardBody body)
        {
            if (body.Hide != string.IsNullOrEmpty(body.PawnId))
            {
                throw new CommandException(HttpStatus.BadRequest, "Give pawnId, or hide: true, but not both.");
            }
            if (body.Seconds.HasValue && (body.Seconds.Value < 1 || body.Seconds.Value > PawnCardShape.MaxSeconds))
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'seconds' must be from 1 to " + PawnCardShape.MaxSeconds + ".");
            }
        }

        private static BridgeResponse Reply(object data)
        {
            return CommandEnvelope.Ok(CommandUtil.ContextFor(null), false, data);
        }

        [DataContract]
        internal sealed class PawnCardBody
        {
            [DataMember(Name = "pawnId")]
            public string PawnId { get; set; }

            [DataMember(Name = "seconds")]
            public int? Seconds { get; set; }

            [DataMember(Name = "hide")]
            public bool Hide { get; set; }
        }
    }
}
