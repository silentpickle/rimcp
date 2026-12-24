using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Read;
using RiMCP.Util;
using UnityEngine;
using Verse;

namespace RiMCP.UI
{
    // A small card about one person for viewers, while a narrator speaks of them. It never holds the
    // clock, takes no clicks outside itself and closes on its own.
    internal sealed class Window_PawnCard : Window
    {
        private const float CardWidth = 340f;
        private const float CardHeight = 150f;
        private const float Edge = 12f;
        private const float FromTop = 110f;
        private const float PortraitSize = 96f;
        private const float LineHeight = 22f;
        private const float RefreshSeconds = 1f;

        private readonly Pawn pawn;
        private readonly Game game;
        private readonly float until;
        private List<string> lines;
        private float refreshAt;

        private Window_PawnCard(Pawn pawn, float until)
        {
            this.pawn = pawn;
            this.until = until;
            game = Current.Game;
            layer = WindowLayer.GameUI;
            forcePause = false;
            absorbInputAroundWindow = false;
            preventCameraMotion = false;
            closeOnAccept = false;
            closeOnCancel = false;
            closeOnClickedOutside = false;
            focusWhenOpened = false;
            doCloseX = true;
            soundAppear = null;
            soundClose = null;
        }

        public override Vector2 InitialSize
        {
            get { return new Vector2(CardWidth, CardHeight); }
        }

        protected override float Margin
        {
            get { return Edge; }
        }

        protected override void SetInitialSizeAndPosition()
        {
            windowRect = new Rect(Edge, FromTop, CardWidth, CardHeight);
        }

        public static void Show(Pawn pawn, float seconds)
        {
            Hide();
            Find.WindowStack.Add(new Window_PawnCard(pawn, Time.realtimeSinceStartup + seconds));
        }

        public static bool Hide()
        {
            return Find.WindowStack.TryRemove(typeof(Window_PawnCard), false);
        }

        public override void WindowUpdate()
        {
            base.WindowUpdate();
            if (Time.realtimeSinceStartup >= until || pawn.Destroyed || Current.Game != game)
            {
                Close(false);
            }
        }

        public override void DoWindowContents(Rect inRect)
        {
            if (lines == null || Time.realtimeSinceStartup >= refreshAt)
            {
                lines = Lines(pawn);
                refreshAt = Time.realtimeSinceStartup + RefreshSeconds;
            }
            GUI.DrawTexture(new Rect(inRect.x, inRect.y, PortraitSize, PortraitSize), PortraitsCache.Get(pawn, new Vector2(PortraitSize, PortraitSize), Rot4.South));
            Rect line = new Rect(inRect.x + PortraitSize + Edge, inRect.y, inRect.width - PortraitSize - Edge, LineHeight);
            foreach (string text in lines)
            {
                Widgets.Label(line, text.Truncate(line.width));
                line.y += LineHeight;
            }
        }

        // Name, mood, worst injury, weapon and closest tie; a line with nothing to say is left out.
        public static List<string> Lines(Pawn pawn)
        {
            return new[] { pawn.LabelShortCap.StripTags(), Mood(pawn), Injury(pawn), Weapon(pawn), Tie(pawn) }.Where(line => !string.IsNullOrEmpty(line)).ToList();
        }

        private static string Mood(Pawn pawn)
        {
            Need_Mood mood = pawn.needs == null ? null : pawn.needs.mood;
            return mood == null ? null : "Mood: " + mood.CurLevelPercentage.ToStringPercent();
        }

        private static string Injury(Pawn pawn)
        {
            Hediff worst = pawn.health.hediffSet.hediffs.Where(hediff => hediff.Visible && hediff.def.isBad).OrderByDescending(hediff => hediff.Severity).FirstOrDefault();
            if (worst == null)
            {
                return null;
            }
            string part = worst.Part == null ? "" : ", " + worst.Part.Label;
            return "Health: " + GameText.Clean(worst.LabelCap) + part;
        }

        private static string Weapon(Pawn pawn)
        {
            ThingWithComps weapon = pawn.equipment == null ? null : pawn.equipment.Primary;
            return weapon == null ? null : "Weapon: " + weapon.LabelCap.StripTags();
        }

        // The strongest feeling about anyone in the colony, good or bad.
        private static string Tie(Pawn pawn)
        {
            if (pawn.relations == null || pawn.MapHeld == null)
            {
                return null;
            }
            var tie = PawnReadService.PawnsForFilter(pawn.MapHeld, "core").Where(role => role.Pawn != pawn)
                .Select(role => new { role.Pawn, opinion = pawn.relations.OpinionOf(role.Pawn) })
                .OrderByDescending(each => Math.Abs(each.opinion)).FirstOrDefault();
            if (tie == null || tie.opinion == 0)
            {
                return null;
            }
            string relation = PawnDetails.RelationLabel(pawn, tie.Pawn);
            return (relation ?? (tie.opinion > 0 ? "Likes" : "Dislikes")) + ": " + tie.Pawn.LabelShortCap.StripTags() + " (" + tie.opinion.ToStringWithSign() + ")";
        }
    }
}
