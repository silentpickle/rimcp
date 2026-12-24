using System;
using System.Collections.Generic;
using System.Linq;
using RiMCP.Read;
using RiMCP.Util;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RiMCP.Command
{
    // Attacking a settlement whose faction is not hostile is an act of war. The game asks the player
    // first; an agent is told the same and must pass declareWar. Why: docs/DESIGN.md#attacks-and-war
    internal static class WarDeclaration
    {
        private const int GoodwillLimit = 100;

        // Another faction's settlement, which is what the game lets a caravan or pods attack.
        public static bool CanTarget(WorldObject target)
        {
            return target is Settlement && Foreign(target);
        }

        // A site the game counts entering as an attack on its faction, which it does without asking.
        public static bool EnteringIsAttack(WorldObject target)
        {
            return target is Site site && Foreign(site) && site.parts.Any(part => part.def.considerEnteringAsAttack);
        }

        private static bool Foreign(WorldObject target)
        {
            return target.Faction != null && target.Faction != Faction.OfPlayer;
        }

        // What an attack costs, or null when the faction is already hostile.
        public static Dictionary<string, object> Describe(WorldObject target)
        {
            Faction faction = target.Faction;
            if (!faction.AllyOrNeutralTo(Faction.OfPlayer))
            {
                return null;
            }
            int change = Faction.OfPlayer.GoodwillToMakeHostile(faction);
            bool startsWar = Faction.OfPlayer.CanChangeGoodwillFor(faction, change);
            int now = faction.PlayerGoodwill;
            int after = startsWar ? GoodwillAfter(now, Faction.OfPlayer.CalculateAdjustedGoodwillChange(faction, change)) : now;
            return Dto.Obj(
                Dto.Field("faction", faction.Name),
                Dto.Field("startsWar", startsWar),
                Dto.Field("goodwillNow", now),
                Dto.Field("goodwillAfter", after),
                Dto.Field("goodwillChange", after - now),
                Dto.Field("warning", GameText.Clean("ConfirmAttackFriendlyFaction".Translate(target.LabelCap, faction.Name).Resolve())),
                Dto.Field("toGoAhead", "Pass declareWar true."));
        }

        internal static int GoodwillAfter(int now, int change)
        {
            return Math.Max(-GoodwillLimit, Math.Min(GoodwillLimit, now + change));
        }

        // Why an attack does not go ahead, or null: it needs declareWar when it costs goodwill.
        internal static string Refusal(Dictionary<string, object> war, bool declared)
        {
            return war == null || declared ? null : Cost(war) + " Pass declareWar true to attack anyway.";
        }

        // The game's warning, then what the attack does to goodwill.
        internal static string Cost(Dictionary<string, object> war)
        {
            string cost = (bool)war["startsWar"]
                ? "It means war with " + war["faction"] + ": goodwill goes from " + war["goodwillNow"] + " to about " + war["goodwillAfter"] + "."
                : war["faction"] + " is not hostile, and its goodwill cannot change now.";
            return war["warning"] + " " + cost;
        }
    }
}
