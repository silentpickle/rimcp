using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Read;
using Verse;
using RiMCP.Util;

namespace RiMCP.Command
{
    internal static class OwnerCommandService
    {
        private static readonly MethodInfo Offered = typeof(CompAssignableToPawn).GetMethod("ShouldShowAssignmentGizmo", BindingFlags.Instance | BindingFlags.NonPublic);

        public static BridgeResponse AssignOwner(BridgeRequest request, RouteMatch route)
        {
            AssignOwnerBody body = CommandUtil.ReadBody<AssignOwnerBody>(request);
            string requestId = CommandUtil.ValidateRequestId(body.RequestId);
            string action = string.IsNullOrWhiteSpace(body.Action) ? "assign" : body.Action.Trim();
            if (action != "assign" && action != "unassign")
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'action' must be assign or unassign.");
            }
            if (string.IsNullOrWhiteSpace(body.PawnId))
            {
                throw new CommandException(HttpStatus.BadRequest, "Missing required field 'pawnId'.");
            }
            CommandContext context = CommandUtil.ContextFor(body.MapId);
            CommandUtil.RequireMap(context);
            RequestKey key = RequestKey.For("assign_owner", requestId, context.Map, route["buildingId"], body.PawnId, action);
            return CommandReceipts.Once(context, key, () => Assign(context, route["buildingId"], body.PawnId, action == "assign"));
        }

        private static CommandResult Assign(CommandContext context, string buildingId, string pawnId, bool assign)
        {
            Building building = RequireBuilding(context.Map, buildingId);
            CompAssignableToPawn owners = building.TryGetComp<CompAssignableToPawn>();
            string label = building.LabelCap.StripTags();
            RequireOwnersOffered(building, owners, label);
            Pawn pawn = ResolveOwner(context.Map, owners, pawnId);
            string name = ReadUtil.PawnName(pawn);
            string named = Find.ActiveLanguageWorker.WithDefiniteArticle(building.Label.StripTags());
            AgentLog.About((assign ? "Assign " + name + " to " : "Unassign " + name + " from ") + named, building);
            List<Pawn> before = owners.AssignedPawnsForReading.ToList();
            Building_Bed previousBed = pawn.ownership?.OwnedBed;
            OwnerChange change = new OwnerChange(building, owners, label, pawn, name, named, before);
            CommandResult unchanged = assign ? AssignPawn(change) : UnassignPawn(change);
            if (unchanged != null)
            {
                return unchanged;
            }
            AgentLog.Done((assign ? "Assigned " + name + " to " : "Unassigned " + name + " from ") + named, building, pawn);
            return Result(true, building, owners, before, null, assign ? MovedFrom(previousBed, pawn.ownership?.OwnedBed) : null);
        }

        private static Building RequireBuilding(Map map, string buildingId)
        {
            Building building = BuildingReadService.FindBuilding(map, buildingId);
            if (building == null)
            {
                throw new CommandException(HttpStatus.NotFound, "Building not found.");
            }
            return building;
        }

        private static void RequireOwnersOffered(Building building, CompAssignableToPawn owners, string label)
        {
            if (owners == null)
            {
                throw new CommandException(HttpStatus.Conflict, label + " has no owners to assign.");
            }
            // The Assign button shows only where owners can be set, such as not on a medical bed.
            if (Offered != null && !(bool)Offered.Invoke(owners, null))
            {
                throw new CommandException(HttpStatus.Conflict, label + " does not take owners now" + (building is Building_Bed ? " (a medical or prisoner bed has none)." : "."));
            }
        }

        private static Pawn ResolveOwner(Map map, CompAssignableToPawn owners, string pawnId)
        {
            // An owner away from the map, such as on a caravan, can still be unassigned.
            Pawn pawn = owners.AssignedPawnsForReading.FirstOrDefault(owner => owner.HasId(pawnId))
                ?? PawnReadService.FindPawn(map, pawnId);
            if (pawn == null)
            {
                throw new CommandException(HttpStatus.NotFound, "Pawn not found.");
            }
            return pawn;
        }

