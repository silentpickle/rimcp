using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;
using RimWorld;
using RimWorld.Planet;
using Verse;

// The kinds of area set_area paints (AreaKinds) and the painting itself (AreaPaint), on a game made without its
// constructor: one map with every area the game has, two allowed areas and an area of a mod's own kind, roofs, one
// wall that holds a roof, and nothing under fog. A grid with fog needs the game's native memory, so the checks for
// unexplored cells give the fog themselves. The areas here write their cells and leave out what the game does next
// (drawing, paths and regions).
internal static partial class Program
{
    private const int PaintMapSide = 24;
    private const int PaintRow = 12;
    private const int PaintWallX = 13;
    // The support distance is 6.9 cells, so the sixth cell from the wall is in range and the seventh is not.
    private const int PaintReach = 6;
    // CellsLeft with the fog given.
    private const int CellsLeftArguments = 3;
    private const string PaintPen = "area:7:6";
    private const string PaintYard = "area:7:7";
    private const string PaintModded = "area:7:8";
    private const float PaintDepthEdge = 0.2f;
    private const float PaintShallow = 0.19f;
    private const string PaintNames = "home, buildRoof, noRoof, snowClear, pollutionClear";
    private const string PaintNotFound = "404 Area not found. Use " + PaintNames + " or an area id from list_zones.";
    private const string AreaKindsType = "RiMCP.Read.AreaKinds";
    private static readonly string[] PaintLayers = { "area" };
    private static readonly string[] PaintNamed = { "home", "buildRoof", "noRoof", "snowClear", "pollutionClear" };

    private sealed class PaintHome : Area_Home
    {
        public override string Label => "Home";
        protected override void Set(IntVec3 c, bool val) => InnerGrid[c] = val;
    }

    private sealed class PaintBuildRoof : Area_BuildRoof
    {
        public override string Label => "Build roof";
        protected override void Set(IntVec3 c, bool val) => InnerGrid[c] = val;
    }

    private sealed class PaintNoRoof : Area_NoRoof
    {
        public override string Label => "No roof";
        protected override void Set(IntVec3 c, bool val) => InnerGrid[c] = val;
    }

    private sealed class PaintSnow : Area_SnowOrSandClear
    {
        public override string Label => "Clear snow";
        protected override void Set(IntVec3 c, bool val) => InnerGrid[c] = val;
    }

    private sealed class PaintPollution : Area_PollutionClear
    {
        public override string Label => "Clear pollution";
        protected override void Set(IntVec3 c, bool val) => InnerGrid[c] = val;
    }

    private sealed class PaintAllowed : Area_Allowed
    {
        protected override void Set(IntVec3 c, bool val) => InnerGrid[c] = val;
    }

    // An area kind the game doesn't have.
    private sealed class PaintModArea : Area
    {
        public override string Label => "Patrol";
        public override UnityEngine.Color Color => default(UnityEngine.Color);
        public override int ListPriority => 0;
        public override string GetUniqueLoadID() => "Area_Patrol";
        protected override void Set(IntVec3 c, bool val) => InnerGrid[c] = val;
    }

    private static void RegisterAreaKindChecks()
    {
        Test("PA1_kind_names", CheckAreaKindNames);
        Test("PA1_mod_area", CheckModArea);
        Test("PA2_roof_exclusion", CheckRoofExclusion);
        Test("PA2_thick_roof", CheckThickRoof);
        Test("PA2_roof_support", CheckRoofSupport);
        Test("PA2_any_order", CheckReopenedRoom);
        Test("PA2_closing_room", CheckClosingRoom);
        Test("PA2_fogged_cells", CheckFoggedCells);
        Test("PA3_paint_erase", CheckPaintErase);
        Test("PA3_both_lists", CheckBothLists);
        Test("PA3_refused_erase", CheckRefusedErase);
        Test("PA4_cells_left", CheckCellsLeft);
        Test("PA4_depth_edge", CheckClearableDepth);
        Test("PA5_area_letters", CheckAreaLetters);
        Test("PA6_names_offered", CheckAreaNamesOffered);
        Test("PA7_missing_expansion", CheckMissingPollution);
        Test("PA8_roof_switch", CheckRoofSwitch);
        Test("PA9_area_rows", CheckAreaRows);
        Test("PA10_open_cells", CheckOpenCells);
    }

