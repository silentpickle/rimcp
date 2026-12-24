using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using RiMCP.Bridge;
using RiMCP.Read;
using RiMCP.Util;
using Verse;

namespace RiMCP.Command
{
    // set_pawn_assignment's kinds for the Prisoner and Slave tabs beyond the prisoner's main mode: a slave's
    // mode, the checkboxes under a prisoner's, and who a prisoner is converted to.
    internal static partial class PawnAssignmentCommandService
    {
        private static CommandResult SetSlaveInteraction(CommandContext context, string pawnId, SetPawnAssignmentBody body)
        {
            SlaveInteractionModeDef mode = CommandUtil.ResolveDef<SlaveInteractionModeDef>(body.InteractionModeDefName, "interactionModeDefName", "Slave interaction mode");
            Pawn slave = ResolveFor(context, pawnId, PawnSettingRules.SlaveInteraction);
            Attempt(slave, "slave interaction");
            SlaveInteractionModeDef previous = slave.guest.slaveInteractionMode;
            if (previous != mode)
            {
                RequireSlaveMode(slave, mode, body.Accept);
                slave.guest.slaveInteractionMode = mode;
            }
            Report(slave, "slave interaction", ReadUtil.DefLabel(mode), previous != mode);
            return new CommandResult(previous != mode, Dto.Obj(
                Dto.Field("assignmentKind", PawnSettingRules.SlaveInteraction),
                Dto.Field("pawn", CommandUtil.PawnSummary(slave)),
                Dto.Field("previousInteractionMode", CommandUtil.DefSummary(previous)),
                Dto.Field("interactionMode", CommandUtil.DefSummary(mode)),
                Dto.Field("warning", mode == SlaveInteractionModeDefOf.NoInteraction ? null : WardenWarning(slave.MapHeld, mode == SlaveInteractionModeDefOf.Execute, false))));
        }

        // The tab's own refusal and question, asked before the mode is set instead of after.
        private static void RequireSlaveMode(Pawn slave, SlaveInteractionModeDef mode, bool? accept)
        {
            if (mode == SlaveInteractionModeDefOf.Imprison
                && RestUtility.FindBedFor(slave, slave, checkSocialProperness: false, ignoreOtherReservations: false, GuestStatus.Prisoner) == null)
            {
                throw new CommandException(HttpStatus.Conflict, ("CannotImprison".Translate() + ": " + "NoPrisonerBed".Translate()).Resolve().StripTags() + ".");
            }
            if (mode != SlaveInteractionModeDefOf.Execute)
            {
                return;
            }
            Faction from = slave.SlaveFaction;
            Consent.Require(accept, from != null && !from.HostileTo(Faction.OfPlayer)
                ? "ExectueNeutralFactionSlave".Translate(slave.Named("PAWN"), from.Named("FACTION")).Resolve().StripTags()
                : ExecutionText(slave));
        }

        // The Banish button of the Bio card and of a caravan's tabs, for whoever they show it. The question is the
        // game's own: what the pawn takes along, who minds, and whether it would be left to die.
        private static CommandResult Banish(CommandContext context, string pawnId, SetPawnAssignmentBody body)
        {
            Pawn pawn = ResolveFor(context, pawnId, PawnSettingRules.Banish);
            string name = AgentLog.Name(pawn);
            AgentLog.About("Banish " + name, pawn);
            Consent.Require(body.Accept, GameText.Clean(PawnBanishUtility.GetBanishPawnDialogText(pawn)));
            object summary = CommandUtil.PawnSummary(pawn);
            Caravan caravan = pawn.GetCaravan();
            PawnBanishUtility.Banish(pawn);
            AgentLog.Done("Banished " + name);
            return new CommandResult(true, Dto.Obj(
                Dto.Field("assignmentKind", PawnSettingRules.Banish),
                Dto.Field("pawn", summary),
                Dto.Field("died", pawn.Dead ? (object)true : null),
                Dto.Field("caravanId", caravan?.ID),
                Dto.Field("load", caravan == null ? null : CaravanCargo.LoadOf(caravan))));
        }

        private static string ExecutionText(Pawn pawn)
        {
            return "A warden will kill " + AgentLog.Name(pawn) + ".";
        }

