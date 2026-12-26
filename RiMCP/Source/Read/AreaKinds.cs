using System;
using System.Globalization;
using System.Linq;
using RimWorld;
using RiMCP.Command;
using RiMCP.Shared;
using Verse;

namespace RiMCP.Read
{
    // One kind of area, with the rules the game's own tools for it keep.
    internal sealed class AreaKind
    {
        // The name set_area takes. Null for allowed areas, which go by their id.
        public string Name;
        // How get_map_view's area layer draws it.
        public char Symbol;
        public string Meaning;
        public Func<Area, bool> Is;
        // Why a map may lack this area, or null where every map has it.
        public string Missing;
        // The game's tools leave unexplored cells of this kind alone.
        public bool ExploredOnly;
        // The kind a cell leaves when it is added to this one, or null.
        public string TakesFrom;
        // A tool that paints this kind too, whose switch it goes by, or null.
        public string StandsFor;
        // Why a cell can't be added, or null.
        public Func<IntVec3, Map, string> Refusal = (cell, map) => null;
        // Whether a cell of the area is still to be worked on. Null for a kind that orders no work.
        public Func<IntVec3, Map, bool> ToDo;
    }

    // Every kind of area the game has, for the reads and for set_area. An area a mod adds has no row, since its rules
    // aren't known. Why: docs/DESIGN.md#painted-areas
    internal static class AreaKinds
    {
        // Colonists clear snow or sand from this depth on (WorkGiver_ClearSnowOrSand).
        private const float ClearableDepth = 0.2f;
        private const string RoofTool = "build_roof";

        // In the order the area layer picks from when a cell is in several.
        public static readonly AreaKind[] All =
        {
            new AreaKind
            {
                Name = AreaShape.NoRoof, Symbol = 'N', Meaning = "no roof: taken off and kept off", Is = area => area is Area_NoRoof,
                ExploredOnly = true, TakesFrom = AreaShape.BuildRoof, StandsFor = RoofTool,
                Refusal = ThickRoof, ToDo = (cell, map) => cell.Roofed(map)
            },
            new AreaKind
            {
                Name = AreaShape.BuildRoof, Symbol = 'B', Meaning = "build roof", Is = area => area is Area_BuildRoof,
                ExploredOnly = true, TakesFrom = AreaShape.NoRoof, StandsFor = RoofTool,
                Refusal = (cell, map) => PlanEvaluation.RoofSupportBlocker(map, cell, out _), ToDo = (cell, map) => !cell.Roofed(map)
            },
            new AreaKind
            {
                Name = AreaShape.PollutionClear, Symbol = 'p', Meaning = "clear pollution", Is = area => area is Area_PollutionClear,
                Missing = "This map has no pollutionClear area: it needs the Biotech expansion.", ToDo = (cell, map) => cell.IsPolluted(map)
            },
            new AreaKind
            {
                Name = AreaShape.SnowClear, Symbol = 's', Meaning = "clear snow or sand", Is = area => area is Area_SnowOrSandClear,
                ToDo = (cell, map) => Clearable(map.snowGrid.GetDepth(cell), cell.GetSandDepth(map))
            },
            new AreaKind { Name = AreaShape.Home, Symbol = 'h', Meaning = "home area", Is = area => area is Area_Home },
            new AreaKind { Symbol = 'a', Meaning = "allowed area", Is = area => area is Area_Allowed }
        };

        public static AreaKind Of(Area area)
        {
            return All.FirstOrDefault(kind => kind.Is(area));
        }

        // The kind with this name in any letter case, or null.
        public static AreaKind Named(string name)
        {
            return All.FirstOrDefault(kind => kind.Name != null && string.Equals(kind.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        // The map's area of the kind with this name, or null.
        public static Area ByName(Map map, string name)
        {
            AreaKind kind = Named(name);
            return kind == null ? null : map.areaManager.AllAreas.FirstOrDefault(kind.Is);
        }

        // By name, by id from list_zones, or by the game's bare number.
        public static Area Find(Map map, string areaId)
        {
            return ByName(map, areaId)
                ?? map.areaManager.AllAreas.FirstOrDefault(area => PawnReadService.AllowedAreaId(area, map) == areaId || area.ID.ToString(CultureInfo.InvariantCulture) == areaId);
        }

        // What set_area takes for this area.
        public static string Id(Area area, Map map)
        {
            return Of(area)?.Name ?? PawnReadService.AllowedAreaId(area, map);
        }

        // Cells still to roof, unroof or clear, or null when there are none.
        public static object CellsLeft(Area area, Map map)
        {
            return CellsLeft(area, map, cell => cell.Fogged(map));
        }

        // Only explored cells count: what lies under the rest is not the player's to know.
        internal static object CellsLeft(Area area, Map map, Func<IntVec3, bool> fogged)
        {
            Func<IntVec3, Map, bool> toDo = Of(area)?.ToDo;
            int left = toDo == null ? 0 : area.ActiveCells.Count(cell => !fogged(cell) && toDo(cell, map));
            return left > 0 ? (object)left : null;
        }

        internal static bool Clearable(float snow, float sand)
        {
            return snow >= ClearableDepth || sand >= ClearableDepth;
        }

        // The game checks this only in its own tool: its builders would take a mountain's roof off.
        private static string ThickRoof(IntVec3 cell, Map map)
        {
            return map.roofGrid.RoofAt(cell)?.isThickRoof == true ? "Overhead mountain: a thick roof can't be taken off." : null;
        }
    }
}
