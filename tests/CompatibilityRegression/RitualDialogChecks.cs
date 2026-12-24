using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

// The ritual window as a dialog: what a requested cast is refused for before the game is asked, the
// game's members the mod reads, and the inputs an answer may give. The window itself needs the game's textures and
// a loaded map, so filling a cast and beginning a ritual can only be checked live.
internal static partial class Program
{
    private const string CastRules = "RiMCP.Command.RitualCastRules";
    private const string RitualWindowType = "RiMCP.Command.RitualDialog";
    private const string SpeakerRole = "speaker";
    private const string HelperRole = "helper";
    private const string FirstPawn = "Human1";
    private const string ThirdPawn = "Human3";
    private const int HelperLimit = 2;
    private const float RareWeight = 1f;
    private const float CommonWeight = 3f;
    private const float RareShare = 0.25f;
    private const float CommonShare = 0.75f;
    private static readonly string[] WrongPairs = { null, "", "speaker", "speaker=", "=Human1", "speaker=Human1=Human2" };
    private static readonly string[] Watchers = { "Ann", "Bo" };
    private static readonly float[] TwoWeights = { RareWeight, CommonWeight };
    private static readonly float[] NoWeight = { 0f };
    private static readonly Type[] RoleKinds = { typeof(RitualRole), typeof(PsychicRitualRoleDef) };
    private static readonly string[] CastInput = { "rolePawns" };
    private static readonly string[] FillThenChoose = { "fill", "choose" };
    private static readonly KeyValuePair<string, string[]>[] OneSpeaker =
    {
        new KeyValuePair<string, string[]>("Speaker", new[] { "Sera" }),
        new KeyValuePair<string, string[]>("Helper", Array.Empty<string>())
    };

    private static void RegisterRitualDialogChecks()
    {
        Test("SU1_cast_pairs", CheckCastPairs);
        Test("SU1_cast_refusals", CheckCastRefusals);
        Test("SU1_begin_text", CheckBeginText);
        Test("SU2_window_members", CheckRitualWindowMembers);
        Test("SU2_outcome_shares", CheckOutcomeShares);
        Test("SU2_launch_warnings", CheckLaunchWarnings);
        Test("SU3_unwanted_input", CheckUnwantedInput);
        Test("SU3_input_order", CheckInputOrder);
        Test("SU5_missing_obligation", CheckMissingObligation);
    }

