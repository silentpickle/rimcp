using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Shared;
using Verse;

namespace RiMCP.Read
{
    // list_buildings' freeFor: the colony's buildings with room for a kind of sleeper, or for one pawn.
    // Why: docs/DESIGN.md#owners-and-beds
    internal sealed class FreeFor
    {
        private const string Owns = "owns";
        private const string Assign = "assign";
        private const string ByThemselves = "byThemselves";
        private const string IfCaptured = "ifCaptured";

        // What is wrong with a bed as this pawn's place to sleep, though it is theirs or could be.
        private static readonly KeyValuePair<string, Func<Building_Bed, Pawn, bool>>[] BedProblems =
        {
            BedProblem("wrongType", (bed, pawn) => !BedRead.IsTypeFor(bed, pawn)),
            BedProblem("notInPrisonCell", (bed, pawn) => BedRead.OutsideCell(bed)),
            BedProblem("burning", (bed, pawn) => bed.IsBurning()),
            BedProblem("noAir", (bed, pawn) => pawn.HarmedByVacuum && BedRead.Airless(bed)),
            BedProblem("ideoligionForbids", (bed, pawn) => bed.CompAssignableToPawn.IdeoligionForbids(pawn)),
            BedProblem("sharedWithNonPartner", (bed, pawn) => HasStranger(bed.OwnersForReading, pawn))
        };

        private readonly string kind;
        private readonly Pawn pawn;

        private FreeFor(string kind, Pawn pawn)
        {
            this.kind = kind;
            this.pawn = pawn;
        }

        // Null when the request doesn't ask.
        public static FreeFor Parse(Map map, string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }
            string wanted = text.Trim();
            if (BedRead.IsKind(wanted))
            {
                return new FreeFor(wanted, null);
            }
            Pawn pawn = PawnReadService.FindPawnOrHeld(map, wanted) ?? ListedAnywhere(map, wanted);
            if (pawn == null)
            {
                throw new BridgeException(HttpStatus.BadRequest, UnknownText(wanted));
            }
            return new FreeFor(null, pawn);
        }

        private static string UnknownText(string wanted)
        {
            return "Unknown freeFor '" + wanted + "'. Use " + string.Join(", ", ReadShape.SleeperKinds) + ", or a pawn's id.";
        }

        // Someone off the map or dead, whom only a throne or a grave knows.
        private static Pawn ListedAnywhere(Map map, string id)
        {
            return map.listerBuildings.allBuildingsColonist.Select(OwnerRead.Seen).Where(owners => owners != null)
                .Select(owners => OwnerRead.Listed(owners, id)).FirstOrDefault(found => found != null);
        }

        public bool Takes(Building building)
        {
            CompAssignableToPawn owners = building.Faction == Faction.OfPlayer ? OwnerRead.Seen(building) : null;
            if (owners == null)
            {
                return false;
            }
            return pawn == null ? building is Building_Bed bed && BedRead.HasRoomFor(kind, bed, owners) : How(building, owners) != null;
        }

        // For a pawn's id, how the building is theirs to use and what is wrong with it; a kind needs no more than bed.free.
        public void AddTo(Dictionary<string, object> row, Building building)
        {
            if (pawn == null)
            {
                return;
            }
            string[] problems = Problems(building);
            row["freeFor"] = Dto.Obj(
                Dto.Field("how", How(building, OwnerRead.Seen(building))),
                Dto.Field("problems", problems.Length == 0 ? null : problems));
        }

        private string How(Building building, CompAssignableToPawn owners)
        {
            if (owners.AssignedPawnsForReading.Contains(pawn))
            {
                return Owns;
            }
            if (owners.HasFreeSlot && OwnerRead.TakesOrders(owners) && OwnerRead.Refusal(owners, pawn) == null)
            {
                return Assign;
            }
            if (!(building is Building_Bed bed) || !BedRead.WouldUse(bed, pawn))
            {
                return null;
            }
            return BedRead.OnlyByCapture(pawn) ? IfCaptured : ByThemselves;
        }

        private string[] Problems(Building building)
        {
            var problems = new List<string>();
            if (OutsideArea(building))
            {
                problems.Add("outsideAllowedArea");
            }
            if (building is Building_Bed bed)
            {
                problems.AddRange(BedProblems.Where(problem => problem.Value(bed, pawn)).Select(problem => problem.Key));
            }
            return problems.ToArray();
        }

        // Nobody walks to their own grave.
        private bool OutsideArea(Building building)
        {
            return !(building is Building_Grave) && pawn.MapHeld == building.Map && !building.Position.InAllowedArea(pawn);
        }

        // Two people who aren't partners are unhappy to share a bed, and only an order puts them in one.
        private static bool HasStranger(IEnumerable<Pawn> owners, Pawn pawn)
        {
            return pawn.RaceProps.Humanlike && owners.Any(owner => owner != pawn && !LovePartnerRelationUtility.LovePartnerRelationExists(pawn, owner));
        }

        private static KeyValuePair<string, Func<Building_Bed, Pawn, bool>> BedProblem(string name, Func<Building_Bed, Pawn, bool> applies)
        {
            return new KeyValuePair<string, Func<Building_Bed, Pawn, bool>>(name, applies);
        }
    }
}