    private sealed class PaintGame
    {
        public readonly Game Game = Blank<Game>();
        public readonly Map Map = Blank<Map>();
        public readonly Faction Player = Blank<Faction>();
        public readonly Dictionary<string, Area> Areas;
        private readonly RoofDef[] roofs = new RoofDef[PaintMapSide * PaintMapSide];

        public PaintGame()
        {
            Player.def = new FactionDef { isPlayer = true };
            var factions = Blank<FactionManager>();
            SetSightField(factions, "ofPlayer", Player);
            var world = Blank<World>();
            world.factionManager = factions;
            SetSightField(Game, "worldInt", world);
            Game.tickManager = Blank<TickManager>();
            SetSightField(Game, "maps", new List<Map> { Map });
            Map.uniqueID = PinMapId;
            Map.info = new MapInfo { Size = new IntVec3(PaintMapSide, 1, PaintMapSide) };
            Map.cellIndices = new CellIndices(Map);
            Map.fogGrid = OnMap<FogGrid>();
            Map.snowGrid = OnMap<SnowGrid>();
            Map.roofGrid = OnMap<RoofGrid>();
            SetSightField(Map.roofGrid, "roofGrid", roofs);
            Map.edificeGrid = new EdificeGrid(Map);
            Map.thingGrid = OnMap<ThingGrid>();
            SetSightField(Map.thingGrid, "thingGrid", roofs.Select(roof => new List<Thing>()).ToArray());
            Map.floodFiller = new FloodFiller(Map);
            Map.zoneManager = OnMap<ZoneManager>();
            SetSightField(Map.zoneManager, "allZones", new List<Zone>());
            Map.planManager = OnMap<PlanManager>();
            SetSightField(Map.planManager, "allPlans", new List<Plan>());
            Areas = PaintAreas();
        }

        private T OnMap<T>()
        {
            T part = Blank<T>();
            SetSightField(part, "map", Map);
            return part;
        }

        // Numbered in this order from 1.
        private Dictionary<string, Area> PaintAreas()
        {
            var areas = new Dictionary<string, Area>
            {
                { "home", new PaintHome() },
                { "buildRoof", new PaintBuildRoof() },
                { "noRoof", new PaintNoRoof() },
                { "snowClear", new PaintSnow() },
                { "pollutionClear", new PaintPollution() },
                { PaintPen, new PaintAllowed { RenamableLabel = "Pen" } },
                { PaintYard, new PaintAllowed { RenamableLabel = "Yard" } },
                { PaintModded, new PaintModArea() }
            };
            int id = 1;
            foreach (Area area in areas.Values)
            {
                area.ID = id++;
                SetSightField(area, "innerGrid", new BoolGrid(PaintMapSide, PaintMapSide));
            }
            PinAreaManager(Map, areas.Values.ToList());
            return areas;
        }

        public void Roof(IntVec3 cell, bool thick = false)
        {
            roofs[Map.cellIndices.CellToIndex(cell)] = new RoofDef { defName = "PaintRoof", isThickRoof = thick };
        }

        // A finished wall, or with queued a blueprint of one.
        public void Wall(IntVec3 cell, bool queued = false)
        {
            ThingDef wall = PlaceWallDef();
            if (!queued)
            {
                Building built = Blank<Building>();
                built.def = wall;
                Map.edificeGrid.InnerArray[Map.cellIndices.CellToIndex(cell)] = built;
                return;
            }
            Blueprint_Build blueprint = Blank<Blueprint_Build>();
            blueprint.def = PlaceDef("Blueprint_Wall", "wall (blueprint)", typeof(Blueprint_Build));
            blueprint.def.entityDefToBuild = wall;
            SetSightField(blueprint, "factionInt", Player);
            Map.thingGrid.ThingsListAt(cell).Add(blueprint);
        }

