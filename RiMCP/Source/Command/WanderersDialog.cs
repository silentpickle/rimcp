using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RiMCP.Read;
using Verse;
using static RiMCP.Util.GameText;

namespace RiMCP.Command
{
    // The people who may take over after the colony is lost. The window's buttons live in its drawing code,
    // so each option does what one of them does.
    internal static class WanderersDialog
    {
        public const string Kind = "newWanderers";
        private const string ConfirmId = "confirm";
        private const string AddId = "add";
        private const string RemovePrefix = "remove";
        private const int AddIndex = 1;
        // As the window allows: its + goes away at six, and the last person can't be removed.
        private const int MostPeople = 6;
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly FieldInfo Generated = typeof(Dialog_ChooseNewWanderers).GetField("generationIndex", Private);
        private static readonly FieldInfo Shown = typeof(Dialog_ChooseNewWanderers).GetField("curPawnIndex", Private);

        // Whether the game still has every member used here.
        public static bool Complete
        {
            get { return Generated != null && Shown != null; }
        }

        private static List<Pawn> People
        {
            get { return Find.GameInitData.startingAndOptionalPawns; }
        }

        public static DialogAdapter For(Dialog_ChooseNewWanderers dialog)
        {
            if (dialog == null || !Complete)
            {
                return null;
            }
            return new DialogAdapter
            {
                Kind = Kind,
                Window = dialog,
                IsOpen = () => Find.WindowStack.IsOpen(dialog),
                PageKey = () => dialog,
                Title = () => Clean("ChooseNewWanderers".Translate().Resolve()),
                Question = () => null,
                Options = () => Options(People.Select(ReadUtil.PawnName).ToArray()),
                NotReady = option => null,
                CanCancel = () => true,
                Choose = option => Choose(dialog, option),
                Cancel = () => dialog.Close(),
                Covered = () => DialogAdapter.Covers(dialog),
                Fields = () => People.Select(Describe).ToArray()
            };
        }

        internal static List<DialogOption> Options(string[] names)
        {
            var options = new List<DialogOption>
            {
                new DialogOption(ConfirmId, 0, "Confirm: " + string.Join(", ", names) + " join", null),
                new DialogOption(AddId, AddIndex, "Add another person", names.Length >= MostPeople ? "At most " + MostPeople + " can come." : null)
            };
            options.AddRange(names.Select((name, index) => new DialogOption(RemovePrefix + (index + 1), AddIndex + 1 + index, "Leave out " + name,
                names.Length <= 1 ? "Someone has to come." : null)));
            return options;
        }

        private static object Describe(Pawn pawn)
        {
            return Dto.Obj(
                Dto.Field("name", ReadUtil.PawnName(pawn)),
                Dto.Field("title", Clean(pawn.story.TitleCap)),
                Dto.Field("age", pawn.ageTracker.AgeBiologicalYears),
                Dto.Field("traits", pawn.story.traits.allTraits.Select(trait => Clean(trait.LabelCap)).ToArray()),
                Dto.Field("skills", pawn.skills.skills.Where(skill => !skill.TotallyDisabled).ToDictionary(skill => skill.def.defName, skill => (object)skill.Level)));
        }

        private static void Choose(Dialog_ChooseNewWanderers dialog, DialogOption option)
        {
            if (option.Id == ConfirmId)
            {
                Confirm(dialog);
                return;
            }
            if (option.Id == AddId)
            {
                int next = (int)Generated.GetValue(dialog);
                Find.GameInitData.startingPawnCount++;
                StartingPawnUtility.AddNewPawn(next);
                Generated.SetValue(dialog, next + 1);
                return;
            }
            Find.GameInitData.startingPawnCount--;
            People.RemoveAt(option.Index - AddIndex - 1);
            Shown.SetValue(dialog, Math.Min(People.Count - 1, (int)Shown.GetValue(dialog)));
        }

        private static void Confirm(Dialog_ChooseNewWanderers dialog)
        {
            var arrival = new IncidentParms { target = Find.AnyPlayerHomeMap, forced = true };
            Find.Storyteller.TryFire(new FiringIncident(IncidentDefOf.GameEndedWanderersJoin, null, arrival));
            Find.LetterStack.RemoveLetter(Find.LetterStack.LettersListForReading.Find(letter => letter.def == LetterDefOf.GameEnded));
            Find.GameEnder.gameEnding = false;
            Find.GameEnder.newWanderersCreatedTick = Find.TickManager.TicksGame;
            dialog.Close();
            Current.Game.InitData = null;
        }
    }
}
