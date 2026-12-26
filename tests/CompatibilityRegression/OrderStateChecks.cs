using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

// When an order already holds, why one is refused where the game says nothing, and what a rectangle takes for an order
// on things. A game with one map: floors, walls and marks are put in by hand, and the game's own tools are asked, so a
// reason here is only checked where the game refuses.
internal static partial class Program
{

    private const string StillFighting = "Raiders still fight nearby.";
    // The game takes this many things for one order at a time.
    private const int OrderCap = 300;
    private const int OverTheCap = OrderCap + 2;

    private static readonly string[] TerrainGrids = { "topGrid", "underGrid", "tempGrid", "foundationGrid" };
    // What the game's floor tools say themselves.
    private static readonly string[] SpokenRefusals = { "TerrainMustBeRemovable", "MessageCannotRemoveSupportingFoundation" };

    private static void RegisterOrderStateChecks()
    {
        Test("AO20_floor_reasons", () => WithMarks(CheckFloorReasons));
        Test("AO21_foundation_reasons", () => WithMarks(CheckFoundationReasons));
        Test("AO22_floor_paint", () => WithMarks(CheckFloorPaint));
        Test("AO23_building_paint", () => WithMarks(CheckBuildingPaint));
        Test("AO24_paint_conflict", () => WithMarks(CheckPaintConflict));
        Test("AO25_things_ordered", () => WithMarks(CheckThingsOrdered));
        Test("AO26_colony_spared", () => WithMarks(CheckColonySpared));
        Test("AO27_instant_order", () => WithMarks(CheckInstantOrder));
        Test("AO28_game_says", () => WithMarks(CheckGameSays));
        Test("AO32_spoken_refusal", () => WithMarks(CheckSpokenRefusal));
        Test("AO33_next_targets", () => WithMarks(CheckNextTargets));
        Test("AO34_conduit_marks", () => WithMarks(CheckConduitMarks));
    }

    // A SightGame whose map has marks, things and floors, shown in game.
    private static void WithOrderGame(Action<SightGame, Map> action)
    {
        WithSightGame(sight =>
        {
            Map map = sight.Map;
            var things = Blank<ThingGrid>();
            SetSightField(things, "map", map);
            SetSightField(things, "thingGrid", Enumerable.Range(0, SightMapSide * SightMapSide).Select(i => new List<Thing>()).ToArray());
            map.thingGrid = things;
            map.edificeGrid = Blank<EdificeGrid>();
            SetSightField(map.edificeGrid, "map", map);
            SetSightField(map.edificeGrid, "innerArray", new Building[SightMapSide * SightMapSide]);
            map.terrainGrid = Blank<TerrainGrid>();
            SetSightField(map.terrainGrid, "map", map);
            foreach (string grid in TerrainGrids)
            {
                SetSightField(map.terrainGrid, grid, new TerrainDef[SightMapSide * SightMapSide]);
            }
            SetSightField(map.terrainGrid, "colorGrid", new ColorDef[SightMapSide * SightMapSide]);
            sight.Game.letterStack = Blank<LetterStack>();
            SetSightField(sight.Game.letterStack, "letters", new List<Letter>());
            LoadedLanguage spoken = LanguageDatabase.activeLanguage;
            LanguageDatabase.activeLanguage = PlainLanguage();
            foreach (string key in SpokenRefusals)
            {
                LanguageDatabase.activeLanguage.keyedReplacements.Add(key, new LoadedLanguage.KeyedReplacement { key = key, value = "The game's words." });
            }
            try
            {
                action(sight, AddMarks(map));
            }
            finally
            {
                LanguageDatabase.activeLanguage = spoken;
            }
        });
    }

    private static T Terrain<T>(Map map, string grid, int x, T value)
    {
        var cells = (T[])Hidden(map.terrainGrid, grid);
        cells[map.cellIndices.CellToIndex(new IntVec3(x, 0, 0))] = value;
        return value;
    }

    private static TerrainDef Ground(string name, bool layered, params string[] affordances)
    {
        TerrainDef def = Blank<TerrainDef>();
        def.defName = name;
        def.layerable = layered;
        def.isPaintable = layered;
        def.affordances = affordances.Select(OrderAffordance).ToList();
        return def;
    }

    private static readonly Dictionary<string, TerrainAffordanceDef> orderAffordances = new[] { "Light", "Heavy" }.ToDictionary(name => name, name => new TerrainAffordanceDef { defName = name });

