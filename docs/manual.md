# RimMCP usage manual

RimMCP lets an MCP client play a running RimWorld game: read the colony, give orders, run the clock,
and answer the game's questions, all through the game's own checks. This manual explains how the
tools fit together. The [tool reference](tool-reference.md) lists every tool and parameter, and the
[getting-started guide](getting-started.md) is the short version an agent receives when it connects.

## Contents

- [How it fits together](#how-it-fits-together)
- [Install and connect](#install-and-connect)
- [Access: what agents may do](#access-what-agents-may-do)
- [How every call works](#how-every-call-works)
- [Reading the game](#reading-the-game)
- [Reply budgets and paging](#reply-budgets-and-paging)
- [Running time](#running-time)
- [Dialogs, letters and the player](#dialogs-letters-and-the-player)
- [Tasks](#tasks): [map](#read-the-map), [work](#work-schedules-and-areas),
  [building](#build), [orders](#map-orders-and-pawn-orders), [any window](#any-window),
  [menus and buttons](#right-click-menus-and-buttons),
  [production](#production), [surgery](#surgery-and-other-operations), [zones](#zones-storage-and-crops), [animals](#animals),
  [research](#research), [quests](#quests), [rituals](#ideology-rituals), [caravans](#caravans),
  [trading](#trading), [saves](#saves-loads-and-leaving), [new games](#new-games), [reference](#reference-and-diagnostics),
  [camera](#camera-and-screen)
- [Several agents at once](#several-agents-at-once)
- [Troubleshooting](#troubleshooting)

## How it fits together

RimMCP has two parts:

- **The mod** runs inside RimWorld. It serves a local HTTP bridge protected by a token and does every
  read and change on the game's main thread, with the game's own rules.
- **The stdio proxy** (`RiMCP.McpProxy`) is the MCP server your client starts. It lists the tools,
  checks arguments against each tool's schema, forwards calls to the bridge, and caps reply sizes.

Both are built from one tool manifest (`Shared/ToolManifest.cs`), so the proxy's tool list and the
mod's routes agree. When you install another build while a chat is open, the proxy notices within a
few seconds of the game coming back, takes the tool list from the running mod, and tells the client
to list tools again (`notifications/tools/list_changed`). The next reply names the new and removed
tools once, and `get_game_context` keeps them under `build.toolListOutdated` until the client has
listed again. A client that never lists again needs a new chat. A proxy built before this can't do
it: restart it once. The proxy works while the game is closed: it still lists tools and serves
the getting-started guide as the MCP resource `rimcp://guide/getting-started`.

## Install and connect

1. Install the mod ([two ways](../README.md#install-this-fork)), enable it, and open its settings page in
   RimWorld.
2. On the **Connection** tab, click **Copy MCP config**. It copies the proxy command, the bridge URL
   and the token. Keep the token private.
3. Add that configuration to your MCP client. Most agents can configure themselves from it.
4. Turn on RimWorld's **Run in background** option. Without it, calls are refused while the game
   isn't in front.
5. In the client, call `get_game_context`. It reports whether the game is at the main menu, in
   new-game setup, or playing, plus the shown map, the load ID, and the mod and proxy builds.

**Agents on**, at the top of the mod settings, is the master switch. Off stops the bridge and keeps
your access choices. In game, the RimMCP button on the bottom bar shows whether agents are working.
Click it for a menu: the **Agent log**, pausing agents, the access level and the settings. The log lists
every change agents made this session, in plain words, with its outcome and which client made it. Click an
entry to jump to what it acted on.

The settings' other tabs:

- **Activity** chooses which agent changes show in game (off, decisions and notes, or every change),
  turns the agent cursor off, and counts calls per tool.
- **Safety** holds **Unattended game setup** (off by default; lets agents answer the game's
  questions about a new game or a save, and start a colony without asking you), **Unattended play** (off by default; a window that has stopped
  the clock for a minute with nobody at the mouse or keyboard no longer stops it, and stays open for
  you to answer), **Mods' menu options and buttons** (on by default; lets
  agents use what mods add to right-click menus and buttons, which RimMCP cannot check in advance),
  and **Test incidents** (off by default; lets agents fire test raids, traders, fires and solar
  flares with `spawn_test_incident`, and only while the game's development mode is on. While it is
  off the tool is hidden from agents). It also holds **RimMCP button in game** (on by default). In a
  Multiplayer session agents can read, but never change the game or run time.

## Access: what agents may do

Tools are grouped. The **Access** tab picks a level, then lets you turn groups or single tools on or
off. Agents see only the tools that are on, and their tool list updates when you change it.

| Level | Groups on |
| --- | --- |
| Full control | Every group. New installs start here. |
| Control | Everything except Game settings and Game setup. |
| Administration | Observe, Diagnostics, Time and Administration. |
| Read only | Observe and Diagnostics, without test incidents. |

| Group | ID | What it allows |
| --- | --- | --- |
| Observe | `observe` | Read the colony, pawns, map, defs, and time status. Also answering dialogs a permitted call opened. |
| Diagnostics | `diagnostics` | Read loaded mods, the game log, and game options; export reference data; with **Test incidents** on, fire test incidents. |
| Time | `time` | Pause, set the speed, and advance time. |
| Administration | `administration` | Work priorities, assignments, policies, bills, zones, storage, areas, owners, building toggles and thermostats, research, animal training, starting rituals. |
| Orders | `orders` | Forbid, haul, cut, harvest, mine, deconstruct, cancel and the Architect menu's other orders; animal designations; blueprints, floors, roofs; caravan departure and routes; trading. |
| Pawn control | `pawnControl` | Draft pawns and give direct orders; right-click options; pressing buttons and steppers. |
| Decisions | `decisions` | Answer letters and quest offers; tell the player things. |
| Game settings | `gameSettings` | Storyteller, difficulty, and global game options. |
| Game setup | `gameSetup` | Save, load, leave, and set up new games. It can abandon a colony or overwrite a save. |
| Presentation | `presentation` | Move the camera for viewers. Never changes the colony. |

A button or right-click option that does the work of a tool in another group is refused while that tool is
off, and the lists give it as `unsupported`: loading or unloading pods (`commit_launch`), **Install** and
**Reinstall** (`place_blueprint`), a hitching spot's caravan (`commit_caravan_draft`), forbidding an item
(`designate`), a thermostat (`set_target_temperature`), copied storage settings (`set_storage`), and an
ideoligion's rituals and speeches (`start_ritual`). In the same way `set_area` refuses `buildRoof` and `noRoof` while
`build_roof` is off.

Each proxy can narrow this further for one agent with `RIMCP_TOOL_GROUPS` or `RIMCP_TOOLS`. See
[Several agents at once](#several-agents-at-once). The mod's settings always win: a proxy cannot
grant a tool the mod has turned off.

## How every call works

### The reply envelope

Every successful reply has the same shape:

```json
{
  "schemaVersion": "1",
  "loadId": "…",
  "tick": 12345,
  "mapId": "0",
  "changed": true,
  "truncated": false,
  "data": {}
}
```

- `tick` is the game tick the reply describes. One in-game hour is 2,500 ticks.
- `loadId` identifies the loaded game. It changes on every load, so it tells you whether earlier
  evidence still applies.
- `changed` appears on commands: `false` means the game already matched the request, or a retry
  returned the first result.
- `truncated` and `budget` appear when the reply hit its byte budget. See
  [Reply budgets](#reply-budgets-and-paging).

The proxy puts the same JSON in the text content too, for clients that ignore `structuredContent`.

### Refusals and errors

A refused call returns an MCP error result (`isError: true`) whose text is the game's or bridge's
reason, such as "Building not found." or a work type the pawn is incapable of. The reason is written
for the agent: read it before retrying. Behind it is an HTTP status:

| Status | Meaning |
| --- | --- |
| 400 | An argument is missing, invalid, or doesn't fit the game (for example, a cell off the map). |
| 403 | A setting forbids it: the tool's group is off, or a mod's option needs the Safety setting. |
| 404 | The ID, scenario, operation or save doesn't exist. |
| 409 | The game is in the wrong state: another save is loaded, the menu or setup changed, a run is already going. |
| 429 | Too many: `tell_player`'s note and letter limits, or too many requests queued for the game. |
| 501 | This game version doesn't expose what RimMCP needs for that screen or data; finish it in game. |
| 504 | The game was too busy to start the request in time. It did not run; try again. |
| 503 | The game can't take requests now: it is loading, saving or changing games (follow `get_operation`), or it is unfocused with **Run in background** off. |

Batch commands (`designate`, `place_blueprint`, `set_work_priorities`, `order_pawns`, `set_storage`
and others) don't fail as a whole for one bad entry. Each entry comes back `applied`,
`alreadySatisfied`, or `rejected` with its reason.

### Load IDs: don't act on a different game

Pass `expectedLoadId` (the `loadId` from a recent reply) on commands that take it. If another save
was loaded since, the call is refused instead of acting on the wrong colony. Always pass it when the
player might load, or another agent might.

### Request IDs: safe retries

Give each change a fresh `requestId`. If the call times out or you aren't sure it ran, repeat it with
the same `requestId`: the bridge returns the first result without acting again. It remembers the last
64 request IDs in the loaded game (32 runs for `advance_time`, 1,000 for operations). Use a new
`requestId` for a new action, even an identical one.

### Previews, revisions and receipts

- **Preview first.** `place_blueprint`, `place_floor`, `build_roof` and `smooth_walls` take
  `preview: true` and report what would happen (footprint, costs, rejected cells, roof support)
  without placing anything. Add `verdicts: true` for per-cell verdicts. Submit the same arguments
  with `preview: false`. `check_placement`, `preview_rescue`, `preview_fight`, `preview_ritual`,
  `preview_caravan_draft`, `preview_caravan_route` and `preview_scenario` are read-only previews.
- **Revisions guard menus and screens.** `list_pawn_actions`, `list_gizmos`, `get_events` (letters),
  `get_setup` and `preview_caravan_draft` return a `revision`. The command that follows takes it
  (`revision` or `expectedRevision`) and is refused if the menu or screen changed since. Read again
  and choose again.
- **Receipts aren't results.** A placed blueprint isn't a built wall, and a `jobIssued` order isn't a
  finished job. Check finished work separately: `get_construction`, `get_building`, `list_work`.

### Operations

Saving, loading, leaving, world generation, site searches and new-game steps run as **operations**.
The command returns an `operationId` at once. Follow it with `get_operation` (add `waitSeconds` to
wait). It reports through loads, with states such as `running`, `awaitingConfirmation` (the game or
the player must answer), `succeeded`, `failed`, `unverified`, `declined` or `cancelled`. Stop one
with `cancel_operation`.

## Reading the game

Start every session with `get_game_context`, then `get_colony_status` or `get_turn_digest`:

- `get_game_context`: the shown map and all map IDs, time, pause and speed, blocking windows
  (`blockedBy`), storyteller and difficulty, expansions, build identity, and per-proxy play metrics.
- `get_colony_status`: the dashboard. `topRisks` lists the colony's dangers worst first, each with
  what to read next; `mood` gives each pawn's break risk; `food` gives stored meals and raw nutrition,
  days left and the trend. `trend` is how the stock moved. `flow` is what people did, per day, from the
  game's own records: nutrition eaten, meals cooked, plants harvested (of any kind). `standingCrops`
  lists the four largest sown food crops with their ripe plants, nutrition when full grown, and the days until
  then on their soil, if it stays warm and lit. Both histories start again when a save is loaded, and
  need six hours.
- `get_turn_digest`: a 2 KiB turn read: pause, blocking windows and their decisions, immediate risks,
  top movers, food, recent letters and the last advance's outcome.

Dangers are defined once: the digest's `risks` counts them, and `get_colony_status` `topRisks` and
`list_threats` `dangers` list them. Drill down only when a decision needs more.

`get_history` is the History tab: this map's wealth split into items, buildings, and colonists and
animals, and the colony's counts of threats, raids, damage and deaths. `include: ["graphs"]` adds the
tab's graphs as a few `[day, value]` points for each curve, and `"milestones"` the events marked along
them; `days` limits both to the last so many days.

`list_threats` `dangers` says what a player would see at a glance: how near each hostile group is and
whether it is closing in, who is down and where, whether an illness is being beaten, who can't get to
food, a bed or the way out, and who stands in a turret's reach. The digest adds the game's own alerts under
`onScreen`.

`list_threats` `threats` has a row for each waking hostile pawn, manhunter, hunting predator and fire in
the home area, and one `hostileSite` row for each mechanoid cluster, turret nest or hive, asleep or
awake. Read a site's `state`, `ticksLeft`, `turretRange` and `wakesWithin` before sending anyone past it.

### Who is cut off

The `cutOff` danger names each colonist on a home map who can't get to food, a bed or the way out. `cannotReach`
gives a reason for each of `food`, `bed` and `wayOut` that is closed, and `thing` the nearest food, bed or door
that an order would open.

| Reason | What opens it |
| --- | --- |
| `outsideAllowedArea` | `set_pawn_assignment` a larger area, or `set_area` to add the cells |
| `forbidden` | `designate` `unforbid` with the `thing`'s ID in `thingIds`; for a building, its **Allow** toggle as below |
| `forbiddenDoor` | `set_building_toggles` with `toggle: "Allow"`, `on: true` and the door in `thing` |
| `foodPolicy` | Another food policy with `set_pawn_assignment`: theirs, or their faith, bars all the food there is |
| `lockedDoor` | No order: a hostile, jammed or unhacked door has to be opened first or gone around |
| `unreachable` | No order: take down a wall or dig a way |

It is major when food can't be reached at all, when someone is hungry and an order keeps them from food, and
when someone is shut in away from the others or without food. The rest is minor: a bed they can't get to, an order in the
way of someone who isn't hungry yet, and a base sealed with everyone and food inside. A meal in the colonist's
pack or hands counts as food, and beer doesn't. Nothing is said when no bed could be theirs: `list_pawns` with
`fields: ["id","name","owns"]` shows who has none. Babies, patients and the downed are named only when nobody could walk to them.
Prisoners are not covered. `cutOff` is also a default stop of `advance_time`.

### Read controls shared by most reads

| Control | Effect |
| --- | --- |
| `mapId` | Read a map other than the shown one. Commands marked "acts on the map shown in game" refuse any other map. |
| `detail` | `summary` (default), `normal`, or `full`, which adds every `include` section. |
| `include` | Add named heavier sections without going to `full`, such as `thoughts` on `get_pawn`. |
| `fields` | Return only these fields. `["id","def","cell"]` gives compact rows. |
| `id` / `ids` | `get_pawn`, `get_building` and `list_gizmos` read one ID or up to 32 in input order; missing IDs come back as per-row errors. `get_pawn` on someone dead gives `dead: true` and the `corpse`'s place. |
| `idsOnly` | Return IDs only. A list that can't refuses it. |
| `area`, `filter` | `list_buildings`, `find_things` and `list_plants` take an area (`{"x":132,"z":90,"radius":8}`, a rectangle, `{"map":true}`, or a room or zone ID) and a filter (`{"def":["Steel"],"forbidden":false}`). |
| `limit`, `cursor` | Page long lists. Pass `nextCursor` back with the same filters. |

### Follow changes instead of rereading

`get_map_survey`, `list_pawns`, `list_buildings`, `find_things`, `list_resources`, `list_work` and
`list_zones` accept `trackRevision: true`. Keep the returned `revision` and pass it as `since` on the
same query. The reply then has only changes:

- `delta: true`: merge the changed fields in `data` and drop the names in `removedFields`.
- `listDelta`: upsert rows by ID, drop `removed` IDs, and use `order` when given.
- `reset: true`: replace your copy with the full reply. This follows a reload, a changed query, or
  the revision falling out of the 48-entry cache.

A reply cut by the byte budget carries no revision. Each page of a paged list has its own.

### Stable and changing facts

Needs, mood and health change by the hour: read them at every checkpoint. Gear, backstory, traits and
incapable work change only when something happens, so read them once per pawn and again after a new
colonist, a fight, or new equipment. For just those, `get_pawn` or `list_pawns` with
`fields: ["incapable", "incapableTags", "thoughts"]` returns the work types and work tags (such as
Violent) a pawn can never do and its mood thoughts, worst first.

## Reply budgets and paging

Each reply's game payload defaults to 4,096 UTF-8 bytes. Set `maxBytes` from 1,024 to 32,768 to change
it. A capped reply sets `truncated: true` and a `budget` naming the omitted fields or row count.

- If `nextCursor` is present, continue with the same filters and that cursor.
- If a section was omitted, retry with a larger budget, less detail, fewer fields or a narrower area.
- For event history, keep the original `since` when the history section was omitted.

The proxy also caps bridge replies at 64 KiB and MCP results at 128 KiB. A capped command still
reports success and its receipt. To recover detail, repeat it with the same `requestId` and a larger
budget where the tool supports retries; otherwise read the game state back.

## Running time

`advance_time` runs the clock and pauses when something needs attention. One run owns time per
loaded game.

- **A fixed stretch:** `hours` from 0.01 to 24. 0.01 hours (25 ticks) follows a fight closely.
- **Until something happens:** `untilStopped: true` with no `hours` keeps playing until a stop
  condition, a blocking window, manual time control, or a load ends it.
- **Speed:** give `speed` every time. Without it a run goes at Superfast.
- **Stop conditions** (`stopOn`) default to:
  - the colony's own: `death`, `downed`, `kidnapping` (a hostile picks up one of the colony's people
    or animals), `injured` (a new injury, or bleeding starts), `mentalBreak`, `breakRisk`,
    `temperature` and `cutOff` (a colonist has no way to any food, is shut in away from the others, or is
    hungry while an order keeps them from food: see [Who is cut off](#who-is-cut-off));
  - threats: `hostiles`, `assault` (a hostile group starts to attack: raiders done staging or
    besieging, a mech cluster waking, or a second group arriving during a fight), `hostilesNear` (a group
    already on the map comes within 35 cells of a colony building), and fires as they close in: `fireNear` (within 35 cells of a colony building), `homeFire` (within 10, or in the home area) and
    `fireInside` (in a room or wall). Each comes once for a blaze; one that spreads doesn't stop the
    run again;
  - `lowFood`, `threatLetter` and `choiceLetter` (a letter with options that waits for an answer: a
    joiner, refugee or ransom offer; its event carries `letterId` for `answer_letter`).

  Opt in to `built`, `researchDone`, `pawnIdle`, `letter`, the caravan stops, and in a fight
  `hostileDown` (a hostile goes down or dies), `hostileDied`, `hostileFled` and `hostilesCleared` (no
  active hostile left in sight). An explicit list replaces the defaults; an empty list disables event
  stops.
- **Watch one build:** with `built`, pass `watch` (`blueprintIds` and/or a `rect`) to stop only for
  that construction.
- **Follow it:** `digest: true` returns the turn digest with the run under `data.advance`.
  `waitSeconds` (up to 90) waits for the end; keep it below your client's timeout. Otherwise follow
  with `get_advance` (also with `digest` and `waitSeconds`).
- **Stop it:** `set_game_speed` pauses or changes speed and ends the run. Cancelling the MCP call does
  not.

Stops fire on changes after the run starts, so read the current risks first. A danger that already
exists won't stop the run.

```json
{
  "untilStopped": true,
  "speed": "Normal",
  "digest": true,
  "stopOn": ["death", "downed", "kidnapping", "injured", "mentalBreak", "breakRisk", "temperature",
             "cutOff", "hostiles", "hostilesNear", "assault", "fireNear", "homeFire", "fireInside",
             "lowFood", "threatLetter", "choiceLetter", "built"],
  "watch": {"blueprintIds": ["<id from place_blueprint results[].id>"]},
  "requestId": "wait-for-cooler-1",
  "waitSeconds": 60
}
```

The run's `summary` counts completed construction, new letters, colonists who went down or idle,
the change in stored food, research progress, and hostiles who died, went down or fled, even when the
event timeline is full. Hostiles' deaths, downings and flights are always events. Those that happen in
the same moment share one event, with a `count` and the first few names. They take at most half of the
timeline.

## Dialogs, letters and the player

The game asks questions in windows. RimMCP shows them; it never answers one on its own.

- **Blocking windows.** A window that pauses the game ends any run and appears in `blockedBy`
  (`get_game_context`, `get_advance`) and `blockingDetails` (digests). An entry with `dialog` is
  answerable: pass its `interactionId`, `page` and an option ID to `answer_dialog`, with a fresh
  `requestId`. `needsPlayer: true` means the window is the player's, or agents can't read it. Start a
  new run after it clears.
- **Windows with nobody there.** With **Unattended play** on, every window that stops the clock lets
  go after a minute without the player's mouse or keyboard, whatever the window is and whichever mod
  it came from. Nothing is answered: the window stays open and `get_advance` lists it in
  `waitingWindows`, with a `dialog` if agents may now answer it. A run goes on through a window only the
  player can answer; one that agents can answer still ends the run. A letter that has run out of time takes two minutes, because the game
  opens it a second time. A choice left open is lost if the game is closed, a save is loaded, or the
  game opens another window of the same kind.
- **Follow-up questions.** A command that triggers an "are you sure?" returns it in `dialogs`, or
  comes back `awaitingInput`. Answer with `answer_dialog`, or leave it on screen for the player.
  Once the player answers or the page changes, the agent's answer is refused.
- **Naming windows.** A dialog of kind `naming` lists its text boxes in `fields` (role, value shown,
  `maxLength`, `suggested` names for a baby). Option `accept` takes the names shown; add `names`, one
  for each field in order, to give your own. The window's own check decides, and its reason comes back.
  This covers the faction, settlement and gravship, babies, animals, mechs and colonists, and every
  rename window (areas, zones, storage, pens, bills, policies).
- **Choice windows.** A child's growth moment and a gauranlen tree's caste list what can be ticked in
  `fields`: each `role` says how many to `choose` and gives `choices` with ids. Answer `accept` with
  `picks`. For a growth moment, `answer_letter` with `open: true` opens the letter's window first. The
  choice can't be undone, and `cancel: true` leaves it for later until the letter runs out.
- **After the colony is lost.** The game-over letter's option for new wanderers opens a dialog of kind
  `newWanderers`: `fields` describes each person, and the options add one, leave one out, or `confirm`.
- **Any other window.** A window of no kind above, a mod's included, comes back as a dialog of kind
  `window`. See [Any window](#any-window).
- **Windows that still need the player.** Options, key bindings, mod settings, the mod list, save lists,
  the menu and development windows. So does a window the player opened, until Unattended play lets go
  of it. Reading a window needs the Harmony mod; without it, only the kinds above can be answered.
- **Letters.** `get_events` lists alerts (with the pawns and places they concern), letters waiting
  (with a choice letter's options and `revision`), and the History tab page by page. Pass
  `history.cursor` back as `since` to read only what is new; `reset` means the cursor came from
  another load. Answer a choice letter with `answer_letter`. `letters: "waiting"` lists only the
  letters that wait for an answer. `clear_notifications` takes the rest off the screen in one call,
  with the learning helper's lessons on show; they stay in the History tab and in `history`. A reply that would pass `maxBytes` shows fewer rows in each
  section: pass `lettersNext` as `lettersAfter` for the next letters, and `history.cursor` as
  `since` for the rest of the history. Without `since` the reply shows the latest entries, and
  `history.omitted` counts older ones that did not fit; a larger `maxBytes` shows them.
- **Talking to the player.** `tell_player` shows a message in game labelled as the agent's, up to 280
  characters, one every 10 seconds. `attention: true` sends a letter instead (three per in-game day),
  which may pause the game. If the player pauses the game or asks agents to stop, don't restart time.

## Tasks

### Read the map

1. `get_map_survey` gives a whole-map overview of up to 45 tiles on a side, its largest regions, and
   the 32-cell tile lattice anchored at the southwest corner. Add `include: ["movers", "notable"]`
   for visible parties, herds, landmarks, exposed ore and loose items (`overview: false` returns
   only those).
2. `get_map_view` zooms in: `tile: "x4z2"` opens that tile, or give `x`, `z`, `width` and `height`.
   `scale` 1–16 shrinks large areas; `as: "counts"` gives exact symbol counts over up to 400×400
   cells; `as: "cells"` gives exact per-cell data for up to 64 cells.
3. Layers: `roof`, `designations`, `terrain`, `fertility`, `passable`, `zone`, `area`, `room`,
   `temperature`, `building`, `blueprint`, `item`, `plant`, `pawn`, `effects` (a cooler's, lamp's or
   turret's overlay), `light`, `beauty`, `pathCost`, `snow`, `gas`, `pollution`, `filth`, `plan`
   (the player's planning marks), and derived `soilPatch`, `ore`, `buildSite`, `reach` and `chokepoints`. A cell in
   several areas shows one letter, `N` (no roof) and `B` (build roof) first; `as: "cells"` names them all. Derived
   layers report `derivedTick`; pass `refreshDerived: true` after a change while paused.
   For what the game says of the cell under the mouse, read one cell: `as: "cells"`, `x`, `z`, and
   layers such as `terrain`, `roof`, `light`, `beauty`, `fertility` and `pathCost` (the ticks the cell
   adds to a step).
4. Inspect what you found: `list_buildings` (`scope: "map"` includes non-colony structures and ore),
   `find_things`, `list_plants`, then `get_building` or `get_info` on an ID.

`get_environment` lists the rooms; `include: ["roomStats"]` adds how the game rates each one, as a score with
the game's words, and whose bedroom it is. A closed room's `bounds` hold the cells inside it. Aim `get_map_view`
with them for its light, roof or floor. Its walls and doors stand one cell outside, so make the rectangle one
cell larger on each side to list its doors: `list_buildings` with `category: "door"` and `detail: "normal"` says
which are `open` and which are `heldOpen` (`set_building_toggles` with `toggle: "Hold open"` changes that). From
a cell to its room: the `room` layer with `as: "cells"` gives the ID that `area: {"room": "<id>"}` takes.
`get_info` on a thing takes `include: ["art"]`: an artwork's title, author and what it depicts, or a book's
title and text.

Fogged cells return only coordinates. Nothing reveals what the player can't see.

### Work, schedules and areas

- **Review:** `list_work` with `sweep: true` gives each pawn's job, priorities and schedule in about
  1 KB. `patient` marks a pawn in bed rest, who does no work. In a call without `sweep`, `include: ["suggestions"]` ranks
  entries by skill and passion in the shape `set_work_priorities` takes; it changes nothing.
- **Set priorities:** `set_work_priorities` sets up to 100 entries (pawn, work type, priority 0–4).
  `set_pawn_work_priority` sets one. Manual priorities turn on once roles differ.
- **Find pawns:** `list_pawns` takes a `filter`: `core` (the default), `colony`, `mechs`, `ghouls`,
  `entities`, `babies`, `guests`, `held` and more. A pawn inside something, such as a casket or a
  kidnapper's arms, has `heldBy`; it takes no orders until it is out.
- **People who will leave:** `stay` on a row marks someone here only for a quest. `as` is `lodger` or `helper` (they
  count as colonists), `heldForQuest` (a prisoner to guard) or `questGuest`. `ends` says what ends the stay:
  `guestsDepart`, `shuttleArrives`, `shuttleLeaves`, `questEnds` or `leaving`. `ticks` is there only when the
  game tells how long; the quest fails when their mood stays under `minMood`. They belong to someone else, so read `incapable` and the
  quest's description before giving them work. `filter: "staying"` lists them all. A refugee may offer to join: that comes
  as a letter, for `answer_letter`.
- **People who might join:** `joins` on an outsider's row answers `yes`, `maybe` or `no` for each way that is open.
  `ifHelped` and `ifTalkedTo` are options of `list_pawn_actions` (**Offer help**, **Free prisoner**, **Talk to**) and are
  certain. `ifRescued: maybe` is settled when they get up. `ifRecruited: yes` means wardens will win them over
  in time; `no` gives the game's reason in `because`, and only a brainwipe ritual changes it. `ifTamed` is for wild
  people, `ifFreed` for captives, `ifAdopted` for babies. `captureAngers: true` means that capturing them, or
  arresting them on their feet, makes an enemy of their faction. Someone with a `stay` has no `ifRecruited`:
  recruiting them fails the quest.
- **Assign:** `set_pawn_assignment` sets one Assign-tab setting: `schedule`, `policy`,
  `medicalCare`, `selfTend`, `hostilityResponse`, `allowedArea`, `carryMedicine` or
  `prisonerInteraction`; or `clearForcedApparel`, after which a pawn ordered to wear something follows
  its apparel policy again. A pawn takes the settings the game shows for it: a guest takes medical care
  and a food policy, a colonist in a mental break takes everything. A refusal names what can be set.
  `allowedArea` answers `respectedNow: false` with a `note` when the pawn ignores the area for now,
  as it does for the whole of a mental break.
  A schedule reads as blocks of hours: `from` 22 `to` 6 crosses midnight, and 0 to 0 is the whole day.
  To set one that crosses midnight, split it: `startHour` 22 to `endHour` 24, and 0 to 6.
- **Prisoners and slaves:** `prisonerInteraction` sets what wardens do with a prisoner: the main mode, or
  with `enabled` a mode that runs beside it (`Bloodfeed`, `HemogenFarm`); `Convert` takes the
  `ideoligionId` to convert to. `slaveInteraction` sets a slave's: `NoInteraction`, `Suppress`, `Imprison`
  (which needs a prisoner bed), `Emancipate` or `Execute`. Killing one is refused until `accept: true`. `get_pawn`
  shows a prisoner's `resistance` and `will`, and a slave's `suppressionPercent` and `rebellionMtbDays`.
- **Beds and owners:** `list_buildings` with `category: "bed"` tells of each bed who owns it (`ownership`) and who it is
  for (`bed`: `colonist`, `slave`, `prisoner` or `animal`, and `medical`, `babies` or `occupants` where they apply).
  `ownership.freeSlots` is how many owners `assign_owner` can add; `bed.free` is how many more would lie down there
  without an order. An unowned double bed has two free slots, but only one newcomer takes it by themselves.
  `assign_owner` answers with the same `ownership`, and with `unassigned` when someone lost their place.
  `freeFor` lists only places with room. Give it a kind: `colonist` (a healthy newcomer), `slave`, `prisoner`, `baby`,
  `animal`, or `patient` for someone who needs a medical bed. Or give it a pawn's id, which finds thrones, graves and
  other owned buildings too. Each row then has `freeFor.how`: `owns` (already theirs), `assign` (`assign_owner` can give
  it to them), `byThemselves` (they would use it, though `assign_owner` can't give it to them) or `ifCaptured` (a downed
  enemy, whom the game lets you capture and not rescue). `freeFor.problems` says what is wrong with it:
  `outsideAllowedArea`, `sharedWithNonPartner`, `ideoligionForbids`, `wrongType`, `notInPrisonCell` (the cell is open),
  `burning` or `noAir`. A kind can't weigh body size, partners or ideoligion, so check with the id once you know who it is. For who
  has no bed, call `list_pawns` with `fields: ["id","name","owns"]`: `owns` holds the ids of a pawn's `bed`, `throne`,
  `grave`, `meditationSpot` and `deathrestCasket`. The game's own alert for missing beds stops after day 30, so look
  after someone joins.
- **Babies:** `babyFeeder` with `feederId` and `mode` says who feeds a baby: `Never`, as `Childcare` work, or
  `Urgent`, at once. `babyFood` with `foodDefName` and `enabled` allows a food or not. `get_pawn` with
  `include: ["assignments"]` lists under `feeding` who differs from `Childcare` and which foods are off.
- **Assign many:** `set_pawn_assignments` gives one setting to `pawnIds` or to everyone a
  `list_pawns` `filter` names, and says who was refused and why. To bring the colony indoors, set
  one `allowedArea` with `filter: "colonists"`, then again with `filter: "animals"`.
- **Areas:** `set_area` adds cells to an area or removes them. `areaId` is `home`, `buildRoof`, `noRoof`,
  `snowClear` (sand too), `pollutionClear`, or an allowed area's id. It also creates, renames and deletes allowed
  areas. `list_zones` gives the game's own areas an `areaId` (an allowed area goes by its `id`), and `cellsLeft` while
  explored cells are still to be roofed, unroofed or cleared. Restrict every pawn you want kept safe, downed ones included, and keep food they will eat
  inside. Clearing pollution makes wastepacks, which then need a place.
- **Taking a roof off:** add the cells to `noRoof`. Builders take the roof off, and the place stays open even
  when a new room is closed around it, so remove the cells again if you want a roof there later. That alone
  doesn't roof them: add them to `buildRoof`. Removing cells from `buildRoof` only stops the roofing, and in a closed
  room the game may add them again. A thick mountain roof can't be taken off. No `cellsLeft` means the work in
  that area is done. It doesn't mean a wall can go: roofs outside the area may hang on it, and they fall on whoever
  is below.
- **Stalled work:** ask why before changing priorities. `get_construction` gives each site a verdict
  (`building`, `ready`, `needsMaterial`, `materialUnusable`, `clearing`, `blocked`, `forbidden`, `noBuilder`).
  A pawn's right-click menu (`list_pawn_actions`) gives the game's reason a job is refused.

### Build

1. Find a spot: `check_placement` on a cell or rectangle, or the `buildSite` map layer.
2. Preview one large `place_blueprint` call: a perimeter (`shape` with `width` and `height`), its
   `openings`, a `Door` placement in each opening, interior partitions as lines (a line takes
   `openings` for its doors too), and `columns: true` once both interior sides are over 12. Up to 50 entries and 256 placements per call.
3. Check rejections, the material budget, columns and roof support. With `stages: true` the preview
   also lists the work room by room (walls, doors, roof, floor, furniture); a stage's `short` is what
   the colony lacks once the stages before it are supplied. Then submit the same call with
   `preview: false` and a `requestId`. A `stuff` given for a building made of no material, such
   as a campfire, is ignored and said in `notes` (`note` in `check_placement`).
4. Floors, roofs and smoothing: `place_floor`, `build_roof` and `smooth_walls`, previewed the same way. `set_area`
   takes a roof off (`noRoof`).
5. Follow progress with `advance_time` (`stopOn: ["built"]` and a `watch`) and `get_construction`.
   Check rooms with `get_environment`: a room with beds that has been opened to the outdoors shows
   `openToOutdoors: true` (it has merged with the outdoors, so it has no id).

The preview and the reply warn (`closesOnlyWayOut`) when the plan would shut something in: once it and
the blueprints already queued are built, a room, bed, person or stockpile has no way to walk to the rest
of the map. The row gives the size of the closed part, what is in it and the entry that closes it. Leave
an opening, plan a door, or place the rest of the plan that opens it before the walls are built. A
forbidden door doesn't count as a way out, and unexplored ground counts as closed.

To install a packed building or move a standing one, give a placement `thingId` instead of `def`:
`{"thingId": "Bed1234", "x": 40, "z": 52, "rotation": "east"}`. It is one order: a colonist packs the
building, carries it and sets it down, keeping its quality. It costs no material and needs no
research, and Construction or Hauling does the work (Growing for a tree). `find_things` lists packed
buildings, and `check_placement` with the `thingId` finds where one fits. Moving a building that carries
power warns with `cutsPower`. A second order for the same building replaces the first. `designate`
`cancel` with the returned blueprint `id` leaves the building where it is. `get_construction` lists the
move with `moves`: the building, whether it is packed, and where it is now.

Plan coolers and heaters before roofing, with a slot in an outer wall and clear ground on the exhaust
side. The preview warns when a cooler's cooled or exhaust cell is or will be impassable, since a
cooler does nothing until both are clear. `get_building` shows a cooler's rotation, cooled cell and exhaust cell, and
`set_target_temperature` sets its thermostat. Coolers need power: `place_blueprint` warns
(`noPowerConnection`) when no conduit is within 6 cells or the nearest one is on a grid with no
generator or battery, and `get_power` shows the cooler on the generator's grid, since a conduit that only touches diagonally doesn't connect. Never open an
outer wall during a heat wave or cold snap.

### Map orders and pawn orders

- `designate` forbids, unforbids, hauls, cuts, harvests, chops, mines, deconstructs, uninstalls or cancels, by
  thing IDs or by rectangles (optionally one def). Unexplored cells are never mined.
- `designate` also gives every other order of the Architect menu, and those the game shows on a selected thing, mods'
  included. `kind` is the order's name: `{"kind": "RemoveFloor", "rects": [{"x": 40, "z": 52, "width": 6, "height": 4}]}`.
  `search_defs` with `architect: "Floors"` lists the orders of that page under `orders`, and `architect: "Orders"` adds
  those shown only on a selected thing. Each row says what it `takes` (`rects`, `thingIds`), whether it `needs` a `color`,
  and in `reverse` what undoes it: `cancel` until it is done, and then the others named. `useInstead` names the tool to
  use for areas, zones, plans, roofs, and slaughtering or releasing animals.
  - An order on cells answers with counts, and with `refusals`: each reason, how many cells, and the first ten.
  - `RemoveFloor` takes up a laid floor. Take back a planned floor with `cancel`. To change a floor, lay the new one
    over it with `place_floor`: the builders take up the old one.
  - `RemoveFoundation` takes up a bridge, with any floor laid on it. `place_floor` with `def: "Bridge"` builds one.
  - `PaintFloor` and `PaintBuilding` need a `color`, such as `Structure_BlueSky`, and dye in stock. A floor marked to be
    painted can't be ordered bare until that is cancelled.
  - `Claim` acts at once. If the game makes the home area by itself, it grows around each claimed building.
  - `Strip`, and any other order here on things, passes over the colony's own people and animals, its guests and its
    prisoners in a rectangle, and counts them in `leftOut`. Name them by `thingIds`.
  - `Open` and `Adopt` take `thingIds` only. Adopting a baby that has no name yet brings a letter, given in `letters`:
    name the baby with `answer_letter` before it runs out.
  - `gameSays` has the game's own warnings, such as that nobody is set to hunt. A mod's order may open a window, which
    comes back in `dialogs`.
- `cancel` over rectangles also takes back orders on the cells themselves (floors to take up, smooth or paint) and counts
  those cells in `cells`. Leave out `defName` for that.
- Conduits, generators, batteries and power switches carry power to whatever is beyond them, and a
  generator does even while switched off. `designate` with `deconstruct`, `uninstall` or `DeconstructConduit` warns
  (`cutsPower`) when taking something down splits a grid or leaves other buildings with no power, only batteries, or too
  little, and lists them. The order is already given: lay a conduit around it before colonists get
  there, or `cancel` it.
- `order_pawn` orders one pawn: `equip`, `wear` (`queue` waits behind the current job like
  shift-click), `rescue`, and, drafted, `move`, `attack` and `tend`. `order_pawns` gives up to 20 and
  never sends two pawns for the same item. Its `refusals` names each pawn that did not get its order
  and the game's reason, such as a mech sent outside its mechanitor's range; pawns with the same
  reason share a row. `waiting` counts orders the game asks about first: answer the question in that
  order's `dialogs`. Draft with `set_pawn_drafted` first.
- `warnings` on an order (`order_pawn`, `order_pawns`, `choose_pawn_action`) means it takes the pawn
  within reach of a hostile turret, shooter, mortar or sleeper (`hostileInReach`), or close enough to
  wake one (`wakesHostiles`), at its target or on the way. It names the nearest three with their distance
  and range. The order is given all the same, so replace it if the pawn should not go. An awake shooter
  or a mortar is named only when the pawn was out of its reach before; under a mountain's roof is out of
  a mortar's.
- `waitsBehind` on an order means it has not started: it names the job in the way and why the game
  won't cut that job short. Drafting ends the job only when `reason` says so, and always drops the
  waiting order.
- To carry a downed pawn somewhere other than a bed: draft a carrier, choose **Carry** from
  `list_pawn_actions`, walk with `order_pawn` `move`, then press **Drop** with `use_gizmo`.
  `preview_rescue` shows which bed a normal rescue would use and its temperature, and in `joins` whether the
  patient would stay. Its `bleedOut`
  gives the patient's time to bleed out and the rescuer's walk to the patient and on to the bed;
  `rescueBeatsBleedOut: false` means send a doctor to tend in place first. The walk leaves out
  tending time.
- Before a fight, `preview_fight` plans where to stand. For each colonist (default: the drafted
  ones, or everyone able to fight if nobody is) it gives the weapon's `range`, `minRange` and `warmupSec`, and `outrangedBy`, the targets
  whose weapon reaches farther. Under `from`, the pawn's own cell and each candidate cell (`cells`,
  as `"x:z"`, up to 6) list one shot per target: `hitPercent` with cover, or the `reason` it can't
  be taken (`outOfRange`, `tooClose`, `noLineOfSight` with `blockedBy`, `apparelBlocks`,
  `noWeapon`, `incapable`). The chance counts cover, light, weather and blind smoke from every cell,
  and `smoke: true` marks a line that smoke crosses. A colonist with no ranged weapon has `melee`:
  the chance that a blow lands on each target after its dodge, wherever they meet.
- When something burns, `preview_fire` plans the answer. Colonists fight only fires in the home area,
  so a wildfire at the wall burns on until that ground is taken in: `homeArea.add` has the patches for
  `set_area` (`areaId: "home"`). `burningRooms` names who to get out first, and `firefighters.notReady`
  says why someone stays away (`drafted`, `inCeremony`, `firefightingOff`, `bedRest`, `allowedArea`,
  `downed`, `mentalBreak`). `include: ["firebreak"]` lists what grows near the walls to `cut`
  or `chopWood`; crops, healroot and berries are left out.
- A refused `attack` order adds the same reason to the game's label, with the numbers or the wall
  that blocks the line, and a `shot` row like `preview_fight`'s.

### Any window

`answer_dialog` works on any window the game or a mod draws, through what it draws.

- **Reading.** `options` has the buttons that stand alone, such as Accept. Each of `fields` is one line,
  with its `text` and its `controls`. A control has an `id` and `text`; other than a button it has a
  `kind`: `radio` or `tab` (`on`), `tick` (`value` on or off), `text`, `slider` (`min`, `max`) or `range`
  (`low~high`). `column` is the heading over a control in a table. Rows that are scrolled out are
  included. A long window gives its first lines and `omitted`; `get_dialog` reads all of it, a page at a
  time, and `search` narrows it.
- **Answering.** Give `page`, the control's id as `option`, and its `text`, exactly, as `label`. Add `set`
  for anything that is not a button. The press happens at once, as a click would, so check the label of
  a button that deletes. The reply has the new `page` and `changes`, `unchanged`, or `closed: true`; `notTaken` says when a box does not read as it was set.
  A window that changed since it was read is refused and must be read again.
- **Opening one.** Many open from a button or an order: loading pods or a portal, assembling a xenogerm, a
  color (`use_gizmo`), the styling station (`choose_pawn_action`; the window comes when the pawn gets
  there), and a letter with a window of its own (`answer_letter` with `open: true`).
- **Behind a tab.** `open_window` with `tab` opens a main tab. **Assign** leads to the apparel, food, drug and
  reading policies and to medical defaults, **Animals** to auto-slaughter, **Quests** to reward
  preferences, **Ideos** to reforming an ideoligion. With `mechanitorId` and `group` it opens that control
  group's recharge settings. It is refused while the player has a tab open, and unless every tool for
  running the colony is on. Close the tab with `cancel: true` when done.
- **Inspect tabs.** `open_window` with `inspect`, and `thingId`, `zoneId`, `worldObjectId` or `tile`, opens one of the
  tabs the game shows for it, a mod's own included. Without `inspect` the refusal lists them. `character`
  renames a colonist, renounces a title or banishes; `gear` takes off apparel and drops weapons and inventory,
  at home too; a pen marker has its animals and auto-cut, and a wind turbine its auto-cut; a fishing zone has
  `fishing`; transporters, portals, outfit stands, bookcases and gene banks have a contents tab to take things
  out by; caravans have needs, health and social; and a `tile` has `terrain`, with its growing period and
  movement difficulty.
  - It opens on the player's screen and never moves their camera. The thing must be on the map shown, and a
    world object or tile needs the world view; go there with `focus_camera` first. It is refused while the player has
    a tab open or is at the controls. If `focus_camera` opened a tab for viewers, close it with `inspect: "none"`.
  - `cancel: true` closes the tab and gives the player's selection back. If they select something else first, the
    tab is theirs and the dialog ends.
  - `betterTool` in the reply names a tool that does the same more directly: `set_bill` and `add_bill_to_workshop` for bills,
    `set_storage`, `set_operation`, `set_pawn_assignment` for prisoners, slaves and guests, `set_animal_training`,
    `order_caravan` for a caravan's gear and `drop_caravan_cargo` for its items.
- **Renaming.** `open_window` with `thingId` and `rename: true` opens the rename window of a mech, an animal, a pen
  marker, a shelf or its storage group, or a gravship's console; `answer_dialog` takes the new name in `names`.
- **Information card.** `open_window` with `thingId` and `card: true` opens the card of a thing in sight or a colony
  member anywhere. Its **Permits** tab is where a titled colonist spends permit points: press the tab, a permit, then
  **Accept permit**. It stops the clock until it is closed. To read stats only, use `get_info`.
- **When it can't be read.** `unread` gives the reason. RimWorld must be drawing: not minimized, and with
  nobody holding a key or mouse button in the game.

### Right-click menus and buttons

- `list_pawn_actions` lists the right-click menu a pawn gets on a thing or cell, as the game builds
  it, with disabled options and their reasons. `choose_pawn_action` picks one by its `revision` and
  option. This covers capturing, arresting, stripping, prioritizing a job and anything mods add.
- An option that goes on to ask for a target takes it as `aimId`, or `aimX` and `aimZ`, in the same
  `choose_pawn_action`. Those known to ask have `asksTarget: true`; any other option may too, and
  choosing it without an aim is refused with what it takes. The game checks the target and its reason
  is the refusal. To dress a patient in bed: `list_pawn_actions` for the doctor on the apparel, then
  choose **Force target to wear** with the patient's id as `aimId`. Sending a nociosphere or firing a
  rocketswarm launcher works the same way; read an option's `caution` first.
- `list_gizmos` lists the buttons a selected building or pawn shows. `use_gizmo` presses one: an
  action (repeat up to 20 times with `times`), a toggle, or one that asks for a target.
- **Targets are the same everywhere.** `choose_pawn_action`, `use_gizmo`, `answer_dialog` and
  `order_caravan` `press` all take them:
  - `aimId`, or `aimX` and `aimZ`: the first target. For hacking, sealing, activating, using an item or
    taking an outfit from a stand, that is the colonist who does it. For an ability, a mortar or a royal
    permit it is what or where.
  - `aim2Id`, or `aim2X` and `aim2Z`: the second, when the game asks again, such as whom a psychic lance
    hits after who uses it, or where a skip puts someone.
  - `aimWorldObjectId` or `aimTile`: a place on the world map.

  The game's own rules decide and their reason is the refusal. The reply's `targeting` has what was
  taken, with `then` for the second target and `gameSays` for any message. The player's camera, map and
  tool in hand stay as they were. A button that hands the mouse a tool, such as **Expand** under **Manage
  areas**, does nothing for an agent: the tool is put away again and `toolPutAway` names it.
- **Royal permits** start from the button on the titled pawn: `use_gizmo`, then `answer_dialog` with the
  permit and `aimX` and `aimZ` for where the troops, supplies, strike or shuttle should come.
- **What can't be undone** needs `irreversible: true`: the monolith past its first level, the obelisks,
  the golden cube, a nociosphere and the other void activations. The lists give the game's warning in
  `irreversible`, and the call without it is refused with the same text. A launch menu's options that
  attack, give the load away, or land at a site where that starts a war need it in `answer_dialog`.
- **Moving a building.** Its **Reinstall** button, or **Install** on the packed item, takes `aimX`,
  `aimZ` and `rotation`; colonists do the work.
- `set_building_toggle` sets one building's toggle by its `gizmo` and `revision` from `list_gizmos`;
  `set_building_toggles` sets one toggle by label, such as a power switch, on up to 50 buildings.
  `set_stepper` moves a +/- control to a target value.
- An option whose question comes later, such as [a call to a faction](#calling-a-faction), ends the next
  `advance_time` run with a dialog for `answer_dialog`.
- A button with a tool of its own, such as launching pods or choosing a bed's owner, is refused and
  names the tool. Piloting a gravship still needs the player. Mods' options run as your click would; they
  need **Mods' menu options and buttons** on.

### Production

`list_production` and `list_workshops` show bills and benches and whether each bill will run.
`get_workshop` and `get_bill` read one. `add_bill_to_workshop` adds a bill; `set_bill` updates or
deletes one. Cooking every crop leaves no raw food, and taming needs raw food.

Both take `worker`, the bill window's worker menu: `anyone`, `slaves` (Ideology), `mechs` or
`nonMechs` (a recipe a work mech can do), or one colonist's pawn id. A bill shows `worker`, and
`workerName` for a pawn, only when it is restricted. The game ignores the skill range of a bill given
to one pawn.

A workbench that does the work itself, such as a mech gestator, takes one bill at a time. A started
bill has `forming`: its `stage` (`gathering`, `preparing` waits for the mechanitor to start the next
cycle, `forming`, `formed` waits for the mechanitor to finish), cycles done and in all, and the time
left in the cycle. Deleting a bill whose new mech is in the gestator destroys the mech; the reply names it in
`destroyedMech`. The other bills there show the blocker `workbenchBusy`, and `wasteContainerFull`
means wastepacks have to be hauled out first. `noWorker` adds the game's own `reasons`, such as too
little bandwidth.

`get_building` lists what any building holds under `contents`: caskets, growth vats, biosculpter
pods, subcore scanners, gene extractors, gestators, transport pods, bookcases and a frame's
materials. `status` there is the inspector's text, with what it waits for and the time left.
### Surgery and other operations

`list_operations` with a `pawnId` reads that patient's Health tab: `booked` operations in order, and
`offered`, what the game lets you book now. A row's `parts` are the body parts it can be done on; pass
one's `part` number. `disabledReason` is the game's own, or says that a xenogerm or embryo is booked from
the item. An operation whose implant or drug isn't on the
map is not listed, as in game. `noOperations` says the game takes none on this pawn now, such as a guest
who can still walk. Without a `pawnId`, it lists every patient with something booked.

`successPercent` is the game's own chance for the best doctor who may do it, with the best medicine the
patient's care setting allows and the bed they are in now. It is left out when the operation can't fail.
`noDoctor` means nobody on their feet with Doctor work on has the skill and is willing. A booked row's
`missingIngredients` gives what is `needed` and `available`, counting only what isn't forbidden, can be
reached, and the care setting allows. `bedProblem` says when there is no bed to operate in.

`set_operation` with `action: "add"` books a `recipe` from an offered row; `remove`, `move`, `suspend`
and `resume` take a booked row's `id`. Drugs are operations too, which is how to give one to a patient
who can't get up. `preview: true` changes nothing. It gives the best `doctor`, `deathIfFailsPercent` (how
often a failed try kills) and the `warnings`:

| Warning | Meaning | Needs `accept` |
|---|---|---|
| `gameAsks` | the game's own Yes/No question, such as an implant a faction forbids | yes |
| `angersFaction` | the patient's faction will count it as harm | yes |
| `kills` | the patient dies | yes |
| `losesPart` | a natural body part is gone for good | yes |
| `cannotBeUndone` | a lasting change no operation takes back | yes |
| `ideologyObjects` | colonists' precepts give a bad thought for it | no |
| `noSkilledDoctor`, `noMedicalBed`, `noAnimalBed`, `medicineBarred` | it will wait until this is fixed | no |
| `cannotComplete` | the game will drop it, such as taking blood from someone who lost too much | no |

An add with a warning that needs `accept` is refused, with the warnings' text, until `accept: true`.
A xenogerm or embryo is implanted from the item, as in game: press its implant button with `use_gizmo` and
pick the patient with `answer_dialog`.

### Zones, storage and crops

`set_zone` creates, grows, shrinks, renames or deletes a stockpile or growing zone. `set_storage` sets
a stockpile's or shelf's priority and what it accepts. `set_growing_zone` chooses the crop and reports
why nothing grows (night rest, season, no grower). `list_zones`, `get_zone` and `list_resources` read
them. `assign_owner` assigns [beds, thrones and other owned buildings](#work-schedules-and-areas).

`set_zone` with `kind: "plan"` draws planning marks, which order nothing: they show the player where
something is meant to go. `list_zones` with `include: ["plans"]` lists the marks on the map, the
player's too, and their ids work with `get_zone` and `set_zone` (`add`, `remove`, `label`, `delete`).
A cell in another plan is refused, so an agent never paints over the player's marks by accident.
The game keeps each patch of touching cells as its own plan. When an edit leaves several, the reply's
`zone` is one of them and `alsoCreated` lists the others, each with its id and `cellCount`.

### Animals

`designate_animal` marks one animal to be hunted, tamed, slaughtered or released to the wild; wild people are tamed this way, since
they can't be recruited. A captured wild person's `get_pawn` prisoner block has `wildMan: true`
and `tameDesignated`. `set_animal_training` sets training flags. `get_building` reads a pen's
enclosure and nutrition.

The rest of the Animals tab is `set_pawn_assignment`: `master` with `masterId` (a colonist, or `none`),
`followDrafted`, `followFieldwork`, `animalDig` and `animalForage` with `enabled`, once the animal has learned
the skill, and `medicalCare` and `allowedArea` as for people. `autoSlaughter` sets how many of the animal's
species to keep, with `limits` such as `{"males": 1, "females": 6}`; -1 is no limit, and one left out
keeps its value. When animals would be slaughtered at once, the call is refused with their names until
`accept: true`. The refusal and the reply's `toSlaughter` name the first 20; `toSlaughterCount` counts
all that are marked. Sterilizing is an operation: `set_operation` with recipe `Sterilize`. `get_pawn` with
`include: ["assignments"]` shows an animal's settings under `animal`.

`get_pawn` or `list_pawns` with `include: ["animal"]` gives an animal's row in the Animals or Wildlife
tab. A tame one has its life stage, pregnancy, order, who it is bonded to, its master and whether it
follows. A wild one has the chance it takes revenge when hurt or when taming fails, and the handling
skill it needs.

### Mechs

`list_mech_groups` gives each mechanitor's bandwidth and control groups: the `group` number, its
`workMode` and its mechs, plus every `workModes` name the game has. `cannotControl` says why a
mechanitor can't change them now. `set_mech_group` sets a group's `workMode`, moves up to 50 mechs
into it with `mechIds`, or both; the reply gives `previousWorkMode` and `moved`. A caravan
takes the mechs named in its draft's `pawnIds`, whatever their work mode.

A mech low on energy has `notRecharging`: `why` names what stops it and `rechargers` counts those for its
kind by what stops each. `fullOfWastepacks` means that the packs have to be hauled out before the
recharger takes another mech. A `mechsNotCharging` danger lists the mechs that waiting will not help, and
`rechargersFull` the full rechargers, before any mech runs low.

### Research

`get_research` shows the current project, what blocks it, and a short row for each project that can
start now. `counts` says how many more are finished or locked: `availableOnly: false` lists them all,
and `detail: "normal"` adds prerequisites, benches and descriptions. `set_research_project` chooses one by
defName and reports blockers such as a missing bench. A project that cannot start yet is refused
with what it is missing: unfinished prerequisites, techprints, a research bench, a mechanitor, or
things to study. Add `researchDone` to `advance_time` to stop
when it finishes; the completion window then appears in `blockedBy`.

### Anomaly

`get_anomaly` reads the Anomaly expansion (it refuses when that isn't active). `monolith` has the
level, `next` with the entities the next level needs, and `canActivate` or the game's reason in
`cannotActivate`. `codex` names the entities discovered, out of how many. `platforms` lists each
holding platform on the map: its strength, what its entity needs (`contained`), the average days
between escape attempts, activity from 0 to 1, and `study`. The top-level `study` lists what else can
be studied. `include: ["studyNotes"]` adds the text of each one's Study notes tab. Studying is a right-click
order. To activate the monolith, read its button in `list_gizmos`,
whose `irreversible` says what the next level brings, then `use_gizmo` with the colonist as `aimId` and
`irreversible: true`. The last level also asks once more, in a dialog.

`set_pawn_assignment` sets what is done with an entity on a platform, by the entity's id: `containment` with
`mode` `MaintainOnly`, `Study`, `Release` or `Execute`, and `extractBioferrite` with `enabled`. Letting it loose or
killing it is refused until `accept: true`. `get_anomaly` shows each platform's `containmentMode`.

### Quests

`list_quests` lists quests as the Quests tab shows them, with whether each offer can be accepted, its
rewards and who can accept it. An accepted one has `timers`, the countdowns the tab draws, with the `ticks` left.
`respond_to_quest` accepts (with `reward` and `accepter` when needed), dismisses or restores one.

`get_pawn` finds a colonist lent to a faction by id: `away` gives `lentTo`, the quest and `returnsInTicks`.

### Ideology rituals

1. `list_ideoligions`, then `get_ideoligion` with `view: "rituals"` for role holders and rituals.
2. `preview_ritual` with a ritual precept ID and a target. For a role change, give `pawnId` and the
   role's `roleId` (`"none"` removes the role). Read `blockers` and the cast.
3. Choose the cast with `rolePawns` (such as `"speaker=Human285"`) and `spectatorIds`, or omit them
   for the game's choice.
4. `start_ritual` with the same arguments, a `requestId` and `expectedLoadId`. Advance time, then
   reread role holders to see whether it succeeded.

### Rituals from a button

Bestowing, psychic rituals, anima linking, childbirth, speeches and trials start from a button or a
right-click option on the pawn or building, with or without Ideology. So can an ideoligion's rituals.

1. `list_gizmos` on the bestower, invoker, ritual spot or pawn, then `use_gizmo`. Anima linking is a
   `list_pawn_actions` option of the colonist at the tree. Nothing starts yet: `dialogs` has the game's
   ritual window, kind `ritual`, and the clock waits while it is open.
2. Read its `fields`: each role's `pawns` and who `canFill` it, `spectators`, `notTakingPart`,
   `quality` with its factors, `outcomes` and `warnings`. What stops it is `begin`'s `disabledReason`.
3. To change the cast, `answer_dialog` with option `cast` and `rolePawns` (`"roleId=pawnId"`),
   `spectatorIds`, or both. The reply has the new page.
4. `answer_dialog` with option `begin` starts it, and `cancel: true` closes the window with nothing done.

Agents can't start a gravship launch. When the player starts one, it opens the same window, and agents can
answer it. Its checkboxes (visitors leave, animals board, mechs board) are on
when it opens and only the player can change them; `warnings` says what each one still on will do.

### Caravans

1. Plan home food, medicine and defense for while the party is away. `list_world` gives the
   destination's world object ID, used as `targetId` below, its `tilesFromHome`, and each faction's
   `goodwill` and `defeated`.
2. `get_caravan_candidates` with `view: "supplies"` gives transfer group IDs and counts.
3. `preview_caravan_draft` with `pawnIds`, `targetId` and `supplies`; check `accepted`, the carry
   limit and the outbound and return food estimates.
4. `commit_caravan_draft` with the same selection, `expectedLoadId`, `expectedRevision` and a
   `requestId`. The result is `packing`; follow `list_caravans` until the caravan forms.
5. Route with `preview_caravan_route` then `set_caravan_route` (`action: "enter"` with the home
   object's ID to return; `"attack"` against another faction's settlement; `"peaceTalks"` at a peace talks
   site, which settles the talks on arrival and sends a letter with the outcome; `"giveGifts"` to
   wait at a hostile settlement, then [give a gift](#gifts)).
6. Travel with `advance_time` and caravan stops: `caravanHungry`, `caravanImmobilized`,
   `caravanDepartureBlocked`, `caravanRouteEnded`, `caravanArrived`. Read the home map with
   `get_colony_status(mapId: …)` meanwhile. `caravanArrived` also stops when the colony's pods or shuttle land.

Attacking a settlement whose faction is not hostile starts a war when the caravan arrives. The preview
then has `war`: the faction, `goodwillNow`, `goodwillAfter` (an estimate) and the game's own warning.
`set_caravan_route` refuses the order until it has `declareWar: true`. The same goes for `visitSite` at
a site where the game counts entering as an attack on its faction, though the game itself doesn't ask.

To found another colony:

1. `preview_caravan_route` with `action: "settle"` and a `tile` (left out, the tile the caravan is on)
   gives `accepted` or the game's `reason`, the `site`'s biome, hilliness and growing days, and the
   game's `warnings`, such as goodwill lost to near factions. When the tile won't do, `canSettleNearby`
   has up to five tiles within three steps that will. The game's limit on colonies is a setting in its
   own options.
2. `set_caravan_route` with `action: "travel"` and the `tile`, then `advance_time` until
   `caravanArrived`.
3. `settle_caravan` with `confirm: true` and a `requestId`. It is an [operation](#operations): the game
   builds a map, and the result has the new colony's `mapId`. The caravan ends there.
An overweight caravan (`massUsed` over `massCapacity`) can't move, and a lighter one is faster.
`list_caravans` with `include: ["inventory"]` lists its cargo, heaviest first, and
`drop_caravan_cargo` drops some by `thing` and `count`. **The game destroys what is dropped.** Without
`destroy: true` the tool only says what would be lost and the load after. Wastepacks also pollute the
tile and cost goodwill with the faction of a settlement near it, which can turn hostile.

`order_caravan` gives a caravan its other orders: `pause` and `resume`, `stop`, `merge` with
`caravanIds` on the same tile, and `split` with the `pawnIds` who leave and the cargo they take in
`lines`. `press` presses one of the buttons the caravan shows where it is now, by its label
(`button`): `list_caravans` with `include: ["buttons"]` lists them, with what each costs in its
`description`. This is how to **hand over goods a settlement asked for** (a trade request quest) once
the caravan has visited it, make camp, refuel its shuttle from the cargo, or call royal aid to the
caravan. One that asks where on the world map takes `aimTile` or `aimWorldObjectId`. A question that
follows, such as the one before goods are handed over, waits for `answer_dialog`.

`order_caravan` `equip` gives a weapon or apparel to a member: `pawnId`, and `thing`, the item's id from
`list_caravans` with `include: ["gear", "inventory"]`, whether it is cargo or on someone else. What it
replaces goes to the cargo, and so does what `unequip` takes off. To leave someone behind,
`set_pawn_assignment` `banish` works on any member of a caravan, and on a free colonist on a map. It is
refused with the game's own question (what they take along, who will mind, whether they are left to
die) until `accept: true`. It can't be undone.

`list_caravans` gives each caravan's `travel`: `tilesPerDay`, `visibility` (higher draws more
ambushes), and what it `forages` a day.

After an encounter, preview and commit a draft on the encounter map to reform. The game blocks
reforming while threats remain.

### Calling a faction

1. `list_pawn_actions` for a pawn who can talk, with the comms console as `targetId`, lists each faction
   with its goodwill, or why the console can't be used. `choose_pawn_action` sends the pawn there.
2. `advance_time`. The game opens the conversation when the pawn arrives, which stops the clock and ends
   the run; the reply's blocking window has the dialog, and `get_game_context` shows it again.
3. `answer_dialog` with the dialog's `page` and an option. Each option says what it costs in goodwill, or
   why it is closed. Every answer turns the page, so read the new one from the reply.
4. End with **(Disconnect)**. The clock stays stopped until then.

Summoning a mech boss is an option on the same console and asks its question at once. A call to a ship in
orbit opens the trade window when the pawn arrives: deal with `commit_trade`, which closes it. The call
isn't needed, as `preview_trade` and `commit_trade` reach the ship without it.

### Transport pods and shuttles

1. `preview_launch` lists the pods and shuttles on the map: `state` (`empty`, `loading`, `loaded`), mass,
   `fuel`, `rangeTiles` (left out when there is no limit), and `cannotLoad` or `cannotLaunch` with why.
2. `preview_launch` with `podIds` and `view` `pawns` or `supplies` gives what can go aboard. Pods next to
   each other can be one group; a shuttle goes alone.
3. `preview_launch` with `podIds`, `pawnIds` and `supplies` checks the load: `accepted` or `blockedBy`,
   and mass against capacity. Add `targetId` or `tile` for the distance, range and fuel of the flight.
4. `commit_launch` with `action: "load"` and the same selection. The load is exactly what is named.
   Colonists carry it aboard and walk in as time passes; `stillToLoad` empties as they do. Pods already
   loading or loaded take no second load (`cannotLoad`): use `action: "cancel"`, then load everything again.
5. `preview_launch` with `podIds` and the target again: `flight.arrivals` has the game's choices there. One
   with `needsCell` takes `x` and `z` on that map. One with `war` or `loses` can't be taken back.
6. `commit_launch` with `action: "launch"`, the target, and `arrival` copied from the preview. A question
   the game asks first comes back in `dialogs` for `answer_dialog`.

A launch is refused until it has `leaveBehind: true` when something is still to load, `declareWar: true` for
an arrival with `war`, and `loseContents: true` for one with `loses`: everything lost at a tile where nobody
can form a caravan, or people who would go with a gift. `action: "cancel"` puts the load back out. A
quest's shuttle can be loaded here, but the colony doesn't choose where it goes. Load the people it came for, and first
anyone else the quest's letter lets aboard (on Royal Ascent, your colonists: without them the ending is lost). Then press
its **Send** button (`use_gizmo`) if it has one; some leave by themselves once everyone they need is aboard. Anyone aboard
for more than a day is put out again. One called with a royal permit goes where you send it: it is listed with the rest,
burns no fuel and flies only so far.

A caravan that travels with a shuttle flies on with `caravanId` instead of `podIds`: `preview_launch` for
its fuel, range and the arrivals at a target, then `commit_launch` `launch`. Everything the caravan has
goes along.

### Trading

Trading uses the game's own trade deal without opening the trade window: the same tradeables,
prices and silver as the window shows. When the window is open already, the tools trade in it.

1. `preview_trade` without `traderId` lists who the colony can trade with: ships in orbit over the
   map (`PassingShip_N`), trader pawns on the map (their pawn id), and settlements a colony caravan
   is visiting (`WorldObject_N`). `blockedBy` says what stops each: a ship needs a powered comms
   console and a powered orbital trade beacon.
2. `preview_trade` with a `traderId` gives the negotiator, each side's silver, and the tradeables
   (page with `limit` and `cursor`, filter with `query`): `id`, `def`, `colonyCount`, `traderCount`,
   `buyPrice` and `sellPrice` each, and `willTrade`. The negotiator is the best able colonist by
   trade price improvement, or `negotiatorId`, checked as the game's menus check: social not
   disabled, able to talk and reach a powered console for a ship, able to reach a trader pawn.
3. `commit_trade` with the `traderId`, `lines` of `thing` (a `def`, or an `id` when several rows
   share a def) and `count` (positive buys, negative sells), `expectedLoadId` and a `requestId`.
   Each line is checked as the window would; the whole deal is refused unless both sides can pay.
   The reply lists what changed hands, silver before and after, and where goods land.

The negotiator does not walk to the console or trader; the trade happens at once. Goods bought from
a ship arrive by drop pod near the trade beacons, and goods sold must be beside a powered beacon. A
trader pawn's goods are placed beside it; a caravan's go into its inventory.

A caravan met on the road asks a question first. Answer **Trade** with `answer_dialog`: the game opens
its trade window over the question. `preview_trade` then lists the met caravan with `windowOpen: true`,
and `commit_trade` trades and closes the window. To leave without trading, close the window with
`answer_dialog`. Either way the question is back: trade again, or answer **Move on** to free the clock.
The same works for a trade window opened any other way. While one is open, only its trader can be
traded with, and its negotiator is the one the game chose.

Traders that pay royal favor (honor), such as the Empire's tribute collector, show `pays:
"royalFavor"`. They only buy, so counts are negative and prices are favor each. The favor goes to the
negotiator for good, so `commit_trade` needs `negotiatorId`, and the reply's `royalFavor` says who got
how much. Favor is rounded down; goods worth less than 1 are refused.

#### Gifts

A gift raises goodwill with the trader's faction. It goes to a trader pawn, a ship or a settlement a
caravan is visiting, or to a hostile settlement a caravan waits at.

1. `preview_trade` with `gift: true` lists who can be given to and what blocks each. With a
   `traderId` it gives the faction's `standing` and the `giveable` rows, silver included:
   `colonyCount`, `valueEach` and `willTake`.
2. `commit_trade` with `gift: true` and the same fields as a trade. Every `count` is positive. The
   reply lists what was given, `goodwillBefore` and the new `standing`.

The game gives about 1 goodwill per 40 silver of value, and less as goodwill rises, down to a quarter
of that from 75. A gift is refused when it is worth less than 1 goodwill, when goodwill is already
100, when it can't rise now (a quest, or an attack on their settlement), and for a permanent enemy or
a trader with no faction to please.

### Saves, loads and leaving

- `list_saves` lists saves, newest first, with whether their mods match. It works at the main menu.
- `save_game` succeeds only once the file is verified complete. Treat `failed` or `unverified` as no
  save. Use a new name each time unless you mean `overwrite`. A save name (`name` or `saveFirst`)
  is at most 40 characters, the game's own limit, without `\ / : * ? " < > |`.
- `load_game` and `leave_game` need `saveFirst` (a save name) or `discardUnsaved: true` when a colony
  is loaded. If the save's version or mods differ, the operation waits (`awaitingConfirmation`)
  for the player, or for `answer_confirmation` with **Unattended game setup** on.
- Commitment-mode games save to their own slot, as in game.

### New games

`start_setup` opens the game's new-colony screens from a scenario. Then, in order:
`set_setup_storyteller`, `generate_world`, `find_starting_sites` and `choose_starting_site`,
`set_setup_ideoligion` (and `edit_setup_ideoligion` for a custom one), `set_starting_pawns`, and
`start_game`. `get_setup` shows the current screen and its `revision`; the setup steps take it as
`expectedRevision` and are refused if the player changed the setup since. `find_starting_sites` is a
read, in the Observe group. `setup_back` goes back a screen and
`cancel_setup` abandons it. The player approves the start in game unless **Unattended game setup** is
on; only then can agents answer setup questions with `answer_confirmation`. `list_scenarios` and
`preview_scenario` show what each scenario starts with. `generate_world` takes `coverage` 5, 30, 50 or
100; 5 is a small planet the game itself offers only in development mode.

### Reference and diagnostics

- `search_defs` and `get_def` read loaded definitions, mods' included. `get_info` reads info-card
  stats for a def or a live thing; `include: ["explanations"]` adds the game's stat reports.
- `search_defs` with `architect: "Furniture"` lists what that category of the Architect menu offers to
  build now, each with its fixed `cost`, and `material` for how much of a material of choice, and the page's orders for
  `designate` in `orders`. `variants`
  names the versions the colony's ideoligions have as their own; `place_blueprint` takes one by `ideoligion`.
- `export_reference` writes the building catalog, the research tree with what each project unlocks,
  setup lists, trait degrees, work types and xenotypes as JSON under the game's save-data folder.
- `spawn_test_incident` fires an orbital trader, trader caravan, raid, kidnapping raid, fire or solar
  flare now, any other incident by its `incidentDef` (on the map or on a caravan), or a mental break
  or a bleeding wound on one pawn, for setting up a test on a disposable save. It can also put in a
  building or stack, a colonist, a quest, a birthday, honor, a title, a need level or a health condition. It needs **Test incidents** on the Safety
  tab and the game's development mode, and answers the new letter ids and, for a ship, its
  `traderId`.
- `list_mods`, `get_mod` and `get_game_log` help when something misbehaves. `get_game_settings` and
  `set_game_settings` read and change storyteller, difficulty and options.
- For the exact rule behind a behaviour, read the game's source with RimSage. See
  [source research](source-research.md).

### What people say and do

`get_colony_log` reads the social and combat entries the Log tab shows, for the whole colony, as the
game words them. Keep the reply's `cursor` and pass it as `since` next time: entries come oldest first,
and `more: true` means read again at once. `incomplete: true` means the game dropped some before you
read them, since it keeps only 150 social entries. Misses and similar small combat entries are counted
in `minorHidden`; `showAll: true` lists them. For one pawn, use `get_pawn` with `include: ["log"]`.

`get_pawn` with `include: ["bio"]` gives who someone is: title, royal title, xenotype and genes,
certainty, abilities, inspiration, a child's growth tier, and life records such as kills. With Royalty
it has `royalty`: honor, the next title and its price, the heir, and what the title demands of the throne
room and bedroom, met or not. For the colony's own people it also gives permits, with what is left of
their cooldown, and unspent permit points; the game doesn't show a visitor's. It also answers for the
members of the colony's caravans and for anyone being carried; `away` says where they are.

For someone dead, `get_pawn` takes their id or the corpse's, and says where the body lies. `include`
`health` (as it was at death), `skills`, `gear`, `relations`, `bio` or `log` for what the corpse's own
tabs show. What is in a casket nobody has opened stays unknown, as it is to the player:
`get_building` gives `contents.unknown`.

### Camera and screen

`get_screen` reads what the player and any viewers see now. `view` is `map`, `world` or `menu`. On the
map it gives the `center` cell and its `room` (with `roomStats` at `detail: "normal"`), the `zoom`, the `visible` rectangle, `counts` of pawns by
role, up to 30 `pawns` (the colony's people first), `fires` and human `corpses`. In the world view it
gives the `objects` in view. `selected`, `inspectTabs` and `inspectTab` describe the selection and its
panes, `mainTab` the tab open along the bottom, and `windows` anything open over the game.
`player.movedCameraSecondsAgo` tells an empty view the player chose from one nobody did. Things under
fog are left out, as they are for the player. `include: ["readouts"]` adds the readouts at the edge of
the map as the player reads them: date, hour, season, weather, outdoor temperature, conditions, a raid
countdown and the alerts.

`focus_camera` moves the camera to a pawn, building, item or cell, panning or cutting, at one of the
game's zoom levels. For a few seconds after the player moves the camera, agent moves wait (`held`,
with `retryAfterSeconds`). It never changes the colony.

`inspect` selects the target and opens one of its tabs. Tabs go by the game's own names, such as
`needs`, `log`, `bills` or `storage`, or by the label drawn on them (`bio`). The reply's `inspect` is
the tab now open; when the one asked for isn't shown, `inspectTabs` lists those that are. Use a zone's
id as `targetId` to show a stockpile's storage tab, and `worldObjectId` to show a caravan or settlement
in the world view.

`follow_camera` keeps the camera on what moves: `targetIds` for one pawn or a group on one map, shown
whole unless you give `zoom`, or `worldObjectId` for a caravan. It goes on after the reply. It ends when
the target is gone or out of sight, you send `stop: true`, `focus_camera` looks at something else, or
the player pans, zooms or changes the view; the player then has the camera for the usual few seconds.
`get_screen` gives `follow`, with `reason` once it has ended. A pawn who is carried or dies is followed
as its carrier or corpse.

`play_tour` shows a list of `shots` one after another and returns at once. A shot takes what
`focus_camera` takes, with `hold` (seconds to stay once the camera is there, 5 by default) and an
optional `caption`. A pawn or a caravan is followed while it is held, and a target gone by its turn is
passed over and listed in `skipped`. A cell without `mapId` is on the map shown when the tour starts,
whatever map an earlier shot opens. Call it with no arguments to read the shot that is on, the seconds
left, or how the last tour ended; `get_screen` gives the same as `tour`. `stop: true` ends it. So does
the player, the moment they pan, zoom or change the view, and so does any other camera call.

`set_caption` shows viewers a line of `text` as a subtitle over the game, under the agent's name, for
`seconds` (20 by default). A new line replaces that agent's last, and `clear: true` takes it away. It
is for the stream only: use `tell_player` for what the player must see. Captions are drawn with the
RimMCP button, so with the button hidden or agent messages off the reply has `done: false` and why.

`hide_interface` clears the screen for a clean shot, 10 seconds by default and 60 at most. The
interface comes back when the time is up, when the player presses a key or clicks, and when a window
needs an answer; `show: true` brings it back at once. It is refused while a window is waiting, and
leaves the player's own screenshot mode alone.

`show_pawn_card` opens a small card about one person at the top left: portrait, mood, worst injury,
weapon and strongest tie, kept up to date while it is open. It closes after `seconds` (15 by default),
when another is shown, or with `hide: true`. It never pauses the game.

## Several agents at once

Run one proxy per agent against the same game. Set on each proxy:

| Variable | Effect |
| --- | --- |
| `RIMCP_ROLE` | An activity label shown in the Agent log, such as `main` or `scribe`. Known roles get startup guidance. |
| `RIMCP_TOOL_GROUPS` | Comma-separated group IDs this agent may use. |
| `RIMCP_TOOLS` | Comma-separated exact tool names, added to the groups. |
| `RIMCP_ACCESS_POLL_SECONDS` | How often, in seconds, the proxy checks the game's **Access** settings and tells the client its tool list changed. Default 5; 0 stops checking. It must be a whole number of seconds. |

An unknown group or tool name stops the proxy at startup, as does a role that isn't 1–32 letters,
digits, underscores or hyphens. `RIMCP_URL` and `RIMCP_TOKEN` (from **Copy MCP config**) tell each
proxy where the bridge is. A call outside the proxy's scope is refused before it
reaches the game.

One agent, **main**, owns the clock, dialogs and saves. Others read from main's evidence and change
the game only for assigned actions. Pass the load ID, map ID and evidence ticks with every
assignment and report. [Role connections](roles.md) has suggested scopes for each role and
client configuration examples; the [agent kit](../RiMCP/Agents/README.md) has ready-made instructions for main
and each helper; the [getting-started guide](getting-started.md#keep-the-game-moving)
describes each role's duties.

## Troubleshooting

| Symptom | Check |
| --- | --- |
| Tools missing from the client | The tool's group or the tool is off on the **Access** tab, or the proxy's `RIMCP_TOOL_GROUPS`/`RIMCP_TOOLS` leaves it out. Restart the client session after changing a proxy's settings. |
| Calls time out, or return 503 or 504 | The game is unfocused without **Run in background**, it is mid-load or mid-save, or a long `waitSeconds` exceeds the client's timeout. |
| "another save was loaded" | Read `get_game_context` for the new `loadId`; recheck evidence before acting. |
| `advance_time` returns at once | A blocking window is open (`blockedBy`), or a run is already going (`get_advance`). |
| A dialog answer is refused | The player answered, or the page changed. Read the dialog again. |
| A reply has `truncated: true` | Follow `nextCursor`, or retry with a larger `maxBytes`, less detail or fewer fields. |
| Wrong build under test | Compare `get_game_context` `data.build.modSha256` with the DLL and check `proxyVersion`. |
| A mod's button is refused with 403 | Turn on **Mods' menu options and buttons** on the Safety tab. |
| An order has `waitsBehind` | The pawn is in a job the player can't interrupt; `reason` says why, and the order starts when it ends. |

For changes to RimMCP itself, see [Building from source](../README.md#building-from-source).
