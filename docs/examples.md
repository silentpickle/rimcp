# Examples

Reading the map, keeping replies small, and planning a room, with calls you can copy. The [manual](manual.md) explains the
tools, and the [tool reference](tool-reference.md) lists every parameter.

## Read just what you need

Most tools accept the same optional read controls:

- `mapId`: select a specific loaded map; defaults to the current map.
- `detail`: `summary`, `normal`, or `full`; defaults to compact `summary`.
- `include`: request specific heavier sections without switching to full detail, such as animal `training`.
- `limit` and `cursor`: page large lists deterministically.
- `idsOnly`: return identifiers only. A list that can't refuses it.

`list_buildings`, `find_things`, and `list_plants` accept an `area` object and a `filter` object. For example, use `area: {"x":132,"z":90,"radius":8}` and `filter: {"def":["Steel","WoodLog"],"forbidden":false}` with `find_things`. Areas can also be rectangles, `{"map":true}`, or a room or zone ID from the corresponding read. `check_placement` accepts a rectangle or single cell in `area`. Use the flat arguments or the corresponding object on a given call.

The building, thing, plant, and pawn lists accept `fields`. Select `["id","def","cell"]` for a compact row with the ID, defName and `{x,z}` cell. Other projected fields follow each tool's `detail` and `include`. `get_pawn`, `get_building`, and `list_gizmos` accept a single ID or up to 32 `ids`. Batch replies preserve input order and return missing IDs as per-row errors.

## Read the map

Map views take `scale` from 1 to 16. Width, height, and origin are still in game cells. At scale 1 the grid is at most 40×40. A scaled grid has at most 48 tiles on either side, with each tile showing the most common visible or unexplored symbol. Tiles are anchored at the southwest origin, partial tiles are included, and rows still run north to south. For example, `{"x":0,"z":0,"width":225,"height":225,"scale":5}` gives a 45×45 grid on a map of that size.

`get_map_survey` gives a whole-map overview up to 45 tiles on either side. It gives priority to visible colonists, hostiles, and structures. Each overview row has a corresponding south coordinate in `rowZ`. The survey also reports the largest connected region per class and names a visible majority class as background. Use `regionsPerClass` from 0 to 3 to control the detail. Region `bounds` are `[x,z,width,height]` and `center` is `[x,z]`.

`get_map_survey` accepts `include: ["movers", "notable"]`. Use `overview: false` to read those sections on their own. These requests show four ranked groups per section by default. `moverLimit` and `notableLimit` accept 0–12, and each section reports how many groups were omitted. A survey with either section uses a smaller overview and defaults to zero terrain regions.

Movers group visible parties by the game's Lord and nearby animals by kind. Pack animals, predators, large wildlife, explosive animals, and tameable producers can get their own groups. Heading comes from visible active path destinations. `nearEdge` describes where an observed group is now. `walkHours` is a straight-line estimate to the nearest visible colonist. Notable groups include visible non-colony landmarks, unclaimed walls and doors, exposed ore, and usable items outside Home and storage. `sampleId` identifies a representative thing.

Use `list_buildings` with `scope: "map"` to include visible map buildings and exposed ore under the same area and def filters. `get_building` can inspect those IDs. Map-wide building reads leave out ordinary rock and non-colony storage contents.

Survey tiles use a separate 32-cell lattice anchored at the southwest map corner. For example, `get_map_view` with `{"tile":"x4z2"}` opens the tile at `(128,64)`. Edge tiles crop at the map boundary. Pass `tile` in place of `x`, `z`, `width`, and `height`.

Use `as: "counts"` for exact counts of the underlying symbols, including `?` for unexplored cells. Counts views omit grid rows and can cover up to 400×400 cells. `layers` adds roofs, designations, terrain, rooms and more to grids and counts alike, with `markedCells` in game cells at every scale. `as: "cells"` gives exact values for up to 64 cells.

## Keep replies small

Tool payloads default to 4,096 UTF-8 bytes. Set `maxBytes` from 1,024 to 32,768 to change the budget. Capped reads report `truncated: true` and a `budget` with the omitted fields or row count. If `nextCursor` appears, continue with the same filters and the returned cursor. For an omitted section or a page whose first row did not fit, retry using the original query with a larger budget, less detail, or narrower filters. For event history, keep the original `since` when the history section was omitted.

The stdio proxy enforces a 64 KiB ceiling on bridge reply bodies and a 128 KiB ceiling on the MCP tool result, which can contain both text and structured JSON. A capped command payload keeps its success status and available receipt details. To recover more detail, reuse the original `requestId` with a larger budget where the tool supports safe retries. Otherwise, read back the game or operation state before repeating a command.

Tool responses use a shared envelope:

```json
{
  "schemaVersion": "1",
  "loadId": "…",
  "tick": 12345,
  "mapId": "1",
  "changed": true,
  "truncated": false,
  "data": {}
}
```

The MCP proxy mirrors the structuredContent JSON in text content for clients that do not read structured tool results yet.

## Plan and furnish a room

Send this to `place_blueprint` with the current `expectedLoadId`. Preview first. For submission, remove `preview` and add a fresh `requestId`.

```json
{
  "preview": true,
  "placements": [
    {
      "shape": "perimeter", "def": "Wall", "stuff": "WoodLog",
      "x": 100, "z": 100, "width": 20, "height": 20,
      "sides": [{"edge": "north", "stuff": "BlocksGranite"}],
      "openings": [{"x": 110, "z": 100}], "columns": true
    },
    {"def": "Door", "stuff": "WoodLog", "x": 110, "z": 100},
    {"def": "Bed", "stuff": "WoodLog", "x": 105, "z": 110}
  ]
}
```

Dimensions are outside dimensions. This example encloses 18×18 cells. Each side may override its building definition and material. North and south overrides take precedence at corners. For a shorter accent segment, reserve its cells as openings and add a line with its own def, material, origin and width or height. A straight conduit uses the same line shape. A request can contain 50 entries and 256 expanded placements. A compact submission reports individual refusals and aggregate outcomes. Placement can succeed partially.

A single-cell door needs two opposite walkable approaches. The check includes existing obstacles, blueprints, frames, and impassable footprints in the request. The roof report counts interior cells outside the game’s support radius and shows example coordinates. Optional columns use a regular grid. Hand-place columns for a different layout. Once the supports are built, call `build_roof` with `{"rects":[{"x":100,"z":100,"width":20,"height":20}]}`. This orders colonists to build the roof, including over the perimeter. Large rooms can require this explicit order. Check `get_map_view(layers=["roof"])` for actual coverage.

Use `place_floor` for a single finish (`def` and `rects`) or a mixed floor plan. Each section in the example below is independent. Change the coordinates to suit the map. Smoothing uses the exposed rock already on the selected cells. The preview gives the material estimate for new construction and reasons for unsuitable cells.

```json
{
  "preview": true,
  "sections": [
    {"def": "WoodPlankFloor", "rects": [{"x": 101, "z": 101, "width": 8, "height": 6}]},
    {"def": "PavedTile", "rects": [{"x": 109, "z": 101, "width": 2, "height": 6}]},
    {"smooth": true, "rects": [{"x": 111, "z": 101, "width": 3, "height": 6}]}
  ]
}
```

Use `smooth_walls` with rectangles for exposed natural rock walls. Use `list_buildings` with `defNames:["Bed"]` and `x,z,width,height` to get finished beds anchored inside the room. `excludeDefs:["Wall"]` omits walls before pagination.