    private static TerrainAffordanceDef OrderAffordance(string name)
    {
        return orderAffordances[name];
    }

    // A building of the colony's along the south edge, standing in every cell it covers.
    private static Building OrderBuilding(SightGame sight, Map map, int x, int width)
    {
        Building building = Bare<Building>();
        building.def = PlaceDef("OrderBuilding", "building", typeof(Building));
        building.def.building = new BuildingProperties();
        building.def.category = ThingCategory.Building;
        building.thingIDNumber = FirstOrderThing + x;
        SetHidden(building, typeof(Thing), "positionInt", new IntVec3(x, 0, 0));
        SetHidden(building, typeof(Thing), "factionInt", sight.Player);
        foreach (int each in Enumerable.Range(x, width))
        {
            map.thingGrid.ThingsListAt(new IntVec3(each, 0, 0)).Add(building);
        }
        return building;
    }

    private static Building OrderWall(SightGame sight, Map map, int x)
    {
        Building wall = OrderBuilding(sight, map, x, 1);
        wall.def.fillPercent = 1f;
        wall.def.passability = Traversability.Impassable;
        ((Building[])Hidden(map.edificeGrid, "innerArray"))[x] = wall;
        return wall;
    }

    // Our reason for each cell of the edge the game's tool refuses, "-" where we have none, "ok" where it takes it, and
    // "holds" where it is never asked.
    private static string CellReasons(object order, Map map, int width)
    {
        Designator tool = Field<Designator>(order, "Tool");
        MethodInfo reason = mod.GetType(OrderReasonsType, true).GetMethods(Static).Single(method => method.Name == "Of" && method.GetParameters().Length == CellArguments);
        return string.Join(" | ", Enumerable.Range(0, width).Select(x => new IntVec3(x, 0, 0))
            .Select(cell => HoldsAt(order, map, cell.x) ? "holds" : tool.CanDesignateCell(cell).Accepted ? "ok" : (string)reason.Invoke(null, new object[] { order, map, cell }) ?? "-").ToArray());
    }

    private static void CheckFloorReasons()
    {
        WithOrderGame((sight, map) =>
        {
            TerrainDef soil = Ground("Soil", false, "Light", "Heavy"), mud = Ground("Mud", false), planks = Ground("Planks", true, "Light", "Heavy");
            foreach (int x in Enumerable.Range(0, OrderRow6))
            {
                Terrain(map, "topGrid", x, planks);
                Terrain(map, "underGrid", x, soil);
            }
            OrderWall(sight, map, 1);
            Terrain(map, "topGrid", 2, soil);
            Terrain(map, "topGrid", PlaceMiddle, mud);
            Terrain(map, "foundationGrid", PlaceMiddle, planks);
            Terrain(map, "underGrid", PlaceMiddle + 1, mud);
            OrderBuilding(sight, map, PlaceMiddle + 1, 1).def.terrainAffordanceNeeded = OrderAffordance("Heavy");
            OrderBuilding(sight, map, OrderRow5, 1).def.terrainAffordanceNeeded = OrderAffordance("Heavy");
            CheckGolden(CellReasons(MenuOrder("RemoveFloor", Bare<Designator_RemoveFloor>()), map, OrderRow6),
                "ok | A wall or rock stands here. | Natural ground: there is no floor to take up. | A bridge or foundation, not a floor: use RemoveFoundation. | A building here needs this floor. | ok",
                "why a floor stays");
        });
    }

    private static void CheckFoundationReasons()
    {
        WithOrderGame((sight, map) =>
        {
            TerrainDef water = Ground("Water", false), bridge = Ground("Bridge", true, "Light");
            foreach (int x in Enumerable.Range(0, OrderRow5))
            {
                Terrain(map, "topGrid", x, water);
                Terrain(map, "foundationGrid", x, bridge);
            }
            OrderWall(sight, map, 1);
            Terrain(map, "foundationGrid", 2, (TerrainDef)null);
            OrderBuilding(sight, map, PlaceMiddle, 1).def.terrainAffordanceNeeded = OrderAffordance("Light");
            CheckGolden(CellReasons(MenuOrder("RemoveFoundation", Bare<Designator_RemoveFoundation>()), map, PlaceMiddle + 1), "ok | A wall stands on it. | No bridge or foundation here. | -", "why a bridge stays; the game has words for the last");
        });
    }

    private static ColorDef TestColor(string name)
    {
        return new ColorDef { defName = name, label = name };
    }

