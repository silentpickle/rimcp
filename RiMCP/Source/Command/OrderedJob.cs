using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Read;
using Verse;
using Verse.AI;

namespace RiMCP.Command
{
    // The job an order or menu option gave a pawn, found by comparing its jobs before and after, and
    // what the reply says about it: the dangers it walks into, and what it waits behind.
    internal static class OrderedJob
    {
        public static HashSet<int> Ids(Pawn pawn)
        {
            return new HashSet<int>(Jobs(pawn).Select(job => job.loadID));
        }

        public static Job New(Pawn pawn, HashSet<int> before)
        {
            return Jobs(pawn).FirstOrDefault(job => !before.Contains(job.loadID));
        }

        public static void Describe(Dictionary<string, object> data, Pawn pawn, HashSet<int> before, bool queueAsked)
        {
            Job job = New(pawn, before);
            if (job == null)
            {
                return;
            }
            OrderDangers.AddWarnings(data, pawn, job);
            if (!queueAsked && pawn.CurJob != null && job != pawn.CurJob)
            {
                data["waitsBehind"] = Dto.Obj(
                    Dto.Field("job", pawn.CurJob.GetReport(pawn).StripTags()),
                    Dto.Field("reason", WaitReason(pawn)));
            }
        }

        // The checks Pawn_JobTracker makes before it lets an order end the current job.
        private static string WaitReason(Pawn pawn)
        {
            JobDriver driver = pawn.jobs.curDriver;
            return WaitReason(pawn.HasAttachment(ThingDefOf.Fire), pawn.CurJob.def.playerInterruptible, driver == null || driver.PlayerInterruptable, pawn.CurJob.def.forceCompleteBeforeNextJob);
        }

        internal static string WaitReason(bool onFire, bool interruptible, bool interruptibleNow, bool finishesFirst)
        {
            if (onFire)
            {
                return "The pawn is on fire; the order starts once the fire is out.";
            }
            if (!interruptible || !interruptibleNow)
            {
                return "The game does not let the player interrupt this job" + (interruptible ? " at this stage" : "")
                    + "; the order starts when it ends. Drafting does not end it, and drops the waiting order.";
            }
            return finishesFirst
                ? "The game finishes this job before a new order. Drafting the pawn ends it at once, and drops the waiting order."
                : "The game put this job first; the order starts when it ends.";
        }

        private static IEnumerable<Job> Jobs(Pawn pawn)
        {
            if (pawn.CurJob != null)
            {
                yield return pawn.CurJob;
            }
            if (pawn.jobs == null || pawn.jobs.jobQueue == null)
            {
                yield break;
            }
            foreach (QueuedJob queued in pawn.jobs.jobQueue)
            {
                yield return queued.job;
            }
        }
    }
}
