using System.Collections.Generic;
using System.Linq;
using Verse;

namespace RiMCP.Read
{
    // The player's planning marks, listed and edited beside zones: each plan is a patch of marked cells
    // with a name and a colour, and orders nothing.
    internal static class PlanMarks
    {
        public const string Kind = "plan";
        // Plan.GetUniqueLoadID.
        private const string IdStart = "Plan_";

        public static string Id(Plan plan)
        {
            return plan.GetUniqueLoadID();
        }

        public static bool IsId(string id)
        {
            return id != null && id.StartsWith(IdStart, System.StringComparison.Ordinal);
        }

        public static Plan Find(Map map, string id)
        {
            return map.planManager.AllPlans.FirstOrDefault(plan => Id(plan) == id);
        }

        public static Dictionary<string, object> Describe(Plan plan)
        {
            return Dto.Obj(
                Dto.Field("id", Id(plan)),
                Dto.Field("kind", Kind),
                Dto.Field("label", plan.label),
                Dto.Field("cellCount", plan.CellCount),
                Dto.Field("plan", Marks(plan)));
        }

        // Its colour, and whether the player has hidden it.
        public static Dictionary<string, object> Marks(Plan plan)
        {
            return Dto.Obj(
                Dto.Field("color", plan.Color?.defName),
                Dto.Field("hidden", plan.Hidden ? (object)true : null));
        }
    }
}
