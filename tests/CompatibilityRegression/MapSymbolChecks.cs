using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

// The symbol get_map_view and get_map_survey draw for one cell (MapViewReadService.CellSymbol), on a bare map one
// cell high with one scenario per cell: buildings on the cell, blueprints and frames, trees and other plants, items
// and buildings that are not edifices, zones and water, in the order CellSymbol weighs them. Each check compares the
// whole row of symbols with today's. Ground that is not water asks the fertility grid, which reads ModsConfig and so
// needs the game's native runtime: soil, rich soil, poor soil and infertile ground are pinned live by
// tests/Replay/suites/map_symbols.json instead.
internal static partial class Program
{
    private const BindingFlags SymbolInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const int SymbolFirstId = 4100;
    private const float SymbolFarmable = 0.5f;

    private static void RegisterMapSymbolChecks()
    {
        Test("X4_edifice_order", CheckEdificeSymbols);
        Test("X4_thing_order", CheckThingSymbols);
        Test("X4_zone_water", CheckZoneWaterSymbols);
        Test("X4_hidden_items", CheckHiddenItemSymbols);
    }

    // The edifice decides alone: natural rock first, then a frame, then a door, then whether it blocks movement.
    private static void CheckEdificeSymbols()
    {
        var cells = new List<Action<SymbolMap, IntVec3>>
        {
            (map, cell) => map.Edifice<Building>(cell, SymbolRock()),
            (map, cell) => map.Edifice<Frame>(cell, SymbolRock()),
            (map, cell) => map.Edifice<Frame>(cell, SymbolBuildingDef(Traversability.Impassable)),
            (map, cell) => map.Edifice<Building_Door>(cell, SymbolBuildingDef(Traversability.Impassable)),
            (map, cell) => map.Edifice<Building_Door>(cell, SymbolBuildingDef(Traversability.Standable)),
            (map, cell) => map.Edifice<Building>(cell, SymbolPlainDef(ThingCategory.Building, Traversability.Impassable)),
            (map, cell) => map.Edifice<Building>(cell, SymbolBuildingDef(Traversability.Impassable)),
            (map, cell) => map.Edifice<Building>(cell, SymbolBuildingDef(Traversability.PassThroughOnly)),
            (map, cell) => map.Edifice<Building>(cell, SymbolBuildingDef(Traversability.Standable)),
            (map, cell) =>
            {
                map.Edifice<Building>(cell, SymbolBuildingDef(Traversability.Impassable));
                map.Add<Blueprint_Build>(cell, SymbolPlainDef(ThingCategory.Ethereal, Traversability.Standable));
                map.Add<Thing>(cell, SymbolItemDef());
                map.Stockpile(cell);
            },
        };
        CheckGolden(SymbolRow(cells, true), "^^x++##bb#", "the edifice symbols");
    }

    // With no edifice: blueprints and frames anywhere in the cell's list, then a tree, then the first item or
    // building in the list, then the zone.
    private static void CheckThingSymbols()
    {
        var cells = new List<Action<SymbolMap, IntVec3>>
        {
            (map, cell) => map.Add<Blueprint_Build>(cell, SymbolPlainDef(ThingCategory.Ethereal, Traversability.Standable)),
            (map, cell) => map.Add<Frame>(cell, SymbolBuildingDef(Traversability.Standable)),
            (map, cell) =>
            {
                map.Add<Thing>(cell, SymbolItemDef());
                map.Add<Blueprint_Build>(cell, SymbolPlainDef(ThingCategory.Ethereal, Traversability.Standable));
            },
            (map, cell) => map.Add<Plant>(cell, SymbolPlantDef("Wood", false)),
            (map, cell) => map.Add<Plant>(cell, SymbolPlantDef("Standard", true)),
            (map, cell) =>
            {
                map.Add<Plant>(cell, SymbolPlantDef("Standard", false));
                map.Stockpile(cell);
            },
            (map, cell) =>
            {
                ThingDef bare = SymbolPlainDef(ThingCategory.Plant, Traversability.Standable);
                map.Add<Plant>(cell, bare);
                map.Growing(cell);
            },
            (map, cell) =>
            {
                map.Add<Thing>(cell, SymbolItemDef());
                map.Add<Plant>(cell, SymbolPlantDef("Wood", false));
            },
            (map, cell) => map.Add<Thing>(cell, SymbolItemDef()),
            (map, cell) =>
            {
                ThingDef always = SymbolPlainDef(ThingCategory.Item, Traversability.Standable);
                always.alwaysHaulable = true;
                map.Add<Thing>(cell, always);
            },
            (map, cell) => map.Add<Building>(cell, SymbolBuildingDef(Traversability.Standable)),
            (map, cell) =>
            {
                map.Add<Building>(cell, SymbolBuildingDef(Traversability.Standable));
                map.Add<Thing>(cell, SymbolItemDef());
            },
            (map, cell) =>
            {
                map.Add<Thing>(cell, SymbolItemDef());
                map.Add<Building>(cell, SymbolBuildingDef(Traversability.Standable));
            },
            (map, cell) =>
            {
                map.Add<Thing>(cell, SymbolPlainDef(ThingCategory.Filth, Traversability.Standable));
                map.Stockpile(cell);
            },
        };
        CheckGolden(SymbolRow(cells, true), "xxxtt=%t**bb*=", "the symbols of things on a cell");
    }

