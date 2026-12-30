using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RiMCP.Util;
using Verse;

namespace RiMCP.Read
{
    // Who a building belongs to and who it could, for everything with owners: beds, thrones, graves, mods' buildings.
    // Why: docs/DESIGN.md#owners-and-beds
    internal static class OwnerRead
    {
        private static readonly MethodInfo Offered = typeof(CompAssignableToPawn).GetMethod("ShouldShowAssignmentGizmo", BindingFlags.Instance | BindingFlags.NonPublic);

        // Who each kind of building takes, as its owner window lists them; the first that fits. The game's other kinds
        // take the free colonists on the map, and a mod's may take anyone.
        private static readonly KeyValuePair<Func<CompAssignableToPawn, bool>, string>[] Takers =
        {
            Taker(owners => owners is CompAssignableToPawn_Throne, "colonists who hold a royal title or can take one, wherever they are."),
            Taker(owners => owners is CompAssignableToPawn_Grave, "free colonists on its map and dead colonists whose bodies lie there."),
            Taker(owners => owners.parent is Building_Bed && !owners.parent.def.building.bed_humanlike, "colony animals."),
            Taker(owners => owners.GetType().Assembly != typeof(CompAssignableToPawn).Assembly, "only those its owner window lists."),
            Taker(owners => true, "free colonists on its map.")
        };

        private static KeyValuePair<Func<CompAssignableToPawn, bool>, string> Taker(Func<CompAssignableToPawn, bool> fits, string takes)
        {
            return new KeyValuePair<Func<CompAssignableToPawn, bool>, string>(fits, takes);
        }

        // The owner part of a building, or null when it has none or the player can't see it, as on an enemy's bed.
        public static CompAssignableToPawn Seen(Building building)
        {
            CompAssignableToPawn owners = building?.TryGetComp<CompAssignableToPawn>();
            return owners != null && owners.PlayerCanSeeAssignments ? owners : null;
        }

        // An owner, or someone the building could take, wherever they are: in a caravan, or a colonist's body.
        public static Pawn Listed(CompAssignableToPawn owners, string pawnId)
        {
            return owners.AssignedPawnsForReading.Concat(owners.AssigningCandidates).FirstOrDefault(pawn => pawn.HasId(pawnId));
        }

        // The Assign button shows only where owners can be set, such as not on a medical bed. A grave shows it whoever
        // it belongs to, so the colony is asked for here.
        public static bool TakesOrders(CompAssignableToPawn owners)
        {
            return owners.parent.Faction == Faction.OfPlayer && (Offered == null || (bool)Offered.Invoke(owners, null));
        }

        // Why the building doesn't take this pawn, or null when it does. The owner window lists only its candidates,
        // greys out those it cannot take with the reason, and refuses those their ideoligion forbids.
        public static string Refusal(CompAssignableToPawn owners, Pawn pawn)
        {
            string refused = ReadUtil.PawnName(pawn) + " cannot be assigned to " + owners.parent.LabelCap.StripTags();
            if (!owners.AssigningCandidates.Contains(pawn))
            {
                return refused + ": it takes " + Takers.First(taker => taker.Key(owners)).Value;
            }
            AcceptanceReport report = owners.CanAssignTo(pawn);
            if (!report.Accepted)
            {
                return refused + (string.IsNullOrEmpty(report.Reason) ? "." : ": " + report.Reason.StripTags());
            }
            return Find.IdeoManager != null && !Find.IdeoManager.classicMode && owners.IdeoligionForbids(pawn)
                ? refused + ": " + "IdeoligionForbids".Translate().ToString().StripTags()
                : null;
        }

        // Adds who owns the building, and for a bed who it is for, where the player can see that.
        public static void AddTo(Dictionary<string, object> row, Building building)
        {
            CompAssignableToPawn owners = Seen(building);
            if (owners == null)
            {
                return;
            }
            row["ownership"] = Ownership(owners);
            if (building is Building_Bed bed)
            {
                row["bed"] = BedRead.Describe(bed, owners);
            }
        }

        // Who owns a building and how many more an order can add, as the reads and assign_owner's reply give it.
        // freeSlots counts what assign_owner can fill without taking anybody's place, so a building that takes no
        // owners by order has none to give.
        public static Dictionary<string, object> Ownership(CompAssignableToPawn owners)
        {
            List<Pawn> assigned = owners.AssignedPawnsForReading;
            int slots = owners.MaxAssignedPawnsCount;
            bool assignable = TakesOrders(owners);
            return Dto.Obj(
                Dto.Field("owners", People(assigned)),
                Dto.Field("slots", slots),
                Dto.Field("freeSlots", assignable ? Math.Max(0, slots - assigned.Count) : (int?)null),
                Dto.Field("assignable", assignable ? (bool?)null : false));
        }

        // Their ids and names, or null for nobody.
        public static object[] People(IEnumerable<Pawn> pawns)
        {
            object[] people = pawns.Select(pawn => DangerSnapshot.PawnExample(pawn)).ToArray();
            return people.Length == 0 ? null : people;
        }

        // The ids of what a pawn owns, or null for nothing.
        public static Dictionary<string, object> Owned(Pawn pawn)
        {
            Pawn_Ownership owned = pawn.ownership;
            if (owned == null)
            {
                return null;
            }
            Dictionary<string, object> ids = Dto.Obj(
                Dto.Field("bed", SeenId(owned.OwnedBed)),
                Dto.Field("deathrestCasket", SeenId(owned.AssignedDeathrestCasket)),
                Dto.Field("throne", SeenId(owned.AssignedThrone)),
                Dto.Field("grave", SeenId(owned.AssignedGrave)),
                Dto.Field("meditationSpot", SeenId(owned.AssignedMeditationSpot)));
            return ids.Count == 0 ? null : ids;
        }

        // A pawn goes on owning a bed whose map is gone, such as a spot at a camp, until they lie down in another.
        private static string SeenId(Building building)
        {
            return building?.Spawned != true || Seen(building) == null ? null : ReadUtil.ThingId(building);
        }
    }
}
