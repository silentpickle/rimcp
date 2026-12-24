using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Read;
using RiMCP.Util;
using Verse;

namespace RiMCP.Command
{
    // set_pawn_assignment's kinds for the Entity tab of something on a holding platform, and for a baby's
    // Feeding tab.
    internal static partial class PawnAssignmentCommandService
    {
        private static CommandResult SetContainment(CommandContext context, string pawnId, SetPawnAssignmentBody body)
        {
            EntityContainmentMode mode = ParseEnum<EntityContainmentMode>(body.Mode, "mode", "Containment mode");
            Pawn entity = ResolveFor(context, pawnId, PawnSettingRules.Containment);
            Attempt(entity, "containment");
            CompHoldingPlatformTarget held = HeldTarget(entity);
            EntityContainmentMode previous = held.containmentMode;
            if (previous != mode)
            {
                RequireContainment(entity, held, mode, body.Accept);
                held.containmentMode = mode;
            }
            Report(entity, "containment", mode.ToString(), previous != mode);
            return new CommandResult(previous != mode, Dto.Obj(
                Dto.Field("assignmentKind", PawnSettingRules.Containment),
                Dto.Field("pawn", CommandUtil.PawnSummary(entity)),
                Dto.Field("previousMode", previous.ToString()),
                Dto.Field("mode", mode.ToString())));
        }

        private static void RequireContainment(Pawn entity, CompHoldingPlatformTarget held, EntityContainmentMode mode, bool? accept)
        {
            if (mode == EntityContainmentMode.Execute && !held.Props.canBeExecuted)
            {
                throw new CommandException(HttpStatus.Conflict, "CantBeExecuted".Translate().Resolve().StripTags());
            }
            if (mode == EntityContainmentMode.Execute || mode == EntityContainmentMode.Release)
            {
                Consent.Require(accept, mode == EntityContainmentMode.Execute
                    ? "A colonist will kill " + AgentLog.Name(entity) + "."
                    : "A colonist will let " + AgentLog.Name(entity) + " off its platform, free to attack.");
            }
        }

        private static CompHoldingPlatformTarget HeldTarget(Pawn entity)
        {
            CompHoldingPlatformTarget held = entity.TryGetComp<CompHoldingPlatformTarget>();
            if (held == null)
            {
                throw new CommandException(HttpStatus.Conflict, "The game has no containment settings for " + AgentLog.Name(entity) + ".");
            }
            return held;
        }

        private static CommandResult SetExtraction(CommandContext context, string pawnId, SetPawnAssignmentBody body)
        {
            if (!body.Enabled.HasValue)
            {
                throw new CommandException(HttpStatus.BadRequest, "Missing required field 'enabled'.");
            }
            Pawn entity = ResolveFor(context, pawnId, PawnSettingRules.ExtractBioferrite);
            Attempt(entity, "bioferrite extraction");
            CompHoldingPlatformTarget held = HeldTarget(entity);
            string greyed = !ResearchProjectDefOf.BioferriteExtraction.IsFinished ? "RequiresBioferriteExtraction"
                : held.HeldPlatform != null && held.HeldPlatform.HasAttachedBioferriteHarvester ? "BioferriteHarvesterAttached" : null;
            if (greyed != null)
            {
                throw new CommandException(HttpStatus.Conflict, greyed.Translate().Resolve().StripTags());
            }
            bool previous = held.extractBioferrite;
            held.extractBioferrite = body.Enabled.Value;
            Report(entity, "bioferrite extraction", held.extractBioferrite ? "on" : "off", previous != held.extractBioferrite);
            return new CommandResult(previous != held.extractBioferrite, Dto.Obj(
                Dto.Field("assignmentKind", PawnSettingRules.ExtractBioferrite),
                Dto.Field("pawn", CommandUtil.PawnSummary(entity)),
                Dto.Field("previousEnabled", previous),
                Dto.Field("enabled", held.extractBioferrite)));
        }

