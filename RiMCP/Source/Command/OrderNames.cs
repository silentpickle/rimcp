using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Bridge;
using Verse;

namespace RiMCP.Command
{
    // What designate calls the game's orders: each by its class without Designator_, but for those with a short name
    // or a tool of their own. Why: docs/DESIGN.md#any-order-of-the-architect-menu
    internal static class OrderNames
    {
        private const string Prefix = "Designator_";
        internal const string Missing = "Field 'kind' is required: forbid, unforbid, haul, cut, harvest, chopWood, mine, deconstruct, uninstall, cancel, or an order of the Architect menu such as RemoveFloor. search_defs with architect lists each page's.";

        // The orders behind designate's short names, whose checks and replies are its own.
        private static readonly Dictionary<Type, string> ShortNames = new Dictionary<Type, string>
        {
            { typeof(Designator_Forbid), "forbid" },
            { typeof(Designator_Unforbid), "unforbid" },
            { typeof(Designator_Haul), "haul" },
            { typeof(Designator_PlantsCut), "cut" },
            { typeof(Designator_PlantsHarvest), "harvest" },
            { typeof(Designator_PlantsHarvestWood), "chopWood" },
            { typeof(Designator_Mine), "mine" },
            { typeof(Designator_Deconstruct), "deconstruct" },
            { typeof(Designator_Uninstall), "uninstall" },
            { typeof(Designator_Cancel), "cancel" }
        };

        // Orders another tool gives, and how to ask it.
        private static readonly Dictionary<Type, OtherTool> Elsewhere = new Dictionary<Type, OtherTool>
        {
            { typeof(Designator_ZoneAddStockpile_Resources), new OtherTool("set_zone", "with kind stockpile, or a zone's zoneId, and add") },
            { typeof(Designator_ZoneAddStockpile_Dumping), new OtherTool("set_zone", "with kind stockpile and add, then set_storage for what it takes") },
            { typeof(Designator_ZoneAdd_Growing), new OtherTool("set_zone", "with kind growing, or a zone's zoneId, and add") },
            { typeof(Designator_ZoneAdd_Fishing), new OtherTool(null, "set_zone does not make fishing zones yet.") },
            { typeof(Designator_ZoneDelete), new OtherTool("set_zone", "with the zone's zoneId, and remove or delete") },
            { typeof(Designator_Plan), new OtherTool("set_zone", "with kind plan, or a plan's zoneId") },
            { typeof(Designator_Plan_Add), new OtherTool("set_zone", "with kind plan, or a plan's zoneId, and add") },
            { typeof(Designator_Plan_Remove), new OtherTool("set_zone", "with the plan's zoneId, and remove or delete") },
            { typeof(Designator_AreaHomeExpand), new OtherTool("set_area", "with areaId home and add") },
            { typeof(Designator_AreaHomeClear), new OtherTool("set_area", "with areaId home and remove") },
            { typeof(Designator_AreaAllowedExpand), new OtherTool("set_area", "with the area's id from list_zones as areaId, and add") },
            { typeof(Designator_AreaAllowedClear), new OtherTool("set_area", "with the area's id from list_zones as areaId, and remove") },
            { typeof(Designator_AreaBuildRoof), new OtherTool("build_roof", "with rects") },
            { typeof(Designator_AreaNoRoof), new OtherTool("set_area", "with areaId noRoof and add") },
            { typeof(Designator_AreaIgnoreRoof), new OtherTool("set_area", "twice with remove: areaId buildRoof, then noRoof") },
            { typeof(Designator_AreaSnowClearExpand), new OtherTool("set_area", "with areaId snowClear and add") },
            { typeof(Designator_AreaSnowClearClear), new OtherTool("set_area", "with areaId snowClear and remove") },
            { typeof(Designator_AreaPollutionClearExpand), new OtherTool("set_area", "with areaId pollutionClear and add") },
            { typeof(Designator_AreaPollutionClearClear), new OtherTool("set_area", "with areaId pollutionClear and remove") },
            { typeof(Designator_SmoothFloors), new OtherTool("place_floor", "with smooth true") },
            { typeof(Designator_SmoothWalls), new OtherTool("smooth_walls", "with rects") },
            { typeof(Designator_Slaughter), new OtherTool("designate_animal", "with action slaughter") },
            { typeof(Designator_ReleaseAnimalToWild), new OtherTool("designate_animal", "with action release") },
            { typeof(Designator_MechControlGroup), new OtherTool("set_mech_group", "with the mechanitor's id and the group") }
        };

