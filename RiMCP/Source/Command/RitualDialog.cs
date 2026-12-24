using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RiMCP.Read;
using RiMCP.Util;
using Verse;
using Verse.AI.Group;
using static RiMCP.Util.GameText;

namespace RiMCP.Command
{
    // The game's ritual window. Why it and not a list of rituals: docs/DESIGN.md#ritual-window
    internal static class RitualDialog
    {
        public const string Kind = "ritual";
        public const string BeginId = "begin";
        public const string CastId = "cast";

        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly Type Base = typeof(Dialog_BeginLordJob);
        private static readonly FieldInfo Drawer = Base.GetField("participantsDrawer", Instance);
        private static readonly MethodInfo BlockingIssues = Base.GetMethod("BlockingIssues", Instance);
        private static readonly MethodInfo Start = Base.GetMethod("Start", Instance);
        private static readonly MethodInfo QualityFactors = Base.GetMethod("PopulateQualityFactors", Instance);
        private static readonly MethodInfo OutcomeList = Base.GetMethod("PopulateOutcomePossibilities", Instance);
        private static readonly FieldInfo BeginAction = typeof(Dialog_BeginRitual).GetField("action", Instance);
        private static readonly FieldInfo ExtraInfos = typeof(Dialog_BeginRitual).GetField("extraInfos", Instance);
        private static readonly FieldInfo Assignments = typeof(Dialog_BeginRitual).GetField("assignments", Instance);
        private static readonly FieldInfo RitualField = typeof(Dialog_BeginRitual).GetField("ritual", Instance);
        private static readonly FieldInfo TargetField = typeof(Dialog_BeginRitual).GetField("target", Instance);
        private static readonly FieldInfo ObligationField = typeof(Dialog_BeginRitual).GetField("obligation", Instance);
        private static readonly FieldInfo OutcomeField = typeof(Dialog_BeginRitual).GetField("outcome", Instance);
        private static readonly FieldInfo VisitorsLeave = typeof(Dialog_BeginGravshipLaunch).GetField("forceVisitorsToLeave", Instance);
        private static readonly FieldInfo AnimalsBoard = typeof(Dialog_BeginGravshipLaunch).GetField("boardColonyAnimals", Instance);
        private static readonly FieldInfo MechsBoard = typeof(Dialog_BeginGravshipLaunch).GetField("boardColonyMechs", Instance);
        private static readonly FieldInfo PsychicDef = typeof(Dialog_BeginPsychicRitual).GetField("psychicRitualDef", Instance);
        private static readonly FieldInfo PsychicAssignments = typeof(Dialog_BeginPsychicRitual).GetField("assignments", Instance);
        private static readonly MethodInfo SleepingPawns = typeof(Dialog_BeginPsychicRitual).GetMethod("SleepingPawns", BindingFlags.Static | BindingFlags.NonPublic);
        private static readonly MethodInfo DraftedPawns = typeof(Dialog_BeginPsychicRitual).GetMethod("DraftedPawns", BindingFlags.Static | BindingFlags.NonPublic);

        public static DialogAdapter For(Dialog_BeginLordJob dialog)
        {
            IRitualCast cast = dialog == null ? null : CastOf(dialog);
            return cast == null ? null : new DialogAdapter
            {
                Kind = Kind,
                Window = dialog,
                IsOpen = () => Find.WindowStack.IsOpen(dialog),
                PageKey = () => dialog,
                Title = () => Text(dialog.HeaderLabel),
                Question = () => Join(Text(dialog.DescriptionLabel), Text(dialog.ExtraExplanationLabel)),
                Options = () => Options(dialog, cast),
                NotReady = option => null,
                CanCancel = () => true,
                Choose = option => Choose(dialog, option),
                Cancel = () => dialog.Close(),
                Covered = () => DialogAdapter.Covers(dialog),
                Callback = option => Code(dialog),
                Takes = new[] { DialogInput.RolePawnsField, DialogInput.SpectatorIdsField },
                InputRefusal = (option, input) => InputRefusal(cast, option, input),
                Fill = cast.Apply,
                Fields = () => Describe(dialog, cast)
            };
        }

        // Each outcome's share, as the window works it out; null when the game gives no weights.
        internal static float?[] Shares(float[] weights)
        {
            float total = weights.Sum();
            return weights.Select(weight => total > 0f ? (float?)(weight / total) : null).ToArray();
        }

        // The cast is changed on its own, so it is always read back before the ritual begins.
        private static string InputRefusal(IRitualCast cast, DialogOption option, DialogInput input)
        {
            bool given = input.Given().Any();
            if (option.Id == BeginId)
            {
                return given ? "Change who takes part with option " + CastId + ", read the new page, then choose " + BeginId + "." : null;
            }
            return given ? cast.Refusal(input) : "Give rolePawns, spectatorIds, or both.";
        }

