using RimWorld;

namespace RiMCP.Read
{
    // Who a bill is restricted to, in the words set_bill takes.
    internal static class BillWorkers
    {
        public const string Anyone = "anyone";
        public const string Slaves = "slaves";
        public const string Mechs = "mechs";
        public const string NonMechs = "nonMechs";

        // A pawn's id, a group, or anyone. A bill has at most one of them set.
        public static string Of(Bill bill)
        {
            if (bill.PawnRestriction != null)
            {
                return ReadUtil.ThingId(bill.PawnRestriction);
            }
            if (bill.SlavesOnly)
            {
                return Slaves;
            }
            if (bill.MechsOnly)
            {
                return Mechs;
            }
            return bill.NonMechsOnly ? NonMechs : Anyone;
        }
    }
}
