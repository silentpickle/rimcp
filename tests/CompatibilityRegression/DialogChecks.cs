using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.Serialization;
using Verse;

// Answering a dialog: its pages, its options, the player taking over, and a letter's revision.
internal static partial class Program
{
    private static void RegisterDialogChecks()
    {
        Test("dialog answers name the page they read, and the player answering, closing, cancel, and revoked access end the interaction", CheckInteractionPages);
        Test("a count dialog takes a value within its range, and other dialogs take none", CheckCountDialog);
        Test("a player's answer that leaves the dialog open ends the agent's part, and changed options make a new page", CheckDialogTakeover);
        Test("dialog answers follow the press rules and keep their receipts after the dialog is forgotten", CheckDialogPressRules);
        Test("an answer to options that shrank since they were read is refused before its option's code is looked up", CheckLateAnswer);
        Test("a press that fails cancels the targeting it started and settles its dialog, and none runs while the player targets", CheckPressFailure);
    }

    private static void RegisterLetterRevisionChecks()
    {
        Test("letter revisions belong to one loaded game", CheckLetterRevision);
    }

    private static void CheckInteractionPages()
    {
        Type runner = mod.GetType("RiMCP.Command.Interactions", true);
        runner.GetMethod("Reset", Static).Invoke(null, null);
        Func<FakeDialog, object> start = fake => runner.GetMethod("Start", Static).Invoke(null, new object[] { "answer_letter", "Test letter", FakeAdapter(fake), null, null });
        Action<object, int, string> answer = (interaction, page, option) => AnswerPage(interaction, page, option, null);

        var fake = new FakeDialog();
        fake.OnChoose = id => fake.Key = "second";
        object first = start(fake);
        int page1 = Field<int>(first, "Page");
        answer(first, page1, "1");
        int page2 = Field<int>(first, "Page");
        Check(page2 > page1 && Field<string>(first, "State") == "open" && fake.Chosen.SequenceEqual(new[] { "1" }), "answering moves the dialog on to a new page");
        ExpectCommandError(409, () => answer(first, page1, "1"));
        Check(fake.Chosen.Count == 1, "an answer for a page no longer showing chooses nothing");
        ExpectCommandError(400, () => answer(first, page2, "9"));

        fake.Options[0][2] = "Yes, now";
        ExpectCommandError(409, () => answer(first, page2, "1"));
        fake.Options[0][2] = "Yes";
        mod.GetType("RiMCP.Command.Interactions", true).GetMethod("Update", Static).Invoke(null, null);
        int page3 = Field<int>(first, "Page");
        Check(page3 > page2, "options that change, and change back, are new pages to read");
        fake.NotReady = "still counting down";
        ExpectCommandError(409, () => answer(first, page3, "1"));
        fake.NotReady = null;
        fake.Covered = true;
        ExpectCommandError(409, () => answer(first, page3, "1"));
        fake.Covered = false;
        var disabled = new FakeDialog();
        disabled.Options[1][3] = "Nobody can go.";
        object refused = start(disabled);
        ExpectCommandError(409, () => answer(refused, Field<int>(refused, "Page"), "2"));
        Check(fake.Chosen.Count == 1 && disabled.Chosen.Count == 0, "refused answers choose nothing");

        fake.OnChoose = id => fake.Open = false;
        answer(first, page3, "2");
        Check(Field<string>(first, "State") == "answered", "an answer that closes the dialog ends it");
        ExpectCommandError(409, () => answer(first, page3, "2"));

        var taken = new FakeDialog();
        object byPlayer = start(taken);
        taken.Key = "the player's next question";
        ExpectCommandError(409, () => answer(byPlayer, Field<int>(byPlayer, "Page"), "1"));
        Check(Field<string>(byPlayer, "State") == "answeredByPlayer" && taken.Chosen.Count == 0, "the player answering first ends the interaction");
        var closing = new FakeDialog();
        object closed = start(closing);
        closing.Open = false;
        runner.GetMethod("Update", Static).Invoke(null, null);
        Check(Field<string>(closed, "State") == "closed", "a dialog closed by the player ends the interaction");

        var cancelling = new FakeDialog();
        object cancel = start(cancelling);
        ExpectCommandError(409, () => Invoke("RiMCP.Command.Interactions", "Cancel", cancel, Field<int>(cancel, "Page")));
        cancelling.CanCancel = true;
        Invoke("RiMCP.Command.Interactions", "Cancel", cancel, Field<int>(cancel, "Page"));
        Check(Field<string>(cancel, "State") == "cancelled" && cancelling.Cancelled, "a dialog that allows it is cancelled as Escape does");
        object revoked = start(new FakeDialog());
        Type interactionType = mod.GetType("RiMCP.Command.Interaction", true);
        ParameterExpression each = Expression.Parameter(interactionType);
        Delegate all = Expression.Lambda(typeof(Func<,>).MakeGenericType(interactionType, typeof(bool)), Expression.Constant(true), each).Compile();
        runner.GetMethod("Revoke", Static).Invoke(null, new object[] { all, "Turned off." });
        Check(Field<string>(revoked, "State") == "revoked", "turning the tool off revokes its open dialogs");
        ExpectCommandError(409, () => answer(revoked, Field<int>(revoked, "Page"), "1"));
        int newest = Field<int>(start(new FakeDialog()), "Page");
        Check(newest > page3, "page numbers are never reused");
        runner.GetMethod("Reset", Static).Invoke(null, null);
    }