        private static List<DialogOption> Options(Dialog_BeginLordJob dialog, IRitualCast cast)
        {
            string[] blockers = Blockers(dialog);
            string begin = RitualCastRules.BeginText(Text(dialog.OkButtonLabel),
                cast.Slots().Select(slot => new KeyValuePair<string, string[]>(slot.Label, Names(cast.In(slot.Id)))), Names(cast.Spectators));
            return new List<DialogOption>
            {
                new DialogOption(BeginId, 0, begin, blockers.Length == 0 ? null : string.Join(" ", blockers)),
                new DialogOption(CastId, 1, "Change who takes part (give rolePawns, spectatorIds, or both)", null)
            };
        }

        // Its Start asks the game's own questions first, such as a warning about a role change.
        private static void Choose(Dialog_BeginLordJob dialog, DialogOption option)
        {
            if (option.Id == BeginId)
            {
                Reflect.Call(Start, dialog);
            }
        }

        // Whose code beginning runs, so a mod's ritual counts as mod content.
        private static Delegate Code(Dialog_BeginLordJob dialog)
        {
            Delegate action = dialog is Dialog_BeginRitual ? BeginAction?.GetValue(dialog) as Delegate : null;
            MethodInfo own = dialog.GetType().GetMethod(Start.Name, Instance);
            return action ?? Delegate.CreateDelegate(typeof(Action), dialog, own);
        }

        private static Dictionary<string, object> Describe(Dialog_BeginLordJob dialog, IRitualCast cast)
        {
            object[] args = { null };
            var factors = (List<QualityFactor>)Reflect.Call(QualityFactors, dialog, args);
            var quality = (FloatRange)args[0];
            return Dto.Obj(
                Dto.Field("roles", cast.Slots().Select(slot => (object)DescribeSlot(cast, slot)).ToArray()),
                Dto.Field("spectators", cast.TakesSpectators ? cast.Spectators.Select(Who).ToArray() : null),
                Dto.Field("notTakingPart", cast.NotTakingPart.Select(Who).ToArray()),
                Dto.Field("newRole", NewRole(dialog)),
                Dto.Field("quality", Dialog_BeginLordJob.QualityNumberToString(quality)),
                Dto.Field("qualityFactors", factors.OrderByDescending(factor => factor.priority).Select(Factor).ToArray()),
                Dto.Field("outcomes", Outcomes(dialog, quality)),
                Dto.Field("duration", Text(dialog.ExpectedDurationLabel(quality))),
                Dto.Field("warnings", Warnings(dialog, quality).Where(text => !string.IsNullOrEmpty(text)).ToArray()));
        }

        private static Dictionary<string, object> DescribeSlot(IRitualCast cast, RitualSlot slot)
        {
            return Dto.Obj(
                Dto.Field("id", slot.Id),
                Dto.Field("label", slot.Label),
                Dto.Field("required", slot.Required),
                Dto.Field("max", slot.Max),
                Dto.Field("pawns", cast.In(slot.Id).Select(Who).ToArray()),
                Dto.Field("canFill", cast.CanFill(slot.Id).Select(ReadUtil.ThingId).ToArray()));
        }

        private static object Who(Pawn pawn)
        {
            return Dto.Obj(Dto.Field("id", ReadUtil.ThingId(pawn)), Dto.Field("name", ReadUtil.PawnName(pawn)));
        }

        private static string Factor(QualityFactor factor)
        {
            string count = string.IsNullOrEmpty(factor.count) ? "" : " (" + factor.count + ")";
            return Clean(factor.label + count + ": " + factor.qualityChange);
        }

        private static object[] Outcomes(Dialog_BeginLordJob dialog, FloatRange quality)
        {
            List<ILordJobOutcomePossibility> list = ((List<ILordJobOutcomePossibility>)Reflect.Call(OutcomeList, dialog)).ToList();
            float?[] shares = Shares(list.Select(outcome => outcome.Weight(quality)).ToArray());
            return list.Select((outcome, index) => (object)Dto.Obj(
                Dto.Field("label", Text(outcome.Label)),
                Dto.Field("chance", shares[index]))).ToArray();
        }

        private static string NewRole(Dialog_BeginLordJob dialog)
        {
            Precept_Role role = dialog is Dialog_BeginRitual ? ((RitualRoleAssignments)Assignments.GetValue(dialog)).RoleChangeSelection : null;
            return role == null ? null : role.LabelCap + ". To give another role, cancel and use start_ritual with pawnId and roleId.";
        }

        private static IEnumerable<string> Warnings(Dialog_BeginLordJob dialog, FloatRange quality)
        {
            if (dialog is Dialog_BeginRitual ritual)
            {
                List<string> infos = (List<string>)ExtraInfos.GetValue(ritual) ?? new List<string>();
                return ExtraChances((RitualOutcomeEffectDef)OutcomeField.GetValue(ritual), quality.min)
                    .Concat(infos).Append(ritual.SleepingWarning).Concat(LaunchSettings(ritual as Dialog_BeginGravshipLaunch)).Select(Clean);
            }
            return dialog is Dialog_BeginPsychicRitual ? PsychicWarnings(dialog, quality) : Enumerable.Empty<string>();
        }

