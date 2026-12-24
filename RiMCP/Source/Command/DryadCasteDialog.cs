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
    // The caste a gauranlen tree's dryads take, chosen in the tree's own window. Its Accept asks the game's
    // confirmation, which comes back as the next dialog.
    internal static class DryadCasteDialog
    {
        public const string Kind = "dryadCaste";
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly Type Base = typeof(Dialog_ChangeDryadCaste);
        private static readonly FieldInfo Tree = Base.GetField("treeConnection", Instance);
        private static readonly FieldInfo Dryads = Base.GetField("connectedPawn", Instance);
        private static readonly FieldInfo Selected = Base.GetField("selectedMode", Instance);
        private static readonly FieldInfo Now = Base.GetField("currentMode", Instance);
        private static readonly FieldInfo Modes = Base.GetField("allDryadModes", Instance);
        private static readonly MethodInfo Meets = Base.GetMethod("MeetsRequirements", Instance);
        private static readonly MethodInfo MeetsMemes = Base.GetMethod("MeetsMemeRequirements", Instance);
        private static readonly MethodInfo StartChange = Base.GetMethod("StartChange", Instance);

        // Whether the game still has every member used here.
        public static bool Complete
        {
            get
            {
                return Tree != null && Dryads != null && Selected != null && Now != null && Modes != null &&
                    Meets != null && MeetsMemes != null && StartChange != null;
            }
        }

        public static DialogAdapter For(Dialog_ChangeDryadCaste dialog)
        {
            if (dialog == null || !Complete)
            {
                return null;
            }
            return PickDialog.For(new PickWindow
            {
                Kind = Kind,
                Window = dialog,
                Question = () => Clean("ChangeMode".Translate().Resolve()),
                Groups = () => new List<PickGroup> { new PickGroup { Role = "caste", Choose = 1, Choices = ModesOf(dialog).Select(mode => Choice(dialog, mode)).ToList() } },
                CanCancel = () => true,
                Accept = picks => Accept(dialog, ModesOf(dialog).First(mode => mode.defName == picks[0]))
            });
        }

        private static List<GauranlenTreeModeDef> ModesOf(Dialog_ChangeDryadCaste dialog)
        {
            return (List<GauranlenTreeModeDef>)Modes.GetValue(dialog);
        }

        private static PickChoice Choice(Dialog_ChangeDryadCaste dialog, GauranlenTreeModeDef mode)
        {
            return new PickChoice { Id = mode.defName, Label = Clean(mode.LabelCap.Resolve()), Detail = Clean(mode.Description), DisabledReason = Locked(dialog, mode) };
        }

        // The words the window shows in place of its Accept button.
        private static string Locked(Dialog_ChangeDryadCaste dialog, GauranlenTreeModeDef mode)
        {
            if (Now.GetValue(dialog) == mode)
            {
                return Clean("AlreadySelected".Translate().Resolve());
            }
            if ((bool)Reflect.Call(Meets, dialog, mode))
            {
                return null;
            }
            return Clean(((bool)Reflect.Call(MeetsMemes, dialog, mode) ? "MissingRequiredCaste" : "MissingRequiredMemes").Translate().Resolve());
        }

        private static void Accept(Dialog_ChangeDryadCaste dialog, GauranlenTreeModeDef mode)
        {
            Selected.SetValue(dialog, mode);
            var tree = (CompTreeConnection)Tree.GetValue(dialog);
            var connected = (Pawn)Dryads.GetValue(dialog);
            float days = ThingDefOf.DryadCocoon.GetCompProperties<CompProperties_DryadCocoon>().daysToComplete;
            TaggedString question = "GauranlenModeChangeDescFull".Translate(tree.parent.Named("TREE"), connected.Named("CONNECTEDPAWN"), days.Named("DURATION"));
            Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(question, () => Reflect.Call(StartChange, dialog)));
        }
    }
}
