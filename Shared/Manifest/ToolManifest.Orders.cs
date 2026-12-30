#nullable disable
using System.Collections.Generic;

namespace RiMCP.Shared
{
    internal static partial class ToolManifest
    {
        private static Dictionary<string, object> DesignateInput()
        {
            Dictionary<string, object> props = MapProperty();
            props["kind"] = Str("Order to apply: forbid, unforbid, haul, cut, harvest, chopWood, mine, deconstruct, uninstall, cancel, or another of the game's: RemoveFloor, RemoveFoundation (bridges), SmoothSurface, PaintFloor, PaintBuilding, RemovePaint, Claim, Strip, Open, Hunt, Tame, MineVein, EjectFuel, ExtractTree. search_defs with architect lists all.");
            props["thingIds"] = J(F("type", "array"), F("items", J(F("type", "string"))), F("maxItems", 300), F("description", "Ids of the things to order, such as items from find_things. Give these or rects."));
            props["rects"] = CellRects("Cells to order, or whose things get the order. Give these or thingIds.");
            props["defName"] = Str("Only things of this ThingDef, such as Plant_Berry or Plant_TreeOak.");
            props["color"] = Str("For PaintFloor and PaintBuilding: a ColorDef such as Structure_BlueSky. A wrong one is refused with the list.");
            return ObjectSchema(props, "kind");
        }

        private static Dictionary<string, object> SurfaceInput(bool floor)
        {
            var props = MapProperty();
            if (floor)
            {
                props["def"] = Str("Floor or bridge TerrainDef such as WoodPlankFloor or Bridge. Supply def or smooth:true.");
                props["smooth"] = Bool("Smooth exposed natural stone in place.");
                props["sections"] = J(F("type", "array"), F("minItems", 1), F("maxItems", 50),
                    F("description", "For mixed floors, use non-overlapping sections instead of top-level def, smooth and rects."),
                    F("items", ObjectSchema(J(F("def", props["def"]), F("smooth", props["smooth"]), F("rects", CellRects("Cells receiving this finish."))), "rects")));
            }
            props["rects"] = CellRects("Rectangles extending east and north from x and z.");
            props["preview"] = Bool("Check cells without designating construction.");
            props["verdicts"] = Bool("Include up to 256 preview cell verdicts with the input section index.");
            props["requestId"] = RequestIdProperty();
            return floor ? ObjectSchema(props) : ObjectSchema(props, "rects");
        }

        private static Dictionary<string, object> PlaceBlueprintInput()
        {
            Dictionary<string, object> props = MapProperty();
            props["placements"] = J(
                F("type", "array"),
                F("minItems", 1),
                F("maxItems", 50),
                F("description", "Buildings to place, in order."),
                F("items", J(
                    F("type", "object"),
                    F("properties", J(
                        F("thingId", Str("Instead of def: a packed building from find_things to install, or a standing building from list_buildings to move. Takes only x, z and rotation, and replaces an earlier order for it.")),
                        F("def", Str("Building defName, such as Campfire, FueledStove, ButcherSpot, or Wall. Required without thingId.")),
                        F("stuff", Str("Material defName for buildings made from one, such as WoodLog, Steel, or BlocksGranite. Defaults to the game's choice. Ignored, with a note, for a building made of no material.")),
                        F("ideoligion", Str("For a building the colony's ideoligions have as their own (an altar, ideogram or shrine): whose it is, by the ideoligion's name or id or the building's own name, as in variants of search_defs with architect. Defaults to the main ideoligion's. Only its own building counts for its believers.")),
                        F("x", Int("Position x.", 0, 1000)),
                        F("z", Int("Position z.", 0, 1000)),
                        F("shape", EnumString("Omit for one building. A line has one dimension equal to 1. A perimeter needs both dimensions at least 3.", "line", "perimeter")),
                        F("width", Int("Outside width extending east from x.", 1, 60)),
                        F("height", Int("Outside height extending north from z.", 1, 60)),
                        F("openings", J(F("type", "array"), F("description", "Cells on a perimeter or line to leave empty, such as door gaps in a partition line. Add a separate Door placement at an opening to fill it."), F("items", ObjectSchema(J(F("x", Int("Absolute x.", 0, 1000)), F("z", Int("Absolute z.", 0, 1000))), "x", "z")))),
                        F("sides", J(F("type", "array"), F("maxItems", 4),
                            F("description", "Override perimeter edges. North/south overrides win at shared corners. Openings always stay open."),
                            F("items", ObjectSchema(J(F("edge", EnumString("Edge to override.", "north", "south", "east", "west")),
                                F("def", Str("Optional alternative building defName.")), F("stuff", Str("Material for this edge."))), "edge")))),
                        F("columns", Bool("For a perimeter, add interior roof columns on a grid using its material where the walls alone cannot hold the roof (both interior dimensions above 12). A grid tile that walls elsewhere in the same request, such as partition lines, already hold up gets no column. Preview their positions first.")),
                        F("rotation", EnumString("Facing. Defaults to the building's usual facing, or for a standing building the way it faces now.", "north", "east", "south", "west")))),
                    F("required", A("x", "z")),
                    F("additionalProperties", false))));
            props["verdicts"] = Bool("Include each expanded cell verdict and its zero-based input entry index.");
            props["effects"] = Bool("Capture overlays for the first four supported placements in a preview. Requires Harmony.");
            props["stages"] = Bool("With preview, list the work room by room: walls, doors, roof, floor and furniture, each with what is left, its material, and what the colony is short of by then.");
            props["preview"] = Bool("Check against the current map and request, returning footprint, projected material cost, columns, exceptions and warnings (a cooler whose cooled or exhaust cell is or will be impassable, a powered building no conduit reaches or whose nearest conduit is on a grid with no generator or battery, or walls that close the only way to a room, bed, person or stockpile) without placing anything.");
            props["requestId"] = J(F("type", "string"), F("maxLength", RequestIdShape.MaxLength), F("description", "Optional id for safe retries: a repeat returns the original result." + RetryWindow));
            return ObjectSchema(props, "placements");
        }

        private static Dictionary<string, object> DesignateAnimalInput()
        {
            Dictionary<string, object> props = MapProperty();
            props["pawnId"] = Str("Animal pawn ThingID or load id.");
            props["action"] = AnimalDesignationAction();
            props["accept"] = Bool("Slaughter or release an animal that belongs to another faction, which costs goodwill.");
            return ObjectSchema(props, "pawnId", "action");
        }

        private static Dictionary<string, object> AnimalDesignationAction()
        {
            return EnumString("Animal designation action. none clears any of the others.", "hunt", "tame", "slaughter", "release", "none");
        }
    }
}
