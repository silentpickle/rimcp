using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;
using Verse.AI.Group;

namespace RiMCP.Read
{
    // Someone who is here only for a quest: what they are to it, whom they belong to, what ends their stay, and when, if
    // the game tells the player.
    // Why: docs/DESIGN.md#people-here-for-a-quest
    internal static class PawnStay
    {
        private const int MoodDigits = 2;
        // Alert_CreepJoinerTimeout names a waiting stranger's time this long before the end.
        private const int StrangerWarningTicks = 30000;
        private const string Held = "heldForQuest";
        private const string Guest = "questGuest";
        private const string GuestsDepart = "guestsDepart";
        private const string ShuttleArrives = "shuttleArrives";
        private static readonly FieldInfo WaitStarted = typeof(ShipJob_WaitTime).GetField("startTick", BindingFlags.Instance | BindingFlags.NonPublic);

        // The first kind that one of the quest's parts makes them.
        private static readonly KeyValuePair<string, Func<Pawn, QuestPart, bool>>[] Kinds =
        {
            Kind(Held, (pawn, part) => pawn.IsPrisonerOfColony && Hosts(part)),
            Kind("helper", (pawn, part) => IsLodger(pawn, part) && part is QuestPart_ExtraFaction kept && kept.areHelpers),
            Kind("lodger", IsLodger),
            Kind(Guest, IsGuest),
        };

        // What ends the stay, first match first.
        private static readonly Func<Visit, End>[] Ends = { ShipLeaves, WalksOut, ShipLands, ShipArrives, TimeIsUp };

        // Every step of the game's visits that takes people off the map.
        private static readonly Type[] WaysOut =
        {
            typeof(LordToil_ExitMap), typeof(LordToil_ExitMapRandom), typeof(LordToil_ExitMapNear), typeof(LordToil_ExitMapAndDefendSelf),
            typeof(LordToil_ExitMapAndEscortCarriers), typeof(LordToil_ExitMapTraderFighting), typeof(LordToil_EnterShuttleOrLeave),
        };

        // Attacks are parts of the same family as visits, and a raid still on its way isn't the player's to know.
        private static readonly Type[] Attacks =
        {
            typeof(QuestPart_AssaultColony), typeof(QuestPart_AssaultThings), typeof(QuestPart_Bossgroup), typeof(RimWorld.QuestGen.QuestPart_SightstealerWave),
        };

        // Null for everyone who isn't here for a quest.
        public static Dictionary<string, object> Describe(Pawn pawn, QuestPeople quests)
        {
            QuestPart[] parts = quests.Naming(pawn);
            if (parts.Length == 0 || HostileFaction(pawn))
            {
                return pawn.creepjoiner == null ? null : WaitingStranger(pawn);
            }
            foreach (KeyValuePair<string, Func<Pawn, QuestPart, bool>> kind in Kinds)
            {
                QuestPart part = parts.FirstOrDefault(candidate => kind.Value(pawn, candidate));
                if (part != null)
                {
                    return Row(new Visit { Pawn = pawn, As = kind.Key, Quest = part.quest, Parts = parts, Ship = quests.ShipFor(pawn) });
                }
            }
            return null;
        }

        private static Dictionary<string, object> Row(Visit visit)
        {
            End end = Ends.Select(rule => rule(visit)).FirstOrDefault(found => found != null) ?? new End("questEnds", visit.Quest, null);
            return Dto.Obj(
                Dto.Field("as", visit.As),
                Dto.Field("faction", BelongsTo(visit)?.Name),
                Dto.Field("quest", QuestFacts.Row(end.Quest)),
                Dto.Field("ends", end.How),
                Dto.Field("ticks", QuestFacts.Left(end.Ticks)),
                Dto.Field("minMood", MinMood(visit.Parts)));
        }

        // The faction the quest keeps them in, or else their own.
        private static Faction BelongsTo(Visit visit)
        {
            return visit.Parts.OfType<QuestPart_ExtraFaction>().Select(part => part.extraFaction?.faction).FirstOrDefault(faction => faction != null)
                ?? (Ours(visit.Pawn) ? null : visit.Pawn.Faction);
        }

        // The quest fails when their mood stays under this; its text says so.
        private static double? MinMood(QuestPart[] parts)
        {
            float[] floors = parts.OfType<QuestPart_MoodBelow>().Where(part => part.State == QuestPartState.Enabled).Select(part => part.threshold).ToArray();
            return floors.Length == 0 ? (double?)null : Math.Round(floors.Max(), MoodDigits);
        }

        private static bool IsLodger(Pawn pawn, QuestPart part)
        {
            return !pawn.IsPrisonerOfColony && (KeepsFaction(pawn, part as QuestPart_ExtraFaction) || (Ours(pawn) && Hosts(part)));
        }

        // Once the quest is over this holds only for those still in that faction, walking out.
        private static bool KeepsFaction(Pawn pawn, QuestPart_ExtraFaction part)
        {
            Faction kept = part?.extraFaction?.faction;
            return kept != null && part.extraFaction.factionType != ExtraFactionType.HostFaction
                && (part.quest.State == QuestState.Ongoing || pawn.Faction == kept);
        }

        private static bool IsGuest(Pawn pawn, QuestPart part)
        {
            return !pawn.IsPrisonerOfColony && !Ours(pawn) && !part.quest.hidden
                && (Hosts(part) || (part is QuestPart_MakeLord && !Attacks.Any(attack => attack.IsInstanceOfType(part))));
        }

        // The parts that send people away when the quest or its time ends.
        private static bool Hosts(QuestPart part)
        {
            return part is QuestPart_Leave || part is QuestPart_ShuttleDelay;
        }

