using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;

// The colony's history: paging by message id and tick, and the watch on the game's own archive.
internal static partial class Program
{
    private static void RegisterHistoryChecks()
    {
        Test("History pages by message id and by tick, reports repeats once, starts over after a load, and flags recorded losses after the cursor", CheckHistoryPaging);
        Test("the History watch, on the game's own archive, sees culled entries go and flags arrivals culled between looks", CheckHistoryWatch);
    }

    private static void CheckHistoryPaging()
    {
        // Message_5 was loaded from a save, so its frame is from the session that made it.
        var entries = new List<object> { HistoryEntry("Letter_1", 10), HistoryEntry("Message_5", 12, 5, 999999), HistoryEntry("Letter_2", 20), HistoryEntry("Message_6", 20, 6, 110) };
        object first = HistoryPage(entries, null, 3, "load-a", 200, 20);
        Check(HistoryIds(first, "Entries").SequenceEqual(new[] { "Message_5", "Letter_2", "Message_6" }), "without a cursor, the latest entries come oldest first: " + string.Join(",", HistoryIds(first, "Entries")));
        Check(!Field<bool>(first, "More") && !Field<bool>(first, "Reset"), "the first page covers everything there");

        // Letter_0, a quest's letter numbered early, arrives late; Letter_9 arrives at the cursor's
        // own tick while paused.
        entries.Add(HistoryEntry("Letter_0", 30));
        entries.Add(HistoryEntry("Message_7", 25, 7, 300));
        entries.Add(HistoryEntry("Message_8", 31, 8, 310));
        entries.Add(HistoryEntry("Letter_9", 20));
        object second = HistoryPage(entries, HistoryCursor(first), 2, "load-a", 400, 31);
        Check(HistoryIds(second, "Entries").SequenceEqual(new[] { "Letter_9", "Message_7" }) && Field<bool>(second, "More"), "the first new page, oldest first, with more to come: " + string.Join(",", HistoryIds(second, "Entries")));
        object third = HistoryPage(entries, HistoryCursor(second), 2, "load-a", 410, 31);
        Check(HistoryIds(third, "Entries").SequenceEqual(new[] { "Letter_0", "Message_8" }) && !Field<bool>(third, "More"), "the next page continues without gaps or repeats: " + string.Join(",", HistoryIds(third, "Entries")));
        object quiet = HistoryPage(entries, HistoryCursor(third), 2, "load-a", 420, 31);
        Check(HistoryIds(quiet, "Entries").Length == 0 && HistoryIds(quiet, "Repeated").Length == 0, "with nothing new, nothing is returned");

        // The game repeats Message_6 while it shows: same id, a later tick and frame.
        entries[3] = HistoryEntry("Message_6", 40, 6, 500);
        object repeat = HistoryPage(entries, HistoryCursor(quiet), 20, "load-a", 510, 40);
        Check(HistoryIds(repeat, "Entries").Length == 0 && HistoryIds(repeat, "Repeated").SequenceEqual(new[] { "Message_6" }), "a repeated message comes back as repeated, not as a new entry");
        object after = HistoryPage(entries, HistoryCursor(repeat), 20, "load-a", 520, 40);
        Check(HistoryIds(after, "Entries").Length == 0 && HistoryIds(after, "Repeated").Length == 0, "a repeat is reported once");

        // Paused at the cursor's tick, a repeat moves only the frame; a frame from another
        // session at that tick is not a repeat.
        entries[5] = HistoryEntry("Message_7", 40, 7, 530);
        entries[6] = HistoryEntry("Message_8", 40, 8, 999999);
        object paused = HistoryPage(entries, HistoryCursor(after), 20, "load-a", 540, 40);
        Check(HistoryIds(paused, "Repeated").SequenceEqual(new[] { "Message_7" }), "a repeat while paused shows by its frame, counting only this session's frames: " + string.Join(",", HistoryIds(paused, "Repeated")));

        object other = HistoryPage(entries, HistoryCursor(after), 2, "load-b", 600, 40);
        Check(Field<bool>(other, "Reset") && HistoryIds(other, "Entries").SequenceEqual(new[] { "Message_7", "Message_8" }), "a cursor from another load starts over with the latest entries");

        object loss = Activator.CreateInstance(mod.GetType("RiMCP.Read.HistoryLoss", true));
        MethodInfo record = loss.GetType().GetMethod("Record");
        record.Invoke(loss, new[] { HistoryEntry("Letter_1", 10) });
        record.Invoke(loss, new[] { HistoryEntry("Message_5", 12, 5, 999999) });
        Check(!Field<bool>(HistoryPage(entries, HistoryCursor(after), 20, "load-a", 700, 40, loss), "Incomplete"), "losing entries already read is no gap");
        record.Invoke(loss, new[] { HistoryEntry("Message_9", 41, 9, 600) });
        Check(Field<bool>(HistoryPage(entries, HistoryCursor(after), 20, "load-a", 700, 41, loss), "Incomplete"), "losing a message after the cursor is a gap, though entries read are still there");
        object late = Activator.CreateInstance(mod.GetType("RiMCP.Read.HistoryLoss", true));
        late.GetType().GetMethod("Record").Invoke(late, new[] { HistoryEntry("Letter_20", 45) });
        Check(Field<bool>(HistoryPage(entries, HistoryCursor(after), 20, "load-a", 700, 46, late), "Incomplete"), "losing a letter after the cursor is a gap");
        ExpectBridgeError(400, () => HistoryPage(entries, "not-a-cursor", 20, "load-a", 0, 0));
    }

