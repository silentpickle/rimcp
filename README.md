# RimMCP Campaign Fork

<a href="https://steamcommunity.com/sharedfiles/filedetails/?id=3809698070"><img src="RiMCP/About/Preview.png" alt="RimMCP: agentic intelligence for the Rim" width="640"></a>

[Original RimMCP on the Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3809698070) (the upstream mod; this fork isn't on the Workshop yet, so [install it from source](#install-this-fork))

RimMCP is a RimWorld mod that connects MCP-compatible clients to a live colony. The mod runs inside RimWorld and hosts a token-protected HTTP endpoint on `127.0.0.1`. MCP clients can then use the bundled stdio proxy.

Supports RimWorld 1.6 and 1.7 unstable using the same mod DLL. The 1.7 engine's compatibility layer loads the assembly built against the 1.6 API; future unstable updates may require further testing.

## Why this fork

This fork builds on rakanssh's RimMCP, which provides the in-game bridge, native controls, and stdio proxy. Thanks to rakanssh for making that foundation available. [Upstream RimMCP](https://github.com/rakanssh/rimcp)

I want an agent to play a RimWorld colony across many sessions and eventually manage expeditions from departure through return. That means seeing the whole map, finding the detail that matters, and knowing when to let the game run. The fork already adds a whole-map survey with named tiles, visible mover groups and landmarks, plus bounded replies and more ways to read or act in batches.

Advance runs can keep the game moving between turns and stop for events, such as a blueprint finishing or a caravan arriving. The fork adds construction planning, live reference exports, and caravan workflows from packing through return. Each role can now use a separate proxy connection with its own tool scope and activity label.

**[Usage manual](docs/manual.md)** · [Tool reference](docs/tool-reference.md) · [Getting started](docs/getting-started.md) · [Role connections](docs/wave-5-roles.md) · [Design](docs/DESIGN.md) · [Verifying a build](docs/verification.md) · [RimSage setup](docs/source-research.md#use-rimsage-with-rimmcp) · [Backlog](docs/backlog.md) · [Build this fork](#building-from-source)

## Current MCP tools

| Area | Tools | Use these for |
| --- | --- | --- |
| Colony overview | `get_game_context`, `get_colony_status` | Current map, time, paused state, selected game speed, storyteller/difficulty, loaded mods, colony dashboard, top risks, and stored and loose food nutrition with days left, spoilage, and its recent trend. |
| Mods and logs | `list_mods`, `get_mod`, `get_game_log`, `export_reference` | Inspect loaded/installed mods, load order, loader warnings, settings panel names, and retained game logs with optional stack traces. Export the running build’s definitions to local JSON. |
| Game settings | `get_game_settings`, `set_game_settings` | Read or change storyteller/difficulty presets, background running, pause options, autosave interval, and master/music volume. |
| Pawns and work | `list_pawns`, `get_pawn`, `list_work`, `get_construction`, `set_pawn_drafted`, `set_pawn_work_priority`, `set_work_priorities`, `set_pawn_assignment`, `set_pawn_assignments` | Inspect colonists, prisoners, animals, threats, work priorities, schedules, policies, medical care, allowed areas, and other Assign-tab settings. `set_work_priorities` sets up to 100 Work-tab entries in one call, each checked and reported on its own. `list_work` with `sweep` gives a compact work and schedule review, and `get_construction` says why each blueprint or frame is or is not being built. |
| Production | `list_production`, `get_bill`, `set_bill`, `list_workshops`, `get_workshop`, `add_bill_to_workshop` | Inspect bills and workbenches, see whether each bill will run and what stops it, add new bills, update bill settings, suspend bills, or delete bills. |
| Operations | `list_operations`, `set_operation` | Read a patient's Health tab: operations booked and on offer, body parts, missing ingredients, who can do them and the best doctor's success chance. Book, cancel, reorder or suspend surgery, and give drugs by a doctor. Harm to a faction, a death or a lasting loss is refused until accepted. |
| Map state | `list_resources`, `list_zones`, `get_zone`, `list_buildings`, `get_building`, `get_environment`, `get_power`, `list_threats`, `preview_fight`, `preview_fire` | Inspect stockpiles, growing zones, buildings, storage contents, weather, rooms, power grids, hazards, fires, and hostile activity, and plan a fight: weapon ranges on both sides, and from each candidate cell which targets are in range and sight, the hit chance with cover, and what blocks the rest. |
| Map survey | `get_map_survey`, `get_map_view` | Survey the whole map, find visible movers and landmarks, and zoom to a named tile or inspect terrain, rooms, temperature, and thing IDs by cell. |
| Items and placement | `find_things`, `check_placement` | Find items with positions, stack sizes, forbidden state and storage, and check where a building fits. |
| Zones, storage, areas and owners | `set_zone`, `set_storage`, `set_growing_zone`, `set_area`, `assign_owner` | Create and edit stockpiles and growing zones, set what storage accepts and its priority, choose a zone's crop, paint the Home, allowed, roof, snow and pollution areas (also to take a roof off), and assign beds, thrones and other buildings to their owners. Each rejected cell is listed with its reason, and growing zones report what stops them, such as the season. |
| Orders | `designate`, `place_blueprint`, `place_floor`, `smooth_walls`, `build_roof`, `order_pawn`, `order_pawns` | Forbid, unforbid, haul, cut, harvest, chop wood, mine, deconstruct or cancel, and any other order of the Architect menu, such as taking up a floor, claiming, stripping or painting; place blueprints for colonists to build; lay floors and bridges, smooth walls and mark roofs to build; and order a pawn to equip a weapon or wear apparel (at once or queued like shift-click), or, drafted, to move, attack, rescue, or tend. All with the game's own checks. `order_pawns` gives up to 20 orders in one call and refuses a second claim on the same item. |
| Right-click menu and buttons | `list_pawn_actions`, `choose_pawn_action`, `list_gizmos`, `set_building_toggle`, `set_building_toggles`, `set_target_temperature`, `use_gizmo`, `set_stepper` | Give any order a pawn's right-click menu offers, such as capturing, arresting, stripping, or prioritizing a job, and press the buttons a selected building or pawn shows: power switches, holding a door open, a turret's hold fire, a mortar's attack, or an ability on a target. Options and buttons come from the game's own lists and are chosen as a click does, a target, on the map or the world, is given to the game's own targeting so its rules decide, what can't be undone needs `irreversible: true`, and a button with a tool of its own names it. Mods' options and buttons work too, marked with their mod. `set_building_toggles` sets one toggle by label on up to 50 buildings. When a mod replaces a building to apply a toggle, such as Hospitality's guest beds, the result names the replacement. `set_target_temperature` sets a thermostat in °C; `get_building` shows its target, and a cooler's rotation, cooled cell and exhaust cell, which `place_blueprint` previews before building. |
| Animals | `designate_animal`, `set_animal_training` | Set hunt/tame/slaughter designations and colony animal training flags. |
| Pods and shuttles | `preview_launch`, `commit_launch` | Load transport pods or a shuttle, check mass, fuel and range, and launch with the game's own choices on arrival: land, attack, give gifts, visit or form a caravan. |
| Anomaly | `get_anomaly` | Read the void monolith, the entity codex, dark research, and each holding platform's containment, escape risk and study. |
| Mechs | `list_mech_groups`, `set_mech_group` | Read each mechanitor's control groups, work modes and bandwidth; set a group's work mode (such as Escort or Recharge) and move mechs between groups. |
| Research and ideology | `get_research`, `set_research_project`, `list_ideoligions`, `get_ideoligion` | Inspect or choose research, see what stops it progressing, and inspect Ideology data when the expansion is active. |
| Rituals | `preview_ritual`, `start_ritual` | Preview an Ideology ritual at a thing or cell, with its cast, readiness and blockers, including a role change; then start it without the ritual window, rechecked first. Other rituals (bestowing, psychic, anima linking, childbirth, speeches) start from their button with `use_gizmo` and `answer_dialog`. |
| Time | `set_game_speed`, `advance_time`, `get_advance`, `get_turn_digest` | Advance for up to 24 in-game hours or keep moving between calls until a watcher or game interaction stops the run. Opt in to stops for selected construction, completed research, new idle colonists, or caravan arrival. A force-pause window ends the run and appears in `blockedBy`. Use `answer_dialog` when the window exposes an interaction, including accepting the generated faction and settlement names. `get_advance` with `digest` follows a run in the compact form. |
| Events and decisions | `get_events`, `get_colony_log`, `list_quests`, `answer_letter`, `clear_notifications`, `respond_to_quest`, `get_dialog`, `answer_dialog`, `open_window`, `tell_player` | See what the game is telling the player: alerts with the pawns, things, or places they concern, letters waiting with a choice letter's options, and the History tab's letters and messages, page by page from where the agent last read. Quests are listed as the Quests tab shows them, with whether each offer can be accepted, its rewards, and who can accept it. Answer letters and accept, dismiss, or restore quests through the game's own dialogs and checks; a question that follows, such as an "are you sure?", is answered page by page, and stays on screen so the player can answer it instead. Decisions show in game, and an agent can tell the player what it is doing, or send a letter when something needs a look. |
| Presentation | `get_screen`, `focus_camera`, `follow_camera`, `play_tour`, `set_caption`, `hide_interface`, `show_pawn_card` | Read what is on the player's screen now: view, camera, who is in it, what is selected and which windows are open. Move the camera to a pawn, building, item or cell for viewers, panning or cutting, at one of the game's zoom levels. The player keeps the camera: for a few seconds after they move it, agent moves wait. `follow_camera` keeps it on a pawn, group or caravan. `set_caption` shows a plan as a subtitle, `hide_interface` clears the screen for a few seconds, and `show_pawn_card` shows a small card about one person. Made for streams; more presentation tools will join this group. |
| History | `get_history` | Read the History tab: colony wealth and what it is made of, counts of threats, raids and deaths, the graphs and the events along them. |
| World and defs | `list_world`, `search_defs`, `get_def`, `get_info` | Inspect factions, world objects, loaded definitions, and info-card stats and parts for a definition or a live thing. |
| Caravans | `get_caravan_candidates`, `preview_caravan_draft`, `commit_caravan_draft`, `list_caravans`, `preview_caravan_route`, `set_caravan_route`, `settle_caravan`, `order_caravan`, `drop_caravan_cargo` | Preview supplies and carry limits, start native packing, reform after an encounter, pause, merge and split, hand over requested goods, drop cargo, and check routes, food, spoilage and movement while traveling. |
| Trading | `preview_trade`, `commit_trade` | List ships in orbit, trader pawns, settlements a caravan is visiting and caravans met on the road, with what blocks each; preview a trader's goods, prices and both sides' silver with the best negotiator; and buy and sell in one checked deal through the game's own trade code, without the trade window. With `gift: true`, give goods or silver for goodwill, also to a hostile settlement a caravan waits at. |
| Test fixtures | `spawn_test_incident` | Fire an orbital trader, trader caravan, raid, kidnap raid, fire, solar flare or wanderer joining now, for tests on a disposable save. Hidden unless **Test incidents** is on in the Safety settings, and it needs development mode. |
| Plants and care | `list_plants`, `get_pawn`, `preview_rescue`, `get_building` | Find productive plants by ID, inspect immunity and bleeding, preview a rescue bed and its temperature, and check a pen's enclosure and nutrition. An active rescue order reports its assigned bed and temperature. |
| Sessions | `list_saves`, `save_game`, `load_game`, `leave_game`, `get_operation`, `cancel_operation` | List saves, and save, load, or return to the main menu. Each runs as an operation that keeps reporting through loads. A save counts only once verified, and replacing a loaded colony always asks for a save first or an explicit discard. |
| New games | `list_scenarios`, `preview_scenario`, `get_setup`, `start_setup`, `set_setup_storyteller`, `generate_world`, `find_starting_sites`, `choose_starting_site`, `set_setup_ideoligion`, `edit_setup_ideoligion`, `set_starting_pawns`, `start_game`, `setup_back`, `cancel_setup`, `answer_confirmation` | Read a scenario's starting pawns, supplies and animals, and set up a new colony through the game's own screens, in view: scenario, storyteller and difficulty (a preset or custom), world, starting site (searched by biome, terrain, water, climate, growing period and distance to other factions), ideoligion (classic, a preset, a saved one, or a custom fixed or fluid one, with its memes, precepts, rituals, roles, buildings and the rest edited under the screen's rules), and colonists arranged, given age and xenotype preferences, and rerolled until they meet skill, trait, work, xenotype and age criteria. Each change takes the setup revision the agent last read, a change by the player stops the agent's next step, and the player approves the start. Screens RimMCP does not drive are left to the player. |

The [usage manual](docs/manual.md) explains how these fit together, and the [tool reference](docs/tool-reference.md) lists every tool's parameters.

Most tools accept the same optional read controls:

- `mapId`: select a specific loaded map; defaults to the current map.
- `detail`: `summary`, `normal`, or `full`; defaults to compact `summary`.
- `include`: request specific heavier sections without switching to full detail, such as animal `training`.
- `limit` and `cursor`: page large lists deterministically.
- `idsOnly`: return identifiers only. A list that can't refuses it.

`list_buildings`, `find_things`, and `list_plants` accept an `area` object and a `filter` object. For example, use `area: {"x":132,"z":90,"radius":8}` and `filter: {"def":["Steel","WoodLog"],"forbidden":false}` with `find_things`. Areas can also be rectangles, `{"map":true}`, or a room or zone ID from the corresponding read. `check_placement` accepts a rectangle or single cell in `area`. Use the flat arguments or the corresponding object on a given call.

The building, thing, plant, and pawn lists accept `fields`. Select `["id","def","cell"]` for a compact row with the ID, defName and `{x,z}` cell. Other projected fields follow each tool's `detail` and `include`. `get_pawn`, `get_building`, and `list_gizmos` accept a single ID or up to 32 `ids`. Batch replies preserve input order and return missing IDs as per-row errors.

Map views take `scale` from 1 to 16. Width, height, and origin are still in game cells. At scale 1 the grid is at most 40×40. A scaled grid has at most 48 tiles on either side, with each tile showing the most common visible or unexplored symbol. Tiles are anchored at the southwest origin, partial tiles are included, and rows still run north to south. For example, `{"x":0,"z":0,"width":225,"height":225,"scale":5}` gives a 45×45 grid on a map of that size.

`get_map_survey` gives a whole-map overview up to 45 tiles on either side. It gives priority to visible colonists, hostiles, and structures. Each overview row has a corresponding south coordinate in `rowZ`. The survey also reports the largest connected region per class and names a visible majority class as background. Use `regionsPerClass` from 0 to 3 to control the detail. Region `bounds` are `[x,z,width,height]` and `center` is `[x,z]`.

`get_map_survey` accepts `include: ["movers", "notable"]`. Use `overview: false` to read those sections on their own. These requests show four ranked groups per section by default. `moverLimit` and `notableLimit` accept 0–12, and each section reports how many groups were omitted. A survey with either section uses a smaller overview and defaults to zero terrain regions.

Movers group visible parties by the game's Lord and nearby animals by kind. Pack animals, predators, large wildlife, explosive animals, and tameable producers can get their own groups. Heading comes from visible active path destinations. `nearEdge` describes where an observed group is now. `walkHours` is a straight-line estimate to the nearest visible colonist. Notable groups include visible non-colony landmarks, unclaimed walls and doors, exposed ore, and usable items outside Home and storage. `sampleId` identifies a representative thing.

Use `list_buildings` with `scope: "map"` to include visible map buildings and exposed ore under the same area and def filters. `get_building` can inspect those IDs. Map-wide building reads leave out ordinary rock and non-colony storage contents.

Survey tiles use a separate 32-cell lattice anchored at the southwest map corner. For example, `get_map_view` with `{"tile":"x4z2"}` opens the tile at `(128,64)`. Edge tiles crop at the map boundary. Pass `tile` in place of `x`, `z`, `width`, and `height`.

Use `as: "counts"` for exact counts of the underlying symbols, including `?` for unexplored cells. Counts views omit grid rows and can cover up to 400×400 cells. The optional roof and designation layers support both projections and keep `markedCells` in game cells at every scale.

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

The MCP proxy mirrors the structuredContent JSON in text content for clients that do not read structured tool results yet (**cough, cough** opencode).

### Caravan travel

`get_caravan_candidates`, `preview_caravan_draft` and `commit_caravan_draft` choose the party and supplies and start
packing, or reform a caravan after an encounter. `preview_caravan_route` and `set_caravan_route` send it on its way.
Attacking a faction that is not hostile starts a war, so `set_caravan_route` needs `declareWar: true` for it.

While it travels, include `caravanRouteEnded` alongside the desired hazard stops in `advance_time.stopOn`. A route ending
can mean arrival, cancellation, or removal from the world map, so read the map and party after the stop. The
[usage manual](docs/manual.md#caravans) has the rest, trade at a visited settlement included.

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

## Install this fork

This fork has no prebuilt release yet, so build it once and copy it into RimWorld. These steps have not yet been tried on a clean machine; the [distribution notes](docs/distribution.md) list what is untested and what to change.

1. Build the mod DLL and the MCP proxy for your platform, as in [Building from source](#building-from-source): `dotnet build RiMCP/Source/RiMCP.csproj -c Release -p:RimWorldManagedPath=...`, then `python scripts/publish-mcp-proxy.py`.
2. Quit RimWorld and copy the repo's `RiMCP` folder into RimWorld's `Mods` folder. It must contain `About/About.xml`, `Assemblies/RiMCP.dll` and `Tools/McpProxy/<platform>/`.
   - macOS (Steam): `~/Library/Application Support/Steam/steamapps/common/RimWorld/RimWorldMac.app/Mods/`
   - Windows (Steam): `C:\Program Files (x86)\Steam\steamapps\common\RimWorld\Mods\`
   - Linux (Steam): `~/.steam/steam/steamapps/common/RimWorld/Mods/`
3. Start RimWorld through Steam (on macOS, opening the app directly skips Workshop mods). In **Mods**, enable **RimMCP Campaign Fork** (`silentpickle.rimcp`) and disable the original Workshop **RimMCP** (`rakanssh.rimcp`) if you have it: they are the same bridge and would compete for its port.
4. Follow [Using the mod](#using-the-mod) to connect a client. `get_game_context` reports the loaded DLL's SHA-256 in `data.build.modSha256`; compare it with `shasum -a 256 RiMCP/Assemblies/RiMCP.dll` to confirm the game runs your build.

After pulling changes, rebuild both and copy the folder again. Read the [usage manual](docs/manual.md) next.

## Using The Mod

The proxy sends a short operating guide when the MCP client connects. Clients that support MCP resources can open `rimcp://guide/getting-started` even while the game is offline. The same [getting-started guide](docs/getting-started.md) is available here.

1. Open the RimMCP mod settings page.
2. On the **Connection** tab, click **Copy MCP config** to copy the MCP configuration including the URL and token.
3. Configure your preferred Agentic client with MCP support. (Most agents can configure themselves given the MCP config info)
4. Choose what agents may do on the **Access** tab. New installs start with **Full control**. Pick **Control** (everything but game settings and game setup), **Administration** (reads, colony settings and time control), or **Read only**. To go further, turn whole groups on or off (Observe, Diagnostics, Time, Administration, Orders, Pawn control, Decisions, Game settings, Game setup and Presentation), or open a group and switch single tools; search finds a tool by name or description. Agents see only the tools that are on, and their tool list updates when you change it. Settings from earlier versions carry over: Allow changes on becomes Full control, and off becomes Read only.

**Agents on** at the top of the settings is the master switch: off stops the bridge, and your access choices are kept for when you turn it back on. In game, the RimMCP button on the bottom bar shows whether agents are on and working, and its tooltip the latest things they did; click it to open the **Agent log**, pause agents, change the access level, or open the settings. The agent log lists every change agents made this session, in plain words, with whether it was done, partly done, refused and why, or is still in progress, and which client made it; click an entry to jump to what it acted on. A cursor named for the agent glides over the map to where it acts, and what agents say and decide shows in bubbles above the RimMCP button: click one to jump to what it is about, or right-click to dismiss it. The **Activity** tab chooses which agent changes show (off, decisions and notes, or every change), turns the cursor off, counts each tool's calls, and lists recent requests. On the **Safety** tab, **Unattended game setup** lets agents answer the game's questions during setup and start the colony without asking you; it is off by default. **Mods' menu options and buttons**, on by default, lets agents use what mods add to right-click menus and buttons; RimMCP cannot check those before they run, so they run as your click would, with a target checked against the mod's own rules.

If you want MCP to work while RimWorld is alt-tabbed or minimized, enable RimWorld's **Run in background** setting. Otherwise requests will timeout when the game is not in focus.

Each MCP tool is one HTTP route on the bridge (`/v1/...`); the proxy turns tool calls into those requests. [The tool reference](docs/tool-reference.md) documents every tool and its parameters, and `Shared/ToolManifest.cs`, which it is generated from, gives each tool's method and path.

## Building From Source

Requirements:

- RimWorld 1.6 reference DLLs, even when running RimWorld 1.7 (see below)
- .NET 8 SDK or newer
- Rust (the toolchain is pinned in `rust-toolchain.toml`)
- Python 3
- A native C/C++ toolchain.
- Linux requires `musl-tools`

On macOS with Homebrew:

```sh
brew install --cask dotnet-sdk
```

Build the RimWorld mod DLL against **RimWorld 1.6**. Set `RimWorldManagedPath` to its managed-assembly directory, or a retained copy containing `Assembly-CSharp.dll`, `UnityEngine.CoreModule.dll`, `UnityEngine.IMGUIModule.dll`, and `UnityEngine.InputLegacyModule.dll` from the same 1.6 installation. On Windows/Linux the normal location is `RimWorld/RimWorldWin64_Data/Managed` or `RimWorld/Data/Managed`, depending on the installation; on macOS it is inside the app bundle:

```sh
dotnet build RiMCP/Source/RiMCP.csproj -c Release \
  -p:RimWorldManagedPath="/path/to/RimWorld/RimWorldMac.app/Contents/Resources/Data/Managed"
```

For PowerShell, pass the property as one quoted argument:

```powershell
dotnet build RiMCP/Source/RiMCP.csproj -c Release "-p:RimWorldManagedPath=D:\RimWorld-1.6\Data\Managed"
```

The output is `RiMCP/Assemblies/RiMCP.dll`, targeting .NET Framework 4.7.2 for RimWorld 1.6 and 1.7. The DLL version is read from `RiMCP/About/About.xml`.

RimWorld 1.7 puts its assemblies in the game root and uses .NET 10 with `UnityStubs.dll` in place of the Unity modules. Those are **runtime assemblies, not compatible build references** for this shared `net472` DLL. Keep the 1.6 references before switching branches, or obtain them from a separate 1.6 installation. The build checks the reference version and required modules and reports a specific error if the 1.7 directory is used. Do not distribute the game reference DLLs with the mod.

Without a 1.6 installation, the `ref/net472` folder of the [Krafs.Rimworld.Ref](https://www.nuget.org/packages/Krafs.Rimworld.Ref) package, version 1.6, works as `RimWorldManagedPath`. The **CI** workflow, which is not enabled on this fork, builds the mod against it and checks and tests the MCP helper. The compatibility tests in `tests/CompatibilityRegression` run real game code, so they run locally: on the assemblies of an installed 1.7 (`scripts/game-harness.sh`, macOS), or on a 1.6 installation.

Run `scripts/check-rimcp.sh` on macOS, Linux or Windows (Git Bash) with the game installed through Steam, or pass the path to a RimWorld 1.6 `Data/Managed` directory. The script runs the static checks, builds the mod, runs the proxy tests, checks the tool reference, and runs the compatibility checks (on an installed 1.7 on macOS, otherwise under Mono outside Windows). It requires the .NET SDK (10 or later for 1.7), Cargo, Python 3, [uv](https://docs.astral.sh/uv/) and ShellCheck, plus ripgrep and, without 1.7, Mono outside Windows. Only macOS has been tested; see the [distribution notes](docs/distribution.md).

`scripts/static-checks.sh` runs the static analysis alone: the complexity ratchet, ruff and mypy on the Python scripts, ShellCheck, rustfmt and clippy (pedantic), and the .NET analyzer ratchet. It is the first step of `scripts/check-rimcp.sh`, the gate to run before landing work. The pre-commit hook runs it too, but only reports: it never blocks a commit. Turn the hook on once per clone:

```sh
git config core.hooksPath .githooks
```

Existing complexity and analyzer warnings are baselined in `scripts/baselines/` and may only go down; thresholds are in `config.toml`. See [the verification guide](docs/verification.md#static-analysis).

`get_game_context` reports the DLL's SHA-256 and enabled access groups in `build`. The stdio proxy adds its version. On a loaded game, `playMetrics` reports wall seconds since load and the running share (0 to 1), sampled on the game thread. Advance summaries include a current sample for the same load. The stdio proxy also reports `replyBytesPerGameHour` once its observed tick range is positive. This rate uses UTF-8 bridge response body bytes, including the current reply, for successful tool replies carrying that load ID and tick. Each proxy process measures its own traffic, and the same load starts a new measurement when the proxy restarts.


Build and publish the MCP proxy for the current platform:

```sh
python scripts/publish-mcp-proxy.py
```

The **Build MCP helpers** workflow builds all four platforms on native runners. Mac helpers are signed and notarized. Published executables are at:

- `RiMCP/Tools/McpProxy/win-x64/RiMCP.McpProxy.exe`
- `RiMCP/Tools/McpProxy/linux-x64/RiMCP.McpProxy`
- `RiMCP/Tools/McpProxy/osx-x64/RiMCP.McpProxy`
- `RiMCP/Tools/McpProxy/osx-arm64/RiMCP.McpProxy`

## License

RimMCP's original code and assets are licensed under the MIT License. See [LICENSE](LICENSE).

RimWorld, Ludeon Studios, and related names and assets are owned by Ludeon Studios. RimMCP is an unofficial community mod and is not endorsed by Ludeon Studios. Distribution and use as a RimWorld mod remains subject to the RimWorld EULA and any platform terms that apply, such as Steam Workshop terms.