    private static object PaintOrder(string name, Designator tool, ColorDef color)
    {
        object order = MenuOrder(name, tool);
        order.GetType().GetProperty("Color").GetSetMethod(true).Invoke(order, new object[] { color });
        ((FieldInfo)mod.GetType(MenuOrderType, true).GetField("PaintColor", Static).GetValue(null)).SetValue(tool, color);
        return order;
    }

    private static void CheckFloorPaint()
    {
        WithOrderGame((sight, map) =>
        {
            TerrainDef soil = Ground("Soil", false, "Light"), planks = Ground("Planks", true, "Light");
            ColorDef red = TestColor("Red"), blue = TestColor("Blue");
            foreach (int x in Enumerable.Range(0, OrderRow7 + 1))
            {
                Terrain(map, "topGrid", x, planks);
                Terrain(map, "underGrid", x, soil);
                Terrain(map, "colorGrid", x, x == 0 ? null : red);
            }
            MarkCell(map, 2, DesignationDefOf.PaintFloor, blue);
            MarkCell(map, PlaceMiddle, DesignationDefOf.PaintFloor, red);
            MarkCell(map, PlaceMiddle + 1, DesignationDefOf.RemovePaintFloor);
            Terrain(map, "colorGrid", OrderRow5, blue);
            MarkCell(map, OrderRow5, DesignationDefOf.RemoveFloor);
            Terrain(map, "colorGrid", OrderRow6, blue);
            OrderWall(sight, map, OrderRow6);
            Terrain(map, "colorGrid", OrderRow7, blue);
            MarkCell(map, OrderRow7, DesignationDefOf.PaintFloor, red);
            Designator_PaintFloor tool = Bare<Designator_PaintFloor>();
            object order = PaintOrder("PaintFloor", tool, red);
            CheckGolden(CellReasons(order, map, OrderRow7 + 1), "ok | holds | It has this color now, but another paint order waits: cancel that first. | holds | It has this color now, but another paint order waits: cancel that first."
                + " | This floor is marked to be taken up: cancel that first. | A wall or rock stands here. | holds",
                "ordering red on a floor that is bare, red, red to be blue, red to be red, red to be bare, blue to be taken up, blue under a wall, and blue to be red");
        });
    }

    private static void CheckBuildingPaint()
    {
        WithOrderGame((sight, map) =>
        {
            ColorDef red = TestColor("Red"), blue = TestColor("Blue");
            Designator_PaintBuilding tool = Bare<Designator_PaintBuilding>();
            object order = PaintOrder("PaintBuilding", tool, red);
            ColorDef[] colors = { red, red, red, blue, blue, null };
            Building[] walls = Enumerable.Range(0, colors.Length).Select(x => OrderBuilding(sight, map, x, 1)).ToArray();
            for (int x = 0; x < walls.Length; x++)
            {
                walls[x].def.building.paintable = colors[x] != null;
                SetHidden(walls[x], typeof(Building), "paintColorDef", colors[x]);
            }
            Check(tool.CanDesignateThing(walls[PlaceMiddle]).Accepted, "a blue wall can be painted red");
            MarkThing(map, walls[1], DesignationDefOf.PaintBuilding, blue);
            MarkThing(map, walls[2], DesignationDefOf.RemovePaintBuilding);
            MarkThing(map, walls[PlaceMiddle], DesignationDefOf.PaintBuilding, red);
            MarkThing(map, walls[PlaceMiddle + 1], DesignationDefOf.Uninstall);
            const string waits = " rejected (It has this color now, but another paint order waits: cancel that first.)";
            CheckGolden(ThingsReply(map, order, colors.Length), "9101" + waits + ", 9102" + waits + ", 9104 rejected (Marked to be uninstalled: cancel that first.), 9100 alreadySatisfied, 9103 alreadySatisfied",
                "red to be blue, red to be bare, blue to be packed, and then red and blue to be red; and the one that takes no paint is passed over");
            CheckGolden(ThingsReply(map, order, 0, walls[OrderRow5]), "9105 rejected (Only the colony's own buildings that take paint can be painted.)", "unless it is named");
        });
    }

