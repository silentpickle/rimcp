using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RiMCP.Util;
using Verse;
using static RiMCP.Util.GameText;

namespace RiMCP.Command
{
    // A child's growth moment: the passions and the trait to choose, in the letter's own window.
    internal static class GrowthDialog
    {
        public const string Kind = "growthMoment";
        private const string PassionPrefix = "passion:";
        private const string TraitPrefix = "trait:";
        private const string NoTraitId = TraitPrefix + "none";
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly Type Base = typeof(Dialog_GrowthMomentChoices);
        private static readonly FieldInfo LetterField = Base.GetField("letter", Instance);
        private static readonly FieldInfo Passions = Base.GetField("chosenPassions", Instance);
        private static readonly FieldInfo ChosenTrait = Base.GetField("chosenTrait", Instance);
        private static readonly MethodInfo CanClose = Base.GetMethod("CanClose", Instance);

        // Whether the game still has every member used here.
        public static bool Complete
        {
            get { return LetterField != null && Passions != null && ChosenTrait != null && CanClose != null; }
        }

        public static DialogAdapter For(Dialog_GrowthMomentChoices dialog)
        {
            if (dialog == null || !Complete)
            {
                return null;
            }
            var letter = (ChoiceLetter_GrowthMoment)LetterField.GetValue(dialog);
            return PickDialog.For(new PickWindow
            {
                Kind = Kind,
                Window = dialog,
                Question = () => Clean(letter.text.Resolve()),
                Groups = () => Groups(letter),
                // The window's Later button, which it refuses once the letter has run out of time.
                CanCancel = () => letter.ArchiveView || !letter.ShouldAutomaticallyOpenLetter,
                Accept = picks => Accept(dialog, letter, picks)
            });
        }

        // The window asks for nothing once the choice is made or the child is gone.
        private static List<PickGroup> Groups(ChoiceLetter_GrowthMoment letter)
        {
            var groups = new List<PickGroup>();
            if (letter.ArchiveView)
            {
                return groups;
            }
            if (!letter.passionChoices.NullOrEmpty() && letter.passionGainsCount > 0)
            {
                groups.Add(new PickGroup { Role = "passion", Choose = letter.passionGainsCount, Choices = letter.passionChoices.Select(skill => PassionChoice(letter.pawn, skill)).ToList() });
            }
            if (!letter.traitChoices.NullOrEmpty())
            {
                groups.Add(new PickGroup { Role = "trait", Choose = 1, Choices = TraitChoices(letter) });
            }
            return groups;
        }

        private static PickChoice PassionChoice(Pawn child, SkillDef skill)
        {
            Passion now = child.skills.GetSkill(skill).passion;
            return new PickChoice { Id = PassionPrefix + skill.defName, Label = Clean(skill.LabelCap.Resolve()), Detail = now + " to " + now.IncrementPassion() };
        }

        private static List<PickChoice> TraitChoices(ChoiceLetter_GrowthMoment letter)
        {
            List<PickChoice> choices = letter.traitChoices
                .Select(trait => new PickChoice { Id = TraitId(trait), Label = Clean(trait.LabelCap), Detail = Clean(trait.TipString(letter.pawn)) }).ToList();
            if (letter.noTraitOptionShown)
            {
                choices.Add(new PickChoice { Id = NoTraitId, Label = Clean("BirthdayNoTraitChoice".Translate().Resolve()), Detail = Clean("BirthdayNoTraitChoiceTooltip".Translate(letter.pawn).Resolve()) });
            }
            return choices;
        }

        private static string TraitId(Trait trait)
        {
            return TraitPrefix + trait.def.defName + (trait.Degree == 0 ? "" : ":" + trait.Degree);
        }

        // As the OK button does, once the window itself agrees the picks are complete.
        private static void Accept(Dialog_GrowthMomentChoices dialog, ChoiceLetter_GrowthMoment letter, string[] picks)
        {
            List<SkillDef> passions = letter.ArchiveView || letter.passionChoices == null ? new List<SkillDef>()
                : letter.passionChoices.Where(skill => picks.Contains(PassionPrefix + skill.defName)).ToList();
            Trait trait = letter.traitChoices?.FirstOrDefault(each => picks.Contains(TraitId(each)));
            Passions.SetValue(dialog, passions);
            ChosenTrait.SetValue(dialog, picks.Contains(NoTraitId) ? ChoiceLetter_GrowthMoment.NoTrait : trait);
            var report = (AcceptanceReport)Reflect.Call(CanClose, dialog);
            if (!report.Accepted)
            {
                throw new CommandException(HttpStatus.Conflict, Clean(report.Reason) ?? "The game does not take these picks.");
            }
            letter.MakeChoices(passions, (Trait)ChosenTrait.GetValue(dialog));
            dialog.Close();
            Find.LetterStack.RemoveLetter(letter);
        }
    }
}