        private static bool Ours(Pawn pawn)
        {
            return pawn.Faction != null && pawn.Faction.IsPlayer;
        }

        // Prisoners held for a quest may come from an enemy; anyone else of a hostile faction has stopped being a guest.
        private static bool HostileFaction(Pawn pawn)
        {
            return !pawn.IsPrisonerOfColony && pawn.Faction.HostileTo(Faction.OfPlayer);
        }

        private static End ShipLeaves(Visit visit)
        {
            return visit.Ship == null || !QuestPeople.IsWaiting(visit.Ship) ? null : new End("shuttleLeaves", visit.Quest, ShipTicks(visit.Ship, visit.Quest));
        }

        // The countdown to its arrival ends when it comes into sight, a moment before it is down.
        private static End ShipLands(Visit visit)
        {
            return visit.Ship == null || !QuestPeople.IsLanding(visit.Ship) ? null : new End(ShuttleArrives, visit.Quest, null);
        }

        // How long a landed ship still waits: an alert counts it down, or a letter said how long it would.
        private static int? ShipTicks(TransportShip ship, Quest quest)
        {
            QuestPart_ShuttleLeaveDelay alert = QuestFacts.Running<QuestPart_ShuttleLeaveDelay>(quest).FirstOrDefault(part => part.shuttle == ship.shipThing);
            if (alert != null)
            {
                return alert.TicksLeft;
            }
            ShipJob_WaitTime wait = (ShipJob_WaitTime)ship.curJob;
            int started = (int)WaitStarted.GetValue(wait);
            return started < 0 || !QuestFacts.Names(quest, wait.duration) ? (int?)null : started + wait.duration - Find.TickManager.TicksGame;
        }

        private static End WalksOut(Visit visit)
        {
            return visit.As != Held && (visit.Quest.Historical || (!Ours(visit.Pawn) && Leaving(visit.Pawn))) ? new End("leaving", visit.Quest, null) : null;
        }

        // As ChoiceLetter_AcceptVisitors tells whether visitors can still be taken in, with the ways out it leaves out.
        private static bool Leaving(Pawn pawn)
        {
            if (pawn.CurJob != null && pawn.CurJob.exitMapOnArrival)
            {
                return true;
            }
            Lord lord = pawn.GetLord();
            LordToil step = lord?.CurLordToil;
            return step != null && (WaysOut.Any(way => way.IsInstanceOfType(step))
                || (lord.LordJob as LordJob_VisitColony)?.exitSubgraph?.lordToils.Contains(step) == true);
        }

        // The game itself calls a shuttle's arrival their departure, so the time it then waits isn't added.
        private static End ShipArrives(Visit visit)
        {
            QuestPart_ShuttleDelay shuttle = visit.Parts.OfType<QuestPart_ShuttleDelay>().FirstOrDefault(part => part.State == QuestPartState.Enabled);
            return shuttle == null ? null : new End(ShuttleArrives, shuttle.quest, shuttle.TicksLeft);
        }

        private static End TimeIsUp(Visit visit)
        {
            QuestPart_Delay timer = visit.Parts.OfType<QuestPart_Leave>().SelectMany(TimersOf).FirstOrDefault(delay => Told(delay, visit.As == Guest));
            return timer == null ? null : new End(GuestsDepart, timer.quest, timer.TicksLeft);
        }

        // The running delays whose end sends these people away.
        private static IEnumerable<QuestPart_Delay> TimersOf(QuestPart_Leave leave)
        {
            return leave.inSignal.NullOrEmpty() ? Enumerable.Empty<QuestPart_Delay>()
                : QuestFacts.Running<QuestPart_Delay>(leave.quest).Where(delay => delay.outSignalsCompleted != null && delay.outSignalsCompleted.Contains(leave.inSignal));
        }

        // Helpers leave on a delay no screen shows. A quest's text can still name the length of a guest's visit.
        private static bool Told(QuestPart_Delay delay, bool guest)
        {
            return !delay.expiryInfoPart.NullOrEmpty() || (guest && QuestFacts.Names(delay.quest, delay.delayTicks));
        }

        // Someone waiting to be spoken to. Their quest is hidden, so only the alert's own countdown is given, while it shows.
        private static Dictionary<string, object> WaitingStranger(Pawn pawn)
        {
            if (!pawn.IsCreepJoiner || !pawn.creepjoiner.IsOnEntryLord)
            {
                return null;
            }
            int? left = StrangerTicks(pawn.creepjoiner.timeoutAt - GenTicks.TicksAbs);
            return left == null ? null : Dto.Obj(Dto.Field("as", Guest), Dto.Field("ends", GuestsDepart), Dto.Field("ticks", left));
        }

        internal static int? StrangerTicks(int left)
        {
            return left > StrangerWarningTicks ? null : QuestFacts.Left(left);
        }

        private static KeyValuePair<string, Func<Pawn, QuestPart, bool>> Kind(string name, Func<Pawn, QuestPart, bool> fits)
        {
            return new KeyValuePair<string, Func<Pawn, QuestPart, bool>>(name, fits);
        }

        private sealed class Visit
        {
            public Pawn Pawn;
            public string As;
            public Quest Quest;
            public QuestPart[] Parts;
            public TransportShip Ship;
        }

        private sealed class End
        {
            public readonly string How;
            public readonly Quest Quest;
            public readonly int? Ticks;

            public End(string how, Quest quest, int? ticks)
            {
                How = how;
                Quest = quest;
                Ticks = ticks;
            }
        }
    }
}