        public bool Holds(string area, int x)
        {
            return Areas[area][Cell(x)];
        }
    }

    // A cell of the row the checks paint.
    private static IntVec3 Cell(int x) => new IntVec3(x, 0, PaintRow);

    private static string PaintRowRect(int x, int width) => "[{\"x\":" + x + ",\"z\":" + PaintRow + ",\"width\":" + width + "}]";

    private static string PaintBody(string area, string list, int x, int width = 1)
    {
        return "{\"areaId\":\"" + area + "\",\"" + list + "\":" + PaintRowRect(x, width) + "}";
    }

    // set_area's answer to this body: the area and its "added" and "removed" as JSON, or its refusal.
    private static string SetAreaReply(string body)
    {
        return AreaCommandReply("SetArea", body);
    }

    private static void WithPaintGame(Action<PaintGame> action)
    {
        SetAccess("full", AllGroups());
        PaintGame paint = new PaintGame();
        Current.Game = paint.Game;
        try
        {
            action(paint);
        }
        finally
        {
            LogCall("Reset");
            Current.Game = null;
        }
    }

    private static object NewPaint(PaintGame paint, string area, Func<IntVec3, bool> fogged)
    {
        Type type = mod.GetType("RiMCP.Command.AreaPaint", true);
        return Activator.CreateInstance(type, PinFields, null, new object[] { paint.Map, paint.Areas[area], 0, fogged }, null);
    }

    private static string PaintCells(object painting, string method, params IntVec3[] cells)
    {
        painting.GetType().GetMethod(method).Invoke(painting, new object[] { cells.ToList() });
        return Json.Serialize(painting.GetType().GetMethod("ToDto").Invoke(painting, null));
    }

    // Each of the game's areas goes by its name in any case, by its id and by its bare number.
    private static void CheckAreaKindNames()
    {
        WithPaintGame(paint =>
        {
            foreach (KeyValuePair<string, Area> each in paint.Areas.Where(pair => pair.Key != PaintModded))
            {
                string id = "\"id\":\"" + each.Key + "\"";
                foreach (string asked in new[] { each.Key, each.Key.ToUpperInvariant(), "area:7:" + each.Value.ID, each.Value.ID.ToString(CultureInfo.InvariantCulture) }.Where(name => !name.StartsWith("AREA", StringComparison.Ordinal)))
                {
                    string reply = SetAreaReply("{\"areaId\":\" " + asked + " \"}");
                    Check(reply.StartsWith("200 changed=False", StringComparison.Ordinal) && reply.Contains(id), asked + " finds " + each.Key + ": " + reply);
                }
            }
            CheckGolden(SetAreaReply("{\"areaId\":\"roof\"}"), PaintNotFound, "a name no kind has");
            CheckGolden(SetAreaReply("{\"areaId\":\"noRoof\",\"delete\":true}"), "409 Only allowed areas can be deleted.", "deleting one of the game's own areas");
            CheckGolden(SetAreaReply("{\"areaId\":\"snowClear\",\"label\":\"Path\"}"), "409 Only allowed areas can be renamed.", "renaming one");
        });
    }

    private static void CheckModArea()
    {
        WithPaintGame(paint =>
        {
            const string refusal = "409 Patrol cannot be edited here: a mod added it, and set_area edits only the game's own areas.";
            CheckGolden(SetAreaReply(PaintBody(PaintModded, "add", 1)), refusal, "painting a mod's area");
            CheckGolden(SetAreaReply("{\"areaId\":\"" + PaintModded + "\",\"delete\":true}"), refusal, "deleting a mod's area");
            Check(!paint.Holds(PaintModded, 1), "it keeps its cells");
        });
    }