        // Who feeds a baby, and when: never, as childcare work, or at once when it is hungry.
        private static CommandResult SetBabyFeeder(CommandContext context, string pawnId, SetPawnAssignmentBody body)
        {
            AutofeedMode mode = ParseEnum<AutofeedMode>(body.Mode, "mode", "Feeding mode");
            Pawn baby = ResolveFor(context, pawnId, PawnSettingRules.BabyFeeder);
            Attempt(baby, "feeding");
            Pawn feeder = ResolveFeeder(baby, body.FeederId);
            AutofeedMode previous = baby.mindState.AutofeedSetting(feeder);
            List<AimedOptions.Said> said = AimedOptions.Hear(() => baby.mindState.SetAutofeeder(feeder, mode));
            Report(baby, "feeding by " + AgentLog.Name(feeder), mode.ToString(), previous != mode);
            return new CommandResult(previous != mode, Dto.Obj(
                Dto.Field("assignmentKind", PawnSettingRules.BabyFeeder),
                Dto.Field("pawn", CommandUtil.PawnSummary(baby)),
                Dto.Field("feeder", CommandUtil.PawnSummary(feeder)),
                Dto.Field("previousMode", previous.ToString()),
                Dto.Field("mode", mode.ToString()),
                Dto.Field("warning", said.Count == 0 ? null : string.Join(" ", said.Select(each => each.Text).ToArray()))));
        }

        // Anyone the Feeding tab lists: the colony's people old enough for childcare.
        private static Pawn ResolveFeeder(Pawn baby, string feederId)
        {
            if (string.IsNullOrWhiteSpace(feederId))
            {
                throw new CommandException(HttpStatus.BadRequest, "Missing required field 'feederId'.");
            }
            Pawn feeder = PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_OfPlayerFaction.FirstOrDefault(each => each != baby && each.HasId(feederId));
            if (feeder == null)
            {
                throw new CommandException(HttpStatus.NotFound, "The colony has no '" + feederId + "' to feed the baby.");
            }
            if (!feeder.RaceProps.Humanlike || ChildcareUtility.CanSuckle(feeder, out _) || feeder.IsWorkTypeDisabledByAge(WorkTypeDefOf.Childcare, out _))
            {
                throw new CommandException(HttpStatus.Conflict, AgentLog.Name(feeder) + " can't feed a baby: only the colony's people old enough for childcare can.");
            }
            return feeder;
        }

        private static CommandResult SetBabyFood(CommandContext context, string pawnId, SetPawnAssignmentBody body)
        {
            if (!body.Enabled.HasValue)
            {
                throw new CommandException(HttpStatus.BadRequest, "Missing required field 'enabled'.");
            }
            ThingDef food = CommandUtil.ResolveDef<ThingDef>(body.FoodDefName, "foodDefName", "Food");
            List<ThingDef> foods = ITab_Pawn_Feeding.BabyConsumableFoods;
            if (!foods.Contains(food))
            {
                throw new CommandException(HttpStatus.Conflict, "Babies can't eat " + food.label + ". They eat: " + string.Join(", ", foods.Select(each => each.defName).ToArray()) + ".");
            }
            Pawn baby = ResolveFor(context, pawnId, PawnSettingRules.BabyFood);
            Attempt(baby, "food");
            bool previous = baby.foodRestriction.BabyFoodAllowed(food);
            baby.foodRestriction.SetBabyFoodAllowed(food, body.Enabled.Value);
            Report(baby, food.label, body.Enabled.Value ? "allowed" : "not allowed", previous != body.Enabled.Value);
            return new CommandResult(previous != body.Enabled.Value, Dto.Obj(
                Dto.Field("assignmentKind", PawnSettingRules.BabyFood),
                Dto.Field("pawn", CommandUtil.PawnSummary(baby)),
                Dto.Field("food", food.defName),
                Dto.Field("previousEnabled", previous),
                Dto.Field("enabled", body.Enabled.Value)));
        }
    }
}