    // The two tools that take paint off a floor give an order beside the one to paint it, and then nobody does either.
    private static void CheckPaintConflict()
    {
        WithOrderGame((sight, map) =>
        {
            TerrainDef planks = Ground("Planks", true, "Light");
            foreach (int x in Enumerable.Range(0, PlaceMiddle))
            {
                Terrain(map, "topGrid", x, planks);
                Terrain(map, "colorGrid", x, TestColor("Red"));
            }
            MarkCell(map, 1, DesignationDefOf.PaintFloor, TestColor("Blue"));
            MarkCell(map, 2, DesignationDefOf.PaintFloor, TestColor("Blue"));
            Building table = OrderBuilding(sight, map, 2, 1);
            table.def.building.paintable = true;
            SetHidden(table, typeof(Building), "paintColorDef", TestColor("Red"));
            CheckGolden(PaintConflicts(Bare<Designator_RemoveFloorPaint>(), map), "- | Marked to be painted: cancel the paint order first. | Marked to be painted: cancel the paint order first.", "taking paint off the floor");
            CheckGolden(PaintConflicts(Bare<Designator_RemovePaint>(), map), "- | Marked to be painted: cancel the paint order first. | -", "taking paint off a building first, which goes well");
        });
    }

    private static string PaintConflicts(Designator tool, Map map)
    {
        object order = MenuOrder("order", tool);
        return string.Join(" | ", Enumerable.Range(0, PlaceMiddle).Select(x => new IntVec3(x, 0, 0)).Select(cell =>
        {
            Check(tool.CanDesignateCell(cell).Accepted, "the game takes the order all the same");
            return (string)Invoke(OrderReasonsType, "Conflict", order, map, cell) ?? "-";
        }).ToArray());
    }

    // The order over the map's south edge, or on these things by id: "number outcome (reason)" for each row, and what
    // else the reply says.
    private static string ThingsReply(Map map, object order, int width, params Thing[] named)
    {
        Type service = mod.GetType(DesignationService, true);
        object kind = Invoke(DesignationService, "KindOf", order);
        object run = Activator.CreateInstance(service.GetNestedType("DesignationRun", BindingFlags.NonPublic), kind, Field<Designator>(order, "Tool"), map, null);
        ((List<Thing>[])Hidden(map.listerThings, "listsByGroup"))[(int)ThingRequestGroup.Everything].AddRange(named);
        Action mark = () => run.GetType().GetMethod("InRects").Invoke(run, new object[] { Strip(width) });
        Action byId = () => run.GetType().GetMethod("ByIds", PlaceInstance).Invoke(run, new object[] { named.Select(thing => thing.ThingID).ToArray() });
        object more = GiveOrder(order, named.Length == 0 ? mark : byId, () => (int)run.GetType().GetProperty("Applied").GetValue(run) > 0);
        object response = run.GetType().GetMethod("Reply").Invoke(run, new[] { FormatterServices.GetUninitializedObject(mod.GetType("RiMCP.Command.CommandContext", true)), more });
        Dictionary<string, object> data = Data(Envelope(response));
        string rows = string.Join(", ", Rows(data["results"]).Cast<Dictionary<string, object>>().Select(OutcomeRow).ToArray());
        string[] usual = { "kind", "label", "applied", "alreadySatisfied", "rejectedCount", "results" };
        return rows + string.Concat(data.Where(each => !usual.Contains(each.Key)).Select(each => " " + each.Key + "=" + Json.Serialize(each.Value)).ToArray());
    }

    private static string OutcomeRow(Dictionary<string, object> row)
    {
        string number = new string(((string)row["id"]).Where(char.IsDigit).ToArray());
        return number + " " + row["outcome"] + (row.TryGetValue("reason", out object reason) ? " (" + reason + ")" : "");
    }

    // Takes what it is told to, and leaves its mark as the game's tools do: never on what has one.
    private static ThingTool NewThingTool(Map map, DesignationDef mark, params Thing[] takes)
    {
        ThingTool tool = Bare<ThingTool>();
        tool.defaultLabel = "test order";
        tool.Leaves = mark;
        tool.Calls = new List<string>();
        tool.Takes = thing => takes.Contains(thing) && map.designationManager.DesignationOn(thing, mark) == null;
        tool.Mark = thing => MarkThing(map, thing, mark);
        return tool;
    }