    // Each roof area takes the cell out of the other. A cell in both, which no tool makes, is put right.
    private static void CheckRoofExclusion()
    {
        WithPaintGame(paint =>
        {
            for (int x = 1; x <= 3; x++) paint.Wall(new IntVec3(x, 0, PaintRow + 1));
            Check(!SetAreaReply(PaintBody("buildRoof", "add", 1, 2)).Contains("takenFrom"), "nothing is taken from an area that didn't hold it");
            string opened = SetAreaReply(PaintBody("noRoof", "add", 1, 3));
            Check(opened.Contains("\"applied\":3,") && opened.Contains("\"takenFrom\":{\"buildRoof\":2"), "noRoof takes the two painted cells: " + opened);
            Check(paint.Areas["buildRoof"].TrueCount == 0 && paint.Areas["noRoof"].TrueCount == 3, "each cell is in one roof area");
            string roofed = SetAreaReply(PaintBody("buildRoof", "add", 1));
            Check(roofed.Contains("\"applied\":1,") && roofed.Contains("\"takenFrom\":{\"noRoof\":1"), "and the reverse: " + roofed);
            paint.Areas["noRoof"][Cell(1)] = true;
            string repaired = SetAreaReply(PaintBody("buildRoof", "add", 1));
            Check(repaired.Contains("\"applied\":1,") && repaired.Contains("\"takenFrom\":{\"noRoof\":1") && !paint.Holds("noRoof", 1), "a cell in both is not called done: " + repaired);
            Check(SetAreaReply(PaintBody("buildRoof", "add", 1)).Contains("\"applied\":0,\"alreadySatisfied\":1,"), "then it is");
            SetAreaReply(PaintBody("home", "add", 1));
            Check(paint.Holds("buildRoof", 1), "the other areas take nothing");
        });
    }

    // The builders would take a mountain's roof off, so the area refuses it. Nothing else does.
    private static void CheckThickRoof()
    {
        WithPaintGame(paint =>
        {
            paint.Roof(Cell(1), true);
            paint.Roof(Cell(2));
            string reply = SetAreaReply(PaintBody("noRoof", "add", 1, 2));
            Check(reply.Contains("\"applied\":1,\"alreadySatisfied\":0,\"rejectedCount\":1,\"rejected\":[{\"x\":1,\"z\":12,\"reason\":\"Overhead mountain: a thick roof can"), "only the thin roof is taken: " + reply);
            Check(!paint.Holds("noRoof", 1) && paint.Holds("noRoof", 2), "and only its cell is painted");
            foreach (string other in PaintNamed.Where(name => !name.EndsWith("Roof", StringComparison.Ordinal)))
            {
                Check(PaintCells(NewPaint(paint, other, cell => false), "Add", Cell(1)).Contains("\"applied\":1,"), other + " doesn't mind the roof");
            }
            paint.Areas["noRoof"][Cell(1)] = true;
            Check(SetAreaReply(PaintBody("noRoof", "remove", 1)).Contains("\"applied\":1,"), "it can be taken out again");
        });
    }

    // buildRoof takes what build_roof takes: cells within reach of a support, built or queued.
    private static void CheckRoofSupport()
    {
        WithPaintGame(paint =>
        {
            const string unsupported = "\"reason\":\"No finished or queued roof support that a roof here could reach. Cells in noRoof carry none.\"";
            Check(SetAreaReply(PaintBody("buildRoof", "add", PaintWallX - PaintReach)).Contains(unsupported), "no wall holds a roof yet");
            paint.Wall(Cell(PaintWallX));
            string reply = SetAreaReply(PaintBody("buildRoof", "add", PaintWallX - PaintReach - 1, 2));
            Check(reply.Contains("\"applied\":1,") && reply.Contains("\"rejected\":[{\"x\":" + (PaintWallX - PaintReach - 1) + ",\"z\":12," + unsupported + "}]"), "one cell is past its reach: " + reply);
            Check(paint.Holds("buildRoof", PaintWallX - PaintReach) && !paint.Holds("buildRoof", PaintWallX - PaintReach - 1), "the last cell in reach is painted");
            Check(SetAreaReply(PaintBody("noRoof", "add", 1)).Contains("\"applied\":1,"), "a roof comes off wherever it is");
            paint.Wall(Cell(1), true);
            Check(SetAreaReply(PaintBody("buildRoof", "add", 1)).Contains("\"applied\":1,"), "a queued wall is enough");
        });
    }

