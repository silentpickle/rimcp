using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

// set_mech_group and list_mech_groups on a hand-built mechanitor: which requests are refused, how a
// group and a mech are found, and what moving mechs and setting a mode change. Who counts as a
// mechanitor needs Biotech and a faction, so it can only be checked live.
internal static partial class Program
{
    private const string MechService = "RiMCP.Command.MechGroupService";
    private const string SetGroupPath = "/v1/mechanitors/x/groups/1";
    private const int MechGroupCount = 2;
    private const int FirstMechNumber = 31;
    private const int SecondMechNumber = 32;
    private const int TooManyMechs = 51;

    private static void RegisterMechGroupChecks()
    {
        Test("MG1_empty_change", CheckMechGroupArguments);
        Test("MG2_group_number", CheckMechGroupNumber);
        Test("MG3_mech_lookup", CheckMechLookup);
        Test("MG4_group_changes", CheckMechGroupChanges);
        Test("MG5_group_rows", CheckMechGroupRows);
    }

    private static Pawn RegressionMech(int number)
    {
        Pawn mech = HealthPawn();
        mech.def.defName = "RegressionMech";
        mech.thingIDNumber = number;
        mech.Name = new NameSingle("Mech " + number);
        return mech;
    }

    // Two groups; both mechs are overseen, and both start in the first group.
    private static Pawn_MechanitorTracker RegressionMechanitor(MechWorkModeDef mode, params Pawn[] mechs)
    {
        Pawn mechanitor = HealthPawn();
        mechanitor.relations = new Pawn_RelationsTracker(mechanitor);
        var tracker = new Pawn_MechanitorTracker(mechanitor);
        mechanitor.mechanitor = tracker;
        for (int i = 0; i < MechGroupCount; i++)
        {
            var group = new MechanitorControlGroup(tracker);
            group.SetWorkMode(mode);
            tracker.controlGroups.Add(group);
        }
        foreach (Pawn mech in mechs)
        {
            mechanitor.relations.DirectRelations.Add(new DirectPawnRelation(PawnRelationDefOf.Overseer, mech, 0));
            tracker.controlGroups[0].AssignedMechs.Add(UnstampedMech(mech));
        }
        return tracker;
    }

    private static AssignedMech UnstampedMech(Pawn mech)
    {
        var assigned = (AssignedMech)FormatterServices.GetUninitializedObject(typeof(AssignedMech));
        assigned.pawn = mech;
        return assigned;
    }

    private static void CheckMechGroupArguments()
    {
        Action<string> set = json => Invoke(MechService, "Set", Request(SetGroupPath, "PUT", json), Route());
        ExpectCommandError(BadRequest400, () => set("{}"));
        ExpectCommandError(BadRequest400, () => set("{\"mechIds\":[]}"));
        string many = string.Join(",", Enumerable.Range(0, TooManyMechs).Select(i => "\"m" + i + "\"").ToArray());
        ExpectCommandError(BadRequest400, () => set("{\"mechIds\":[" + many + "]}"));
    }

    private static void CheckMechGroupNumber()
    {
        Pawn_MechanitorTracker tracker = RegressionMechanitor(new MechWorkModeDef());
        for (int i = 0; i < MechGroupCount; i++)
        {
            Check(Invoke(MechService, "Group", tracker, (i + 1).ToString(CultureInfo.InvariantCulture)) == tracker.controlGroups[i], "group " + (i + 1) + " is found");
        }
        foreach (string number in new[] { "0", "-1", "x", "", (MechGroupCount + 1).ToString(CultureInfo.InvariantCulture) })
        {
            ExpectCommandError(NotFound, () => Invoke(MechService, "Group", tracker, number));
        }
    }

    private static void CheckMechLookup()
    {
        Pawn first = RegressionMech(FirstMechNumber);
        Pawn stranger = RegressionMech(SecondMechNumber);
        Pawn_MechanitorTracker tracker = RegressionMechanitor(new MechWorkModeDef(), first);
        Func<string[], List<Pawn>> find = ids => (List<Pawn>)Invoke(MechService, "Mechs", tracker, ids);
        Check(find(new[] { first.ThingID, first.ThingID }).SequenceEqual(new[] { first }), "a mech named twice counts once");
        Check(find(null).Count == 0 && find(Array.Empty<string>()).Count == 0, "no ids is no mechs");
        ExpectCommandError(NotFound, () => find(new[] { first.ThingID, stranger.ThingID }));
    }

    // Moving a mech, or changing the mode of a group that has one, makes the game read ModsConfig, which only a
    // running game has; docs/verification.md lists both as live checks.
    private static void CheckMechGroupChanges()
    {
        var work = new MechWorkModeDef { defName = "RegressionWork" };
        var escort = new MechWorkModeDef { defName = "RegressionEscort" };
        Pawn mech = RegressionMech(FirstMechNumber);
        Pawn_MechanitorTracker tracker = RegressionMechanitor(work, mech);
        MechanitorControlGroup full = tracker.controlGroups[0];
        MechanitorControlGroup empty = tracker.controlGroups[1];
        Func<MechanitorControlGroup, Pawn[], MechWorkModeDef, int> moved = (group, mechs, mode) =>
            ((List<Pawn>)Invoke(MechService, "Apply", group, mechs.ToList(), mode)).Count;

        Check(moved(full, new[] { mech }, null) == 0, "a mech already in the group is no move");
        Check(moved(full, new[] { mech }, work) == 0 && full.WorkMode == work, "the mode it has is no change");
        Check(moved(empty, Array.Empty<Pawn>(), null) == 0 && empty.WorkMode == work, "no mode given leaves the mode");
        Check(moved(empty, Array.Empty<Pawn>(), escort) == 0 && empty.WorkMode == escort, "the mode given is set");
        Check(full.WorkMode == work && full.MechsForReading.SequenceEqual(new[] { mech }), "the other group is untouched");
    }

    private static void CheckMechGroupRows()
    {
        var work = new MechWorkModeDef { defName = "RegressionWork" };
        Pawn_MechanitorTracker tracker = RegressionMechanitor(work, RegressionMech(FirstMechNumber), RegressionMech(SecondMechNumber));
        var rows = ((object[])Invoke(MechService, "DescribeGroups", tracker)).Cast<Dictionary<string, object>>().ToList();
        Check(rows.Select(row => (int)row["group"]).SequenceEqual(new[] { 1, MechGroupCount }), "groups are numbered from 1");
        Check(rows.Select(row => ((Array)row["mechs"]).Length).SequenceEqual(new[] { MechGroupCount, 0 }), "each group lists its own mechs");
        Check(rows.All(row => row["workMode"] != null), "each group has a mode");
    }
}
