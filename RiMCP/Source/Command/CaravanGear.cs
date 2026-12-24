using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RimWorld.Planet;
using RiMCP.Bridge;
using RiMCP.Read;
using RiMCP.Util;
using Verse;

namespace RiMCP.Command
{
    // Weapons and apparel between a caravan's members and its cargo, as dragging them in its Gear tab.
    // Why: docs/DESIGN.md#caravan-gear
    internal static class CaravanGear
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private const string Subject = "a caravan member's gear";
        private static readonly FieldInfo Dragged = typeof(WITab_Caravan_Gear).GetField("draggedItem", Private);
        private static readonly MethodInfo DropOnPawn = typeof(WITab_Caravan_Gear).GetMethod("TryEquipDraggedItem", Private);
        private static readonly MethodInfo DropOnCargo = typeof(WITab_Caravan_Gear).GetMethod("MoveDraggedItemToInventory", Private);
        private static readonly MethodInfo ShowsWeapon = typeof(WITab_Caravan_Gear).GetMethod("IsVisibleWeapon", Private);

        public static CommandResult Equip(Caravan caravan, CaravanOrders.OrderBody body)
        {
            RequireHooks();
            Pawn pawn = Person(caravan, body.PawnId);
            Thing item = Item(caravan, body.Thing);
            string label = GameText.Clean(item.LabelCapNoCount);
            if (WearerOf(item) == pawn)
            {
                AgentLog.NoChange(AgentLog.Name(pawn) + " already has " + label);
                return new CommandResult(false, Reply(caravan, pawn));
            }
            string question = item.def.IsApparel ? null : EquipmentUtility.GetPersonaWeaponConfirmationText(item, pawn);
            if (!question.NullOrEmpty())
            {
                Consent.Require(body.Accept, GameText.Clean(question));
            }
            return Drop(caravan, item, DropOnPawn, pawn, "Gave " + label + " to " + AgentLog.Name(pawn), pawn);
        }

        public static CommandResult Unequip(Caravan caravan, CaravanOrders.OrderBody body)
        {
            RequireHooks();
            Thing item = Item(caravan, body.Thing);
            string label = GameText.Clean(item.LabelCapNoCount);
            Pawn wearer = WearerOf(item);
            if (wearer == null)
            {
                AgentLog.NoChange(label + " was already in the cargo of " + caravan.LabelCap);
                return new CommandResult(false, Reply(caravan, null));
            }
            return Drop(caravan, item, DropOnCargo, wearer, "Put " + AgentLog.Name(wearer) + "'s " + label + " in the cargo of " + caravan.LabelCap);
        }

        private static void RequireHooks()
        {
            if (Dragged == null || DropOnPawn == null || DropOnCargo == null || ShowsWeapon == null)
            {
                throw new CommandException(HttpStatus.Conflict, "Caravan gear hooks are unavailable on this game build.");
            }
        }

        // Lets go of the item in a Gear tab of its own, so nothing the player is dragging is lost. The tab
        // refuses with a message on screen.
        private static CommandResult Drop(Caravan caravan, Thing item, MethodInfo drop, Pawn shown, string done, params object[] target)
        {
            var tab = new WITab_Caravan_Gear();
            Dragged.SetValue(tab, item);
            List<Window> before = FollowUps.Snapshot();
            List<AimedOptions.Said> said = CaravanSelection.With(new[] { caravan }, () => AimedOptions.Hear(() =>
            {
                Reflect.Call(drop, tab, target);
                AnswerYes(before);
            }));
            string refused = string.Join(" ", said.Where(each => each.Refuses).Select(each => each.Text).ToArray());
            if (refused.Length > 0)
            {
                throw new CommandException(HttpStatus.Conflict, refused);
            }
            List<Window> asked = FollowUps.OpenedSince(before);
            if (asked.Count == 0)
            {
                caravan.RecacheInventory();
                AgentLog.Done(done);
            }
            Dictionary<string, object> data = Reply(caravan, shown);
            FollowUps.Report(data, CaravanOrders.Tool, Subject, asked);
            return new CommandResult(true, data);
        }

