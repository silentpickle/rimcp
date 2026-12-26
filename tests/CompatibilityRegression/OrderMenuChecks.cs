using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

// What designate and search_defs make of the orders on offer, and what the player had selected while one is given. The
// menu itself reads the game's mod list, which this process has not got, so its tools are given as a list.
internal static partial class Program
{
    private const string PlayerZone = "the zone the player selected";

    private static void RegisterOrderMenuChecks()
    {
        Test("AO29_menu_orders", () => WithMarks(CheckMenuOrders));
        Test("AO30_menu_lookup", () => WithMarks(CheckMenuLookup));
        Test("AO31_selection_kept", () => WithMarks(CheckSelectionKept));
    }

    private static T Labelled<T>(string label) where T : Designator, new()
    {
        T tool = Bare<T>();
        tool.defaultLabel = label;
        return tool;
    }

    private static List<Designator> OrdersOffered()
    {
        return new List<Designator>
        {
            Labelled<Designator_Cancel>("cancel"), Labelled<Designator_PlantsCut>("cut plants"), Labelled<Designator_Claim>("claim"), Labelled<Designator_PaintFloor>("paint floor"),
            Labelled<OtherRegressionMod.Designator_Claim>("claim more"), Labelled<Designator_AreaNoRoof>("no roof")
        };
    }

    private static Root PlayScreen(MapInterface screen)
    {
        UIRoot_Play ui = (UIRoot_Play)FormatterServices.GetUninitializedObject(typeof(UIRoot_Play));
        ui.mapUI = screen;
        Root root = (Root)FormatterServices.GetUninitializedObject(typeof(Root_Play));
        // A Unity object counts as alive only with a native pointer; any non-zero value will do here. 1.7's has none.
        typeof(UnityEngine.Object).GetField("m_CachedPtr", PlaceInstance)?.SetValue(root, new IntPtr(1));
        root.uiRoot = ui;
        return root;
    }

    private static string OrdersFound(string query)
    {
        List<Designator> offered = OrdersOffered();
        MethodInfo rows = mod.GetType(ArchitectOrdersType, true).GetMethods(Static).Single(method => method.Name == "Rows" && method.GetParameters().Length == CellArguments);
        var found = (object[])rows.Invoke(null, new object[] { offered, offered, query });
        return found == null ? "none" : string.Join(" ", found.Cast<Dictionary<string, object>>().Select(row => (string)row["order"]).ToArray());
    }

    private static void CheckMenuOrders()
    {
        CheckGolden(OrdersFound(""), "cancel cut Claim PaintFloor OtherRegressionMod.Designator_Claim AreaNoRoof", "every order by the name designate takes");
        CheckGolden(OrdersFound(" PAINT "), "PaintFloor", "filtered by name");
        CheckGolden(OrdersFound("more"), "OtherRegressionMod.Designator_Claim", "and by label");
        CheckGolden(OrdersFound("strip"), "none", "nothing found leaves the list out");
        List<Designator> menu = OrdersOffered();
        Designator strip = Labelled<Designator_Strip>("strip");
        var only = (IEnumerable<Designator>)Invoke(ArchitectOrdersType, "OnlyOnThings", menu, new List<Designator> { Labelled<Designator_Claim>("claim"), strip });
        Check(only.SequenceEqual(new[] { strip }), "the Orders page adds what no page shows, and only that");
    }

    private static object OrderOffered(string name)
    {
        return Invoke(ArchitectOrdersType, "Pick", name, OrdersOffered());
    }

    private static void CheckMenuLookup()
    {
        CheckGolden(CommandRefusal(DesignateBadRequest, () => OrderOffered("Strip")),
            "The game offers no order 'Strip' now. Field 'kind' takes forbid, unforbid, haul, cut, harvest, chopWood, mine, deconstruct, uninstall, cancel, Claim, OtherRegressionMod.Designator_Claim, PaintFloor.",
            "an order that is not on the menu now, with those that are designate's to give");
        object modded = OrderOffered("otherregressionmod.designator_claim");
        Check(Field<Designator>(modded, "Tool") is OtherRegressionMod.Designator_Claim && Field<string>(modded, "Name") == "OtherRegressionMod.Designator_Claim", "a mod's order by its full type name");
    }

    // A mod's tool may add to what is selected, as the game's zone tools do, so it runs with nothing selected.
    private static void CheckSelectionKept()
    {
        MapInterface screen = Bare<MapInterface>();
        screen.selector = new Selector();
        FieldInfo rootField = typeof(Current).GetField("rootInt", Static);
        rootField.SetValue(null, PlayScreen(screen));
        try
        {
            Map map = MarkMap();
            var selected = (List<object>)Hidden(screen.selector, "selected");
            selected.Add(PlayerZone);
            int during = -1;
            MarkTool tool = NewMarkTool(map, DesignationDefOf.RemoveFloor);
            tool.Mark = cell =>
            {
                during = selected.Count;
                selected.Add(new object());
                MarkCell(map, cell.x, DesignationDefOf.RemoveFloor);
            };
            CellsReply(map, MenuOrder("Test", tool), 1);
            Check(during == 0, "nothing is selected while a mod's tool runs: " + during);
            Check(selected.Count == 1 && ReferenceEquals(selected[0], PlayerZone), "the player's selection is back after it");
        }
        finally
        {
            rootField.SetValue(null, null);
        }
    }
}
