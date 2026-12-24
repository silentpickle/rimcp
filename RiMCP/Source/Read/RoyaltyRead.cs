using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Util;
using Verse;

namespace RiMCP.Read
{
    // A pawn's standing with each faction that gives titles, a colonist's permits, and what its title demands of
    // its throne room and bedroom.
    internal static class RoyaltyRead
    {
        // Null without the expansion, and for a pawn with neither honor nor a title.
        public static object Describe(Pawn pawn)
        {
            if (!ModsConfig.RoyaltyActive || pawn.royalty == null)
            {
                return null;
            }
            object[] factions = Find.FactionManager.AllFactionsVisibleInViewOrder.Where(faction => Stands(pawn, faction))
                .Select(faction => (object)Standing(pawn, faction)).ToArray();
            return factions.Length == 0 ? null : Dto.Obj(
                Dto.Field("factions", factions),
                Dto.Field("throneRoom", ThroneRoom(pawn)),
                Dto.Field("bedroom", Bedroom(pawn)));
        }

        private static bool Stands(Pawn pawn, Faction faction)
        {
            return faction.def.HasRoyalTitles && (pawn.royalty.GetFavor(faction) > 0 || pawn.royalty.GetCurrentTitle(faction) != null);
        }

        private static Dictionary<string, object> Standing(Pawn pawn, Faction faction)
        {
            RoyalTitleDef title = pawn.royalty.GetCurrentTitle(faction);
            RoyalTitleDef next = title.GetNextTitle(faction);
            bool permits = ShowsPermits(pawn);
            return Dto.Obj(
                Dto.Field("faction", faction.Name),
                Dto.Field("title", TitleName(title, pawn)),
                Dto.Field("honor", pawn.royalty.GetFavor(faction)),
                Dto.Field("nextTitle", TitleName(next, pawn)),
                Dto.Field("nextTitleHonor", next?.favorCost),
                Dto.Field("heir", ReadUtil.PawnName(pawn.royalty.GetHeir(faction))),
                Dto.Field("permitPoints", permits ? (object)pawn.royalty.GetPermitPoints(faction) : null),
                Dto.Field("permits", permits ? pawn.royalty.PermitsFromFaction(faction).Select(Permit).ToArray() : null));
        }

        // As the info card offers its Permits tab: nothing tells the player what aid a visiting noble holds.
        internal static bool ShowsPermits(Pawn pawn)
        {
            return pawn.Faction == Faction.OfPlayer && !pawn.IsQuestLodger();
        }

        private static string TitleName(RoyalTitleDef title, Pawn pawn)
        {
            return title == null ? null : GameText.Clean(title.GetLabelCapFor(pawn));
        }

        private static Dictionary<string, object> Permit(FactionPermit permit)
        {
            return Dto.Obj(
                Dto.Field("defName", permit.Permit.defName),
                Dto.Field("label", ReadUtil.DefLabel(permit.Permit)),
                Dto.Field("readyInTicks", permit.OnCooldown ? (object)CooldownLeft(permit.LastUsedTick, permit.Permit.CooldownTicks, Find.TickManager.TicksGame) : null));
        }

        internal static int CooldownLeft(int lastUsed, int cooldown, int now)
        {
            return Math.Max(0, lastUsed + cooldown - now);
        }

        private static Dictionary<string, object> ThroneRoom(Pawn pawn)
        {
            RoyalTitle title = pawn.royalty.HighestTitleWithThroneRoomRequirements();
            return title == null ? null : Demands(title, pawn, title.def.throneRoomRequirements,
                pawn.ownership?.AssignedThrone != null, pawn.royalty.GetUnmetThroneroomRequirements());
        }

        private static Dictionary<string, object> Bedroom(Pawn pawn)
        {
            RoyalTitle title = pawn.royalty.HighestTitleWithBedroomRequirements();
            return title == null ? null : Demands(title, pawn, title.def.GetBedroomRequirements(pawn),
                pawn.ownership?.OwnedBed != null, pawn.royalty.GetUnmetBedroomRequirements());
        }

        // The game checks a room only once the pawn owns a throne or bed in it, so without one unmet is
        // left out rather than empty.
        private static Dictionary<string, object> Demands(RoyalTitle title, Pawn pawn, IEnumerable<RoomRequirement> needs, bool assigned, IEnumerable<string> unmet)
        {
            return Dto.Obj(
                Dto.Field("needs", needs.Select(need => GameText.Clean(need.LabelCap())).ToArray()),
                Dto.Field("assigned", assigned),
                Dto.Field("unmet", assigned ? unmet.Select(GameText.Clean).ToArray() : null),
                Dto.Field("graceDaysLeft", title.RoomRequirementGracePeriodActive(pawn) ? (object)Math.Round(title.RoomRequirementGracePeriodDaysLeft, 1) : null));
        }
    }
}
