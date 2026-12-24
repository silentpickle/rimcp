using System.Collections.Generic;
using Verse;

namespace RiMCP.Command
{
    // Who acts on a button: the pawn whose button it is, or the colonist a building's button was aimed
    // at, such as whoever is to hack it. Tells whether it got a job, and what the reply says about it.
    internal sealed class GizmoActor
    {
        private readonly Pawn pawn;
        private readonly bool aimedAt;
        private readonly HashSet<int> before;

        private GizmoActor(Pawn pawn, bool aimedAt)
        {
            this.pawn = pawn;
            this.aimedAt = aimedAt;
            before = pawn == null ? null : OrderedJob.Ids(pawn);
        }

        public static GizmoActor Of(Map map, Thing thing, string aimId)
        {
            Pawn aimed = thing is Pawn || string.IsNullOrWhiteSpace(aimId) ? null : Targets.FindVisibleThing(map, aimId) as Pawn;
            return aimed != null && aimed.IsPlayerControlled ? new GizmoActor(aimed, true) : new GizmoActor(thing as Pawn, false);
        }

        // Only a colonist who was picked for the work has to take it.
        public bool TookJob
        {
            get { return !aimedAt || OrderedJob.New(pawn, before) != null; }
        }

        public void Describe(Dictionary<string, object> data)
        {
            if (pawn == null)
            {
                return;
            }
            data["job"] = PawnActionService.PawnJob(pawn);
            if (aimedAt)
            {
                OrderedJob.Describe(data, pawn, before, false);
            }
        }
    }
}