    private static object RitualSlots()
    {
        Type slotType = mod.GetType("RiMCP.Command.RitualSlot", true);
        var slots = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(slotType));
        slots.Add(RitualSlotOf(slotType, SpeakerRole, 1));
        slots.Add(RitualSlotOf(slotType, HelperRole, HelperLimit));
        slots.Add(RitualSlotOf(slotType, "singer", null));
        return slots;
    }

    private static object RitualSlotOf(Type slotType, string id, int? max)
    {
        object slot = Activator.CreateInstance(slotType);
        slotType.GetField("Id").SetValue(slot, id);
        slotType.GetField("Label").SetValue(slot, id);
        slotType.GetField("Max").SetValue(slot, max);
        return slot;
    }

    // Pairs separated by spaces, or null for none.
    private static string CastRefusal(string rolePawns, string spectator = null, bool takesSpectators = true)
    {
        string[] spectators = spectator == null ? null : new[] { spectator };
        return (string)Invoke(CastRules, "Refusal", RitualSlots(), CastPairs(rolePawns?.Split(' ')), spectators, takesSpectators);
    }

    private static List<KeyValuePair<string, string>> CastPairs(string[] entries)
    {
        return (List<KeyValuePair<string, string>>)Invoke(CastRules, "Pairs", new object[] { entries });
    }

    private static void CheckCastPairs()
    {
        KeyValuePair<string, string> pair = CastPairs(new[] { " " + SpeakerRole + " = " + FirstPawn + " " }).Single();
        Check(pair.Key == SpeakerRole && pair.Value == FirstPawn, "a pair is read with its spaces trimmed");
        Check(CastPairs(null).Count == 0, "no entries make no pairs");
        foreach (string wrong in WrongPairs)
        {
            ExpectCommandError(400, () => CastPairs(new[] { wrong }));
        }
    }

    private static void CheckCastRefusals()
    {
        Check(CastRefusal("speaker=Human1 helper=Human2", ThirdPawn) == null, "a cast within the roles is asked of the game");
        Check(CastRefusal("SPEAKER=Human1") == null, "a role's id is matched without case");
        string unknown = CastRefusal("dancer=Human1");
        Check(unknown != null && unknown.Contains("dancer") && unknown.Contains(HelperRole), "an unknown role is refused, naming the roles there are");
        Check(CastRefusal("speaker=Human1 helper=Human1").Contains(FirstPawn), "a pawn takes one role");
        Check(CastRefusal("speaker=Human1", FirstPawn) != null, "a pawn with a role does not also watch");
        Check(CastRefusal("helper=Human1 helper=Human2") == null, "a role is filled up to its limit");
        Check(CastRefusal("helper=Human1 helper=Human2 helper=Human3").Contains("At most 2"), "one more than the limit is refused, with the limit");
        Check(CastRefusal("singer=Human1 singer=Human2 singer=Human3") == null, "a role without a limit takes any number");
        Check(CastRefusal(null, FirstPawn, takesSpectators: false) != null, "a ritual without spectators refuses them");
    }

    private static void CheckBeginText()
    {
        string text = (string)Invoke(CastRules, "BeginText", "Begin", OneSpeaker, Watchers);
        Check(text == "Begin (Speaker: Sera; spectators: Ann, Bo)", "the begin option names the cast, so another cast is another page: " + text);
        string empty = (string)Invoke(CastRules, "BeginText", "Begin", Array.Empty<KeyValuePair<string, string[]>>(), Array.Empty<string>());
        Check(empty == "Begin (nobody takes part yet)", "an empty cast says so: " + empty);
    }

    // The window is driven through these members, so an update that renames one is noticed here.
    private static void CheckRitualWindowMembers()
    {
        Type window = mod.GetType(RitualWindowType, true);
        foreach (FieldInfo member in window.GetFields(Static).Where(field => typeof(MemberInfo).IsAssignableFrom(field.FieldType)))
        {
            Check(member.GetValue(null) != null, "the game's ritual window still has what " + member.Name + " reads");
        }
        foreach (Type role in RoleKinds)
        {
            Type cast = mod.GetType("RiMCP.Command.RitualCast`1", true).MakeGenericType(role);
            foreach (FieldInfo member in cast.GetFields(Static).Where(field => typeof(MemberInfo).IsAssignableFrom(field.FieldType)))
            {
                Check(member.GetValue(null) != null, "the pawn list for " + role.Name + " still has what " + member.Name + " reads");
            }
        }
    }

    private static void CheckOutcomeShares()
    {
        var shares = (float?[])Invoke(RitualWindowType, "Shares", TwoWeights);
        Check(shares[0] == RareShare && shares[1] == CommonShare, "outcomes share the total weight");
        Check(((float?[])Invoke(RitualWindowType, "Shares", NoWeight)).Single() == null, "outcomes without weight have no chance to show");
        Check(((float?[])Invoke(RitualWindowType, "Shares", Array.Empty<float>())).Length == 0, "a ritual without outcomes shows none");
    }

    private static string LaunchText(bool visitorsLeave, bool animalsBoard, bool mechsBoard)
    {
        return string.Join("|", ((IEnumerable<string>)Invoke(RitualWindowType, "LaunchWarnings", visitorsLeave, animalsBoard, mechsBoard)).ToArray());
    }

    private static void CheckLaunchWarnings()
    {
        Check(LaunchText(false, false, false).Length == 0, "a launch with every checkbox off warns of nothing");
        Check(LaunchText(true, false, false).Contains("visitor"), "a launch says it sends visitors away");
        Check(LaunchText(false, true, false).Contains("animal"), "a launch says it boards the animals");
        Check(LaunchText(false, false, true).Contains("mech"), "a launch says it boards the mechs");
    }

    private static object DialogInputOf(string field, params string[] values)
    {
        object input = Activator.CreateInstance(mod.GetType("RiMCP.Command.DialogInput", true), true);
        input.GetType().GetField(field).SetValue(input, values);
        return input;
    }

    private static object StartFake(object adapter)
    {
        return mod.GetType("RiMCP.Command.Interactions", true).GetMethod("Start", Static).Invoke(null, new object[] { "use_gizmo", "A ritual", adapter, null, null });
    }

    private static void CheckUnwantedInput()
    {
        var fake = new FakeDialog();
        object dialog = StartFake(FakeAdapter(fake));
        ExpectCommandError(400, () => AnswerPage(dialog, Field<int>(dialog, "Page"), "1", null, DialogInputOf("RolePawns", "speaker=Human1")));
        Check(fake.Chosen.Count == 0, "a dialog that takes no cast refuses one and chooses nothing");
        AnswerPage(dialog, Field<int>(dialog, "Page"), "1", null);
        Check(fake.Chosen.Count == 1, "it is answered without one");
    }

    private static void CheckInputOrder()
    {
        var fake = new FakeDialog();
        object adapter = FakeAdapter(fake);
        var order = new List<string>();
        string refusal = "Not now.";
        fake.OnChoose = id => order.Add("choose");
        Action<string, object> set = (name, value) => adapter.GetType().GetField(name).SetValue(adapter, value);
        set("Takes", CastInput);
        set("InputRefusal", Typed(adapter.GetType().GetField("InputRefusal").FieldType, args => refusal));
        set("Fill", Typed(adapter.GetType().GetField("Fill").FieldType, args =>
        {
            order.Add("fill");
            return null;
        }));
        object dialog = StartFake(adapter);
        object input = DialogInputOf("RolePawns", "speaker=Human1");
        ExpectCommandError(409, () => AnswerPage(dialog, Field<int>(dialog, "Page"), "1", null, input));
        ExpectCommandError(400, () => AnswerPage(dialog, Field<int>(dialog, "Page"), "1", null, DialogInputOf("SpectatorIds", FirstPawn)));
        Check(order.Count == 0, "a refused input fills in and chooses nothing");
        refusal = null;
        AnswerPage(dialog, Field<int>(dialog, "Page"), "1", null, input);
        Check(order.SequenceEqual(FillThenChoose), "the inputs are filled in before the option is chosen");
        mod.GetType("RiMCP.Command.Interactions", true).GetMethod("Reset", Static).Invoke(null, null);
    }

    // A funeral is neither held at any time nor on a date, and its target check reads the obligation.
    private static void CheckMissingObligation()
    {
        Func<bool, RitualObligationTrigger[], bool> without = (anytime, triggers) =>
        {
            var ritual = (Precept_Ritual)FormatterServices.GetUninitializedObject(typeof(Precept_Ritual));
            ritual.isAnytime = anytime;
            ritual.obligationTriggers = triggers?.ToList();
            return (bool)Invoke("RiMCP.Command.RitualCommandService", "WorksWithoutObligation", ritual);
        };
        var funeral = (RitualObligationTrigger)FormatterServices.GetUninitializedObject(typeof(RitualObligationTrigger_MemberDied));
        var date = (RitualObligationTrigger)FormatterServices.GetUninitializedObject(typeof(RitualObligationTrigger_Date));
        Check(!without(false, new[] { funeral }) && !without(false, null), "a funeral needs its obligation");
        Check(without(true, null), "a ritual held at any time needs none");
        Check(without(false, new[] { funeral, date }), "a ritual with a date is asked about without one, as the game does");
    }
}