        // Assigns the pawn, or gives the reply when it already owns the building; null means it was assigned.
        private static CommandResult AssignPawn(OwnerChange change)
        {
            if (change.Before.Contains(change.Pawn))
            {
                AgentLog.NoChange(change.Name + " already owned " + change.Named, change.Building);
                return Result(false, change.Building, change.Owners, change.Before, change.Name + " already owns " + change.Label + ".", null);
            }
            RequireAssignable(change);
            change.Owners.TryAssignPawn(change.Pawn);
            if (!change.Owners.AssignedPawnsForReading.Contains(change.Pawn))
            {
                throw new CommandException(HttpStatus.Conflict, "The game did not assign " + change.Name + " to " + change.Label + ".");
            }
            return null;
        }

        // The dialog lists only its candidates, greys out those it cannot take with the
        // reason, and refuses those their ideoligion forbids.
        private static void RequireAssignable(OwnerChange change)
        {
            string refused = change.Name + " cannot be assigned to " + change.Label;
            if (!change.Owners.AssigningCandidates.Contains(change.Pawn))
            {
                throw new CommandException(HttpStatus.Conflict, refused + ": it takes " + (change.Building is Building_Bed && !change.Building.def.building.bed_humanlike ? "colony animals." : "free colonists on its map."));
            }
            AcceptanceReport report = change.Owners.CanAssignTo(change.Pawn);
            if (!report.Accepted)
            {
                throw new CommandException(HttpStatus.Conflict, refused + (string.IsNullOrEmpty(report.Reason) ? "." : ": " + report.Reason.StripTags()));
            }
            if (Find.IdeoManager != null && !Find.IdeoManager.classicMode && change.Owners.IdeoligionForbids(change.Pawn))
            {
                throw new CommandException(HttpStatus.Conflict, refused + ": " + "IdeoligionForbids".Translate().ToString().StripTags());
            }
        }

        // Unassigns the pawn, or gives the reply when it does not own the building; null means it was unassigned.
        private static CommandResult UnassignPawn(OwnerChange change)
        {
            // On a bed, unassigning frees whatever bed the pawn owns, so check it is this one.
            if (!change.Before.Contains(change.Pawn))
            {
                AgentLog.NoChange(change.Name + " did not own " + change.Named, change.Building);
                return Result(false, change.Building, change.Owners, change.Before, change.Name + " does not own " + change.Label + ".", null);
            }
            change.Owners.TryUnassignPawn(change.Pawn);
            return null;
        }

        // The bed the game freed for a new one. A throne, a grave, a meditation spot and a deathrest casket are owned beside it.
        private static string MovedFrom(Building_Bed previousBed, Building_Bed bedNow)
        {
            return previousBed == bedNow ? null : ReadUtil.ThingId(previousBed);
        }

        private static CommandResult Result(bool changed, Building building, CompAssignableToPawn owners, List<Pawn> before, string alreadySatisfied, string movedFrom)
        {
            List<Pawn> after = owners.AssignedPawnsForReading.ToList();
            return new CommandResult(changed, Dto.Obj(
                Dto.Field("building", SummaryDto.Thing(building)),
                Dto.Field("owners", after.Select(pawn => (object)SummaryDto.Pawn(pawn)).ToArray()),
                Dto.Field("slots", owners.MaxAssignedPawnsCount),
                // Assigning to a full bed replaces an owner, as in game.
                Dto.Field("unassigned", changed && before.Except(after).Any() ? before.Except(after).Select(pawn => (object)SummaryDto.Pawn(pawn)).ToArray() : null),
                Dto.Field("movedFromBed", movedFrom),
                Dto.Field("alreadySatisfied", alreadySatisfied)));
        }

        // One assign or unassign request: the building, its owners, the pawn, and the names its messages use.
        private sealed class OwnerChange
        {
            public OwnerChange(Building building, CompAssignableToPawn owners, string label, Pawn pawn, string name, string named, List<Pawn> before)
            {
                Building = building;
                Owners = owners;
                Label = label;
                Pawn = pawn;
                Name = name;
                Named = named;
                Before = before;
            }

            public Building Building { get; }

            public CompAssignableToPawn Owners { get; }

            public string Label { get; }

            public Pawn Pawn { get; }

            public string Name { get; }

            public string Named { get; }

            public List<Pawn> Before { get; }
        }

        [DataContract]
        private sealed class AssignOwnerBody
        {
            [DataMember(Name = "mapId")]
            public string MapId { get; set; }

            [DataMember(Name = "pawnId")]
            public string PawnId { get; set; }

            [DataMember(Name = "action")]
            public string Action { get; set; }

            [DataMember(Name = "requestId")]
            public string RequestId { get; set; }
        }
    }
}
