using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Util;
using Verse;

namespace RiMCP.Read
{
    // What a faction's row in the Factions tab shows beyond its goodwill: who leads it, where it stands
    // with the colony, the goodwill it drifts to, and which other factions it is at war with.
    internal static class FactionTies
    {
        public static void AddTo(Dictionary<string, object> dto, Faction faction)
        {
            foreach (KeyValuePair<string, object> field in Describe(faction))
            {
                dto[field.Key] = field.Value;
            }
        }

        private static Dictionary<string, object> Describe(Faction faction)
        {
            // A permanent enemy's goodwill never moves, so the tab gives no figure it would drift to.
            bool drifts = !faction.IsPlayer && faction.HasGoodwill && !faction.def.permanentEnemy;
            return Dto.Obj(
                Dto.Field("leader", faction.leader == null || faction.IsPlayer ? null : Dto.Obj(
                    Dto.Field("name", ReadUtil.PawnName(faction.leader)),
                    Dto.Field("title", GameText.Clean(faction.LeaderTitle)))),
                Dto.Field("relation", faction.IsPlayer ? null : faction.PlayerRelationKind.ToString()),
                Dto.Field("naturalGoodwill", drifts ? (object)faction.NaturalGoodwill : null),
                Dto.Field("enemies", Enemies(faction)));
        }

        // As the tab lists them: hidden factions and the colony itself are left out.
        private static string[] Enemies(Faction faction)
        {
            return Find.FactionManager.AllFactionsVisibleInViewOrder
                .Where(other => other != faction && !other.IsPlayer && other.HostileTo(faction))
                .Select(other => other.Name).ToArray();
        }
    }
}
