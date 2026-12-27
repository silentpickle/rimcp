# RimMCP Campaign Fork

<img src="RiMCP/About/Preview.png" alt="RimMCP Campaign Fork: agentic intelligence for the Rim" width="640">

RimMCP lets an AI agent play your RimWorld colony. It is a RimWorld mod with an [MCP](https://modelcontextprotocol.io) server: your agent reads the colony, gives orders, runs the clock and answers the game's questions, all through the game's own rules. It works with Claude Code, Codex, OpenCode and any other client that supports local (stdio) MCP servers.

The mod serves a token-protected address on `127.0.0.1`, and the MCP helper that comes with it connects your client to that. One DLL runs on RimWorld 1.6 and 1.7.

**Start:** [Install](#install-this-fork) · [Connect your agent](#using-the-mod) · [Agents and skills](#agents-and-skills) · [Fork it](#fork-it)<br>
**Read:** [Usage manual](docs/manual.md) · [Tool reference](docs/tool-reference.md) · [Getting started](docs/getting-started.md) · [Examples](docs/examples.md) · [Role connections](docs/roles.md) · [RimSage setup](docs/source-research.md#use-rimsage-with-rimmcp)<br>
**Work on it:** [Contributing](docs/CONTRIBUTING.md) · [Build](#building-from-source) · [Design](docs/DESIGN.md) · [Verifying a build](docs/verification.md) · [Releasing](docs/distribution.md) · [Backlog](docs/backlog.md) · [Changelog](CHANGELOG.md)

## Install this fork

Get the mod one of two ways. It isn't on the Steam Workshop yet.

- **Release zip:** download it from [Releases](https://github.com/silentpickle/rimcp/releases/latest) and unzip it into RimWorld's `Mods` folder.
- **From source:** [build it](#building-from-source), then copy the repo's `RiMCP` folder into the `Mods` folder.

| Platform (Steam) | `Mods` folder |
| --- | --- |
| Windows | `C:\Program Files (x86)\Steam\steamapps\common\RimWorld\Mods\` |
| Linux | `~/.steam/steam/steamapps/common/RimWorld/Mods/` |
| macOS, RimWorld 1.6 | `~/Library/Application Support/Steam/steamapps/common/RimWorld/RimWorldMac.app/Mods/` |
| macOS, RimWorld 1.7 | `~/Library/Application Support/Steam/steamapps/common/RimWorld/RimWorld.app/Mods/` |

The zip and the source copy make a folder named `RiMCP`, and so does the original's zip. Move an existing `RiMCP` folder out of `Mods` first, so that the two don't mix.

Then start RimWorld through Steam. In **Mods**, turn on **RimMCP Campaign Fork** and turn off the original **RimMCP** if you have it. They use the same port, so only one can run.

**On a Mac, with the zip:** the helper isn't notarized by Apple, so macOS blocks it after a browser download. Clear the mark once: `xattr -dr com.apple.quarantine "<Mods folder>/RiMCP"`.

Only macOS on Apple silicon has been played on so far. The helpers for Windows, Linux and Intel Macs are built and tested by GitHub, but not yet in a game. [Tell us](https://github.com/silentpickle/rimcp/issues) how it goes.

**Add the [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077) mod too**, above RimMCP in the list. RimMCP runs without it, but then agents can't read or answer most of the game's windows and other mods' windows, and the `effects` map layer is off.

## Using the mod

1. Open **Options → Mod settings → RimMCP**.
2. On the **Connection** tab, click **Copy MCP config**. It holds the helper's command, the address and your token, so keep it private.
3. Add it to your client's MCP settings, or paste it to your agent and ask it to add it.
4. Turn on RimWorld's **Run in background** option. Without it, calls are refused while the game isn't in front.
5. Choose what agents may do on the **Access** tab. New installs start with **Full control**. Pick **Control** (everything but game settings and game setup), **Administration** (reads, colony settings and time control), or **Read only**. To go further, turn whole groups on or off (Observe, Diagnostics, Time, Administration, Orders, Pawn control, Decisions, Game settings, Game setup and Presentation), or open a group and switch single tools; search finds a tool by name or description. Agents see only the tools that are on, and their tool list updates when you change it. Settings from earlier versions carry over: Allow changes on becomes Full control, and off becomes Read only.

**Agents on** at the top of the settings is the master switch: off stops the bridge, and your access choices are kept for when you turn it back on. In game, the RimMCP button on the bottom bar shows whether agents are on and working, and its tooltip the latest things they did; click it to open the **Agent log**, pause agents, change the access level, or open the settings. The agent log lists every change agents made this session, in plain words, with whether it was done, partly done, refused and why, or is still in progress, and which client made it; click an entry to jump to what it acted on. A cursor named for the agent glides over the map to where it acts, and what agents say and decide shows in bubbles above the RimMCP button: click one to jump to what it is about, or right-click to dismiss it. The **Activity** tab chooses which agent changes show (off, decisions and notes, or every change), turns the cursor off, counts each tool's calls, and lists recent requests. On the **Safety** tab, **Unattended game setup** lets agents answer the game's questions during setup and start the colony without asking you; it is off by default. **Mods' menu options and buttons**, on by default, lets agents use what mods add to right-click menus and buttons; RimMCP cannot check those before they run, so they run as your click would, with a target checked against the mod's own rules.

Each MCP tool is one HTTP route on the bridge (`/v1/...`); the proxy turns tool calls into those requests. [The tool reference](docs/tool-reference.md) documents every tool and its parameters, and `Shared/ToolManifest.cs`, which it is generated from, gives each tool's method and path.

Then ask your agent something:

- "Anyone worth trying to recruit from the injured raiders?"
- "Make a corn field on the rich soil, queue up meals."
- "Set up a new colony with a doctor and two shooters, and play the first three days."

## Agents and skills

An agent needs nothing but the connection. The helper sends it a short guide when it connects, and `rimcp://guide/getting-started` has the longer one, even while the game is closed.

For longer games the mod also carries an [agent kit](RiMCP/Agents/README.md), in its `Agents` folder: rules of play, a skill for starting, checking on and stopping a colony, and five helpers that take a question off the main agent's hands (steward, tactician, land advisor, researcher and scribe).

In Claude Code it is a plugin:

```text
/plugin marketplace add silentpickle/rimcp
/plugin install rimmcp@rimmcp
```

For Codex and other clients, copy the folder's contents into the folder you play from. Its `AGENTS.md` is the starting point.

An agent that will change RimMCP itself reads the [AGENTS.md](AGENTS.md) at the top of this repository.

## Fork it

**[Fork this repository](https://github.com/silentpickle/rimcp/fork)**, change what you like, and publish your own version if you want to. It is MIT licensed. [Fork it, change it, send it back](docs/CONTRIBUTING.md) lists what to rename so that your mod and this one can live side by side on the Workshop, and how to send a change back.

This repository is a fork itself. rakanssh wrote the original [RimMCP](https://github.com/rakanssh/rimcp) ([on the Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3809698070)): the in-game bridge, the native controls and the helper all began there. Thank you, rakanssh.

## Why this fork

I want an agent to play a RimWorld colony across many sessions and eventually manage expeditions from departure through return. That means seeing the whole map, finding the detail that matters, and knowing when to let the game run. The fork already adds a whole-map survey with named tiles, visible mover groups and landmarks, plus bounded replies and more ways to read or act in batches.

Advance runs can keep the game moving between turns and stop for events, such as a blueprint finishing or a caravan arriving. The fork adds construction planning, live reference exports, and caravan workflows from packing through return. Each role can now use a separate proxy connection with its own tool scope and activity label.

## What agents can do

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
| Orders | `designate`, `place_blueprint`, `place_floor`, `smooth_walls`, `build_roof`, `order_pawn`, `order_pawns` | Forbid, unforbid, haul, cut, harvest, chop wood, mine, deconstruct or cancel, and any other order of the Architect menu, such as taking up a floor, claiming, stripping or painting; place blueprints for colonists to build; lay floors and bridges, smooth walls and mark roofs to build; and order a pawn to equip a weapon, wear apparel (at once or queued like shift-click) or rescue someone, or, drafted, to move, attack or tend. All with the game's own checks. `order_pawns` gives up to 20 orders in one call and refuses a second claim on the same item. |
| Right-click menu and buttons | `list_pawn_actions`, `choose_pawn_action`, `list_gizmos`, `set_building_toggle`, `set_building_toggles`, `set_target_temperature`, `use_gizmo`, `set_stepper` | Give any order a pawn's right-click menu offers, such as capturing, arresting, stripping, or prioritizing a job, and press the buttons a selected building or pawn shows: power switches, holding a door open, a turret's hold fire, a mortar's attack, or an ability on a target. Options and buttons come from the game's own lists and are chosen as a click does, a target, on the map or the world, is given to the game's own targeting so its rules decide, what can't be undone needs `irreversible: true`, and a button with a tool of its own names it. Mods' options and buttons work too, marked with their mod. `set_building_toggles` sets one toggle by label on up to 50 buildings. When a mod replaces a building to apply a toggle, such as Hospitality's guest beds, the result names the replacement. `set_target_temperature` sets a thermostat in °C; `get_building` shows its target, and a cooler's rotation, cooled cell and exhaust cell, which `place_blueprint` previews before building. |
| Animals | `designate_animal`, `set_animal_training` | Mark animals to hunt, tame, slaughter or release to the wild, and set colony animals' training. |
| Pods and shuttles | `preview_launch`, `commit_launch` | Load transport pods or a shuttle, check mass, fuel and range, and launch with the game's own choices on arrival: land, attack, give gifts, visit or form a caravan. |
| Anomaly | `get_anomaly` | Read the void monolith, the entity codex, dark research, and each holding platform's containment, escape risk and study. |
| Mechs | `list_mech_groups`, `set_mech_group` | Read each mechanitor's control groups, work modes and bandwidth; set a group's work mode (such as Escort or Recharge) and move mechs between groups. |
| Research and ideology | `get_research`, `set_research_project`, `list_ideoligions`, `get_ideoligion` | Inspect or choose research, see what stops it progressing, and inspect Ideology data when the expansion is active. |
| Rituals | `preview_ritual`, `start_ritual` | Preview an Ideology ritual at a thing or cell, with its cast, readiness and blockers, including a role change; then start it without the ritual window, rechecked first. Other rituals (bestowing, psychic, anima linking, childbirth, speeches) start from their button with `use_gizmo` and `answer_dialog`. |
| Time | `set_game_speed`, `advance_time`, `get_advance`, `get_turn_digest` | Advance for up to 24 in-game hours or keep moving between calls until a watcher or game interaction stops the run. Opt in to stops for selected construction, completed research, new idle colonists, or caravan arrival. A force-pause window ends the run and appears in `blockedBy`. Use `answer_dialog` when the window exposes an interaction, including naming the faction and settlement, with the game's names or your own. `get_advance` with `digest` follows a run in the compact form. |
| Events and decisions | `get_events`, `get_colony_log`, `list_quests`, `answer_letter`, `clear_notifications`, `respond_to_quest`, `get_dialog`, `answer_dialog`, `open_window`, `tell_player` | See what the game is telling the player: alerts with the pawns, things, or places they concern, letters waiting with a choice letter's options, and the History tab's letters and messages, page by page from where the agent last read. Quests are listed as the Quests tab shows them, with whether each offer can be accepted, its rewards, and who can accept it. Answer letters and accept, dismiss, or restore quests through the game's own dialogs and checks; a question that follows, such as an "are you sure?", is answered page by page, and stays on screen so the player can answer it instead. Decisions show in game, and an agent can tell the player what it is doing, or send a letter when something needs a look. |
| Presentation | `get_screen`, `focus_camera`, `follow_camera`, `play_tour`, `set_caption`, `hide_interface`, `show_pawn_card` | Read what is on the player's screen now: view, camera, who is in it, what is selected and which windows are open. Move the camera to a pawn, building, item or cell for viewers, panning or cutting, at one of the game's zoom levels. The player keeps the camera: for a few seconds after they move it, agent moves wait. `follow_camera` keeps it on a pawn, group or caravan. `set_caption` shows a plan as a subtitle, `hide_interface` clears the screen for a few seconds, and `show_pawn_card` shows a small card about one person. Made for streams; more presentation tools will join this group. |
| History | `get_history` | Read the History tab: colony wealth and what it is made of, counts of threats, raids and deaths, the graphs and the events along them. |
| World and defs | `list_world`, `search_defs`, `get_def`, `get_info` | Inspect factions, world objects, loaded definitions, and info-card stats and parts for a definition or a live thing. |
| Caravans | `get_caravan_candidates`, `preview_caravan_draft`, `commit_caravan_draft`, `list_caravans`, `preview_caravan_route`, `set_caravan_route`, `settle_caravan`, `order_caravan`, `drop_caravan_cargo` | Preview supplies and carry limits, start native packing, reform after an encounter, pause, merge and split, hand over requested goods, drop cargo, and check routes, food, spoilage and movement while traveling. |
| Trading | `preview_trade`, `commit_trade` | List ships in orbit, trader pawns, settlements a caravan is visiting and caravans met on the road, with what blocks each; preview a trader's goods, prices and both sides' silver with the best negotiator; and buy and sell in one checked deal through the game's own trade code, without the trade window. With `gift: true`, give goods or silver for goodwill, also to a hostile settlement a caravan waits at. |
| Test fixtures | `spawn_test_incident` | Fire any incident now, such as a trader, raid, fire or solar flare, or put in a building, colonist, quest, wound or mental break, for tests on a disposable save. Hidden unless **Test incidents** is on in the Safety settings, and it needs development mode. |
| Plants and care | `list_plants`, `get_pawn`, `preview_rescue`, `get_building` | Find productive plants by ID, inspect immunity and bleeding, preview a rescue bed and its temperature, and check a pen's enclosure and nutrition. An active rescue order reports its assigned bed and temperature. |
| Sessions | `list_saves`, `save_game`, `load_game`, `leave_game`, `get_operation`, `cancel_operation` | List saves, and save, load, or return to the main menu. Each runs as an operation that keeps reporting through loads. A save counts only once verified, and replacing a loaded colony always asks for a save first or an explicit discard. |
| New games | `list_scenarios`, `preview_scenario`, `get_setup`, `start_setup`, `set_setup_storyteller`, `generate_world`, `find_starting_sites`, `choose_starting_site`, `set_setup_ideoligion`, `edit_setup_ideoligion`, `set_starting_pawns`, `start_game`, `setup_back`, `cancel_setup`, `answer_confirmation` | Read a scenario's starting pawns, supplies and animals, and set up a new colony through the game's own screens, in view: scenario, storyteller and difficulty (a preset or custom), world, starting site (searched by biome, terrain, water, climate, growing period and distance to other factions), ideoligion (classic, a preset, a saved one, or a custom fixed or fluid one, with its memes, precepts, rituals, roles, buildings and the rest edited under the screen's rules), and colonists arranged, given age and xenotype preferences, and rerolled until they meet skill, trait, work, xenotype and age criteria. Each change takes the setup revision the agent last read, a change by the player stops the agent's next step, and the player approves the start. Screens RimMCP does not drive are left to the player. |

The [usage manual](docs/manual.md) explains how these fit together, the [tool reference](docs/tool-reference.md) lists every tool's parameters, and the [examples](docs/examples.md) show map reads and room plans.

## Building from source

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

Build the RimWorld mod DLL against **RimWorld 1.6**. Set `RimWorldManagedPath` to its managed-assembly directory, or a retained copy containing `Assembly-CSharp.dll`, `UnityEngine.CoreModule.dll`, `UnityEngine.IMGUIModule.dll`, and `UnityEngine.InputLegacyModule.dll` from the same 1.6 installation. The normal location is `RimWorld/RimWorldWin64_Data/Managed` on Windows and `RimWorld/RimWorldLinux_Data/Managed` on Linux; on macOS it is inside the app bundle:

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

Without a 1.6 installation, the `ref/net472` folder of the [Krafs.Rimworld.Ref](https://www.nuget.org/packages/Krafs.Rimworld.Ref) package, version 1.6, works as `RimWorldManagedPath`. The **CI** workflow builds the mod against it, runs the static checks, and checks and tests the MCP helper, on every push and pull request. The compatibility tests in `tests/CompatibilityRegression` run real game code, so they run locally: on the assemblies of an installed 1.7 (`scripts/game-harness.sh`, macOS), or on a 1.6 installation.

Run `scripts/check-rimcp.sh` on macOS, Linux or Windows (Git Bash). It needs RimWorld 1.6's assemblies and finds a Steam installation of 1.6 by itself. With 1.7 installed, pass a 1.6 `Data/Managed` folder or the reference package's `ref/net472`, or set `RimWorldManagedPath`. The script runs the static checks, builds the mod, runs the proxy tests, checks the tool reference, and runs the compatibility checks (on an installed 1.7 on macOS, otherwise under Mono outside Windows). It requires the .NET SDK (10 or later for 1.7), Cargo, Python 3, [uv](https://docs.astral.sh/uv/) and ShellCheck, plus ripgrep and, without 1.7, Mono outside Windows. Only macOS has been tested; see the [distribution notes](docs/distribution.md).

`scripts/static-checks.sh` runs the static analysis alone: the complexity ratchet, ruff and mypy on the Python scripts, ShellCheck, rustfmt and clippy (pedantic), and the .NET analyzer ratchet. It is the first step of `scripts/check-rimcp.sh`, the gate to run before landing work. The pre-commit hook runs it too, but only reports: it never blocks a commit. Turn the hook on once per clone:

```sh
git config core.hooksPath .githooks
```

Existing complexity and analyzer warnings are baselined in `scripts/baselines/` and may only go down; thresholds are in `config.toml`. See [the verification guide](docs/verification.md#static-analysis).

`get_game_context` reports the DLL's SHA-256 and enabled access groups in `build`. The stdio proxy adds its version. On a loaded game, `playMetrics` reports wall seconds since load and the running share (0 to 1), sampled on the game thread. Advance summaries include a current sample for the same load. The stdio proxy also reports `replyBytesPerGameHour` once its observed tick range is positive. This rate uses UTF-8 bridge response body bytes, including the current reply, for successful tool replies carrying that load ID and tick. Each proxy process measures its own traffic, and the same load starts a new measurement when the proxy restarts.


Build and publish the MCP proxy for the current platform:

```sh
python3 scripts/publish-mcp-proxy.py
```

The **Build MCP helpers** workflow builds all four platforms on native runners. It signs and notarizes the Mac helpers when the repository has Apple's signing secrets, and gives them an ad hoc signature otherwise. [Releasing](docs/distribution.md) says how the pieces become a release. The executables go to:

- `RiMCP/Tools/McpProxy/win-x64/RiMCP.McpProxy.exe`
- `RiMCP/Tools/McpProxy/linux-x64/RiMCP.McpProxy`
- `RiMCP/Tools/McpProxy/osx-x64/RiMCP.McpProxy`
- `RiMCP/Tools/McpProxy/osx-arm64/RiMCP.McpProxy`

## Made with AI

Much of this fork's code and documentation was written with AI coding agents, then checked by automated tests and in live games. The mod has no AI in it and sends nothing out by itself: you connect the agent you choose.

## License

RimMCP's original code and assets are licensed under the MIT License. See [LICENSE](LICENSE).

RimWorld, Ludeon Studios, and related names and assets are owned by Ludeon Studios. Portions of the materials used to create this content/mod are trademarks and/or copyrighted works of Ludeon Studios Inc. All rights reserved by Ludeon. This content/mod is not official and is not endorsed by Ludeon. Distribution and use as a RimWorld mod remains subject to the RimWorld EULA and any platform terms that apply, such as Steam Workshop terms.
