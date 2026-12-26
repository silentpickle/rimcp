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
                return refused + ": it takes " + (owners.parent is Building_Bed && !owners.parent.def.building.bed_humanlike ? "colony animals." : "free colonists on its map.");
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
