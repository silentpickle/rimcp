using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RiMCP.Read;
using RiMCP.Util;
using Verse;

namespace RiMCP.Command
{
    // Options and buttons that go on to ask for a target, such as whom to dress or who should hack.
    // AimedPress gives them the aim; this says which are known to ask, hears what the game says about
    // the aim, and decides whether the option was refused. Why: docs/DESIGN.md#options-that-ask-for-a-target
    internal static class AimedOptions
    {
        public const string Given = "given";
        public const string Refused = "refused";
        private const string NothingTaken = "The pawn took no new job for this target and the game did not say why; it may already be doing it.";

        private static readonly FieldInfo LiveMessages = typeof(Messages).GetField("liveMessages", BindingFlags.Static | BindingFlags.NonPublic);

        // Menu providers, and types whose own option this is, that always ask. Others are found out
        // when chosen.
        private static readonly HashSet<string> AlwaysAsk = new HashSet<string>
        {
            "FloatMenuOptionProvider_DressOtherPawn",
            "FloatMenuOptionProvider_TransferEntity",
            "CompInteractableRocketswarmLauncher",
            "CompNociosphere",
            "CompPushable"
        };

        // Types whose own buttons ask who should do it, or where. A hint, like the list above.
        private static readonly HashSet<string> AskingButtons = new HashSet<string>
        {
            "Building_GravEngine",
            "Building_OutfitStand",
            "Building_VoidMonolith",
            "CompHackable",
            "CompHoldingPlatformTarget",
            "CompInteractable",
            "CompPlantable",
            "CompSealable",
            "CompUsable"
        };

        internal sealed class Said
        {
            public string Text;
            public bool Refuses;
        }

        public static bool Asks(string provider, string origin)
        {
            return AlwaysAsk.Contains(provider) || (origin != null && AlwaysAsk.Contains(origin));
        }

        public static bool ButtonAsks(string origin)
        {
            return AskingButtons.Contains(origin);
        }

        // What the game's own button for this says it will do, for an option that acts through a
        // thing's interaction, such as sending a nociosphere. The right-click option leaves it out.
        public static string Caution(Thing clicked, string origin)
        {
            Building_HoldingPlatform platform = clicked as Building_HoldingPlatform;
            ThingWithComps owner = platform != null && platform.HeldPawn != null ? platform.HeldPawn : clicked as ThingWithComps;
            CompInteractable acts = owner == null ? null : owner.AllComps.OfType<CompInteractable>().FirstOrDefault(comp => comp.GetType().Name == origin);
            string description = acts == null ? null : acts.Props.activateDescString;
            return string.IsNullOrEmpty(description) ? null : description.Formatted(owner.Named("THING")).Resolve().StripTags();
        }

        // Runs an action and returns the messages the game showed for it. The game does not repeat a
        // message that is still on screen, so those showing are set aside while it runs.
        public static List<Said> Hear(Action run)
        {
            List<Message> live = LiveMessages == null ? null : LiveMessages.GetValue(null) as List<Message>;
            if (live == null)
            {
                run();
                return new List<Said>();
            }
            List<Message> showing = live.ToList();
            live.Clear();
            try
            {
                run();
                return live.Select(message => new Said { Text = message.text.StripTags(), Refuses = message.def == MessageTypeDefOf.RejectInput }).ToList();
            }
            finally
            {
                live.InsertRange(0, showing.Where(old => live.All(message => message.text != old.text)));
            }
        }

        // The targeting row for an aim the game was given: refused when the game rejected it.
        public static Dictionary<string, object> Outcome(IEnumerable<Said> said, object target)
        {
            List<Said> all = said.ToList();
            string refusal = Refusals(all);
            return refusal != null
                ? Dto.Obj(Dto.Field("targeting", Refused), Dto.Field("reason", refusal))
                : Dto.Obj(Dto.Field("targeting", Given), Dto.Field("target", target), Dto.Field("gameSays", Joined(all)));
        }

        // What the game said no with, or null.
        public static string Refusals(IEnumerable<Said> said)
        {
            return Joined(said.Where(each => each.Refuses));
        }

        private static string Joined(IEnumerable<Said> said)
        {
            string text = string.Join(" ", said.Select(each => each.Text).ToArray());
            return text.Length == 0 ? null : text;
        }

        // Why a game option that asked for a target did nothing, or null when it went ahead. took is
        // whether the pawn got a job or the game opened a question.
        public static string Refusal(Dictionary<string, object> targeting, bool aimed, bool took, string caution)
        {
            if (targeting == null)
            {
                return null;
            }
            if ((targeting["targeting"] as string) != Given)
            {
                return targeting["reason"] + (aimed || caution == null ? "" : " " + caution);
            }
            return took ? null : NothingTaken;
        }
    }
}