    private static void CheckCountDialog()
    {
        Type runner = mod.GetType("RiMCP.Command.Interactions", true);
        runner.GetMethod("Reset", Static).Invoke(null, null);
        var fake = new FakeDialog();
        fake.Options = new List<string[]> { new[] { "ok", "0", "OK", null } };
        fake.OnChoose = id => fake.Open = false;
        object adapter = FakeAdapter(fake);
        int set = -1;
        adapter.GetType().GetField("Min").SetValue(adapter, 1);
        adapter.GetType().GetField("Max").SetValue(adapter, 75);
        adapter.GetType().GetField("SetValue").SetValue(adapter, (Action<int>)(value => set = value));
        object count = runner.GetMethod("Start", Static).Invoke(null, new object[] { "choose_pawn_action", "Pick up some", adapter, null, null });
        int page = Field<int>(count, "Page");
        ExpectCommandError(400, () => AnswerPage(count, page, "ok", null));
        ExpectCommandError(400, () => AnswerPage(count, page, "ok", 76));
        Check(set == -1 && fake.Chosen.Count == 0, "a missing or out-of-range count chooses nothing");
        AnswerPage(count, page, "ok", 30);
        Check(set == 30 && fake.Chosen.SequenceEqual(new[] { "ok" }) && Field<string>(count, "State") == "answered", "the count is set, then OK chosen");
        object plain = runner.GetMethod("Start", Static).Invoke(null, new object[] { "answer_letter", "A letter", FakeAdapter(new FakeDialog()), null, null });
        ExpectCommandError(400, () => AnswerPage(plain, Field<int>(plain, "Page"), "1", 3));
        runner.GetMethod("Reset", Static).Invoke(null, null);
    }

