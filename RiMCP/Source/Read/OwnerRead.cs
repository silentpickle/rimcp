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

        // An owner, or someone the building could take, wherever they are: in a caravan, or a colonist's body.
        public static Pawn Listed(CompAssignableToPawn owners, string pawnId)
        {
            return owners.AssignedPawnsForReading.Concat(owners.AssigningCandidates).FirstOrDefault(pawn => pawn.HasId(pawnId));
        }

        // The Assign button shows only where owners can be set, such as not on a medical bed.
        public static bool TakesOrders(CompAssignableToPawn owners)
        {
            return Offered == null || (bool)Offered.Invoke(owners, null);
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
    }
}
