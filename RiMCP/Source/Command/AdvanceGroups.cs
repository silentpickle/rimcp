using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Read;
using Verse;
using Verse.AI.Group;

namespace RiMCP.Command
{
    // A hostile group in sight at one frame of a run.
    internal sealed class GroupSight
    {
        public int Id;
        public string Label;
        public int Count;
        // The group's toil, as get_map_survey's movers name it in stage, without its LordToil_ prefix.
        public string Stage;
        public bool Attacking;
        public bool Asleep;
    }

    // Notices a hostile group that starts to attack or wakes. Why: docs/DESIGN.md#what-stops-a-run
    internal static class AdvanceGroups
    {
        // The game counts these as high danger, but the group is still gathering.
        private static readonly Type[] Gathering = { typeof(LordToil_Stage), typeof(LordToil_Siege) };

        // Attacks the game doesn't count as high danger itself.
        private static readonly Type[] OtherAttacks =
        {
            typeof(LordToil_DefendHiveAggressively), typeof(LordToil_ShamblerAssault), typeof(LordToil_FleshbeastAssault),
            typeof(LordToil_GorehulkAssault), typeof(LordToil_DevourerAssault), typeof(LordToil_SightstealerAssault),
            typeof(LordToil_ChimeraAttack), typeof(LordToil_HuntDownColonists), typeof(LordToil_MetalhorrorActive)
        };

        public static void Capture(AdvanceObservation observation)
        {
            IEnumerable<GroupSight> seen = Find.Maps.SelectMany(map => map.lordManager.lords.Select(lord => See(map, lord)));
            foreach (GroupSight group in seen.Where(group => group != null))
            {
                observation.Groups[group.Id] = group;
            }
        }

        public static void Detect(AdvanceObservation before, AdvanceObservation now, List<AdvanceEvent> events)
        {
            foreach (GroupSight group in now.Groups.Values.OrderBy(group => group.Id))
            {
                before.Groups.TryGetValue(group.Id, out GroupSight earlier);
                string change = Change(earlier, group);
                if (change != null)
                {
                    events.Add(new AdvanceEvent { Kind = AdvanceWatchers.Assault, Tick = now.Tick, Detail = Describe(earlier, group, change) });
                }
            }
        }

        // What the group began to do, or null. A mech cluster that wakes defends its ground at first.
        private static string Change(GroupSight earlier, GroupSight group)
        {
            if (group.Attacking)
            {
                return earlier?.Attacking == true ? null : "attacking";
            }
            return earlier?.Asleep == true && !group.Asleep ? "awake" : null;
        }

        internal static bool IsAttack(Type toil, bool highDanger)
        {
            return highDanger ? !Matches(Gathering, toil) : Matches(OtherAttacks, toil);
        }

        private static bool Matches(Type[] kinds, Type toil)
        {
            return kinds.Any(kind => kind.IsAssignableFrom(toil));
        }

        private static string Describe(GroupSight earlier, GroupSight group, string change)
        {
            string stages = earlier == null ? group.Stage : earlier.Stage + " to " + group.Stage;
            return group.Label + " (" + group.Count + ") " + change + ": " + stages;
        }

        private static GroupSight See(Map map, Lord lord)
        {
            LordToil toil = lord.CurLordToil;
            if (toil == null)
            {
                return null;
            }
            List<Pawn> seen = lord.ownedPawns.Where(pawn => pawn.Spawned && !pawn.Downed && PawnReadService.Visible(map, pawn) &&
                pawn.HostileTo(Faction.OfPlayer)).ToList();
            if (seen.Count == 0)
            {
                return null;
            }
            return new GroupSight
            {
                Id = lord.loadID,
                Label = lord.faction?.Name ?? seen[0].KindLabel,
                Count = seen.Count,
                Stage = toil.GetType().Name.Replace("LordToil_", ""),
                Attacking = IsAttack(toil.GetType(), toil.ForceHighStoryDanger),
                Asleep = toil is LordToil_Sleep
            };
        }
    }
}
