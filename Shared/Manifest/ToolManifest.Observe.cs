#nullable disable
using System.Collections.Generic;

namespace RiMCP.Shared
{
    internal static partial class ToolManifest
    {
        private static Dictionary<string, object> FightInput()
        {
            return Input(MapId(), Cursor(),
                Prop("pawnIds", StringItems("Colonist ThingID or load id. Defaults to the drafted colonists, else every core colonist able to fight now, not downed or in a mental state.", FightPlanShape.MaxPawns)),
                Prop("cells", StringItems("Candidate cell as x:z, such as 120:85, to check besides where each pawn stands.", FightPlanShape.MaxCells)),
                Prop("targetIds", StringItems("Target ThingID or load id. Defaults to the " + FightPlanShape.DefaultTargets + " nearest visible hostiles still standing.", FightPlanShape.MaxTargets)));
        }

        private static Dictionary<string, object> SurveyInput()
        {
            return Input(MapId(), Include("movers", "notable"),
                Prop("regionsPerClass", Int("Regions per class. Defaults to 1 on overview-only requests and 0 when extra parts are included.", 0, MapViewShape.MaxRegionsPerClass)),
                Prop("overview", Bool("Set false to return requested parts without the overview and regions.")),
                Prop("moverLimit", Int("Maximum mover groups, defaults to 4.", 0, MapViewShape.MaxSurveyGroups)),
                Prop("notableLimit", Int("Maximum notable groups, defaults to 4.", 0, MapViewShape.MaxSurveyGroups)));
        }

        private static Dictionary<string, object> MapViewInput()
        {
            const int maximumOrigin = 1000;
            return InputWithOptionalMap(true, new string[0],
                Prop("x", Int("West edge in game cells.", 0, maximumOrigin)),
                Prop("z", Int("South edge in game cells.", 0, maximumOrigin)),
                Prop("width", Int("Game cells west to east. Defaults to 32 times scale. Max 40 for unscaled grids.", 1, MapViewShape.MaxCellSpan)),
                Prop("height", Int("Game cells south to north. Defaults to 32 times scale. Max 40 for unscaled grids.", 1, MapViewShape.MaxCellSpan)),
                Prop("layers", J(F("type", "array"), F("items", EnumString("Extra layer.", MapViewShape.Layers)))),
                Prop("effectThingId", Str("Visible built source for the effects layer.")),
                Prop("refreshDerived", Bool("Resample derived map layers, including while paused.")),
                Prop("scale", Int("Game cells per grid tile side. Defaults to 1. Scaled grids have at most 48 tiles on each side.", 1, MapViewShape.MaxScale)),
                Prop("as", EnumString("grid (default), symbol counts, or exact cells (scale 1, up to 64 cells, requires layers).", MapViewShape.Grid, MapViewShape.Counts, MapViewShape.Cells)),
                Prop("tile", Str("Tile name from get_map_survey, such as x6z4. Use instead of x, z, width, and height.")));
        }

        private static Dictionary<string, object> BuildingDefs()
        {
            return J(F("type", "array"), F("items", Str("Exact building defName.")));
        }

        // A property, so the tool list built in a field initializer above never finds it unset.
        private static string[] PawnSections
        {
            get { return new[] { "inspectText", "needs", "thoughts", "health", "skills", "work", "assignments", "training", "gear", "relations", "bio", "log", "animal" }; }
        }

        private static Dictionary<string, object> DefKind()
        {
            return J(
                F("type", "string"),
                F("description", "Def type without the Def suffix, an alias such as research, or all."),
                F("examples", A("thing", "hediff", "ability", "trainable", "billStoreMode", "billRepeatMode", "timeAssignment", "all")));
        }

        private static Dictionary<string, object> BuildingCategory()
        {
            return J(
                F("type", "string"),
                F("description", "Optional building category or defName substring. Known categories: production, power, bed, storage."),
                F("examples", A("production", "power", "bed", "storage", "Shelf")));
        }

        private static Dictionary<string, object> FreeForInput()
        {
            return Str("Only the colony's places with room for someone. A kind (" + string.Join(", ", ReadShape.SleeperKinds)
                + ") finds beds they would take without an order, and bed.free says how many more would; patient means a medical bed. "
                + "A pawn's id finds any building it owns, can be assigned or would use, and freeFor in the row says how and what is wrong.");
        }

        private static Dictionary<string, object> PawnFilter()
        {
            return EnumString("Pawns to list. core (the default) is colonists, slaves and prisoners; colony adds the colony's animals, mechs and ghouls; guests includes visitors; held is only pawns inside something (a casket, pod, holding platform or someone's arms); staying is everyone here only for a quest, lodgers among the colonists too.", ReadShape.PawnFilters);
        }
    }
}
