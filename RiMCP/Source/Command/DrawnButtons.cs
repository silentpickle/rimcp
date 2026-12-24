using System.Reflection;
using RimWorld;
using Verse;
using Verse.AI.Group;

namespace RiMCP.Command
{
    // The bestower's button works out whether it can be pressed only while it is drawn, which never
    // happens for an agent, so the same checks are made here with the game's own reasons.
    internal static class DrawnButtons
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly FieldInfo Job = typeof(Command_BestowerCeremony).GetField("job", Private);

        public static void Check(Verse.Command command)
        {
            LordJob_BestowingCeremony job = command is Command_BestowerCeremony ? Job?.GetValue(command) as LordJob_BestowingCeremony : null;
            string reason = job == null ? null : BestowingRefusal(job);
            if (reason != null)
            {
                command.Disable(reason);
            }
        }

        private static string BestowingRefusal(LordJob_BestowingCeremony job)
        {
            Pawn target = job.target;
            if (!JobDriver_BestowingCeremony.AnalyzeThroneRoom(job.bestower, target))
            {
                Faction faction = job.bestower.Faction;
                RoyalTitleDef title = target.royalty.GetTitleAwardedWhenUpdating(faction, target.royalty.GetFavor(faction));
                return "BestowingCeremonyThroneroomRequirementsNotSatisfiedShort".Translate(target.Named("PAWN"), title.label.Named("TITLE"));
            }
            if (!job.GetSpot().IsValid)
            {
                return "MessageBestowerUnreachable".Translate();
            }
            Lord lord = target.GetLord();
            if (lord == null)
            {
                return null;
            }
            return (lord.LordJob is LordJob_Ritual ? "CantStartRitualTargetIsAlreadyInRitual" : "MessageBestowingTargetIsBusy").Translate(target.LabelShort);
        }
    }
}