    // Cells kept open carry no roof, so in map order those far from the only wall are refused until the near ones are in.
    private static void CheckReopenedRoom()
    {
        WithPaintGame(paint =>
        {
            paint.Wall(Cell(PaintWallX));
            foreach (int x in Enumerable.Range(0, PaintMapSide))
            {
                for (int z = 0; z < PaintMapSide; z++) paint.Areas["noRoof"][new IntVec3(x, 0, z)] = true;
            }
            string reply = SetAreaReply(PaintBody("buildRoof", "add", PaintWallX - PaintReach - 1, PaintReach + 1));
            Check(reply.Contains("\"applied\":6,\"alreadySatisfied\":0,\"rejectedCount\":1,") && reply.Contains("\"takenFrom\":{\"noRoof\":6"), "all six in reach are taken over in one call: " + reply);
        });
    }

    // build_roof and its preview count the cells of the request as roofed, so they take what set_area takes in one call.
    private static void CheckClosingRoom()
    {
        WithPaintGame(paint =>
        {
            paint.Wall(Cell(PaintWallX));
            var closing = new HashSet<IntVec3>(Enumerable.Range(0, PaintWallX).Select(Cell));
            foreach (int x in Enumerable.Range(0, PaintMapSide))
            {
                for (int z = 0; z < PaintMapSide; z++) paint.Areas["noRoof"][new IntVec3(x, 0, z)] = true;
            }
            Func<int, HashSet<IntVec3>, bool> supported = (x, cells) => Invoke("RiMCP.Command.PlanEvaluation", "RoofSupportBlocker", paint.Map, Cell(x), false, cells) == null;
            int last = PaintWallX - PaintReach;
            Check(!supported(last, null) && supported(PaintWallX - 1, null), "with the rest kept open only the cell beside the wall");
            Check(supported(last, closing), "with the row closing, all in reach");
            Check(!supported(last - 1, closing), "and none past it");
            closing.Remove(Cell(last + 1));
            Check(!supported(last, closing), "a gap in the row carries nothing");
        });
    }

    // The game's roof tools leave unexplored cells alone, both ways. Its other area tools take them.
    private static void CheckFoggedCells()
    {
        WithPaintGame(paint =>
        {
            paint.Wall(new IntVec3(1, 0, PaintRow + 1));
            foreach (string area in PaintNamed.Append(PaintPen))
            {
                bool roof = area.EndsWith("Roof", StringComparison.Ordinal);
                paint.Areas["buildRoof"][Cell(1)] = paint.Areas["noRoof"][Cell(1)] = false;
                string added = PaintCells(NewPaint(paint, area, cell => true), "Add", Cell(1));
                Check(added.Contains("\"reason\":\"Unexplored cell.\"") == roof && paint.Holds(area, 1) != roof, area + " and an unexplored cell to add: " + added);
                paint.Areas[area][Cell(1)] = true;
                string removed = PaintCells(NewPaint(paint, area, cell => true), "Remove", Cell(1));
                Check(removed.Contains("\"reason\":\"Unexplored cell.\"") == roof && paint.Holds(area, 1) == roof, area + " and one to remove: " + removed);
                Check(PaintCells(NewPaint(paint, area, cell => false), "Remove", Cell(1)).Contains(roof ? "\"applied\":1," : "\"alreadySatisfied\":1,"), area + " and an explored one");
            }
            paint.Areas["noRoof"][Cell(1)] = true;
            Check(PaintCells(NewPaint(paint, "noRoof", cell => true), "Add", Cell(1)).Contains("\"rejectedCount\":1,"), "one painted already is not called done under fog");
        });
    }