    private static void CheckThingsOrdered()
    {
        WithOrderGame((sight, map) =>
        {
            Building[] things = Enumerable.Range(0, OrderRow5).Select(x => OrderBuilding(sight, map, x, 1)).ToArray();
            MarkThing(map, things[1], DesignationDefOf.Strip);
            ThingTool tool = NewThingTool(map, DesignationDefOf.Strip, things[0], things[1], things[PlaceMiddle]);
            object order = MenuOrder("Test", tool);
            CheckGolden(ThingsReply(map, order, OrderRow5), "9100 applied, 9103 applied, 9101 alreadySatisfied", "a rectangle takes what the order can go on, and then what it is on");
            CheckGolden(string.Join(" ", tool.Calls.ToArray()), "mark9100 mark9103 end", "each is marked once, and the click ends once");
            tool.Calls.Clear();
            CheckGolden(ThingsReply(map, order, OrderRow5), "9100 alreadySatisfied, 9101 alreadySatisfied, 9103 alreadySatisfied", "again it holds everywhere");
            Check(tool.Calls.Count == 0, "and no click is ended");
            CheckGolden(ThingsReply(map, order, 0, things[2]), "9102 rejected (The game does not allow this order here, and does not say why.)", "a thing named that the game refuses is told so, not that it holds");
        });
    }

    private static Pawn OrderPawn(Map map, int x)
    {
        Pawn pawn = HealthPawn();
        pawn.def.defName = "Person";
        pawn.def.size = IntVec2.One;
        pawn.thingIDNumber = FirstOrderThing + x;
        pawn.mindState = Blank<Verse.AI.Pawn_MindState>();
        SetSightField(pawn, "mapIndexOrState", (sbyte)0);
        SetSightField(pawn, "positionInt", new IntVec3(x, 0, 0));
        map.thingGrid.ThingsListAt(new IntVec3(x, 0, 0)).Add(pawn);
        return pawn;
    }

    // A stranger, a colonist, a guest of the colony and an invisible stalker lie in a row after a fight.
    private static void CheckColonySpared()
    {
        WithOrderGame((sight, map) =>
        {
            Pawn stranger = OrderPawn(map, 0), colonist = OrderPawn(map, 1), guest = OrderPawn(map, 2);
            SetSightField(colonist, "factionInt", sight.Player);
            guest.guest = Blank<Pawn_GuestTracker>();
            SetSightField(guest.guest, "hostFactionInt", sight.Player);
            map.thingGrid.ThingsListAt(new IntVec3(PlaceMiddle, 0, 0)).Add(sight.Stalker);
            object order = MenuOrder("Strip", NewThingTool(map, DesignationDefOf.Strip, stranger, colonist, guest, sight.Stalker));
            CheckGolden(ThingsReply(map, order, PlaceMiddle + 1),
                "9100 applied leftOut={\"count\":2,\"reason\":\"The colony\\u0027s own people and animals, its guests and its prisoners are taken by thingIds only.\"}",
                "a rectangle takes only the stranger, and says nothing of the stalker");
            CheckGolden(ThingsReply(map, order, 0, colonist, guest), "9101 applied, 9102 applied", "each can be named");
        });
    }

    // Claim leaves no mark. Over a rectangle the colony's own buildings are nothing to it; named, one is already so.
    private static void CheckInstantOrder()
    {
        WithOrderGame((sight, map) =>
        {
            Building own = OrderBuilding(sight, map, 0, 1);
            object order = MenuOrder("Claim", Bare<Designator_Claim>());
            CheckGolden(ThingsReply(map, order, PlaceMiddle), "", "a rectangle over the colony's own wall");
            CheckGolden(ThingsReply(map, order, 0, own), "9100 alreadySatisfied", "the wall by its id");
        });
    }

    // A thing the game refuses with a reason is what the order is about, so a rectangle tells of it. One it refuses
    // without a word is something else.
    private static void CheckSpokenRefusal()
    {
        WithOrderGame((sight, map) =>
        {
            Building[] things = Enumerable.Range(0, PlaceMiddle).Select(x => OrderBuilding(sight, map, x, 1)).ToArray();
            ThingTool tool = NewThingTool(map, DesignationDefOf.Strip);
            tool.Refuses = thing => thing == things[1] ? StillFighting : "";
            CheckGolden(ThingsReply(map, MenuOrder("Test", tool), PlaceMiddle), "9101 rejected (" + StillFighting + ")", "only the one with a reason");
        });
    }