        // Chances outside the list of outcomes, such as the mother dying in childbirth. The window shows
        // them for the lowest quality expected.
        private static IEnumerable<string> ExtraChances(RitualOutcomeEffectDef outcome, float quality)
        {
            return (outcome?.extraOutcomeDescriptions ?? new List<RitualOutcomeEffectDef.ExtraOutcomeChanceDescription>())
                .Select(extra => extra.description.Formatted(extra.qualityToValue(quality)).Resolve());
        }

        private static IEnumerable<string> LaunchSettings(Dialog_BeginGravshipLaunch launch)
        {
            return launch == null ? Enumerable.Empty<string>() : LaunchWarnings((bool)VisitorsLeave.GetValue(launch),
                (bool)AnimalsBoard.GetValue(launch), ModsConfig.BiotechActive && (bool)MechsBoard.GetValue(launch));
        }

        // The launch window's own checkboxes, all on when it opens.
        internal static IEnumerable<string> LaunchWarnings(bool visitorsLeave, bool animalsBoard, bool mechsBoard)
        {
            const string PlayerOnly = " Only the player can turn this off, with the window's checkbox.";
            if (visitorsLeave)
            {
                yield return "Beginning orders every visitor who isn't hostile off the gravship, traders and guests too." + PlayerOnly;
            }
            if (animalsBoard)
            {
                yield return "Beginning orders every colony animal aboard the gravship." + PlayerOnly;
            }
            if (mechsBoard)
            {
                yield return "Beginning orders every colony mech aboard the gravship." + PlayerOnly;
            }
        }

        // What the ritual will do to its target comes first.
        private static IEnumerable<string> PsychicWarnings(Dialog_BeginLordJob dialog, FloatRange quality)
        {
            var def = (PsychicRitualDef)PsychicDef.GetValue(dialog);
            var assignments = (PsychicRitualRoleAssignments)PsychicAssignments.GetValue(dialog);
            string number = Dialog_BeginLordJob.QualityNumberToString(quality);
            return new[] { def.OutcomeDescription(quality, number, assignments) }.Concat(def.OutcomeWarnings(assignments)).Select(Text)
                .Append(Disturbed(SleepingPawns, assignments, "PsychicRitualWakingPawnWarning", "PsychicRitualWakingPawnsWarning"))
                .Append(Disturbed(DraftedPawns, assignments, "PsychicRitualUndraftPawnWarning", "PsychicRitualUndraftPawnsWarning"));
        }

        // Who beginning wakes or undrafts, in the window's words, or null for nobody.
        private static string Disturbed(MethodInfo list, PsychicRitualRoleAssignments assignments, string one, string several)
        {
            var pawns = (List<Pawn>)Reflect.Call(list, null, assignments);
            string names = pawns.Select(pawn => pawn.LabelShortCap).ToCommaList(useAnd: true);
            return pawns.Count == 0 ? null : Text((pawns.Count > 1 ? several : one).Translate(names));
        }

        private static string[] Blockers(Dialog_BeginLordJob dialog)
        {
            var issues = (IEnumerable<string>)Reflect.Call(BlockingIssues, dialog) ?? Enumerable.Empty<string>();
            return issues.Append(SilentRefusal(dialog)).Where(issue => !string.IsNullOrEmpty(issue)).Select(Clean).Distinct().ToArray();
        }

        // What the game checks again as the ritual begins. It closes the window and starts nothing when
        // either fails, without saying so.
        private static string SilentRefusal(Dialog_BeginLordJob dialog)
        {
            Precept_Ritual ritual = dialog is Dialog_BeginRitual ? (Precept_Ritual)RitualField.GetValue(dialog) : null;
            if (ritual == null)
            {
                return null;
            }
            var target = (TargetInfo)TargetField.GetValue(dialog);
            var assignments = (RitualRoleAssignments)Assignments.GetValue(dialog);
            string reason = ritual.behavior.CanStartRitualNow(target, ritual, null, assignments.ForcedRolesForReading);
            if (!string.IsNullOrEmpty(reason))
            {
                return reason;
            }
            return ritual.behavior.CanExecuteOn(target, (RitualObligation)ObligationField.GetValue(dialog)) ? null : "The game does not allow this ritual at that target.";
        }

        private static string[] Names(IEnumerable<Pawn> pawns)
        {
            return pawns.Select(ReadUtil.PawnName).ToArray();
        }

        private static string Text(TaggedString text)
        {
            return text.NullOrEmpty() ? null : Clean(text.Resolve());
        }

        private static string Join(params string[] parts)
        {
            string text = string.Join("\n\n", parts.Where(part => !string.IsNullOrEmpty(part)).ToArray());
            return text.Length == 0 ? null : text;
        }

        // The game has these two kinds of role. A mod's window with a kind of its own has no adapter.
        private static IRitualCast CastOf(Dialog_BeginLordJob dialog)
        {
            object drawer = Drawer.GetValue(dialog);
            if (drawer is PawnRoleSelectionWidgetBase<RitualRole> ritual)
            {
                return new RitualCast<RitualRole>(ritual);
            }
            return drawer is PawnRoleSelectionWidgetBase<PsychicRitualRoleDef> psychic ? new RitualCast<PsychicRitualRoleDef>(psychic) : null;
        }
    }
}