    // A zone wins over the ground; water is deep when it blocks movement and shallow otherwise.
    private static void CheckZoneWaterSymbols()
    {
        var cells = new List<Action<SymbolMap, IntVec3>>
        {
            (map, cell) => map.Stockpile(cell),
            (map, cell) => map.Growing(cell),
            (map, cell) =>
            {
                map.Growing(cell);
                map.Water(cell, Traversability.Impassable);
            },
            (map, cell) => map.Water(cell, Traversability.Impassable),
            (map, cell) => map.Water(cell, Traversability.PassThroughOnly),
            (map, cell) => map.Water(cell, Traversability.Standable),
        };
        CheckGolden(SymbolRow(cells, true), "=%%w~~", "the zone and water symbols");
    }

    // The survey asks without items: an item no longer stands for its cell, but a building still does.
    private static void CheckHiddenItemSymbols()
    {
        var cells = new List<Action<SymbolMap, IntVec3>>
        {
            (map, cell) =>
            {
                map.Add<Thing>(cell, SymbolItemDef());
                map.Stockpile(cell);
            },
            (map, cell) =>
            {
                map.Add<Thing>(cell, SymbolItemDef());
                map.Add<Building>(cell, SymbolBuildingDef(Traversability.Standable));
            },
            (map, cell) =>
            {
                map.Add<Thing>(cell, SymbolItemDef());
                map.Water(cell, Traversability.Standable);
            },
            (map, cell) =>
            {
                map.Add<Thing>(cell, SymbolItemDef());
                map.Add<Plant>(cell, SymbolPlantDef("Wood", false));
            },
            (map, cell) => map.Add<Blueprint_Build>(cell, SymbolPlainDef(ThingCategory.Ethereal, Traversability.Standable)),
            (map, cell) => map.Edifice<Building>(cell, SymbolBuildingDef(Traversability.Impassable)),
        };
        CheckGolden(SymbolRow(cells, false), "=b~tx#", "the symbols without items");
    }

    // Builds the map, one scenario per cell along x, and reads every cell's symbol in order.
    private static string SymbolRow(List<Action<SymbolMap, IntVec3>> cells, bool showItems)
    {
        var map = new SymbolMap(cells.Count);
        for (int x = 0; x < cells.Count; x++)
        {
            cells[x](map, new IntVec3(x, 0, 0));
        }
        MethodInfo symbol = mod.GetType("RiMCP.Read.MapViewReadService", true).GetMethod("CellSymbol", Static);
        return new string(Enumerable.Range(0, cells.Count)
            .Select(x => (char)symbol.Invoke(null, new object[] { new IntVec3(x, 0, 0), map.Map, SymbolFarmable, showItems }))
            .ToArray());
    }

    private static ThingDef SymbolPlainDef(ThingCategory category, Traversability passability)
    {
        ThingDef def = (ThingDef)FormatterServices.GetUninitializedObject(typeof(ThingDef));
        def.defName = "X4Symbol" + category;
        def.category = category;
        def.passability = passability;
        def.size = IntVec2.One;
        return def;
    }