    // A rectangle over more things than one call takes: the same call again goes on with those left.
    private static void CheckNextTargets()
    {
        WithOrderGame((sight, map) =>
        {
            Building[] things = Enumerable.Range(0, OverTheCap).Select(number =>
            {
                Building building = OrderBuilding(sight, map, 0, 1);
                building.thingIDNumber = FirstOrderThing + number;
                return building;
            }).ToArray();
            object order = MenuOrder("Test", NewThingTool(map, DesignationDefOf.Strip, things));
            string first = ThingsReply(map, order, 1);
            Check(first.EndsWith(" applied notProcessed=2", StringComparison.Ordinal) && first.Split(',').Length == OrderCap, "the first call takes what it can: " + first.Substring(first.Length - OrderCap / 5));
            string second = ThingsReply(map, order, 1);
            Check(second.StartsWith("9400 applied, 9401 applied, 9100 alreadySatisfied,", StringComparison.Ordinal), "the second goes on: " + second.Substring(0, OrderCap / 5));
        });
    }

    // The mark on a conduit to come down is the one a wall gets, and says nothing of conduits there.
    private static void CheckConduitMarks()
    {
        WithOrderGame((sight, map) =>
        {
            Building wall = OrderBuilding(sight, map, 0, 1), conduit = OrderBuilding(sight, map, 1, 1);
            conduit.def.building.isPowerConduit = true;
            MarkThing(map, wall, DesignationDefOf.Deconstruct);
            MarkThing(map, conduit, DesignationDefOf.Deconstruct);
            Designator_DeconstructConduit tool = Bare<Designator_DeconstructConduit>();
            object order = MenuOrder("DeconstructConduit", tool);
            Check(!HoldsOn(order, wall) && HoldsOn(order, conduit), "a marked wall is no conduit that is ordered");
        });
    }

    private static bool HoldsOn(object order, Thing thing)
    {
        MethodInfo holds = mod.GetType("RiMCP.Command.OrderMarks", true).GetMethods(BindingFlags.Static | BindingFlags.Public)
            .Single(method => method.Name == "Holds" && method.GetParameters().Last().ParameterType == typeof(Thing));
        return (bool)holds.Invoke(null, new object[] { order, thing });
    }

    // Hunt and Tame give their warnings when the click ends, and Adopt sends a letter that waits for a name.
    private static void CheckGameSays()
    {
        WithOrderGame((sight, map) =>
        {
            var live = (List<Message>)typeof(Messages).GetField("liveMessages", Static).GetValue(null);
            Message earlier = Bare<Message>();
            earlier.text = "On screen before.";
            Message warning = Bare<Message>();
            warning.text = "Nobody <b>hunts</b>.";
            StandardLetter letter = Blank<StandardLetter>();
            letter.ID = SightDeerId;
            letter.Label = "A baby";
            letter.disappearAtTick = -1;
            MarkTool tool = NewMarkTool(map, DesignationDefOf.RemoveFloor);
            tool.Ends = () =>
            {
                live.Add(warning);
                sight.Game.letterStack.LettersListForReading.Add(letter);
            };
            live.Add(earlier);
            try
            {
                string reply = CellsReply(map, MenuOrder("Test", tool), 1);
                CheckGolden(reply, "changed=True {\"kind\":\"Test\",\"label\":\"Test order\",\"applied\":1,\"alreadySatisfied\":0,\"rejectedCount\":0,\"gameSays\":\"Nobody hunts.\",\"letters\":[{\"id\":5102,\"label\":\"A baby\"}]}",
                    "the reply carries what the order brought, and not what was there");
                Check(live.Contains(earlier), "the player's message stays on screen");
            }
            finally
            {
                live.Clear();
            }
        });
    }
}

// A thing tool that marks as told and writes it down.
internal sealed class ThingTool : Designator
{
    internal List<string> Calls { get; set; }
    internal DesignationDef Leaves { get; set; }
    internal Func<Thing, bool> Takes { get; set; }
    // The reason for a thing it refuses, empty for none.
    internal Func<Thing, string> Refuses { get; set; }
    internal Action<Thing> Mark { get; set; }

    protected override DesignationDef Designation
    {
        get { return Leaves; }
    }

    public override AcceptanceReport CanDesignateCell(IntVec3 loc)
    {
        return false;
    }

    public override AcceptanceReport CanDesignateThing(Thing t)
    {
        return Takes(t) ? AcceptanceReport.WasAccepted : new AcceptanceReport(Refuses?.Invoke(t));
    }

    public override void DesignateThing(Thing t)
    {
        Calls.Add("mark" + t.thingIDNumber);
        Mark(t);
    }

    protected override void FinalizeDesignationSucceeded()
    {
        Calls.Add("end");
    }
}