    // For every area, adding cells and removing them gives back what was there. Snow and pollution are painted
    // without the request, whose reply counts the work left: that asks which expansions are on, which needs the game.
    private static void CheckPaintErase()
    {
        WithPaintGame(paint =>
        {
            for (int x = 1; x <= 3; x++) paint.Wall(new IntVec3(x, 0, PaintRow + 1));
            foreach (string area in paint.Areas.Keys.Where(key => key != PaintModded))
            {
                paint.Areas[area][Cell(1)] = true;
                string added = PaintCells(NewPaint(paint, area, cell => false), "Add", Cell(1), Cell(2), Cell(3));
                Check(added.Contains("\"applied\":2,\"alreadySatisfied\":1,\"rejectedCount\":0,"), area + " takes two cells: " + added);
                string removed = PaintCells(NewPaint(paint, area, cell => false), "Remove", Cell(2), Cell(3), Cell(4));
                Check(removed.Contains("\"applied\":2,\"alreadySatisfied\":1,\"rejectedCount\":0,"), area + " gives them back: " + removed);
                Check(paint.Areas[area].TrueCount == 1 && paint.Holds(area, 1), area + " is as it was");
                paint.Areas[area][Cell(1)] = false;
            }
            Check(SetAreaReply("{\"areaId\":\"noRoof\",\"add\":[{\"x\":" + (PaintMapSide - 1) + ",\"z\":1,\"width\":3}]}").Contains("\"applied\":1,\"alreadySatisfied\":0,\"rejectedCount\":0,\"rejected\":[],\"outsideMap\":2"), "cells off the map are counted");
        });
    }

    private static void CheckBothLists()
    {
        WithPaintGame(paint =>
        {
            paint.Areas["buildRoof"][Cell(1)] = true;
            string reply = SetAreaReply("{\"areaId\":\"noRoof\",\"add\":" + PaintRowRect(1, 1) + ",\"remove\":" + PaintRowRect(1, 1) + "}");
            Check(reply.StartsWith("200 changed=True", StringComparison.Ordinal) && !paint.Holds("noRoof", 1) && !paint.Holds("buildRoof", 1), "a cell in both lists ends outside: " + reply);
        });
    }

    // The agent log counts refused cells of either list, with each reason once.
    private static void CheckRefusedErase()
    {
        WithPaintGame(paint =>
        {
            Func<bool, bool, string> log = (addFogged, removeFogged) =>
            {
                object added = NewPaint(paint, "noRoof", cell => addFogged);
                object removed = NewPaint(paint, "noRoof", cell => removeFogged);
                PaintCells(added, "Add", Cell(1));
                PaintCells(removed, "Remove", Cell(1));
                LogCall("Begin", "set_area", "c");
                Invoke("RiMCP.Command.ZoneCommandService", "ReportCells", "'No roof'", "allowed area", false, Field<object>(added, "Outcomes"), Field<object>(removed, "Outcomes"), 0, false, null);
                string report = DescribeReport(AgentLogType().GetField("call", Static).GetValue(null));
                LogCall("Reset");
                return report;
            };
            CheckGolden(log(true, true), " | log refused: Change 'No roof' [2 rejected: Unexplored cell.]", "both lists refused");
            CheckGolden(log(false, true), " | log partlyDone: Changed 'No roof': added 1 cell; 1 rejected [1 rejected: Unexplored cell.]", "only the removal refused");
            CheckGolden(log(false, false), " | log done: Changed 'No roof': removed 1 cell []", "neither refused");
        });
    }

    private static object CellsLeft(PaintGame paint, string area, Func<IntVec3, bool> fogged)
    {
        return mod.GetType(AreaKindsType, true).GetMethods(Static).Single(method => method.Name == "CellsLeft" && method.GetParameters().Length == CellsLeftArguments)
            .Invoke(null, new object[] { paint.Areas[area], paint.Map, fogged });
    }

