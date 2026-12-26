using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Command;
using RiMCP.Util;
using Verse;

namespace RiMCP.Read
{
    // The orders the game offers now: those on the Architect menu, and those it shows only on a selected thing.
    // Why: docs/DESIGN.md#any-order-of-the-architect-menu
    internal static class ArchitectOrders
    {
        // The page that also lists what only a selected thing shows.
        private const string OrdersPage = "Orders";
        private const string Rects = "rects";
        private const string ThingIds = "thingIds";
        private static readonly string[] Cancel = { "cancel" };

        // What puts an order's work back once it is done. Until then cancel takes the order back.
        private static readonly Dictionary<Type, string[]> Opposites = new Dictionary<Type, string[]>
        {
            { typeof(Designator_Forbid), new[] { "unforbid" } },
            { typeof(Designator_Unforbid), new[] { "forbid" } },
            { typeof(Designator_RemoveFloor), new[] { "place_floor" } },
            { typeof(Designator_RemoveFoundation), new[] { "place_floor" } },
            { typeof(Designator_PaintFloor), new[] { "RemoveFloorPaint" } },
            { typeof(Designator_RemoveFloorPaint), new[] { "PaintFloor" } },
            { typeof(Designator_PaintBuilding), new[] { "RemovePaint" } },
            { typeof(Designator_RemovePaint), new[] { "PaintBuilding", "PaintFloor" } }
        };

        // The order asked for, with a tool of its own, or a refusal that lists what is offered.
        public static MenuOrder Require(string name)
        {
            return Pick(name, All());
        }

        private static MenuOrder Pick(string name, List<Designator> offered)
        {
            List<Type> types = offered.Select(tool => tool.GetType()).ToList();
            Designator found = offered.FirstOrDefault(tool => OrderNames.Same(OrderNames.Of(tool.GetType(), types), name) || OrderNames.Same(tool.GetType().FullName, name));
            if (found == null)
            {
                throw new CommandException(HttpStatus.BadRequest, OrderNames.Unknown(name, types.Where(IsOwn).Select(type => OrderNames.Of(type, types))));
            }
            return new MenuOrder(OrderNames.Of(found.GetType(), types), Fresh(found));
        }

        // Goes by its class in designate: it has no short name and no other tool.
        private static bool IsOwn(Type order)
        {
            return OrderNames.ShortName(order) == null && OrderNames.Instead(order) == null;
        }

        // The menu's own tool may be in the player's hand, with their color and drag on it.
        internal static Designator Fresh(Designator shown)
        {
            if (shown.GetType().GetConstructor(Type.EmptyTypes) == null)
            {
                return shown;
            }
            Designator fresh = (Designator)Activator.CreateInstance(shown.GetType());
            fresh.isOrder = shown.isOrder;
            return fresh;
        }

        private static List<Designator> All()
        {
            return OnePerClass(OnMenu().Concat(OnThings()));
        }

        private static IEnumerable<Designator> OnMenu()
        {
            return DefDatabase<DesignationCategoryDef>.AllDefsListForReading.Where(page => page.Visible).SelectMany(ArchitectMenu.Orders);
        }

        private static IEnumerable<Designator> OnThings()
        {
            return Find.ReverseDesignatorDatabase.AllDesignators.Where(tool => tool.Visible);
        }

        internal static List<Designator> OnePerClass(IEnumerable<Designator> tools)
        {
            return tools.GroupBy(tool => tool.GetType()).Select(same => same.First()).ToList();
        }

        // A page's orders for search_defs, or null when it has none of its own: every page repeats cancel and
        // deconstruct, so short names are listed on the Orders page alone.
        public static object[] Rows(string category, string query)
        {
            DesignationCategoryDef page = ArchitectMenu.Category(category);
            IEnumerable<Designator> shown = ArchitectMenu.Orders(page);
            return page.defName == OrdersPage ? Rows(OnePerClass(shown.Concat(OnlyOnThings(OnMenu(), OnThings()))), All(), query)
                : Rows(OnePerClass(shown.Where(tool => OrderNames.ShortName(tool.GetType()) == null)), All(), query);
        }

        private static IEnumerable<Designator> OnlyOnThings(IEnumerable<Designator> onMenu, IEnumerable<Designator> onThings)
        {
            HashSet<Type> known = new HashSet<Type>(onMenu.Select(tool => tool.GetType()));
            return onThings.Where(tool => !known.Contains(tool.GetType()));
        }

        // offered is every order there is, which decides whose name is taken.
        private static object[] Rows(List<Designator> listed, List<Designator> offered, string query)
        {
            List<Type> types = offered.Select(tool => tool.GetType()).ToList();
            object[] rows = listed
                .Select(tool => new MenuOrder(OrderNames.Of(tool.GetType(), types), tool))
                .Where(order => Matches(order, query))
                .Select(order => (object)Row(order))
                .ToArray();
            return rows.Length == 0 ? null : rows;
        }

        private static bool Matches(MenuOrder order, string query)
        {
            return string.IsNullOrWhiteSpace(query) || Contains(order.Name, query) || Contains(order.Label, query);
        }

        private static bool Contains(string text, string query)
        {
            return text != null && text.IndexOf(query.Trim(), StringComparison.OrdinalIgnoreCase) >= 0;
        }

        internal static Dictionary<string, object> Row(MenuOrder order)
        {
            OrderNames.OtherTool other = OrderNames.Instead(order.Tool.GetType());
            string unusable = other == null ? order.Unusable : other.Tool == null ? other.Text : null;
            bool taken = other == null && unusable == null;
            return Dto.Obj(
                Dto.Field("order", order.Name),
                Dto.Field("label", order.Label),
                Dto.Field("takes", taken ? Takes(order) : null),
                Dto.Field("needs", taken && order.TakesColor ? "color" : null),
                Dto.Field("reverse", taken ? Reverse(order) : null),
                Dto.Field("useInstead", other?.Tool == null ? null : other.Text),
                Dto.Field("unsupported", unusable));
        }

        private static string[] Takes(MenuOrder order)
        {
            if (order.WhyByIdOnly != null)
            {
                return new[] { ThingIds };
            }
            return order.TakesThings ? new[] { Rects, ThingIds } : new[] { Rects };
        }

        private static string[] Reverse(MenuOrder order)
        {
            string[] opposite;
            string[] after = Opposites.TryGetValue(order.Tool.GetType(), out opposite) ? opposite : Array.Empty<string>();
            string[] all = (order.Marks.Length > 0 ? Cancel : Array.Empty<string>()).Concat(after).ToArray();
            return all.Length == 0 ? null : all;
        }
    }
}
