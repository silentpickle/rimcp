using System;
using System.Collections.Generic;
using RimWorld;
using RiMCP.Util;
using Verse;

namespace RiMCP.Read
{
    // What decides whether an outsider joins, as plain values, so the rules can be checked without a map.
    internal sealed class JoinStanding
    {
        // Someone who could come to be one of the colony's free people, and isn't yet.
        public bool Outsider;
        // Here for a quest: taking them in fails it, and stay says so.
        public bool ForQuest;
        public bool WantsHelp;
        public bool WaitsToTalk;
        public bool Baby;
        public bool Adoptable;
        public bool Wild;
        public bool Prisoner;
        public bool Slave;
        // Whoever they belong to is this colony, so once let go they are colonists again.
        public bool HomeIsOurs;
        public bool Downed;
        // The game would offer Rescue, or they already lie in the colony's care.
        public bool Rescuable;
        public bool LeftAfterRescue;
        // Of no faction, or of one whose rescued people may stay.
        public bool RescuedMayStay;
        public bool Recruitable;
        public bool Angers;
        // The game's words for someone who can't be recruited.
        public string Refusal;

        public static JoinStanding Of(Pawn pawn, bool forQuest)
        {
            if (!IsOutsider(pawn))
            {
                return new JoinStanding();
            }
            bool recruitable = pawn.guest.Recruitable;
            bool baby = pawn.ageTracker?.CurLifeStage?.claimable == true;
            return new JoinStanding
            {
                Outsider = true,
                ForQuest = forQuest,
                WantsHelp = pawn.mindState.WillJoinColonyIfRescued && !pawn.mindState.AnythingPreventsJoiningColonyIfRescued,
                WaitsToTalk = pawn.creepjoiner != null && pawn.IsCreepJoiner && !pawn.creepjoiner.Disabled && pawn.creepjoiner.IsOnEntryLord,
                Baby = baby,
                Adoptable = baby && ModsConfig.BiotechActive && pawn.Spawned && pawn.AdoptableBy(Faction.OfPlayer),
                Wild = pawn.IsWildMan(),
                Prisoner = pawn.IsPrisonerOfColony,
                Slave = pawn.IsSlaveOfColony,
                HomeIsOurs = pawn.HomeFaction != null && pawn.HomeFaction.IsPlayer,
                Downed = pawn.Downed,
                Rescuable = InOurCare(pawn) || OffersRescue(pawn),
                LeftAfterRescue = pawn.guest.leftAfterRescue,
                RescuedMayStay = pawn.Faction == null || pawn.Faction.def.rescueesCanJoin,
                Recruitable = recruitable,
                Angers = Angered(pawn.Faction),
                Refusal = recruitable ? null : RefusalFor(pawn)
            };
        }

        private static bool IsOutsider(Pawn pawn)
        {
            return !pawn.Dead && pawn.guest != null && pawn.mindState != null && pawn.RaceProps.Humanlike && !pawn.IsSubhuman
                && (pawn.Faction == null || !pawn.Faction.IsPlayer || pawn.IsPrisonerOfColony || pawn.IsSlaveOfColony);
        }

        // As Pawn_GuestTracker.Notify_PawnUndowned tells whose patient they are once they stand up.
        private static bool InOurCare(Pawn pawn)
        {
            return pawn.HostFaction.IsPlayerSafe() || (pawn.IsWildMan() && pawn.InBed() && pawn.CurrentBed().Faction == Faction.OfPlayer);
        }

        // FloatMenuOptionProvider_RescuePawn, but for what depends on the rescuer.
        private static bool OffersRescue(Pawn pawn)
        {
            return pawn.Spawned && HealthAIUtility.WantsToBeRescued(pawn) && !pawn.Faction.HostileTo(Faction.OfPlayer)
                && pawn.playerSettings?.medCare != MedicalCareCategory.NoCare;
        }

        // As the menu's Capture says "angers faction".
        private static bool Angered(Faction faction)
        {
            return faction != null && !faction.IsPlayer && !faction.Hidden && !faction.HostileTo(Faction.OfPlayer);
        }

        // The inspect pane's words, and the Bio tab's for a strange visitor, whom the pane leaves out.
        private static string RefusalFor(Pawn pawn)
        {
            string key = pawn.Faction == null && pawn.creepjoiner == null ? "UnrecruitableNoFaction".Translate() : "Unrecruitable".Translate();
            return GameText.Clean(key.CapitalizeFirst());
        }
    }

    // Whether an outsider would join, for each way of taking them in: yes, maybe or no. A way that isn't open is left out.
    // Why: docs/DESIGN.md#who-would-join
    internal static class PawnJoining
    {
        private const string Yes = "yes";
        private const string Maybe = "maybe";
        private const string No = "no";

        // The game puts these in place of the rest, and they are certain.
        private static readonly KeyValuePair<string, Func<JoinStanding, object>>[] Offers =
        {
            Way("ifHelped", who => who.WantsHelp ? Yes : null),
            Way("ifTalkedTo", who => who.WaitsToTalk ? Yes : null),
        };

        private static readonly KeyValuePair<string, Func<JoinStanding, object>>[] Ways =
        {
            Way("ifRescued", IfRescued),
            Way("ifRecruited", IfRecruited),
            Way("because", who => IfRecruited(who) == No ? who.Refusal : null),
            Way("ifTamed", who => who.Wild ? Maybe : null),
            Way("ifFreed", IfFreed),
            Way("ifAdopted", who => who.Adoptable ? Yes : null),
            Way("captureAngers", who => who.Angers && !who.Baby && !Captive(who) ? (object)true : null),
        };

        public static Dictionary<string, object> Describe(Pawn pawn, bool forQuest)
        {
            return Answers(JoinStanding.Of(pawn, forQuest));
        }

        internal static Dictionary<string, object> Answers(JoinStanding who)
        {
            if (!who.Outsider)
            {
                return null;
            }
            Dictionary<string, object> row = Row(Offers, who);
            if (row.Count == 0 && !who.ForQuest)
            {
                row = Row(Ways, who);
            }
            return row.Count == 0 ? null : row;
        }

        private static Dictionary<string, object> Row(KeyValuePair<string, Func<JoinStanding, object>>[] ways, JoinStanding who)
        {
            return Dto.Obj(Array.ConvertAll(ways, way => Dto.Field(way.Key, way.Value(who))));
        }

        // The game settles it when they stand up, and shows no chance; nor does this. Babies never stand up.
        private static string IfRescued(JoinStanding who)
        {
            if (!who.Downed || !who.Rescuable || who.Baby || Captive(who))
            {
                return null;
            }
            return who.RescuedMayStay && !who.LeftAfterRescue ? Maybe : No;
        }

        // A colonist under arrest only has to be let go, and a wild person is tamed.
        private static string IfRecruited(JoinStanding who)
        {
            if (who.Baby || who.Wild || who.Slave || who.HomeIsOurs)
            {
                return null;
            }
            return who.Recruitable ? Yes : No;
        }

        private static string IfFreed(JoinStanding who)
        {
            return !Captive(who) || who.Wild ? null : who.HomeIsOurs ? Yes : No;
        }

        private static bool Captive(JoinStanding who)
        {
            return who.Prisoner || who.Slave;
        }

        private static KeyValuePair<string, Func<JoinStanding, object>> Way(string name, Func<JoinStanding, object> answer)
        {
            return new KeyValuePair<string, Func<JoinStanding, object>>(name, answer);
        }
    }
}
