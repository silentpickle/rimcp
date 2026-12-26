using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Read;
using RiMCP.Util;
using Verse;

namespace RiMCP.Command
{
    // An order of the Architect menu, or of a selected thing, given with the game's own tool for it.
    // Why: docs/DESIGN.md#any-order-of-the-architect-menu
    internal sealed class MenuOrder
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        internal const string ColorOnlyForPaint = "Only the paint orders, PaintFloor and PaintBuilding, take a color.";

        internal static readonly FieldInfo PaintColor = typeof(Designator_Paint).GetField("colorDef", Private);
        internal static readonly PropertyInfo PaintColors = typeof(Designator_Paint).GetProperty("Colors", Private);

        // Orders a rectangle must not give, and why.
        private static readonly Dictionary<Type, string> ByIdOnly = new Dictionary<Type, string>
        {
            { typeof(Designator_Open), "a rectangle could open every ancient casket in it" },
            { typeof(Designator_Adopt), "it takes effect at once and cannot be taken back" }
        };

        public readonly string Name;
        public readonly Designator Tool;
        public readonly DesignationDef[] Marks;
        // Null but for a paint order.
        public ColorDef Color { get; private set; }

        public MenuOrder(string name, Designator tool)
        {
            Name = name;
            Tool = tool;
            Marks = OrderMarks.Of(tool);
        }

        public string Label
        {
            get { return GameText.Clean(Tool.LabelCap); }
        }

        // Whether it acts on things by themselves, read from what the class does.
        public bool TakesThings
        {
            get { return Overrides("CanDesignateThing", typeof(Thing)) && Overrides("DesignateThing", typeof(Thing)); }
        }

        // Whether a rectangle is a set of cells to it, rather than the things in them.
        public bool TakesCells
        {
            get { return Tool is Designator_Cells || !TakesThings; }
        }

        // Whether it does all the cells in a call of its own, which ends as the game's does.
        public bool TakesCellsTogether
        {
            get { return Overrides("DesignateMultiCell", typeof(IEnumerable<IntVec3>)); }
        }

        public bool TakesColor
        {
            get { return Tool is Designator_Paint; }
        }

        // Taking one down can cut power.
        public bool TakesDown
        {
            get { return Tool is Designator_Deconstruct || Tool is Designator_Uninstall; }
        }

        // Null when a rectangle may give it.
        public string WhyByIdOnly
        {
            get
            {
                string why;
                return ByIdOnly.TryGetValue(Tool.GetType(), out why) ? why : null;
            }
        }

        // Why a call cannot give this order at all, or null: some of a mod's are buttons and mark nothing.
        public string Unusable
        {
            get
            {
                bool marks = TakesThings || TakesCellsTogether || Overrides("DesignateSingleCell", typeof(IntVec3));
                return marks ? null : Name + " is a button and marks no cells or things, so designate cannot give it.";
            }
        }

        public bool TakesAny(List<Thing> things)
        {
            return TakesThings && things.Any(thing => Tool.CanDesignateThing(thing).Accepted);
        }

        // Whether a rectangle over this thing means it. The game gives a reason only for what the order is about, such as a
        // mortar whose owners still fight, and refuses the rest without a word. An order that acts at once leaves no mark,
        // so Claim says nothing of the colony's own walls.
        public bool Concerns(Thing thing)
        {
            AcceptanceReport report = Tool.CanDesignateThing(thing);
            return report.Accepted || !string.IsNullOrWhiteSpace(report.Reason) || (Marks.Length > 0 && OrderMarks.Holds(this, thing)) || OrderReasons.Means(this, thing);
        }

        // Refuses what this order cannot be given: things for a cell order, a def for cells, a rectangle where it is too wide.
        public void RequireTargets(bool byIds, string defName)
        {
            string refusal = Unusable;
            if (refusal != null)
            {
                throw new CommandException(HttpStatus.Conflict, refusal);
            }
            refusal = byIds ? (TakesThings ? null : Name + " marks cells: give rects.") : RectRefusal(defName);
            if (refusal != null)
            {
                throw new CommandException(HttpStatus.BadRequest, refusal);
            }
        }

        private string RectRefusal(string defName)
        {
            if (WhyByIdOnly != null)
            {
                return Name + " takes thingIds only: " + WhyByIdOnly + ".";
            }
            return TakesCells && !string.IsNullOrWhiteSpace(defName) ? Name + " marks the cells of rects, whatever is on them: leave out defName." : null;
        }

        public void SetColor(string name)
        {
            if (!TakesColor)
            {
                RefuseColor(name);
                return;
            }
            Color = CommandUtil.RequireColor(name, (IEnumerable<ColorDef>)Reflect.Call(PaintColors.GetGetMethod(true), Tool));
            PaintColor.SetValue(Tool, Color);
        }

        public static void RefuseColor(string name)
        {
            if (!string.IsNullOrWhiteSpace(name))
            {
                throw new CommandException(HttpStatus.BadRequest, ColorOnlyForPaint);
            }
        }

        // Marks as a click would, and returns what the reply adds: the game's messages, letters that came, and any
        // window a mod opened. finish says whether the tool still has to end the click, which is when the game gives
        // most of its warnings.
        public Dictionary<string, object> Give(Action mark, Func<bool> finish)
        {
            Dictionary<string, object> data = new Dictionary<string, object>();
            List<AimedOptions.Said> said = new List<AimedOptions.Said>();
            Action give = () => said = AimedOptions.Hear(() => Finished(mark, finish));
            List<Letter> before = Letters();
            ActionOrigin origin = GameActions.Of(new[] { Tool.GetType() });
            if (origin.IsMod)
            {
                Press.Execute(data, origin, "designate", Label, null, AimList.None, () => Selection.Cleared(give));
            }
            else
            {
                give();
            }
            if (said.Count > 0)
            {
                data["gameSays"] = string.Join(" ", said.Select(each => each.Text).ToArray());
            }
            object[] letters = Letters().Except(before).Select(letter => (object)Dto.Obj(Dto.Field("id", letter.ID), Dto.Field("label", GameText.Clean(letter.Label)))).ToArray();
            if (letters.Length > 0)
            {
                data["letters"] = letters;
            }
            return data;
        }

        private static List<Letter> Letters()
        {
            return Current.Game == null ? new List<Letter>() : Find.LetterStack.LettersListForReading.Where(letter => letter.CanShowInLetterStack).ToList();
        }

        private void Finished(Action mark, Func<bool> finish)
        {
            try
            {
                mark();
            }
            finally
            {
                if (finish())
                {
                    Tool.Finalize(true);
                }
            }
        }

        private bool Overrides(string method, Type argument)
        {
            return Tool.GetType().GetMethod(method, new[] { argument }).DeclaringType != typeof(Designator);
        }
    }
}