    // Work still to do in the area, on explored cells only, and left out when there is none.
    private static void CheckCellsLeft()
    {
        WithPaintGame(paint =>
        {
            for (int x = 1; x <= 4; x++)
            {
                foreach (Area area in paint.Areas.Values) area[Cell(x)] = true;
            }
            paint.Roof(Cell(1));
            Check(Equals(CellsLeft(paint, "noRoof", cell => false), 1) && Equals(CellsLeft(paint, "buildRoof", cell => false), 3), "one roof to take off, three to build");
            Check(Equals(CellsLeft(paint, "buildRoof", cell => cell == Cell(2)), 2), "an unexplored cell is not counted");
            Check(CellsLeft(paint, "noRoof", cell => cell == Cell(1)) == null, "none left is left out");
            foreach (string none in new[] { "home", PaintPen, PaintModded })
            {
                Check(CellsLeft(paint, none, cell => false) == null, none + " has nothing to do here");
            }
            Check(SetAreaReply("{\"areaId\":\"noRoof\"}").Contains("\"cellCount\":4,\"cellsLeft\":1"), "set_area gives it: " + SetAreaReply("{\"areaId\":\"noRoof\"}"));
        });
    }

    private static void CheckClearableDepth()
    {
        Func<float, float, bool> clearable = (snow, sand) => (bool)Invoke(AreaKindsType, "Clearable", snow, sand);
        Check(!clearable(PaintShallow, PaintShallow), "colonists leave a thin cover");
        Check(clearable(PaintDepthEdge, 0f) && clearable(0f, PaintDepthEdge), "snow or sand alone is enough at the edge");
    }

    // One letter for a cell in several areas, and every area by the name set_area takes.
    private static void CheckAreaLetters()
    {
        WithPaintGame(paint =>
        {
            object layer = ((System.Collections.IEnumerable)Invoke("RiMCP.Read.MapLayerRegistry", "Select", new object[] { PaintLayers })).Cast<object>().Single();
            var meanings = Field<Dictionary<char, string>>(layer, "Meanings");
            string[] weakestFirst = { PaintModded, PaintPen, "home", "snowClear", "pollutionClear", "buildRoof", "noRoof" };
            string letters = "" + Field<Func<IntVec3, Map, char>>(layer, "Sample")(Cell(1), paint.Map);
            foreach (string area in weakestFirst)
            {
                paint.Areas[area][Cell(1)] = true;
                letters += Field<Func<IntVec3, Map, char>>(layer, "Sample")(Cell(1), paint.Map);
            }
            CheckGolden(letters, "-oahspBN", "the letters as areas are added");
            Check(letters.All(meanings.ContainsKey) && meanings.Count == letters.Length, "each letter is explained");
            var named = (string[])Field<Func<IntVec3, Map, object>>(layer, "Value")(Cell(1), paint.Map);
            Check(named.OrderBy(name => name).SequenceEqual(weakestFirst.OrderBy(name => name)), "every area on the cell is named: " + string.Join(", ", named));
        });
    }

    // The names in the tool list are the rows of the table.
    private static void CheckAreaNamesOffered()
    {
        var names = (string[])mod.GetType("RiMCP.Shared.AreaShape", true).GetProperty("Names").GetValue(null);
        var rows = ((Array)mod.GetType(AreaKindsType, true).GetField("All").GetValue(null)).Cast<object>().Select(kind => Field<string>(kind, "Name")).Where(name => name != null);
        CheckGolden(string.Join(", ", names), PaintNames, "the names");
        Check(names.OrderBy(name => name).SequenceEqual(rows.OrderBy(name => name)), "each has a row, and each named row is offered");
    }