        // The tab asks before a persona weapon bonds, which accept has answered. Its Yes reads the selected
        // caravan, so it is pressed here rather than left for later.
        private static void AnswerYes(List<Window> before)
        {
            foreach (Dialog_MessageBox box in FollowUps.OpenedSince(before).OfType<Dialog_MessageBox>())
            {
                box.Close(false);
                box.buttonAAction?.Invoke();
            }
        }

        // The tab has rows for colonists and prisoners only.
        private static bool HasRow(Pawn pawn)
        {
            return pawn.IsColonist || pawn.IsPrisoner;
        }

        private static Pawn Person(Caravan caravan, string id)
        {
            Pawn pawn = caravan.PawnsListForReading.FirstOrDefault(each => each.HasId(id));
            if (pawn == null)
            {
                throw new CommandException(HttpStatus.NotFound, "Pawn " + id + " is not in this caravan. Use pawn ids from list_caravans.");
            }
            if (!HasRow(pawn))
            {
                throw new CommandException(HttpStatus.Conflict, "Only the caravan's people can be given gear, and " + AgentLog.Name(pawn) + " is not one.");
            }
            return pawn;
        }

        // Something worn, held or carried in the caravan that the tab would show.
        private static Thing Item(Caravan caravan, string id)
        {
            Thing item = WornBy(caravan.PawnsListForReading).Concat(CaravanInventoryUtility.AllInventoryItems(caravan)).FirstOrDefault(each => each.HasId(id));
            if (item == null)
            {
                throw new CommandException(HttpStatus.NotFound, "The caravan has no '" + id + "'. Use an id from list_caravans with include gear or inventory.");
            }
            if (!item.def.IsApparel && !(bool)Reflect.Call(ShowsWeapon, new WITab_Caravan_Gear(), item.def))
            {
                throw new CommandException(HttpStatus.Conflict, GameText.Clean(item.LabelCapNoCount) + " is neither a weapon nor apparel.");
            }
            return item;
        }

        // A mech's built-in weapon has no row, and a mech couldn't get it back.
        internal static IEnumerable<Thing> WornBy(IEnumerable<Pawn> pawns)
        {
            return pawns.Where(HasRow).SelectMany(Worn);
        }

        private static IEnumerable<Thing> Worn(Pawn pawn)
        {
            IEnumerable<Thing> held = pawn.equipment == null ? Enumerable.Empty<Thing>() : pawn.equipment.AllEquipmentListForReading;
            return pawn.apparel == null ? held : held.Concat(pawn.apparel.WornApparel);
        }

        private static Pawn WearerOf(Thing item)
        {
            return item.ParentHolder is Pawn_EquipmentTracker || item.ParentHolder is Pawn_ApparelTracker ? item.ParentHolder.ParentHolder as Pawn : null;
        }

        private static Dictionary<string, object> Reply(Caravan caravan, Pawn pawn)
        {
            return Dto.Obj(Dto.Field("caravanId", caravan.ID), Dto.Field("gear", pawn == null ? null : Row(pawn)));
        }

        // Each person with what they hold and wear.
        public static object[] Describe(Caravan caravan)
        {
            return caravan.PawnsListForReading.Where(HasRow).Select(Row).ToArray();
        }

        private static Dictionary<string, object> Row(Pawn pawn)
        {
            return Dto.Obj(
                Dto.Field("pawnId", ReadUtil.ThingId(pawn)),
                Dto.Field("name", ReadUtil.PawnName(pawn)),
                Dto.Field("items", Worn(pawn).Select(item => Dto.Obj(
                    Dto.Field("id", ReadUtil.ThingId(item)),
                    Dto.Field("label", GameText.Clean(item.LabelCapNoCount)),
                    Dto.Field("locked", item is Apparel apparel && pawn.apparel.IsLocked(apparel) ? (bool?)true : null))).ToArray()));
        }
    }
}