        // A tool that gives an order instead of designate, or a null one when none does yet.
        internal sealed class OtherTool
        {
            public readonly string Tool;
            private readonly string how;

            public OtherTool(string tool, string how)
            {
                Tool = tool;
                this.how = how;
            }

            public string Text
            {
                get { return Tool == null ? how : Tool + " " + how; }
            }

            public string Advice
            {
                get { return Tool == null ? how : "use " + Text + "."; }
            }
        }

        // The name asked for, tidied: a short name where the order has one. Refused when it is missing or another tool's.
        public static string Require(string kind)
        {
            string name = Bare(kind == null ? "" : kind.Trim());
            if (name.Length == 0)
            {
                throw new CommandException(HttpStatus.BadRequest, Missing);
            }
            Type known = ShortNames.Keys.Concat(Elsewhere.Keys).FirstOrDefault(type => Names(type, name));
            OtherTool other = known == null ? null : Instead(known);
            if (other != null)
            {
                throw new CommandException(HttpStatus.Conflict, "designate does not do " + Bare(known.Name) + ": " + other.Advice);
            }
            return known == null ? name : ShortName(known);
        }

        // Null for an order that goes by its class.
        public static string ShortName(Type order)
        {
            string name;
            return ShortNames.TryGetValue(order, out name) ? name : null;
        }

        // The tool that gives this order instead, or null.
        public static OtherTool Instead(Type order)
        {
            OtherTool other;
            return Elsewhere.TryGetValue(order, out other) ? other : null;
        }

        // Why a button that takes this order up is refused. The buttons on a zone or a plan have classes of their own,
        // made from the menu's.
        public static string ButtonRefusal(Type order)
        {
            for (Type each = order; each != typeof(Designator) && each != null; each = each.BaseType)
            {
                OtherTool other = Instead(each);
                if (other != null)
                {
                    return "An order of the Architect menu: " + other.Advice;
                }
            }
            return "An order of the Architect menu: use designate.";
        }

        // The name designate takes for an order: short, or its class. A mod's class whose name something else here already
        // has goes by its full type name.
        public static string Of(Type order, ICollection<Type> offered)
        {
            string name = Bare(order.Name);
            if (GameActions.IsGame(order.Assembly))
            {
                return ShortName(order) ?? name;
            }
            bool taken = ShortNames.Values.Any(each => Same(each, name)) || ShortNames.Keys.Concat(Elsewhere.Keys).Concat(offered).Any(each => each != order && Same(Bare(each.Name), name));
            return taken ? order.FullName : name;
        }

        // The refusal for a name no order has now, with those there are.
        public static string Unknown(string name, IEnumerable<string> offered)
        {
            return "The game offers no order '" + name + "' now. Field 'kind' takes " + string.Join(", ", ShortNames.Values.Concat(offered.OrderBy(each => each, StringComparer.OrdinalIgnoreCase)).ToArray()) + ".";
        }

        public static bool Same(string left, string right)
        {
            return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }

        private static bool Names(Type order, string name)
        {
            return Same(Bare(order.Name), name) || Same(order.FullName, name) || Same(ShortName(order), name);
        }

        internal static string Bare(string name)
        {
            return name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) ? name.Substring(Prefix.Length) : name;
        }
    }
}