    // Without Biotech the map has no such area.
    private static void CheckMissingPollution()
    {
        WithPaintGame(paint =>
        {
            const string missing = "This map has no pollutionClear area: it needs the Biotech expansion.";
            paint.Map.areaManager.AllAreas.Remove(paint.Areas["pollutionClear"]);
            CheckGolden(SetAreaReply(PaintBody("PollutionClear", "add", 1)), "409 " + missing, "painting it");
            object read = Invoke("RiMCP.Read.ZoneReadService", "GetZone", Request("/v1/zones/pollutionClear"), Route("id", "pollutionClear"));
            Check(Field<int>(read, "StatusCode") == 404 && Field<string>(read, "Body").Contains(missing), "reading it: " + Field<string>(read, "Body"));
            Check(SetAreaReply(PaintBody("home", "add", 1)).Contains("\"applied\":1,"), "the others are there");
        });
    }

    // The roof areas order what build_roof orders, so they are off with it. Nothing else is.
    private static void CheckRoofSwitch()
    {
        WithPaintGame(paint =>
        {
            const string off = "403 It does what build_roof does, which is off in RimMCP settings.";
            try
            {
                SetToolsOff("build_roof");
                foreach (string area in PaintNamed)
                {
                    bool roof = area.EndsWith("Roof", StringComparison.Ordinal);
                    Check((SetAreaReply("{\"areaId\":\"" + area + "\",\"add\":[]}") == off) == roof, area + " with build_roof off");
                    Check((SetAreaReply(PaintBody(area, "remove", 1)) == off) == roof, area + " to remove, with build_roof off");
                }
                SetToolsOff("place_floor");
                Check(SetAreaReply(PaintBody("noRoof", "add", 1)).StartsWith("200", StringComparison.Ordinal), "another tool's switch doesn't matter");
            }
            finally
            {
                SetAccess("full", AllGroups());
            }
        });
    }

    // list_zones and get_zone name each area as set_area does.
    private static void CheckAreaRows()
    {
        WithPaintGame(paint =>
        {
            paint.Areas["noRoof"][Cell(1)] = true;
            paint.Roof(Cell(1));
            var rows = Rows(Data(Call("ZoneReadService", "ListZones", "/v1/zones?detail=full"))["zones"]).Cast<Dictionary<string, object>>().ToDictionary(row => (string)row["id"]);
            Func<string, Dictionary<string, object>> area = id => (Dictionary<string, object>)rows[id]["area"];
            foreach (string name in PaintNamed)
            {
                Check((string)area("area:7:" + paint.Areas[name].ID)["areaId"] == name, name + " is named in its row");
                var read = (Dictionary<string, object>)Data(Call("ZoneReadService", "GetZone", "/v1/zones/" + name, "id", name.ToUpperInvariant()));
                Check((string)read["id"] == "area:7:" + paint.Areas[name].ID, "get_zone finds " + name);
            }
            Check((int)area("area:7:3")["cellsLeft"] == 1 && !area("area:7:2").ContainsKey("cellsLeft"), "only an area with work left says how much");
            Check(!area(PaintPen).ContainsKey("areaId") && !area(PaintModded).ContainsKey("areaId"), "an allowed area goes by its id, and a mod's by nothing");
        });
    }

    // A planned room's roofing left leaves out what is roofed and what is kept open.
    private static void CheckOpenCells()
    {
        WithPaintGame(paint =>
        {
            object stages = FormatterServices.GetUninitializedObject(mod.GetType("RiMCP.Command.PlanStages", true));
            SetSightField(stages, "map", paint.Map);
            Func<int, bool> toRoof = x => (bool)stages.GetType().GetMethod("ToRoof", PinFields).Invoke(stages, new object[] { Cell(x) });
            paint.Roof(Cell(2));
            paint.Areas["noRoof"][Cell(3)] = true;
            Check(toRoof(1), "an open cell is still to roof");
            Check(!toRoof(2), "a roofed one is not");
            Check(!toRoof(3), "one in the no-roof area is not either");
        });
    }
}