    private static void CheckDialogTakeover()
    {
        Type runner = mod.GetType("RiMCP.Command.Interactions", true);
        runner.GetMethod("Reset", Static).Invoke(null, null);
        Func<FakeDialog, object> start = fake => runner.GetMethod("Start", Static).Invoke(null, new object[] { "use_gizmo", "A box", FakeAdapter(fake), null, null });
        Action<object, int, string> answer = (interaction, page, option) => AnswerPage(interaction, page, option, null);

        var box = new FakeDialog();
        object taken = start(box);
        box.Activations++;
        ExpectCommandError(409, () => answer(taken, Field<int>(taken, "Page"), "1"));
        Check(Field<string>(taken, "State") == "answeredByPlayer" && box.Chosen.Count == 0, "a player's answer that leaves the box open is still the player's");

        var mine = new FakeDialog();
        object own = start(mine);
        answer(own, Field<int>(own, "Page"), "1");
        runner.GetMethod("Update", Static).Invoke(null, null);
        Check(Field<string>(own, "State") == "open", "the agent's own answer keeps the dialog the agent's");

        var changing = new FakeDialog();
        object dialog = start(changing);
        int first = Field<int>(dialog, "Page");
        changing.Options[1][2] = "No, never";
        runner.GetMethod("Update", Static).Invoke(null, null);
        int second = Field<int>(dialog, "Page");
        Check(second > first, "changed options make a new page");
        var described = (Dictionary<string, object>)runner.GetMethod("Describe", Static).Invoke(null, new[] { dialog });
        Check(((object[])described["options"]).Cast<Dictionary<string, object>>().Any(option => (string)option["text"] == "No, never"), "reading again shows the changed options");
        ExpectCommandError(409, () => answer(dialog, first, "2"));
        answer(dialog, second, "2");
        Check(changing.Chosen.SequenceEqual(new[] { "2" }), "the new page can be answered");
        runner.GetMethod("Reset", Static).Invoke(null, null);
    }

    private static void CheckDialogPressRules()
    {
        Type runner = mod.GetType("RiMCP.Command.Interactions", true);
        runner.GetMethod("Reset", Static).Invoke(null, null);
        Func<object> origin = () => Activator.CreateInstance(mod.GetType("RiMCP.Command.ActionOrigin", true));
        var fake = new FakeDialog();
        object dialog = runner.GetMethod("Start", Static).Invoke(null, new object[] { "answer_letter", "A letter", FakeAdapter(fake), null, null });
        string id = Field<string>(dialog, "Id");
        string body = "{\"page\":" + Field<int>(dialog, "Page") + ",\"option\":\"1\",\"requestId\":\"retry-1\"}";
        Func<object> send = () => Invoke("RiMCP.Command.DecisionCommandService", "AnswerDialog", Request("/v1/interactions/" + id + "/answer", "POST", body), Route("interactionId", id));
        object first = send();
        Check((int)first.GetType().GetField("StatusCode").GetValue(first) == 200 && fake.Chosen.Count == 1, "the answer runs once");
        runner.GetMethod("Reset", Static).Invoke(null, null);
        object again = send();
        var json = Json.Deserialize<Dictionary<string, object>>((string)again.GetType().GetField("Body").GetValue(again));
        Check((int)again.GetType().GetField("StatusCode").GetValue(again) == 200 && !(bool)json["changed"] && fake.Chosen.Count == 1, "a retry gets its receipt after the dialog is forgotten, without answering again");

        Type runtime = mod.GetType("RiMCP.Bridge.BridgeRuntime", true);
        FieldInfo settingsField = runtime.GetField("settings", Static);
        object saved = settingsField.GetValue(null);
        object settings = Activator.CreateInstance(mod.GetType("RiMCP.Settings.RiMCPSettings", true));
        settings.GetType().GetField("AllowModActions").SetValue(settings, false);
        try
        {
            settingsField.SetValue(null, settings);
            object modded = origin();
            modded.GetType().GetField("Mod").SetValue(modded, "Some mod");
            var modFake = new FakeDialog();
            object modDialog = runner.GetMethod("Start", Static).Invoke(null, new object[] { "use_gizmo", "A mod's menu", FakeAdapter(modFake), null, modded });
            string modId = Field<string>(modDialog, "Id");
            string modBody = "{\"page\":" + Field<int>(modDialog, "Page") + ",\"option\":\"1\"}";
            ExpectCommandError(403, () => Invoke("RiMCP.Command.DecisionCommandService", "AnswerDialog", Request("/v1/interactions/" + modId + "/answer", "POST", modBody), Route("interactionId", modId)));
            Check(modFake.Chosen.Count == 0, "a mod's dialog is not answered while mods' content is off");
        }
        finally
        {
            settingsField.SetValue(null, saved);
            runner.GetMethod("Reset", Static).Invoke(null, null);
        }
    }