        // A mode that runs beside the main one, such as hemogen farm. The tab's own code books or drops its operation.
        private static CommandResult ToggleInteraction(Pawn pawn, PrisonerInteractionModeDef mode, bool? enabled)
        {
            if (!enabled.HasValue)
            {
                throw new CommandException(HttpStatus.BadRequest, mode.defName + " runs beside the main mode, so it needs enabled: true or false.");
            }
            bool previous = pawn.guest.IsInteractionEnabled(mode);
            bool wanted = enabled.Value;
            if (previous != wanted)
            {
                ITab_Pawn_Visitor tab = (ITab_Pawn_Visitor)InspectTabManager.GetSharedInstance(typeof(ITab_Pawn_Prisoner));
                pawn.guest.ToggleNonExclusiveInteraction(mode, wanted);
                Selection.With(pawn, () => tab.NonExclusiveInteractionToggled(mode, wanted));
            }
            Report(pawn, ReadUtil.DefLabel(mode), wanted ? "on" : "off", previous != wanted);
            return new CommandResult(previous != wanted, Dto.Obj(
                Dto.Field("assignmentKind", PawnSettingRules.PrisonerInteraction),
                Dto.Field("pawn", CommandUtil.PawnSummary(pawn)),
                Dto.Field("interactionMode", CommandUtil.DefSummary(mode)),
                Dto.Field("previousEnabled", previous),
                Dto.Field("enabled", wanted)));
        }

        // The ideoligion to convert to: the one asked for, else the one set before, else the colony's main one.
        private static Ideo ConversionTarget(Pawn pawn, PrisonerInteractionModeDef mode, string ideoligionId)
        {
            if (ideoligionId == null)
            {
                return pawn.guest.ideoForConversion ?? (mode == PrisonerInteractionModeDefOf.Convert ? Faction.OfPlayer.ideos?.PrimaryIdeo : null);
            }
            if (mode != PrisonerInteractionModeDefOf.Convert)
            {
                throw new CommandException(HttpStatus.BadRequest, "ideoligionId goes with interactionModeDefName Convert.");
            }
            Ideo[] ours = Faction.OfPlayer.ideos == null ? Array.Empty<Ideo>() : Faction.OfPlayer.ideos.AllIdeos.ToArray();
            Ideo ideo = ours.FirstOrDefault(each => each.GetUniqueLoadID() == ideoligionId);
            if (ideo == null)
            {
                throw new CommandException(HttpStatus.NotFound, "The colony has no ideoligion '" + ideoligionId + "'. Its own: " + string.Join(", ", ours.Select(each => each.GetUniqueLoadID() + " (" + each.name + ")").ToArray()) + ".");
            }
            if (!Wardens(pawn.MapHeld).Any(warden => warden.Ideo == ideo))
            {
                throw new CommandException(HttpStatus.Conflict, ideo.name + ": " + "NoWardenOfIdeo".Translate(ideo.memberName.Named("MEMBERNAME")).Resolve().StripTags() + ".");
            }
            return ideo;
        }

        private static IEnumerable<Pawn> Wardens(Map map)
        {
            return map == null ? Enumerable.Empty<Pawn>() : map.mapPawns.FreeColonistsSpawned.Where(pawn => ColonyDangers.WorkActive(pawn, WorkTypeDefOf.Warden));
        }

        // Why no warden will do it, as the tab says when a mode is picked; null when one can.
        private static string WardenWarning(Map map, bool kills, bool enslaves)
        {
            Pawn[] wardens = Wardens(map).ToArray();
            if (wardens.Length == 0)
            {
                return "No colonist has Warden on, so nothing happens until one does.";
            }
            if (kills && wardens.All(warden => warden.WorkTagIsDisabled(WorkTags.Violent)))
            {
                return "MessageCantDoExecutionBecauseNoWardenCapableOfViolence".Translate().Resolve().StripTags();
            }
            bool willing = !enslaves || wardens.Any(warden => new HistoryEvent(HistoryEventDefOf.EnslavedPrisoner, warden.Named(HistoryEventArgsNames.Doer)).DoerWillingToDo());
            return willing ? null : "MessageNoWardenCapableOfEnslavement".Translate().Resolve().StripTags();
        }
    }
}
