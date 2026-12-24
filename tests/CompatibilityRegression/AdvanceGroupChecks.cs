using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;
using Verse.AI.Group;

// advance_time's assault stop: a hostile group that starts to attack.
internal static partial class Program
{
    private const string AssaultKind = "assault";
    private const int GroupStart = 100;
    private const int GroupFrame = GroupStart + 10;
    private const int RaidGroup = 5;
    private const int RaidSize = 8;
    private const string StageName = "Stage";
    private const string AttackName = "AssaultColony";

    private static void RegisterAdvanceGroupChecks()
    {
        Test("AS1_staging_ends", CheckStagingEnds);
        Test("AS2_attack_continues", CheckAttackContinues);
        Test("AS3_second_group", CheckSecondGroup);
        Test("AS4_attack_stages", CheckAttackStages);
        Test("AS5_cluster_wakes", CheckClusterWakes);
    }

    private static object Group(string stage, bool attacking, int id = RaidGroup)
    {
        return New("GroupSight", "Id", id, "Label", "Red Claws", "Count", RaidSize, "Stage", stage, "Attacking", attacking);
    }

    private static object Groups(object game, int tick, params object[] groups)
    {
        object observation = Observation(game, tick, TimeSpeed.Superfast);
        foreach (object group in groups)
        {
            Field<IDictionary>(observation, "Groups")[Field<int>(group, "Id")] = group;
        }
        return observation;
    }

    private static object GroupRun(object[] before, object[] now)
    {
        object game = new object();
        object run = AdvanceRun(game, Groups(game, GroupStart, before));
        Step(run, Groups(game, GroupFrame, now));
        return run;
    }

    private static void CheckStagingEnds()
    {
        object run = GroupRun(new[] { Group(StageName, false) }, new[] { Group(AttackName, true) });
        Check(Field<string>(run, "EndReason") == AssaultKind, "a staging group that attacks stops a default run");
        Check(Field<string>(Field<object>(run, "StoppedBy"), "Detail") == "Red Claws (" + RaidSize + ") attacking: " + StageName + " to " + AttackName,
            "the stop names the group and the change of stage");
    }

    private static void CheckAttackContinues()
    {
        object[] attack = { Group(AttackName, true) };
        Check(Events(GroupRun(attack, attack)).Length == 0, "a group already attacking does not stop the run");
        Check(Events(GroupRun(attack, new[] { Group("KidnapCover", true) })).Length == 0, "one attack stage after another is the same attack");
        Check(Events(GroupRun(attack, new[] { Group("ExitMap", false) })).Length == 0, "a group giving up does not stop the run");
        Check(Events(GroupRun(new[] { Group(StageName, false) }, new[] { Group(StageName, false) })).Length == 0, "a group still staging does not stop the run");
    }

    private static void CheckSecondGroup()
    {
        object run = GroupRun(new[] { Group(AttackName, true) }, new[] { Group(AttackName, true), Group(AttackName, true, RaidGroup + 1) });
        Check(Events(run).SequenceEqual(new[] { AssaultKind }), "a second group that arrives attacking stops the run");
        Check(Field<string>(Field<object>(run, "StoppedBy"), "Detail").EndsWith("attacking: " + AttackName, StringComparison.Ordinal), "a group with no earlier stage gives only the new one");
    }

    private static object Sleeper(string stage, bool asleep)
    {
        object group = Group(stage, false);
        SetFields(group, new object[] { "Asleep", asleep });
        return group;
    }

    private static void CheckClusterWakes()
    {
        object[] asleep = { Sleeper("Sleep", true) };
        object[] awake = { Sleeper("DefendPoint", false) };
        object run = GroupRun(asleep, awake);
        Check(Field<string>(run, "EndReason") == AssaultKind, "a cluster that wakes stops a default run though it only defends");
        Check(Field<string>(Field<object>(run, "StoppedBy"), "Detail") == "Red Claws (" + RaidSize + ") awake: Sleep to DefendPoint", "the stop says that it woke");
        Check(Events(GroupRun(asleep, asleep)).Length == 0, "a group still asleep does not stop the run");
        Check(Events(GroupRun(awake, awake)).Length == 0, "nor does one that was already awake");
        Check(Events(GroupRun(asleep, new[] { Group(AttackName, true) })).Length == 1, "waking to attack is one event");
    }

    private static void CheckAttackStages()
    {
        MethodInfo isAttack = mod.GetType("RiMCP.Command.AdvanceGroups", true).GetMethod("IsAttack", Static);
        Func<Type, bool, bool> attack = (toil, danger) => (bool)isAttack.Invoke(null, new object[] { toil, danger });
        Check(attack(typeof(LordToil_AssaultColony), true), "a high-danger stage is an attack");
        Check(!attack(typeof(LordToil_Stage), true) && !attack(typeof(LordToil_Siege), true), "staging and besieging are not");
        Check(attack(typeof(LordToil_ShamblerAssault), false), "an entity attack is one though the game does not call it high danger");
        Check(!attack(typeof(LordToil_ExitMap), false) && !attack(typeof(LordToil_DefendPoint), false), "leaving and defending are not");
    }
}