    private static void CheckLetterRevision()
    {
        Letter letter = (Letter)FormatterServices.GetUninitializedObject(typeof(StandardLetter));
        letter.ID = 7;
        Type choiceType = mod.GetType("RiMCP.Read.LetterChoice", true);
        IList choices = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(choiceType));
        choices.Add(Activator.CreateInstance(choiceType, 0, "1", "Accept", null));
        MethodInfo revision = mod.GetType("RiMCP.Read.LetterChoices", true).GetMethod("Revision", Static);
        string a = (string)revision.Invoke(null, new object[] { "session-1", letter, choices });
        string b = (string)revision.Invoke(null, new object[] { "session-2", letter, choices });
        Check(a != b, "the same letter and options in another loaded game have another revision");
        Check(a == (string)revision.Invoke(null, new object[] { "session-1", letter, choices }), "a revision is stable within one loaded game");
    }

    private static void CheckLateAnswer()
    {
        Type runner = mod.GetType("RiMCP.Command.Interactions", true);
        runner.GetMethod("Reset", Static).Invoke(null, null);
        Type optionType = mod.GetType("RiMCP.Command.DialogOption", true);
        var fake = new FakeDialog();
        fake.Options.Add(new[] { "3", "2", "Later", null });
        object adapter = FakeAdapter(fake);
        // As in a node tree, an option's code is found by its place among the options showing now.
        FieldInfo callback = adapter.GetType().GetField("Callback");
        callback.SetValue(adapter, Typed(callback.FieldType, args => fake.Options[(int)optionType.GetField("Index").GetValue(args[0])] == null ? null : (Action)(() => { })));
        object dialog = runner.GetMethod("Start", Static).Invoke(null, new object[] { "answer_letter", "A letter", adapter, null, null });
        string id = Field<string>(dialog, "Id");
        string body = "{\"page\":" + Field<int>(dialog, "Page") + ",\"option\":\"3\"}";
        fake.Options.RemoveRange(1, 2);
        ExpectCommandError(409, () => Invoke("RiMCP.Command.DecisionCommandService", "AnswerDialog", Request("/v1/interactions/" + id + "/answer", "POST", body), Route("interactionId", id)));
        Check(fake.Chosen.Count == 0, "nothing is chosen");
        runner.GetMethod("Reset", Static).Invoke(null, null);
    }

    private static void CheckPressFailure()
    {
        Type targets = mod.GetType("RiMCP.Command.Targets", true);
        FieldInfo active = targets.GetField("Active", Static);
        FieldInfo cancel = targets.GetField("Cancel", Static);
        object savedActive = active.GetValue(null);
        object savedCancel = cancel.GetValue(null);
        Type runner = mod.GetType("RiMCP.Command.Interactions", true);
        runner.GetMethod("Reset", Static).Invoke(null, null);
        bool targeting = false;
        int cancels = 0;
        try
        {
            active.SetValue(null, (Func<bool>)(() => targeting));
            cancel.SetValue(null, (Action)(() => { targeting = false; cancels++; }));
            var fake = new FakeDialog();
            fake.OnChoose = option => { targeting = true; throw new InvalidOperationException("the option failed"); };
            object dialog = runner.GetMethod("Start", Static).Invoke(null, new object[] { "use_gizmo", "A box", FakeAdapter(fake), null, null });
            string id = Field<string>(dialog, "Id");
            Func<int, object> answer = page => Invoke("RiMCP.Command.DecisionCommandService", "AnswerDialog",
                Request("/v1/interactions/" + id + "/answer", "POST", "{\"page\":" + page + ",\"option\":\"1\"}"), Route("interactionId", id));
            int first = Field<int>(dialog, "Page");
            bool failed = false;
            try
            {
                answer(first);
            }
            catch (InvalidOperationException)
            {
                failed = true;
            }
            Check(failed, "the option's failure reaches the caller");
            Check(!targeting && cancels == 1, "targeting the failed press started is cancelled");
            int settled = Field<int>(dialog, "Page");
            Check(settled > first && Field<string>(dialog, "State") == "open", "the dialog is settled on a new page, so the failed answer is not taken for the player's");

            targeting = true;
            ExpectCommandError(409, () => answer(settled));
            Check(fake.Chosen.Count == 1 && Field<int>(dialog, "Page") == settled && cancels == 1, "while the player targets, nothing runs and their targeting is left alone");
        }
        finally
        {
            active.SetValue(null, savedActive);
            cancel.SetValue(null, savedCancel);
            runner.GetMethod("Reset", Static).Invoke(null, null);
        }
    }

    private sealed class FakeDialog
    {
        public int Activations;
        public object Key = "first";
        public bool Open = true;
        public bool CanCancel;
        public bool Cancelled;
        public bool Covered;
        public string NotReady;
        public List<string[]> Options = new List<string[]> { new[] { "1", "0", "Yes", null }, new[] { "2", "1", "No", null } };
        public List<string> Chosen = new List<string>();
        public Action<string> OnChoose = id => { };
    }

    // As Press.Execute answers: checked against the page, chosen, then settled even if it failed.
    private static object AnswerPage(object interaction, int page, string option, object value, object input = null)
    {
        Type runner = mod.GetType("RiMCP.Command.Interactions", true);
        object given = input ?? mod.GetType("RiMCP.Command.DialogInput", true).GetField("None", Static).GetValue(null);
        object[] args = { interaction, page, option, value, given, null };
        object chosen;
        try
        {
            chosen = runner.GetMethod("Prepare", Static).Invoke(null, args);
        }
        catch (TargetInvocationException e)
        {
            throw e.InnerException ?? e;
        }
        try
        {
            ((Action)args[args.Length - 1])();
        }
        finally
        {
            runner.GetMethod("Settle", Static).Invoke(null, new[] { interaction });
        }
        return chosen;
    }

    private static object FakeAdapter(FakeDialog fake)
    {
        Type adapterType = mod.GetType("RiMCP.Command.DialogAdapter", true);
        Type optionType = mod.GetType("RiMCP.Command.DialogOption", true);
        object adapter = Activator.CreateInstance(adapterType);
        Action<string, object> set = (name, value) => adapterType.GetField(name).SetValue(adapter, value);
        set("Kind", "dialog");
        set("IsOpen", (Func<bool>)(() => fake.Open));
        set("PageKey", (Func<object>)(() => fake.Key));
        set("Title", (Func<string>)(() => null));
        set("Question", (Func<string>)(() => "Do you agree?"));
        set("CanCancel", (Func<bool>)(() => fake.CanCancel));
        set("Cancel", (Action)(() => { fake.Cancelled = true; fake.Open = false; }));
        set("Covered", (Func<bool>)(() => fake.Covered));
        set("Options", Typed(adapterType.GetField("Options").FieldType, args =>
        {
            IList list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(optionType));
            foreach (string[] option in fake.Options) list.Add(Activator.CreateInstance(optionType, option[0], int.Parse(option[1]), option[2], option[3]));
            return list;
        }));
        set("NotReady", Typed(adapterType.GetField("NotReady").FieldType, args => fake.NotReady));
        set("Activations", (Func<int>)(() => fake.Activations));
        set("Choose", Typed(adapterType.GetField("Choose").FieldType, args =>
        {
            string id = (string)optionType.GetField("Id").GetValue(args[0]);
            fake.Activations++;
            fake.Chosen.Add(id);
            fake.OnChoose(id);
            return null;
        }));
        return adapter;
    }
}