    private static void CheckHistoryWatch()
    {
        Type watcherType = mod.GetType("RiMCP.Read.HistoryWatcher", true);
        object watcher = Activator.CreateInstance(watcherType, true);
        object loss = Field<object>(watcher, "Loss");
        Archive archive = new Archive();
        Action<int> look = tick => watcherType.GetMethod("Look").Invoke(watcher, new object[] { archive, tick });
        Func<List<object>> entries = () => archive.ArchivablesListForReading.Select(each => Invoke("RiMCP.Read.HistoryEntry", "Of", each)).ToList();
        for (int i = 0; i < 200; i++) archive.Add(new FakeArchivable("Old_" + i, i));
        look(1000);
        string read = HistoryCursor(HistoryPage(entries(), null, 20, "load-a", 0, 1000, loss));

        archive.Add(new FakeArchivable("New_0", 1000));
        look(1000);
        object one = HistoryPage(entries(), read, 300, "load-a", 0, 1000, loss);
        Check(archive.ArchivablesListForReading.All(each => each.GetUniqueLoadID() != "Old_0") && Field<int>(loss, "Unseen") < 0 && !Field<bool>(one, "Incomplete"),
            "an arrival that culls an entry already read is seen go, and the entries left show nothing else went");
        Check(HistoryIds(one, "Entries").SequenceEqual(new[] { "New_0" }), "the arrival is read: " + string.Join(",", HistoryIds(one, "Entries")));

        // More arrivals between two looks than the tab keeps: the game culls every older entry, and
        // one of the new ones before the watch sees it.
        string caughtUp = HistoryCursor(one);
        for (int i = 1; i <= 201; i++) archive.Add(new FakeArchivable("New_" + i, 1001));
        look(1001);
        Check(archive.ArchivablesListForReading.Count == 200, "the game keeps only its limit");
        Check(Field<bool>(HistoryPage(entries(), caughtUp, 300, "load-a", 0, 1001, loss), "Incomplete"), "a reader caught up before the burst is told entries may be missing");
        FieldInfo unseen = loss.GetType().GetField("Unseen");
        object flagged = unseen.GetValue(loss);
        unseen.SetValue(loss, -1);
        Check(!Field<bool>(HistoryPage(entries(), caughtUp, 300, "load-a", 0, 1001, loss), "Incomplete"), "every entry the watch saw go had been read, so only the unseen one makes the gap");
        unseen.SetValue(loss, flagged);

        string after = HistoryCursor(HistoryPage(entries(), null, 20, "load-a", 0, 1001, loss));
        look(1001);
        Check(!Field<bool>(HistoryPage(entries(), after, 300, "load-a", 0, 1001, loss), "Incomplete"), "a reader caught up after the burst is not told again while nothing changes");
    }

    private sealed class FakeArchivable : IArchivable
    {
        private readonly string id;
        private readonly int tick;

        public FakeArchivable(string id, int tick)
        {
            this.id = id;
            this.tick = tick;
        }

        public UnityEngine.Texture ArchivedIcon => null;
        public UnityEngine.Color ArchivedIconColor => default(UnityEngine.Color);
        public string ArchivedLabel => id;
        public string ArchivedTooltip => id;
        public int CreatedTicksGame => tick;
        public bool CanCullArchivedNow => true;
        public LookTargets LookTargets => null;
        public void OpenArchived() { }
        public void ExposeData() { }
        public string GetUniqueLoadID() => id;
    }

    private static object HistoryEntry(string loadId, int tick, int messageId = -1, int frame = 0)
    {
        return Activator.CreateInstance(mod.GetType("RiMCP.Read.HistoryEntry", true), new object[] { null, loadId, tick, messageId, frame });
    }

    private static object HistoryPage(IEnumerable entries, string since, int limit, string loadId, int frame, int tick, object loss = null)
    {
        IList typed = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(mod.GetType("RiMCP.Read.HistoryEntry", true)));
        foreach (object entry in entries) typed.Add(entry);
        return Invoke("RiMCP.Read.EventHistory", "Page", typed, since, limit, loadId, frame, tick, loss);
    }

    private static string[] HistoryIds(object page, string field)
    {
        return Field<IEnumerable>(page, field).Cast<object>().Select(entry => Field<string>(entry, "LoadId")).ToArray();
    }

    private static string HistoryCursor(object page)
    {
        object next = Field<object>(page, "Next");
        return (string)next.GetType().GetMethod("Encode").Invoke(next, null);
    }
}