    private static ThingDef SymbolBuildingDef(Traversability passability)
    {
        ThingDef def = SymbolPlainDef(ThingCategory.Building, passability);
        def.building = (BuildingProperties)FormatterServices.GetUninitializedObject(typeof(BuildingProperties));
        return def;
    }

    private static ThingDef SymbolRock()
    {
        ThingDef def = SymbolBuildingDef(Traversability.Impassable);
        def.building.isNaturalRock = true;
        return def;
    }

    private static ThingDef SymbolItemDef()
    {
        ThingDef def = SymbolPlainDef(ThingCategory.Item, Traversability.Standable);
        def.designateHaulable = true;
        return def;
    }

    private static ThingDef SymbolPlantDef(string harvestTag, bool forceIsTree)
    {
        ThingDef def = SymbolPlainDef(ThingCategory.Plant, Traversability.Standable);
        def.plant = (PlantProperties)FormatterServices.GetUninitializedObject(typeof(PlantProperties));
        def.plant.harvestTag = harvestTag;
        def.plant.forceIsTree = forceIsTree;
        return def;
    }

    // A map one cell high: cell indices, an edifice grid, a thing grid, a zone grid and the terrain's top grid,
    // set by reflection so no grid constructor or Unity content runs.
    private sealed class SymbolMap
    {
        public readonly Map Map;
        private readonly Building[] edifices;
        private readonly Zone[] zones;
        private readonly TerrainDef[] terrain;
        private int nextId = SymbolFirstId;

        public SymbolMap(int width)
        {
            Map = (Map)FormatterServices.GetUninitializedObject(typeof(Map));
            Map.info = new MapInfo { Size = new IntVec3(width, 1, 1) };
            Map.cellIndices = new CellIndices(Map);
            edifices = new Building[width];
            zones = new Zone[width];
            terrain = new TerrainDef[width];
            Map.edificeGrid = Grid<EdificeGrid>(("innerArray", edifices));
            Map.thingGrid = Grid<ThingGrid>(("thingGrid", Enumerable.Range(0, width).Select(i => new List<Thing>()).ToArray()));
            Map.zoneManager = Grid<ZoneManager>(("zoneGrid", zones));
            Map.terrainGrid = Grid<TerrainGrid>(("topGrid", terrain), ("tempGrid", new TerrainDef[width]),
                ("underGrid", new TerrainDef[width]), ("foundationGrid", new TerrainDef[width]));
        }

        private T Grid<T>(params (string Field, object Value)[] fields)
        {
            T grid = (T)FormatterServices.GetUninitializedObject(typeof(T));
            typeof(T).GetField("map", SymbolInstance).SetValue(grid, Map);
            foreach (var (field, value) in fields)
            {
                typeof(T).GetField(field, SymbolInstance).SetValue(grid, value);
            }
            return grid;
        }

        public T Add<T>(IntVec3 cell, ThingDef def) where T : Thing
        {
            T thing = (T)FormatterServices.GetUninitializedObject(typeof(T));
            thing.def = def;
            thing.thingIDNumber = nextId++;
            typeof(Thing).GetField("positionInt", SymbolInstance).SetValue(thing, cell);
            Map.thingGrid.ThingsListAtFast(cell).Add(thing);
            return thing;
        }

        public void Edifice<T>(IntVec3 cell, ThingDef def) where T : Building
        {
            edifices[cell.x] = Add<T>(cell, def);
        }

        public void Stockpile(IntVec3 cell)
        {
            zones[cell.x] = (Zone)FormatterServices.GetUninitializedObject(typeof(Zone_Stockpile));
        }

        public void Growing(IntVec3 cell)
        {
            zones[cell.x] = (Zone)FormatterServices.GetUninitializedObject(typeof(Zone_Growing));
        }

        public void Water(IntVec3 cell, Traversability passability)
        {
            TerrainDef water = (TerrainDef)FormatterServices.GetUninitializedObject(typeof(TerrainDef));
            water.defName = "X4Water" + passability;
            water.passability = passability;
            water.tags = new List<string> { "Water" };
            terrain[cell.x] = water;
        }
    }
}
