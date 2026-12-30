# Changelog

All notable changes to this project are documented in this file.

## [Unreleased]

### Changed

- `assign_owner` answers with `ownership`, as `list_buildings` and `get_building` give it: `owners` as `{id, name}`, `slots` and `freeSlots`. It had `owners` and `slots` at the top of its reply, with longer owner rows. `unassigned` lists `{id, name}` too.
- For programs that call the bridge directly: a command whose JSON body has a key the tool doesn't take is refused with 400, naming the key and those it takes. It used to be ignored, so a misspelled `preview` could make the change. An array as the body is refused too. The helper already refused such arguments, so MCP clients see no difference.
- `designate_animal` asks the game's own Hunt, Tame, Slaughter and Release tools whether an animal can be marked, so it follows what an update or a mod changes there. The game's reason is given when it has one. An animal that already has the mark answers unchanged, without asking for `accept` again.

### Fixed

- Helpers running side by side no longer risk sharing an id in the agent log: a helper's id there is eight characters, up from four.
- Calls that wait for the game, such as `advance_time` and anything with `waitSeconds`, no longer hold a thread each. With many waiting at once, other calls could be answered seconds late.
- `set_game_settings` takes `expectedLoadId`, as its schema says. It refused it as an unknown setting.
- A token made with **Regenerate token** counts at once, on every thread that checks one.
- `designate_animal` says so when an animal can't be tamed because it has scaria. It said only that it can't be tamed.

## [2.2.0] - 2026-12-26

### For players

- **An agent kit** comes with the mod, in its `Agents` folder: rules of play, a skill for starting, checking on and stopping a colony, a skill for connecting a client, and five helpers (steward, tactician, land advisor, researcher and scribe). In Claude Code it is a plugin: `/plugin marketplace add silentpickle/rimcp`.
- The first version with a ready-to-use zip, with helpers for Windows, Linux and both kinds of Mac.
- The README starts with installing and connecting. [Examples](docs/examples.md) and [forking and contributing](docs/CONTRIBUTING.md) have pages of their own.

### Added

- `designate` takes any order the Architect menu or a selected thing offers, a mod's included, by its class name: `RemoveFloor`, `RemoveFoundation` (bridges), `SmoothSurface`, `PaintFloor` and `PaintBuilding` (with `color`), `RemovePaint`, `Claim`, `Strip`, `Open`, `Hunt`, `Tame`, `MineVein`, `EjectFuel`, `ExtractTree` and more. Orders on cells answer with counts and the refusals grouped by reason.
- `search_defs` with `architect` lists each page's orders under `orders`: what each takes, whether it needs a color, what undoes it, and which tool to use instead where another one gives it. The Orders page adds the orders the game shows only on a selected thing.
- `designate` gives the game's own warnings for these orders in `gameSays`, such as that nobody is set to hunt, and any letter they bring in `letters`.
- `place_floor` builds bridges, and any other ground the Architect menu lays: `def: "Bridge"`. `designate` `RemoveFoundation` takes one up.
- `set_area` paints every area the game has. `areaId` takes `home`, `buildRoof`, `noRoof`, `snowClear` (sand too) and `pollutionClear`, beside the ids of allowed areas. `noRoof` takes roofs off and keeps the place open; removing cells from `buildRoof` stops the roofing. A cell added to one roof area leaves the other, and `takenFrom` counts those.
- `list_zones` gives each of the game's areas its `areaId`, the name `set_area` takes, and `cellsLeft`: explored cells still to roof, unroof or clear. `set_area` answers with `cellsLeft` too, and `get_zone` finds an area by its name.
- `list_pawns` and `get_pawn` give `stay` for anyone here only for a quest: `as` (`lodger`, `helper`, `heldForQuest` or `questGuest`), the `faction` they belong to, the `quest`, what `ends` the stay (`guestsDepart`, `shuttleArrives`, `shuttleLeaves`, `questEnds` or `leaving`), `ticks` when the game tells the player how long, and `minMood` when the quest fails if their mood stays under it. `filter: "staying"` lists them all; their `role` is unchanged.
- `list_pawns`, `get_pawn` and `preview_rescue` give `joins` for an outsider: whether they would join `ifHelped`, `ifTalkedTo`, `ifRescued`, `ifRecruited` (with the game's reason in `because` when not), `ifTamed`, `ifFreed` or `ifAdopted`, each `yes`, `maybe` or `no`, and `captureAngers` when taking them makes an enemy of their faction. Someone held or visiting for a quest has none.
- `list_quests` gives an accepted quest's `timers`: the countdowns the Quests tab draws, with `ticks`, and `urgent` when the quest runs out with one.
- `get_pawn` finds a colonist lent to a faction: who they are, and `away` with `lentTo`, the quest and `returnsInTicks`.
- `list_buildings` and `get_building` tell who owns a bed, throne, grave, meditation spot, deathrest casket or a mod's owned building (`ownership`: owners, slots, free slots), and who a bed is for (`bed`: colonist, slave, prisoner or animal, medical, for babies, who lies in it, and how many more would lie down there without an order).
- `list_buildings` takes `freeFor`: a kind of sleeper (`colonist`, `slave`, `prisoner`, `baby`, `animal`, `patient`) or a pawn's id. It lists only places with room. For a pawn, each row says whether it is already theirs, `assign_owner` can give it, they would use it by themselves, or a downed enemy could be put there once captured, and what is wrong with it, such as being outside their allowed area.
- `get_pawn` and `list_pawns` give `owns`: the ids of a pawn's bed, throne, grave, meditation spot and deathrest casket. `list_pawns` with `fields: ["id","name","owns"]` shows who has no bed.
- `advance_time` stop `cutOff`: a colonist has no way to any food, is shut in away from the others, or is hungry while an order keeps them from food. **On by default**, once each time someone's level becomes major.
- `get_environment` gives each closed room `bounds`, the cells inside it, so other reads can be aimed at the room. Its walls and doors stand one cell outside.
- `list_buildings` and `get_building` say whether a door is `open` and `heldOpen`, at `detail: "normal"` or by `fields`.
- `clear_notifications` (Decisions) clears the player's screen in one call: every letter that asks nothing, and the learning helper's lessons on show, marked learned. Letters that wait for an answer stay and are listed. `keepHours` leaves recent letters, `what` picks one kind, and `preview` only counts.
- An `uncomfortableBeds` danger names whose bed is hotter or colder than they sleep well in, by the game's own rule, and `indoorCoolers`, the running coolers that blow their heat into a closed room.
- `preview_fire` (Observe) plans the answer to a fire: its `stage` (`inside`, `atBase`, `near` or `far`), how fast the fires grow, the rooms on fire with the people in them, the patches to add to the home area so colonists fight what burns at the base, who can fight it and what keeps the others from it, and with `include: ["firebreak"]`, the plants to cut in front of the walls. It reports; what to do is up to whoever plays.
- A `fuelShort` danger names a fuel the map no longer has enough of, how many days until the first thing that burns all day goes out, and the stoves, lamps and generators that go out soonest. Major once something stands empty with none left.
- A `leftDrafted` danger names colonists who stand drafted, hungriest first, when no active hostile is on the map.
- Insect cocoons, as a wastepack infestation leaves, are a `hostileSite`, and an order that goes near them warns with `wakesHostiles`. Every site has `wakesWithin`, how close someone may come before it wakes.
- `preview_fire` lists people held by a ritual under `notReady` as `inCeremony`: they don't fight fires or take orders until it ends.
- `advance_time` stops `fireNear` (a wildfire within 35 cells of a colony building) and `fireInside` (in a room or wall). **On by default**, once each per blaze, beside `homeFire`.

- **What a player sees at a glance**, in `list_threats` `dangers` (`get_colony_status` has the same rows without the names):
  - `hostilesPresent` and `animalThreats` name each group with its `cellsFromBase`, `stage` and `trend` (`closing`, `holding` or `leaving`), and are extreme once one is in a colony room.
  - `illness`: whether immunity or death comes first at today's pace, in days, for each ill person.
  - `inMentalBreak`: who is in a mental break now, and whether it is a violent one.
  - `cutOff` names each colonist on a home map who can't get to food, a bed or the way out. `cannotReach` says why for each (`outsideAllowedArea`, `forbidden`, `forbiddenDoor`, `foodPolicy`, `lockedDoor` or `unreachable`), and `thing` names the food, bed or door that an order would open. It is minor or major by what happens next.
  - `downedCorePawns`, `hungryPawns` and `unsafeTemperature` name the people, with whether they lie in a bed and how far from the base, their food, or the temperature where they stand.
  - A `hostileSite` has `inReach`: the colonists its awake turrets can hit where they stand.
- `get_turn_digest` has `onScreen`, the game's own urgent alerts and conditions as the player reads them, and `risks.closest`, the threat nearest the base. When the digest is too long, `risks` is now among the last sections to go.
- `advance_time` stop `hostilesNear`: hostiles, manhunters or hunting predators already on the map come within 35 cells of a colony building. **On by default**, once for each group.

### Changed

- `designate`: `kind` is no longer a closed list. A missing one is refused with how to list the orders, and an unknown one with the names on offer now. An order that belongs to another tool is refused with how to ask that tool.
- In a rectangle, the menu's orders on things pass over the colony's own people and animals, its guests and its prisoners, and count them in `leftOut`; name them by `thingIds`. `Open` and `Adopt` take `thingIds` only.
- A button that hands over an order's tool is refused with the tool that gives that order, such as `set_zone` for a zone's Expand button.
- The `area` layer of `get_map_view` draws a letter for the kind of area (`N` no roof, `B` build roof, `p` pollution, `s` snow, `h` home, `a` allowed, `o` from a mod) instead of one `+`. With `as: "cells"` it lists areas by the names `set_area` takes.
- `set_area` refuses `buildRoof` and `noRoof` while `build_roof` is off in RimMCP's settings.
- `set_area`'s "Area not found" lists the names it takes.
- `order_pawn` `rescue` and `preview_rescue` say so when the game offers **Offer help** or **Free prisoner** in place of Rescue, and name the tools that choose it. Someone waiting to be helped no longer counts as rescued because they lie in a bed.
- `assign_owner` refuses with who the building really takes: titled colonists for a throne, colonists and dead colonists for a grave, and whoever its window lists for a mod's building.
- `get_map_view` layer `room` gives, as its exact value, the room id that `get_environment` gives and `area.room` takes, instead of the game's own number. It is null outdoors and in doorways.
- The `homeFire` stop covers a fire within 10 cells of a colony building too, not only one in the home area.
- The `fires` danger covers a fire inside the base (extreme), at it or in the home area (major), near it (minor, major while it grows) and one growing far away (minor), with its worst blazes and the `change` over the last hours. Until now only fires in the home area counted.
- `get_environment` blazes have a `stage`, and the 8 worst are listed instead of 20, so a wildfire no longer pushes `hazards` out of a default reply.
- With **Unattended game setup** on, agents answer the game's question about a save made with other mods or on another version, with `answer_confirmation`. Until now `load_game` waited for the player.

### Fixed

- `preview_launch`, `preview_caravan_draft`, and `set_operation` and `clear_notifications` with `preview: true` work in a Multiplayer session and while a save is held, as other previews do. They were refused as changes.
- `list_work` with `suggestions` counts every active job as covered while manual priorities are off. It called work uncovered that colonists already did.
- `get_screen` keeps ghouls, mechs and entities ahead of wild animals when more creatures are in view than it lists.
- `get_colony_status` lists in `recentEvents` only the letters the player sees, without the game's text markup.
- A `save_game`, `advance_time` or other call that waited and then met a full request queue keeps its `operationId` or `runId` instead of answering that RimMCP is busy.
- A read refuses `limit`, `cursor` and `idsOnly` when it has no pages or IDs-only form. It used to ignore them and answer in full.
- **Read only** access never includes `spawn_test_incident`, even with **Test incidents** on.
- `set_building_toggles` gives the new building's `on` when a mod replaces the one it pressed, whatever case the toggle's label was given in.
- Closing a game no longer logs an error from RimMCP's fire and threat watches.
- When a mod's code fails while a value is read, the reply still leaves the value out, and the game log now says why, once.
- `designate` `cancel` over rectangles takes back orders kept on cells: floors to take up, smooth or paint, and mining on unexplored rock. Before, an agent could order them and not take them back. `cells` counts them.
- `place_blueprint` with `stages: true` no longer counts cells the player keeps open (the no-roof area) as roofing left.
- A prisoner's `resistance` and `will` read as the Prisoner tab shows them: no resistance for someone loyal or wild, at least 0.1 while any is left, and `will` only with Ideology and never for a wild person.
- `fields` takes `prisoner` and `slave`, which were on every row but refused by name.
- `assign_owner` said a pawn had moved from their bed when they were given a throne, grave, meditation spot or deathrest casket, though they still owned the bed.
- `assign_owner` answered "Pawn not found." for people a building does take: a titled colonist on another map or in a caravan for a throne, and a dead colonist for a grave.
- `build_roof` over cells kept open (the no-roof area) takes every cell in reach of a wall in one call, and its preview says so. Both refused the cells away from the wall.
- `cutOff` no longer names the wrong people when more colonists are shut in than are outside.
- A building an ideoligion has as its own, such as an altar or a named ideogram, is placed as that one. RimMCP placed the plain version, which never counted for the believers, so their "desired" alert could not be answered. `place_blueprint` takes `ideoligion` to say whose; `search_defs` with `architect` lists the `variants`.
- `commit_trade` takes a packed building, such as a sculpture, by the id `preview_trade` gives. When several of one kind were on sale, none could be bought.
- A death letter no longer counts as waiting for an answer: its **Read more** only shows the body's log. It was listed under `letters: "waiting"` and stopped `advance_time` as a `choiceLetter`.
- `list_threats` keeps every danger when `maxBytes` is small. The least severe give up their examples first; before, the whole `dangers` list was dropped.
- `get_map_view` shows a burning cell as `!`. It used to look like an item.
- `play_tour` says why it refuses a shot that only closes a tab: it closes the tabs it opens by itself.
- Loading a save while an agent had a window or an inspect tab open threw an error for one frame. Open dialogs and camera tours now wait until the load is over, and `load_game` and `leave_game` close an open tab first, because the game reads freed memory when it draws one during a load.
- `list_world` leaves out hidden factions, as the game's Factions tab does. It used to name them.

## [2.1.0] - 2026-12-24

### Added

- **Tours.** `play_tour` (Presentation) shows viewers a list of up to 20 shots one after another: each is what `focus_camera` takes (thing, zone, cell or world object, zoom, inspect tab) with a `hold` and an optional `caption`. A pawn or caravan is followed while it is held, and a target gone by its turn is passed over. It stops the moment the player pans, zooms or changes the view. `stop: true` ends it, and a call with no arguments, or `get_screen`'s `tour`, says how it goes.
- `get_history` (Observe) reads the History tab: colony wealth by items, buildings, and colonists and animals; counts of threats, raids, damage and deaths; and with `include`, the graphs and the events marked along them.
- **Planning marks.** `list_zones` with `include: ["plans"]` and `get_zone` read them, and `set_zone` draws (`kind: "plan"`), extends, erases, renames and deletes them. A cell in another plan is refused.
- `get_map_view` layers `light`, `beauty`, `pathCost`, `snow`, `gas`, `pollution`, `filth` and `plan`, so one cell read gives what the game shows for the cell under the mouse.
- `get_environment` with `include: ["roomStats"]`: how the game rates each room, and whose bedroom it is.
- `get_info` with `include: ["art"]`: an artwork's title, author and what it depicts, or a book's title and text.
- `get_pawn` for someone dead takes the corpse's id too, and `include` `health`, `skills`, `gear`, `relations`, `bio` and `log` for what the corpse's tabs show.
- `get_pawn` and `list_pawns` with `include: ["animal"]`: an animal's row in the Animals or Wildlife tab.
- `get_pawn` `bio` has `royalty`: honor, next title, permits, heir, and the throne room and bedroom demands with those not met.
- `list_world` with `include: ["factionTies"]`: each faction's leader, relation, natural goodwill and enemies.
- `get_anomaly` with `include: ["studyNotes"]`: the text of each Study notes tab.
- `get_screen` with `include: ["readouts"]`: date, hour, season, weather, temperature, conditions, raid countdown and alerts, as shown at the edge of the map.
- `search_defs` with `architect`: what a category of the Architect menu offers to build now, with costs. `get_def` gives a buildable's `build` cost and category.
- **Any window.** A window with no adapter of its own, a mod's included, is a dialog of kind `window`: its lines, tick boxes, text boxes, sliders, tabs and buttons, with rows that are scrolled out. `answer_dialog` takes the control's id as `option`, its exact text as `label`, and `set` for anything that is not a button, and the reply says what changed. It needs the Harmony mod. Options, mod settings, the mod list, save lists, the menu and development windows stay the player's, and so does a window the player opened unless Unattended play has let go of it.
- `get_dialog` (Observe) reads one open dialog again, a page at a time, with `search`.
- `open_window` (Administration) opens a main tab, whose buttons lead to policies, auto-slaughter, medical defaults, reward preferences and reforming an ideoligion, or a mech control group's recharge settings.
- **Inspect tabs.** `open_window` with `inspect` opens any inspect tab of a thing, pawn, zone, caravan, other world object or world tile, a mod's own included, for `get_dialog` to read and `answer_dialog` to press: rename a colonist, renounce a title, take off apparel or drop inventory at home, choose a pen's animals and auto-cut, set a fishing zone, empty a transporter, bookcase or gene bank, or read a tile's terrain. The player's camera stays put, and closing the tab gives their selection back.
- **Information card.** `open_window` with `thingId` and `card: true` opens the game's information card. Its Permits tab spends a titled colonist's royal permit points.
- `open_window` with `thingId` and `rename: true` renames a mech, an animal, a pen, a shelf or its storage group, or a gravship.
- The pod loading button, the styling station, the entity codex and letters that open a window of their own are no longer refused.
- **Unattended play** (Safety tab, off by default): a window that has stopped the clock for a minute with nobody at the mouse or keyboard lets go of it, whatever the window is and whichever mod it came from. The window stays open for the player, a run goes on through it, and `get_advance` lists it in `waitingWindows`.
- `advance_time` stop condition `choiceLetter`: a new letter with options that waits for an answer (a joiner, refugee or ransom offer). **On by default**, because such a letter waits for the player and often expires. A plain letter with only Close and Jump to location does not count. A choice letter that is also a threat stops as `threatLetter`; `stopOn: ["letter"]` also matches it. Letter events (`letter`, `threatLetter`, `choiceLetter`) now carry `letterId`, the id `answer_letter` takes, and the digest's `advance` gives `stoppedBy` (kind, detail, letterId), so the firing stop is visible even after newer events.
- `preview_rescue` reports `bleedOut` for the patient: `ticksToBleedOut` and `hoursToBleedOut` (the same estimate `get_pawn` gives; left out, with `bleeding: false`, when not bleeding), `rescueWalkTicks` and `rescueWalkHours` for the rescuer's path to the patient and on to the bed, `rescueBeatsBleedOut`, and `marginTicks`. `rescueBeatsBleedOut` is left out when there is no bleeding or no path. Tending time is not included.
- `place_blueprint`: a `line` takes `openings`, so a partition with doors is one entry instead of several segments.
- `place_blueprint`: `columns: true` counts walls elsewhere in the same request, so partition lines that already hold the roof leave no redundant columns inside the rooms. A room a partition closes off counts the hall's own walls as well, so one partition splitting a hall into two narrow rooms leaves no columns.
- `place_blueprint` preview and reply warn (`coolerSideBlocked`) when a cooler's cooled or exhaust cell is a wall, rock, unexplored, or a planned impassable building, naming the side and cell. The placement stays allowed for plug-wall retrofits.
- `place_blueprint` preview and reply warn (`noPowerConnection`) when a powered building has no conduit within the game's 6-cell reach, or its nearest conduit is on a grid with no generator or battery. A conduit planned in the same request within reach suppresses the warning.
- **Trading.** `preview_trade` lists who the colony can trade with (ships in orbit over the map, trader pawns on it, settlements a colony caravan is visiting) and what blocks each; with a `traderId` it previews the game's own trade deal without opening the window: the negotiator (the best able colonist by trade price improvement, or `negotiatorId`), both sides' silver, and each tradeable's counts and buy and sell price. `commit_trade` buys (positive `count`) and sells (negative) in one deal, checks each line as the window would, refuses a deal either side cannot pay for before the game's `TryExecute`, and reports what changed hands, silver before and after, and where goods land. The session always closes. Right-click trading and comms-console refusals now point at these tools.
- `spawn_test_incident` (Diagnostics) fires an orbital trader, trader caravan, raid, kidnapping raid, fire or solar flare with the game's own worker, for setting up tests. It needs the new **Test incidents** setting on the Safety tab (off by default; while off the tool is hidden from agents) and the game's development mode.
- `spawn_test_incident` kind `wandererJoin` fires the game's `WandererJoin` incident by its own worker: a wanderer asks to join in a choice letter, so `advance_time`'s `choiceLetter` stop can be tested live.
- `spawn_test_incident` kinds `incident` (any IncidentDef, on the map or on a caravan), `mentalBreak` and `wound` (on one pawn), so a live check can set up a mech cluster, a trader met on the road, a break or a bleeding colonist.
- `preview_fight` (Observe) plans a fight: for each colonist (`pawnIds`; default the drafted ones, else every core colonist able to fight now: not downed or in a mental state) the weapon's `range`, `minRange`, `warmupSec`, `cooldownSec` and `melee`, and `outrangedBy`; from its own cell and up to 6 candidate `cells` (`"x:z"`), one shot per target with `distance` and `hitPercent` (the game's estimate with cover), or `reason`: `outOfRange`, `tooClose`, `noLineOfSight` (with `blockedBy`, the first wall on the line), `apparelBlocks`, `noWeapon` or `incapable`. `targets` (default the 6 nearest visible hostiles still standing) gives each one's weapon and range and `outranges`.
- A refused `attack` order (`order_pawn`, `order_pawns`) says what stops the shot after the game's label, as its own sentence, such as "Fire at Seabia: Cannot hit target. Out of range: the target is 31.6 cells away, the weapon reaches 25." or the wall that blocks the line, and adds a `shot` row like `preview_fight`'s.
- `set_caravan_route` and `preview_caravan_route` take `action: "peaceTalks"` at a peace talks site, the game's own **Visit peace talks**: the talks settle on arrival. `preview_caravan_draft` and `commit_caravan_draft` accept the site as `targetId`; the party only travels there, so give it the arrival with `set_caravan_route` once it is on the world map.
- `list_world` gives each faction's `goodwill` toward the colony (left out for the player's own, hidden and temporary factions) and `defeated`, and each world object's `tilesFromHome`: the straight-line distance in tiles to the nearest home map on the same planet layer, left out when there is none.
- **Gifts.** `preview_trade` and `commit_trade` take `gift: true` to give goods or silver for goodwill, through the game's own gift mode, to a trader pawn, a ship or a visited settlement. `set_caravan_route` and `preview_caravan_route` take `action: "giveGifts"` to wait at a hostile settlement, where a gift can then be given. A gift that would earn no goodwill is refused before the goods go.
- **Hostile sites.** `list_threats` lists a sleeping mechanoid cluster, turrets and hives, which it used to leave out. Things within 12 cells of each other are one `hostileSite` entry with its `state` (`dormant`, `countdown` with `ticksLeft`, `active`, `disabled`), `turretRange`, `bounds`, nearest colony building and contents by kind with cells; `detail: "full"` lists each thing with its id. A `hostileSites` danger row goes with it: major when active or within a day of waking, minor while asleep, and none while everything in it is disabled (an unpowered turret, an unmanned mortar). `summary.hostileSites` counts them. A sleeping mechanoid is now in its site instead of having a row of its own; `summary.hostiles` still counts it, and `summary.total` is the number of `threats` rows.
- A `bleeding` danger for core pawns losing blood from untended wounds, walking or downed, with `ticksToBleedOut`: major when a pawn would bleed to death within a day. The digest's `risks` counts them as `bleeding`.
- `list_mech_groups` says why a mech low on energy isn't recharging (`notRecharging`): no recharger for its kind, rechargers full of wastepacks, no power, out of reach or outside its area, all taken, or its group's work mode or recharge range. It also gives each mech's `energyPercent` and each group's recharge range. A `mechsNotCharging` danger lists the mechs that stay low until someone acts, and `rechargersFull` the rechargers full of wastepacks, before any mech runs low.
- `place_blueprint` preview and reply warn (`closesOnlyWayOut`) when the plan, once it and earlier blueprints are built, leaves rooms, beds, people or stockpiles with no way to walk to the rest of the map. Each closed part is one row with its size, what is in it, and the entry that closes it. Doors count as ways through; forbidden ones don't.
- A `noResearchProject` danger when the colony has a research bench and projects it can start but none is chosen, by the game's own alert.
- `place_blueprint` with `preview` and `stages: true` lists the plan as work to do, room by room: walls, doors, roof, floor and furniture, each with what is left, its material, and what the colony is short of by the time it gets there. Buildings outside any closed room are listed on their own.
- `designate` takes `uninstall`: a colonist packs the building into an item that keeps its quality, to move or sell.
- `designate` `deconstruct` and `uninstall` warn (`cutsPower`) when taking the buildings down splits a power grid or leaves other buildings with less: which are removed, how many grids a split leaves, and each building that loses out with its new `supply` (`none`, `batteriesOnly` or `short`). It counts buildings already marked to come down, and connects loose buildings to the nearest conduit as the game will.
- **Mech control groups.** `list_mech_groups` (Observe) gives each mechanitor's bandwidth, groups, work modes and mechs. `set_mech_group` (Pawn control) sets a group's work mode, moves mechs into it, or both. `list_gizmos` says when it leaves the groups out.
- **Attack any settlement.** `set_caravan_route` and `preview_caravan_route` take `action: "attack"` at a settlement of a faction that is not hostile. The preview adds `war`: the goodwill now, after and lost, and the game's own warning. The order is refused without `declareWar: true`.
- **Found a colony from a caravan.** `settle_caravan` (Orders) does what the game's **Settle** button does, as an operation whose result has the new `mapId`; it is refused without `confirm: true`. `preview_caravan_route` with `action: "settle"` says whether a tile can be settled, the game's warnings about near factions, and up to five tiles nearby when it can't. `action: "travel"` with `tile` sends a caravan to a tile with nothing on it.
- **Transport pods and shuttles.** `preview_launch` (Observe) lists the pods and shuttles on a map with mass, fuel and range, what can go aboard, whether a load fits, and, once loaded, the arrivals the game offers at a tile or settlement (land, attack at the edge or in the center, visit, gift, form a caravan). `commit_launch` (Orders) loads, launches or unloads them through the game's own loading order and arrival menu. Launching before everything is aboard, losing the load, giving people away with a gift, and attacking a faction that is not hostile each need their own argument.
- **Comms calls.** A pawn can call any faction from a comms console with `choose_pawn_action`, and `answer_dialog` drives the game's own conversation: a trader caravan, an orbital trader, military aid, an heir, an AI core, and whatever a mod adds. Summoning a mech boss from the console works the same way, as does sending the last colonist into a cryptosleep casket. Calling a ship stays with `preview_trade`.

- `get_pawn` and `list_pawns` give `certainty` (0 to 1) with a pawn's `ideoligion`, whoever the pawn is, and a prisoner's `convertTo`: the ideoligion a Convert prisoner is being converted to.
- `advance_time` stop condition `kidnapping`: a hostile picks up one of the colony's people or animals. **On by default.** The event names who is carried and who carries them. A colonist going down and starting to bleed already stopped a run (`downed`, `injured`).
- `advance_time` stop condition `assault`: a hostile group in sight starts to attack, such as raiders who were staging or besieging, a mech cluster that woke, or a second group during a fight, which `hostiles` doesn't report. **On by default.** The event names the faction, the number of attackers, and the stage before and after.
- `advance_time` records what becomes of hostiles in sight: `hostileDied`, `hostileDown` and `hostileFled` events, one for everyone it happened to at the same moment, and counts in the run's `summary` (`hostilesDied`, `hostilesDowned`, `hostilesFled`). None stops a run unless asked for in `stopOn`; `hostileDown` there also stops on a death. New opt-in stop `hostilesCleared`: no active hostile is left in sight on any map.
- `advance_time` stop condition `homeFire`: a new blaze in the home area. **On by default.** It stops once for each blaze, not for each burning cell, and gives the cell. Fires outside the home area don't count until one spreads into it.
- `get_pawn` answers for the dead with `dead: true` and `corpse`: its id, map, cell, what holds it (`in`: a grave, a container, someone carrying it), rot stage and time since death. It said "Pawn not found." A body already destroyed that the game has forgotten is still not found, and one under fog is left out.
- `get_events`: `letters: "waiting"` lists only the letters that wait for an answer, from the agent or the player, and `letters: "none"` leaves them out.

- `set_bill` and `add_bill_to_workshop` take `worker`, as the bill window's worker menu does: `anyone`, `slaves`, `mechs`, `nonMechs` or one colonist's pawn id. A choice the game's menu leaves out or greys out is refused with the reason. A restricted bill shows `worker` in every bill read.

- `get_building` lists the `contents` of every building that holds things (caskets, growth vats, biosculpter pods, scanners, extractors, gestators, transport pods, bookcases, frames), with the inspector's `status` text; these answered `supported: false` before. A gestator also gives its `activeBill`.
- A mech gestator's bill shows `forming`: stage, cycles, time left in the cycle and its mechanitor. A `noWorker` blocker adds the game's own `reasons`.
- **Operations.** `list_operations` (Observe) reads the Health tab's Operations list for a colonist, slave, prisoner, guest or animal: what is booked, in order, with the doctor who could do it and what is missing, and what can be booked now, with each body part, the game's reason when it is greyed out, and the best doctor's success chance. `set_operation` (Administration) books, cancels, reorders, suspends and resumes them, including giving a drug to a patient who can't get up. `preview: true` gives the warnings first. One that angers a faction, kills, or can't be undone is refused until `accept: true`. `add_bill_to_workshop` with a pawn's id now points here instead of answering "Workshop not found".

- `set_pawn_assignments` gives one setting to many pawns in a call, named by `pawnIds` (up to 100) or by a `list_pawns` `filter`, such as one allowed area for every colonist. It takes `set_pawn_assignment`'s fields and a `requestId`. The reply names who changed, groups who was refused by reason, and passes on notes such as a pawn whose mental break ignores the area. Release and Execution are refused here and stay one prisoner at a time.
- `set_pawn_assignment` kind `clearForcedApparel`, the Assign tab's Clear button: a pawn ordered to wear something keeps it on whatever its apparel policy says, until this. `include: ["assignments"]` lists what is forced in `forcedApparel`.
- `list_pawns` filters `mechs`, `ghouls`, `entities`, `babies`, `children`, `held` and `colony` (everyone who is the colony's: people, animals, mechs and ghouls). Every filter, and `get_pawn`, now also finds a pawn inside something, such as a cryptosleep casket, a holding platform or a kidnapper's arms, and says so in `heldBy`. A colony mech's `role` is `colonyMech` and a ghoul's is `ghoul`, where both were `other`; `get_colony_status` counts them under those names.
- `place_blueprint` and `check_placement` take `thingId` in place of `def`: a colonist installs a packed building, or moves a standing one in a single order, with the same preview, refusals and warnings as a new building, and `cutsPower` when it carries power where it stands. `designate` `cancel` on the blueprint takes the order back. `get_construction` lists each with `moves`, and no longer makes the game log an error for one.
- `set_pawn_assignment` and `set_pawn_assignments` take the rest of the Animals tab: `master`, `followDrafted`, `followFieldwork`, `animalDig`, `animalForage`, and `autoSlaughter` with a species' `limits`, refused with the animals' names until `accept: true` when it would slaughter some at once. `get_pawn` shows them under `assignments.animal`.
- `set_pawn_assignment` takes `slaveInteraction`, a prisoner's modes that run beside the main one (`Bloodfeed`, `HemogenFarm`, with `enabled`) and the `ideoligionId` to convert to. It warns when no warden can do it. `get_pawn` has a `slave` block with the mode, suppression and days between rebellions, and a prisoner's `alsoOn`.
- `designate_animal` takes `release`, to let an animal go to the wild, warns when the animal is bonded to someone, and asks for `accept` before slaughtering or releasing one that belongs to another faction.
- `order_caravan` takes `equip` and `unequip`, to move weapons and apparel between a caravan's members and its cargo as its Gear tab does, and `list_caravans` takes `include: ["gear"]`.
- `set_pawn_assignment` takes `banish`, for any member of a caravan and for a free colonist on a map. It is refused with the game's own question until `accept: true`.
- `set_pawn_assignment` takes what is done with an entity on a holding platform (`containment`, `extractBioferrite`) and a baby's feeding (`babyFeeder`, `babyFood`). `get_anomaly` shows a platform's `containmentMode` and `extractBioferrite`, and `get_pawn` a baby's `assignments.feeding`.

- **Targets for every button.** `use_gizmo`, `answer_dialog` and `order_caravan` `press` take the targets `choose_pawn_action` takes, and all four take a second one (`aim2Id`, or `aim2X` and `aim2Z`) and a place on the world map (`aimWorldObjectId` or `aimTile`). This opens what was refused before: hacking, sealing, activating, using an item from its button, outfit stands, planting, inspecting a gravship engine, abilities with any second target or a world target, and royal permits. The game's own validator decides, and its reason is the refusal.
- **What can't be undone.** The void monolith past its first level, obelisks, the golden cube, the fleshmass heart, void structures and an unnatural corpse can be activated with `irreversible: true`. `list_gizmos` and `list_pawn_actions` give the game's warning in `irreversible`, and the call without it is refused with that text.
- `preview_launch` and `commit_launch` fly a shuttle called with a royal permit, and with `caravanId` the shuttle a caravan travels with. `order_caravan` `press` refuels it from the cargo.
- `use_gizmo` presses **Install** and **Reinstall** with a cell and `rotation`, so a building can be moved.
- `choose_pawn_action` can call a ship in orbit or walk up to a trader; the trade window that opens is dealt in with `commit_trade`. It can also send a pawn to a styling station.
- Order `warnings` name awake hostile shooters and mortars, when the order leads into their reach from outside it.

### Changed

- `set_pawn_assignment` refuses a prisoner's `Execution` until `accept: true`.
- Sending a nociosphere needs `irreversible: true`; before, the option only carried a `caution`.
- A press that shows the world map or another map to pick a place puts the player's view, open tab and tool in hand back.
- A schedule is sent as blocks of hours everywhere (`{"assignment": "Sleep", "from": 22, "to": 6}`), as `list_work` with `sweep` already did, instead of 24 rows: in `get_pawn`, `list_pawns`, `list_work` and the reply of `set_pawn_assignment`. That reply's `changedHours` is now a count, which takes it from about 2.5 KB to a few hundred bytes.
- **Trading in an open trade window.** `preview_trade` and `commit_trade` cover the trader whose trade window is open, however it was opened, so a caravan met on the road can be traded with: answer **Trade**, then trade. The deal closes the window, and the reply's `blockingDetails` gives the question beneath it. `answer_dialog` can close the trade window without trading.

- **Dropping caravan cargo.** `drop_caravan_cargo` (Orders) lightens a caravan on the world map through the game's own button. The game destroys what is dropped, so without `destroy: true` it is refused with what would be lost and the load after. `list_caravans` with `include: ["inventory"]` now gives each kind of cargo's `id`, `label` and `mass` beside `def` and `count`, in the rows of the game's Items tab, heaviest first.

- **Royal favor traders.** `preview_trade` and `commit_trade` cover traders that pay royal favor (honor), such as the Empire's tribute collector. The favor goes to the negotiator, so `commit_trade` needs `negotiatorId`, and goods worth less than 1 favor are refused.
- **What is on screen.** `get_screen` (Observe) reads the player's screen now: map or world view, the camera's center, room, zoom and visible rectangle, the pawns, fires and human corpses in it, what is selected with its inspect tabs and the open one, the main tab and windows open, and how long ago the player moved the camera. `detail: "normal"` adds each pawn's job and the game's ratings of the room in the middle, such as impressiveness. Fogged cells and hidden pawns are left out.
- `get_pawn` finds pawns in the colony's caravans and those being carried, which it used to answer with `Pawn not found`. `away` gives the caravan or the carrier.
- `get_pawn`'s `opinions` give the `relation` between two people as the Social tab words it, including those the game works out, such as sister, uncle or cousin. `relations` lists only direct ones.
- **The Log tab.** `get_pawn` and `list_pawns` take `include: ["log"]` (or `fields: ["log"]`) for the latest 20 social and combat entries on a pawn's Log tab, worded as the tab words them. `get_colony_log` (Observe) reads the whole colony's as a feed with a cursor, so nothing between two reads is missed; it says when the game may have dropped entries.
- **Growth moments.** `answer_letter` takes `open: true` for a letter answered in its own window, and the child's passions and traits come back as a dialog; `answer_dialog` takes the choice in `picks`. A gauranlen tree's caste window works the same way.
- **New wanderers.** The window that chooses who takes over after the colony is lost is a dialog too, with options to add someone, leave someone out and confirm.
- **Your own names in naming windows.** `answer_dialog` takes `names` for the faction, settlement and gravship naming windows, checked by the window's own validator. The windows that name a baby, animal, mech or colonist, and every rename window (areas, zones, storage groups, pens, bills, policies), are now dialogs too, with their text boxes in `fields`.
- `generate_world` takes `coverage: 5`, the small planet the world screen offers only in development mode. Development mode is not needed and is not turned on.
- **Every ritual window.** Bestowing ceremonies, psychic rituals, anima linking, childbirth, speeches, trials and ideoligion rituals can be started from their own button (`use_gizmo`) or right-click option (`choose_pawn_action`). The ritual window that opens is a dialog of kind `ritual`: `fields` gives its roles, who can fill them, spectators, expected quality, outcomes and warnings (in childbirth, the mother's chance to die); `answer_dialog` changes the cast with option `cast` (`rolePawns`, `spectatorIds`) and starts it with option `begin`. The bestower's button now shows the game's reason when the throne room, the spot or the recipient isn't ready.

- The proxy follows the running mod. When the installed build has another tool list than the proxy was built with, the proxy takes the list from the game, sends `notifications/tools/list_changed`, and names the new and removed tools in the next reply and in `get_game_context` (`build.toolListOutdated`) until the client lists again. `/v1/access` and `/v1/tools` carry the list's `fingerprint`.

- **Caravan orders.** `order_caravan` (Orders) pauses, resumes, stops, merges and splits caravans on the world map. `list_caravans` gives each caravan's `travel`: `tilesPerDay`, `visibility`, `forages` and `foragedPerDay`.
- `get_pawn` and `list_pawns` take `include: ["bio"]` for what the Bio and Genes tabs and the info card's Records show: title, royal title, xenotype and active genes, certainty, abilities with cooldowns, inspiration, a child's growth tier, guilt, and counts such as kills. `detail: "full"` leaves out both `bio` and `log`, so ask for them by name.
- `focus_camera` `inspect` opens any tab the game shows for the target, found from the target's own tabs: log, training, prisoner and guest on a pawn, bills, storage, contents and so on for buildings, by name or by the label on the tab. When it isn't there, the reply lists the tabs that are (`inspectTabs`) instead of failing. `targetId` also takes a zone, and `worldObjectId` shows a caravan, settlement or site in the world view with its own tabs.
- `get_colony_status` `food` adds `flow` (nutrition eaten, meals cooked and plants harvested per day, from the game's own pawn records) and `standingCrops` (the four largest sown food crops: plants, ripe ones, nutrition when full grown, days to go). `trend` still says only how the stock moved.

- `get_anomaly` (Observe), with the Anomaly expansion: the void monolith's level, what the next one needs and whether it can be activated, the entities discovered, dark research, each holding platform's containment, escape risk and study, and what else on the map can be studied.

- `export_reference` adds `traits.json` (every degree with its stats and skills, and what it conflicts with), `work-types.json` and `xenotypes.json` (with genes), and gives what each research project `unlocks`. The export's `schemaVersion` is now 2.
- **Caravan buttons.** `list_caravans` with `include: ["buttons"]` lists the buttons a caravan shows where it is, and `order_caravan` with `action: "press"` presses one by its label. This covers handing over the goods of a trade request quest, making camp, calling royal aid to a caravan, and mods' buttons.
- **Follow.** `follow_camera` (Presentation) keeps the camera on a pawn, a group on one map, or a caravan in the world view until it is stopped, the target is gone, `focus_camera` looks elsewhere, or the player moves the camera. `get_screen` says what is followed and why the last follow ended.
- **Captions.** `set_caption` (Presentation) shows an agent's current plan as a subtitle over the game, under its name, until its time is up. It makes no sound, never stops the clock and isn't kept, unlike `tell_player`. One line per agent, three at most; `get_screen` lists them. It follows the **Agent messages** setting.
- **Clean shots.** `hide_interface` (Presentation) hides the game's interface for up to 60 seconds with the game's own screenshot mode. It comes back when the time is up, at the player's first key or click, when a window needs an answer, or with `show: true`.
- **A person's card.** `show_pawn_card` (Presentation) shows viewers a small window with one person's portrait, mood, worst injury, weapon and strongest tie. It never pauses the game and closes on its own.

### Changed

- A window that stops the clock, opened by an agent's own call, can be closed with `answer_dialog` when Escape would close it. Before, it was only listed in `windowsLeftForPlayer`.
- `get_environment` `hazards` groups the map's fires into blazes instead of listing the first 50 cells: each `blaze` has `fires`, `homeFires`, `bounds` and `nearestColonyBuilding` with its distance, the worst first (most fires in the home area, then closest to a building). Past 20 blazes, one `moreBlazes` entry counts the rest.
- `get_research` is compact by default. With a colony loaded it lists only projects that can start now (`availableOnly: false` lists all), as rows of name, cost and progress as the research window shows them, with `counts` of the finished and locked ones. `detail: "normal"` gives the old rows.
- The proxy's startup guidance and the getting-started guide follow how agents play now: main alone runs the clock, dialogs, drafting and blueprints; the steward has a standing assignment (work, schedules, beds); a tactician plans fights. The unused sentinel and builder roles are gone. Every mention of `advance_time` says to give a `speed`.
- The schemas of `save_game`, `load_game`, `leave_game` and `start_setup` give the 40-character limit on a new save's name, which only the refusal said before.
- `focus_camera` with `inspect: none` and no `targetId` or cell closes the inspect pane without moving the camera, even while the player's camera hold is on, so a narrator can close a pane whose pawn died or left the map, or one the player is panning around.
- `get_environment` no longer silently drops a room opened to the outdoors. Every room has `openToOutdoors` and `roofed`; the outdoors is listed where colony beds stand (with `beds` and `roofedCells`, and no id), and `summary.roomsOpenToOutdoors` counts it.
- `get_construction`: a site with `blockedBy` no longer shows a contradictory `builders: 0`. It gives `constructors` (colonists with Construction on) and a `buildersNote` saying no one can start until the blocker is cleared.
- `place_blueprint` and `check_placement` say in the `stuff` description that it is ignored, with a note, for a building made of no material.

- `order_pawn`, `order_pawns` and `choose_pawn_action` warn (`warnings`) when an order ends or passes within reach of a hostile turret or a sleeping hostile, or close enough to wake one, naming the nearest three with their distance and range. The order is still given.
- `choose_pawn_action` takes a target (`aimId`, or `aimX` and `aimZ`) for the game's own options that ask for one, not only mods': dressing another pawn, such as a patient in bed or a prisoner, moving an entity to another holding platform, choosing the platform for a capture, pushing, and aiming a rocketswarm launcher or a nociosphere. The game checks the target, and its message is the refusal. `list_pawn_actions` marks such options `asksTarget`, with the game's own description of what a serious one will do in `caution`.
- An order that has to wait says so: `waitsBehind` on `order_pawn`, `order_pawns` and `choose_pawn_action` names the job in the way and why the game won't interrupt it.
- `preview_fight` counts light, blind smoke and point-blank shots at someone lying down in the hit chance from candidate cells, as the game does from the pawn's own cell, and marks lines that smoke crosses with `smoke`. Colonists without a ranged weapon get `melee`, the chance that a blow lands on each target.
- `order_pawns` gives `refusals`: the pawns whose order was refused, by name, with the game's reason, one row per reason. Before, the reasons were only inside the separate results.
- The turn digest's `advance.stoppedBy` says whom the stop was about (`pawnId`, `pawn`).

### Fixed

- On a Mac, the game asks not to be slowed by App Nap while another window covers it, the likely reason for a clock that crawls then. A minute with the window covered ran at full speed, though it also did before this.
- Windows: the rows at the end of a long filter list have their names, and a box on a row goes by the row's name instead of the description in its tooltip.
- Windows no longer get around a tool that is switched off: a main tab needs every tool for running the colony whichever button led to it, and so does all that opens from it; the pod loading, caravan and trade windows need the tool that does their work.
- Setting a partly ticked box, such as a category in a filter, to `on` ticks it. One press cleared it, and the reply said `on`. A box that ends up reading otherwise is named in `notTaken`.
- `get_dialog` pages and searches the buttons that stand alone when a window has many, as the styling station does, instead of dropping them all from a reply of the default size.
- `open_window` no longer takes the player off the world view.
- Windows: an answer is refused when its row was swapped for one whose name differs only by a number, such as Muffalo 1 and Muffalo 2; a range keeps the least gap the game's own slider keeps; and a long list is read as far before an answer as it was for the agent, so that a slow frame no longer makes every answer fail.
- A long `answer_dialog` reply keeps its page, what was answered and the dialogs that opened, instead of dropping them with the rest. Its list of changes is cut to a share of the reply.
- A window that Unattended play let go of is the player's own again as soon as they touch the game.
- `get_pawn` health lists only the conditions the Health tab shows. It gave away a hidden metalhorror infection, a pregnancy nobody had noticed yet and a disease still incubating, for the living, those away and the dead.
- An id learned while a creature was in the open no longer finds it once it turns invisible, such as a revenant after an attack. `focus_camera`, `play_tour`, `get_info`, `use_gizmo`, `list_gizmos`, `order_pawn`, `preview_fight`, `tell_player` and every aim answer as for an id that isn't there, and an order's `warnings` don't name it. Only fog was checked.
- `get_map_view` layer `pathCost` no longer marks the ground around a fire as very slow. It gave the cost a path pays to keep clear of the fire, which could also show a fire in an unexplored cell next door. It gives the ticks the cell adds to a step, as the manual says.
- `get_history` counts wealth afresh, as opening the History tab does. While paused after a trade or a raid it could give a figure two hours old.
- `get_pawn` `bio` gives royal permits, their cooldowns and permit points only for the colony's own people, as the info card's Permits tab does. A visiting or raiding noble's were given away.
- In `play_tour`, a cell without `mapId` is on the map shown when the tour starts. After a shot of someone on another map it was shown on that map, under the wrong caption. A map that closes during a tour is passed over like any missing target.
- `list_world` `factionTies` gives `naturalGoodwill` only where the Factions tab does. A permanent enemy, such as pirates, had 0, as if it would calm down. A quest's temporary faction now has its `relation`, as in the tab.
- `get_info` with `include: ["art"]` reads a packed sculpture too, as its Art tab does. It gave nothing, as if the piece depicted nothing.
- `set_zone` on planning marks says when the game made more than one plan of them, as it does of patches that don't touch or a plan cut in two: `alsoCreated` lists the others with their ids. The reply named one, so deleting it left the rest on the map.
- A refused load of pods, and any other order the game had just refused in a preview, gives the game's reason. The second refusal in one frame came back as "The game refused this load."
- A caravan formed with `commit_caravan_draft` toward a hostile town no longer leaves with orders to attack it, nor to enter a site or hold peace talks: it only travels there, as the tool says.
- A call with an argument its tool doesn't have is refused, naming the ones it takes. It used to be dropped in silence, so a misspelled filter gave an unfiltered list. "Missing required argument" now says which.
- `preview_trade` and `preview_fight` no longer make the game log an error for a colonist who can't negotiate or shoot at all.
- `get_pawn` `relations` lists the whole family as the Social tab does: children, siblings and other ties the game works out, mothers no longer labelled "Father", and `dead: true` for those who died. Relatives the player has never met, and mechs, are left out. `opinions` also works in a caravan.
- `preview_trade` and `commit_trade` no longer leave color tags in a person's label.
- An autosave or a map load no longer hangs, with every tool refused, while the game window is covered by another.
- `advance_time`'s `caravanArrived` stop also fires when the colony's pods or shuttle land, saying where.
- `preview_launch` no longer accepts a flight to a tile where nothing can be done on arrival.
- `get_map_view` marked creatures the player can't see, such as a hidden sightstealer, on the grid and in the `pawn` layer.
- `get_building` listed what is inside a casket nobody has opened, such as an ancient one. It now gives `contents.unknown`, as the game does.
- `order_pawns` counted an order that waits for the answer to a question as `given`. It is counted in `waiting` now.
- Loading another game is no longer taken for the player moving the camera, which held `focus_camera` back for 5 seconds after each load.
- `set_pawn_assignment` checks each setting by the game tab that shows it, not the whole pawn. A colonist in a mental break, a prisoner, a guest, an animal and a pawn away in a caravan each take what the game lets the player set: an allowed area or schedule for the first, medical care and a food policy for a guest. A refusal gives the reason and names what can be set for that pawn. `allowedArea` replies with `respectedNow` and, when the pawn ignores the area for now, a `note` saying why. `set_pawn_work_priority` and `set_work_priorities` also accept a colonist in a mental break.
- `preview_trade` and `commit_trade` no longer refuse every trader after someone has traded by hand in the game's window. The game leaves its trade session active when the window closes; the tools now look for the window itself.
- `get_events` no longer drops the whole `letters` or `history` section when the reply is too long. Each section shows fewer rows and a way on: `lettersNext` (pass it as `lettersAfter`) and `history.cursor`, which is always there. Without `since`, `history.omitted` counts the older entries left out. Alerts name fewer culprits first, and are left out only when nothing else makes room (`alertsOmitted`). Letters are listed in the order of their ids.
- A baby crying or giggling no longer stops `advance_time` as a `mentalBreak`. Any mental state that leaves the pawn's jobs alone is left out.
- A `get_events` history cursor no longer depends on the number format of the culture the game runs under.
- `search_defs` and `get_def` give a mod's subclass of a listed def type one kind, its parent's (`thing` for a `ThingDef` subclass), wherever the kind appears. Searching by the subclass's own name still finds just its defs.
- A bill no longer looks ready while another bill has its gestator (`workbenchBusy`), while wastepacks are still inside (`wasteContainerFull`), or while its mechanitor is dead or suspended (`mechanitorAway`). A bill already forming no longer reports missing ingredients or workers.
- The `lowFood` danger's `count` is the nutrition still needed to reach the game's Low food threshold, and its label gives the stored amount and the threshold. It used to be the stored amount, so an empty store read major with count 0. The `medicineDays` danger says that it counts loose medicine as well as stored.
- `designate` `harvest` by `rects` takes fruit trees such as cocoa, as the game's harvest tool does, and an order already on one reads `alreadySatisfied`. Each kind's own rule (such as `cut` leaving grown trees to `chopWood`) now holds for `thingIds` as well as `rects`.
- `designate`: `defName` with `thingIds` limits the order to that def, as it does with `rects`; it was read and then ignored. Things of another def are rejected with the reason.
- `commit_trade` with a trader pawn that has a quest to give (Odyssey) now brings the quest, as closing the trade window does. Before, the quest was never offered. The reply has `questReceived`.
- Pawn reads no longer give away creatures the player can't see because they are invisible, such as a stalking revenant. Only fog was checked.
- A player's slow pan now holds the camera for them. Zoomed in at a high frame rate each frame moved less than the tolerance, so `focus_camera` could take the camera away in the middle of a pan.
- The Agent log keeps the entries for changes made while a new game is being set up. It asked the new game for its date, which it has none of before the world exists, and dropped the entry.
- `preview_ritual` and `start_ritual` for a funeral with nobody to bury answer with "This ritual has no eligible obligation at this target." instead of a `NullReferenceException`.
- `list_threats`, `get_colony_status` and `get_pawn` with `thoughts` no longer fail with a `NullReferenceException` when the game cannot label a mood thought, such as an addiction's invisible first stage. The thought is named by its def.
- Mood thoughts that the game hides from the Needs tab, such as an addict's `PsychiteWithdrawal` at mood 0 before withdrawal starts, no longer appear in `get_pawn` `thoughts` or among a danger's causes.
- `set_caravan_route` with `action: "visitSite"` no longer starts a war without a word: at a site where the game counts entering as an attack on a faction that is not hostile, it needs `declareWar: true`, and the preview gives the cost as `war`.
- `use_gizmo` presses a quest shuttle's **Send** and a royal shuttle's **Dismiss** button. They were refused as if they went on to the world map, which only the royal shuttle's **Launch** does.
- `use_gizmo` **Install** and **Reinstall** place the building the way `rotation` asks, or the way it stood. The game turns its tool to the usual facing as it is taken up, so the blueprint could face another way, over cells that were never checked, while the reply gave the facing asked for. `rotation` in the reply is now the blueprint's own.
- The buttons of an obelisk, a fleshmass heart, an unnatural corpse, a void structure, the golden cube and a held nociosphere need `irreversible: true`, and so do their right-click options. The game writes the button once, in a type they all share, so `use_gizmo` went ahead without asking and `list_gizmos` gave no warning; `choose_pawn_action` did the same for the obelisks, the heart and the void structures.
- An agent's press no longer spoils the tool the player is holding. Their **Install** tool came back only by failing the call after the order was given, so a retry gave it twice; a building they had turned came back facing the usual way; and **Expand** or **Shrink** under **Manage areas** left them with a brush that painted the area with their next click. Such a brush is put away and the reply says so in `toolPutAway`.
- A button or right-click option that does the work of a tool in another group is refused while that tool is off, and listed as `unsupported`. With **Orders** off and **Pawn control** on, `use_gizmo` could still load pods, move buildings, form a caravan at a hitching spot and forbid items; with **Administration** off, set thermostats, paste storage settings and start rituals.
- `order_caravan` `equip` and `unequip` no longer take the built-in weapon off a combat mech in the caravan. Like the Gear tab, they move only what colonists and prisoners hold and wear, and the cargo.
- Landing a called shuttle at a site of a faction that is not hostile, where the game counts entering as an attack, needs `irreversible: true` in `answer_dialog`, and the refusal gives the goodwill it costs. The game gives no warning, so the war came as a surprise.
- `commit_launch` for pods on a map the player isn't looking at no longer clears what they had selected or closes the inspect pane.
- `set_pawn_assignment` `autoSlaughter` on a big herd no longer answers with more than a reply holds. The refusal and `toSlaughter` name the first 20 animals, and the new `toSlaughterCount` counts them all.
- With development mode on, agents are no longer offered **Debug: Finish now** and **Debug: Apply techprint** in the Research tab, the **Dev tool...** buttons of the health, gear and gene tabs, or the debug part of the Quests tab. Only labels starting with "DEV:" or "(Debug)" were recognised.

## [2.0.0] - 2026-11-28

### Changed

- **The fork has its own identity.** Package ID `silentpickle.rimcp` (was `rakanssh.rimcp`), name **RimMCP Campaign Fork**, author silentpickle, and source and bug links to github.com/silentpickle/rimcp. The original mod's Workshop ID file is removed, so a future upload creates a new Workshop item instead of touching the original. Saves made with the old package ID list a different mod, so loading one shows the game's mod-mismatch question (`load_game` waits in `awaitingConfirmation`); the save itself loads fine. Mod settings carry over when the folder name is unchanged. Enable only one of the two mods.
- `scripts/game-harness.sh` runs the compatibility harness on the installed RimWorld 1.7's own assemblies, without starting the game, so the mod's C# is checked against the code that runs it. `scripts/check-rimcp.sh` uses it when 1.7 is installed, and needs only the 1.6 reference package to build. It also finds every game member, text and enum value the DLL uses that 1.7 no longer has, before a call fails in play.
- `scripts/check-rimcp.sh` runs on Linux and Windows (Git Bash) as well as macOS, with each platform's Steam path as the default. It also checks that the tool reference is current.

### Documentation

- A [usage manual](docs/manual.md), a [tool reference](docs/tool-reference.md) generated from the manifest by `scripts/tool-reference.py`, a [verification guide](docs/verification.md), and [distribution notes](docs/distribution.md). The roadmap and wave workflow docs are retired into these.

### Added

- A new **Presentation** access group for what viewers see, starting with `focus_camera`: move the game's camera to a pawn, building, item or cell, with a smooth pan (or `motion: "cut"`), an optional pan time, and the game's zoom levels. It switches maps or leaves the world view as the game's own jumps do, and finds no things in fog. For 5 seconds after the player moves the camera, calls answer `held` with `retryAfterSeconds` and leave it alone. The reply gives `previous`, where the camera was. Camera moves stay out of the agent log. Full control and Control include the group; Administration and Read only do not.
- `answer_dialog` can accept the game's naming windows (faction and settlement, faction, settlement, gravship). The dialog reports `kind: "naming"`, the displayed names under `fields` with their role and length limit, and one `accept` option whose text names exactly what it accepts. Accepting uses the window's own validation and naming code; a name the game refuses is refused with its message, and a name the player edits makes a new page. Editing and randomizing names stay with the player.
- `get_advance` takes `digest: true` for the same 2 KiB turn read as `advance_time`, bound to the requested run and rebuilt when a wait ends. The run's `endReason`, `endTick` and new `blockedAtStop` are history; `blockedBy` and `blockingDetails` describe the game when the reply is sent.
- `list_work` takes `sweep: true` (and optionally `workTypes`) for a routine review: each pawn's job, work as defName to priority, work it cannot do among the chosen types, and its schedule as hour blocks.
- The built-in getting-started guide (`rimcp://guide/getting-started`) has a short colony-care checklist: work, schedules and areas, food kinds, temperature, mood, and stalled work.
- The getting-started guide has a short building paragraph: build big in one previewed `place_blueprint` call, plan temperature devices before roofing, never open an outer wall during a heat wave or cold snap, and check rooms with `get_environment` and stalls with `get_construction`.
- `get_construction`: one verdict per outstanding blueprint or frame (`building`, `ready`, `clearing`, `needsMaterial`, `materialUnusable`, `blocked`, `forbidden`, `noBuilder`), with counts by verdict and material shortfalls across every site. Material is counted as usable at the site and on the map, so forbidden or unreachable stock no longer looks available. Builder refusals come from the game's own `GenConstruct.CanConstruct`.

- One danger model. The digest, `get_colony_status` and the new `dangers` list in `list_threats` read the same snapshot. New dangers: mental break risk by each pawn's own game thresholds (`breakRisk`, minor/major/extreme); heatstroke and hypothermia by stage (`temperatureHarm`), and pawns outside their safe temperature (`unsafeTemperature`); vital work needed now that nobody up and free can do (`uncoveredWork`: firefighting, doctoring, cooking, harvesting); manhunters and hunting predators, and fires, in `topRisks`. Rows carry a `severity` and sort worst first.
- `advance_time` stop conditions `breakRisk` (a pawn reaches extreme break risk) and `temperature` (heatstroke or hypothermia reaches the serious stage), both on by default.
- `get_pawn` covers the inspector's tabs: `thoughts` lists every mood thought grouped as the Needs tab shows them, situational ones included; `relations` adds `opinions` both ways; `gear` adds frayed or tattered apparel and the safe and comfortable temperature ranges; the pawn gives its `backstory`, the work it can never do (`incapable`), and for a prisoner its interaction mode, resistance and will. Pawns at break risk carry their top mood penalties as `causes` in `list_threats` dangers and colony status.
- `list_work` sweep rows mark `patient: true` for a pawn in bed rest and give its `breakRisk`. The digest's food gives `meals` and `raw` beside `stored`.
- The getting-started guide adds lessons from the Tedshobrad heat wave: restrict every pawn and keep food they will eat inside the area, check cooler power connections and generator fuel, carry a downed pawn with Carry and Drop, why an order can wait behind a job the player cannot interrupt, and that wild prisoners are tamed rather than recruited.

### Changed

- `lowMood` (a fixed 0.35 mood cutoff) is replaced by `breakRisk` in the digest, `topRisks` and the colony status mood block. `hostilesPresent` now counts only visible hostiles, as `list_threats` does.

### Fixed

- `get_map_survey` counted a predator hunting wildlife as an animal threat; it now matches `list_threats`, which counts only predators hunting the colony's people or animals.
- `get_colony_status` and the `injured` stop condition used different tests for bleeding; both now use the total bleed rate.
- `designate_animal` refused wild people ("Pawn is not an animal"), although the game's Tame and Hunt designators accept them. A wild person can now be marked to tame or hunt under the same checks.
- `get_construction` called a site `blocked` when the colony's own building (such as the wall a cooler replaces) or mineable rock was in the way. Builders clear both without an order, so these now read `clearing`.

## [1.2.0] - 2026-11-21

### Added

- An agent log: every change an agent makes, in plain words, with whether it was done, partly done, refused and why, or is still in progress, when it happened, and which client made it. It opens from the RimMCP button on the bottom bar, whose tooltip shows the latest lines, and clicking an entry jumps to what it acted on.
- Agent changes in game: a cursor named for the agent glides over the map to where it acts, and a short pulse marks the spot. What agents say and decide shows in speech bubbles above the RimMCP button; click one to jump to what it is about, or open the agent log from it. A setting chooses which changes show: off, decisions and notes (the default), or every change, with bursts folded into one bubble that counts up. Only decisions and agent letters are kept in the History tab.
- `tell_player`: an agent can tell you what it is doing or flag something, in a bubble labelled as its own words, or as an "Agent message" letter when it needs your attention. One note every 10 seconds and 3 letters per in-game day; in the Decisions group.

### Changed

- Smaller tool list and replies. Each read tool offers only the controls it uses and lists its own `include` sections; an unknown section is refused with the ones it has, instead of being ignored. `get_pawn` reads at normal detail by default (needs, mood, health, skills and traits), with thoughts, work, assignments, training, gear and relations by `include` or `detail=full`. `get_game_context` names the expansions and counts the other mods; `include=["mods"]` lists them all.
- Decisions in game name the client that made them, such as "Codex: Accepted the quest...". In `get_events`, letters and History entries RimMCP posted carry `postedBy`.
- A confirmation that `order_pawn` raises, such as bonding a persona weapon, can be answered with `answer_dialog`.
- The helper answers with the MCP protocol version the client asks for, and gives clients short instructions on how to start.

### Fixed

- `answer_letter` and `respond_to_quest` refused letter and quest ids sent as numbers, as their schemas ask, with "Missing required argument".
- Slaves were listed as colonists, so `list_pawns` with `filter=slave` found none.
- A long call, such as a save with `waitSeconds`, could reply with an error after its work ran, if RimWorld lost focus during the wait.
- A call that timed out after the game had started it could be done twice by a retry without `requestId`. A timeout now only happens before the work starts, and says so.
- `advance_time` missed colonists who were carried, in a container or on a caravan, so their downing or death went unreported.
- Retrying a delete of a zone, an allowed area or a bill with the same `requestId` said it was not found; it now returns the first result. `set_bill` takes a `requestId` for this.
- After another game was loaded, the old one stayed in memory until later calls cleared it.
- Days of food left now count what prisoners eat, and only predators hunting the colony's people or animals count as threats.
- A wrong `mapId` said no map was loaded; it now lists the maps.
- The connected count counted every caller since startup; it now counts the agents active in the last minute.
- The RimMCP button's status tooltip flickered while it updated.
- Reading a pawn's medicine to carry no longer adds a setting to the pawn.
- A request that fails with an error is written to the game's log once, with its stack trace, for bug reports.

## [1.1.0] - 2026-10-18

### Added

- Sessions: `save_game`, `load_game` and `leave_game` run as operations you can follow with `get_operation` and stop with `cancel_operation`, and `list_saves` shows each save's game version, whether its mods match, and commitment mode. A save counts only once verified, replacing a loaded colony always needs a save first or an explicit discard, and saving first holds the game unchanged until it is replaced, so nothing done after the save is lost. Commitment mode keeps the game's own save rules.
- New games, set up through the game's own screens while you watch:
  - `start_setup` opens them for a scenario from `list_scenarios`, with `get_setup`, `setup_back` and `cancel_setup`.
  - Storyteller and difficulty, preset or custom (`set_setup_storyteller`), the world (`generate_world`), and the starting site: `find_starting_sites` searches by biome, terrain, water, climate, growing period and distance to other factions, and `choose_starting_site` picks one.
  - Ideoligion: classic, a preset, a saved one, or a custom fixed or fluid one (`set_setup_ideoligion`), with its memes, culture, styles and precepts edited under the screen's own rules (`edit_setup_ideoligion`).
  - Colonists (`set_starting_pawns`): arranged, given an age and xenotype, rerolled until they meet skill, passion, trait, work, xenotype and age criteria, and named.
  - A change you make stops the agent's next step, and `start_game` asks you to approve the colony. The Unattended game setup setting, off by default, lets agents start it without you, answering the game's questions with `answer_confirmation`.
- `get_events` shows what the game is telling you: alerts and who or what they concern, letters waiting and their options, and the History tab, read from where the agent left off, with nothing repeated and entries the game dropped first flagged.
- Decisions, which count as ordinary play, need no approval and show in game: `answer_letter` answers a letter in its own dialog or dismisses it, `respond_to_quest` accepts a quest for a chosen reward and colonist or dismisses or restores it, and `answer_dialog` answers what an answer leads to, such as a letter's next page, an "are you sure?" box, or how many to pick up. Dialogs stay on screen so you can answer first, and a waiting dialog stops `advance_time` until it is answered.
- `assign_owner` sets the owners of beds, thrones and other buildings, with the Assign dialog's checks.
- Right-click menus and buttons:
  - `list_pawn_actions` and `choose_pawn_action` use the menu a pawn gets on a thing or cell, so any order it offers works, such as capture, arrest, strip, or prioritize.
  - `list_gizmos` lists the buttons a building or pawn shows, `set_building_toggle` sets building toggles (power switches, doors held open, medical beds, hold fire), and `use_gizmo` presses the rest, checking targets with the button's own rules, such as a mortar's attack or a psycast.
  - Mods' options and buttons work too, marked with their mod. A Safety setting, Mods' menu options and buttons (on by default), turns them off.
- Guardrails for all of these: what agents cannot finish yet, such as trading, rituals, the comms console, the world map, or a child's growth moment, is refused before anything runs or left to you; choices read before something changed, or before another game was loaded, are refused; and agents wait while you are aiming and never touch your selection, camera or map.
- New access groups: Decisions (on under Full control and Control) and Game setup (Full control only).

### Changed

- `list_quests` follows the Quests tab: by tab, without hidden quests, with what an offer needs (requirements, expiry, reward choices, who can accept it) and, once accepted, the accepter and the reward chosen.
- Settings are in tabs (Connection, Access, Activity, Safety) under an Agents on master switch. Access browses and searches every tool by group and turns single tools on or off on top of the access level, and Activity counts calls per tool.
- Agents see only the tools that are on, and are told when that changes.
- A RimMCP button on the bottom bar shows whether agents are on and working, and pauses them or changes the access level in a click.
- Tool descriptions are about a fifth shorter, so agents load less.
- While RimWorld loads, saves or changes games, agents get a 503 instead of reading a half-built game.

## [1.0.0] - 2026-10-17

### Added

- Colony control, through the game's own designators, right-click menus, and placement rules, so every in-game check applies and refusals give the game's reason:
  - Storage and zones: `set_zone` (stockpiles and growing zones), `set_storage` (priority, categories, things, and special filters such as AllowRotten), `set_area` (Home and allowed areas), and `set_growing_zone`.
  - Work orders: `designate` (forbid, haul, cut, harvest, chop, mine, deconstruct, cancel), and `check_placement` and `place_blueprint` for building.
  - Pawn orders: `order_pawn` to equip, wear, move, attack, rescue, or tend, replacing the current job or queued like a shift-click.
- Time control: `set_game_speed`, and `advance_time`/`get_advance` to run the game for 0.01 to 24 in-game hours, then pause, stopping early when a colonist dies, goes down, is hurt, or has a mental break, or on hostiles, low food, or a threat letter.
- Finding things: `find_things`, and `get_map_view`, a text map with colonists by letter, other pawns, terrain, and roof and designation layers.
- Blockers that say why something will not happen: bills (ingredients, workers, fuel, power), growing zones (season, sowable cells, growers, and why sown plants are not growing), blueprints (materials, skill), and research (no bench or researcher).
- The dashboard tracks food: stored meals and raw nutrition, daily use, days left, what rots soon, and the trend, with risks for hungry pawns, blocked bills, and rotting food.
- Safe retries: commands that create or order something take `requestId`, and a retry returns the first result without acting again, so it never undoes what a player did in between.

### Changed

- Access presets (Full control, Control, Administration, Read only) and per-group switches replace Allow changes, which carries over. Turning RimMCP or a group off applies at once, also to requests still waiting and a running advance, and writes and time control are refused during Multiplayer sessions.
- Stockpiles report what they accept, by category and including special filters, building limits, and quality and hit point ranges, instead of an ingredient summary.
- Power is reported in watts (`netPowerW`), and stored food uses the game's Low food count (`storedHumanNutrition`).
- The proxy runs tool calls concurrently, honours cancellation, and fails at once when RimWorld is in the background with Run in background off.
- Def search and large reads cost far less main-thread time, bursts of requests are spread across frames, and the settings log shows each request's main-thread time.

### Fixed

- Commands follow the game's own checks for drafting, prisoner modes (Convert now works), work priorities, animal designations, and bills.
- Reads no longer log errors, modify the save, or reveal anything under fog, such as an unopened ancient shrine's sleepers and loot.
- `get_environment` lists real rooms only, without doorways or the outdoors.
- `search_defs` finds modded def subclasses, and `list_work` lists every active work type.

## [0.5.6] - 2026-10-13

### Changed

- Declare RimWorld 1.7 support while retaining the shared .NET Framework 4.7.2 build for RimWorld 1.6 and 1.7.

### Fixed

- Read research definitions, quests, ideologies, and world context at the main menu without dereferencing a missing game or world. Research progress and completion are omitted when no colony is loaded.
- Return a controlled error when setting research without a loaded colony.
- Include the remaining repeat count in production bill reads.
- Return numeric pagination cursors matching the MCP tool input schema.
- Respond to MCP `ping` requests without contacting the game bridge.

## [0.5.5] - 2026-10-11

### Changed

- switched proxy to rust, package size down to 8mb 🦀

## [0.5.4] - 2026-10-11

### Changed

- reduced mod size by trimming dependencies

## [0.5.3] - 2026-10-10

### Added

- Mod inspection with loaded and installed inventories, load order, loader warnings, dependencies, assemblies, and settings panel discovery.
- Recent in-game log reads with severity/search filters and optional stack traces.
- Game settings tools for storyteller/difficulty presets, background running, pause options, autosave interval, and master/music volume.
- Defining mod information in definition search and detail results.
- Paused state and selected game speed in game context.
- A manual GitHub Actions workflow to sign and notarize both macOS helpers using a Developer ID Application certificate.

### Changed

- Rename the mod to **RimMCP** across the artwork, descriptions, settings, and messages.
- Rename the access toggle to **Allow changes** to cover colony commands and global game settings.

### Fixed

- Return game context at the main menu without requiring a loaded world.

## [0.5.2] - 2026-09-28

### Changed

- Rename the public mod to **Rim-MCP**, including its artwork, descriptions, settings, and messages. Existing package IDs, MCP configuration, and internal paths stay unchanged.

## [0.5.1] - 2026-09-28

### Changed

- Use the full Workshop description in the in-game mod page, with plain headings and lists that render in RimWorld.

## [0.5.0] - 2026-09-28

### Fixed

- Simplify the pawn-assignment tool schema so MCP clients can discover all arguments.
- Bundle native .NET runtime libraries and their license notices with the connection helpers.
- Restore the Unix helper's executable permission when it is missing after installation.

### Added

- An **Allow colony changes** setting, enabled by default, that can block commands while keeping reads available. Existing configurations without this setting also default to enabled; a saved off setting stays off.
- Workshop description and final 1280 × 720 preview artwork with editable SVG source.
- Clean release packaging with a Workshop folder, ZIP archive, and SHA-256 checksum.

### Changed

- Settings labels and bridge health responses now distinguish read-only access from enabled colony commands.

## [0.4.0] - 2026-09-27

### Fixed

- Reject target-count bills for recipes whose product counter cannot support them.
- Contain HTTP client disconnect and listener shutdown errors within the bridge request handler.
- Calculate calendar fields from absolute game ticks while preserving elapsed `ticksGame` values.
- Return protocol errors for malformed MCP request envelopes without terminating the proxy.

### Added

- Production command tools and endpoints: `set_bill` (update/delete) and `add_bill_to_workshop` (add).
- Request queue limits and rate limiting (HTTP 429) to the main thread dispatcher under heavy load.
- Multi-platform packaging and launcher scripts to support native proxy execution on Windows, Linux, and macOS (arm64/x64).

### Changed

- Paginate threats before constructing response objects and count threat categories in a single pass.
- Increased the main thread dispatch wait timeout to 10 seconds.
- Downgraded the MCP proxy target framework from .NET 10.0 to .NET 8.0.
- Updated the mod's configuration generator to delegate execution to the platform-specific launcher scripts.
- Replaced duplicated bridge route and MCP tool catalogs with a shared manifest and `/v1/tools` introspection endpoint.
- Made def search mod-aware by discovering loaded def subclasses and accepting arbitrary def kind names.
- Made production bill repeat/store mode settings def-driven, including stockpile targets for `SpecificStockpile`.
- Consolidated repeated summary DTO construction for pawn, thing, building, workshop, bill, and faction responses.
- Hardened JSON serialization so non-finite numeric values emit `null` and unsupported DTO values fail explicitly instead of falling back to `ToString()`.

## [0.3.0] - 2026-05-26

### Added

- Typed MCP command tools and PUT endpoints for pawn drafting, work priorities, Assign-style pawn settings, animal designations, animal training, and current research selection.
- Ideoligion read tools for listing and inspecting Ideology beliefs when the expansion is active.
- MCP tool annotations for read-only reads, idempotent commands, destructive commands, and closed-world bridge behavior.
- Pawn assignment, ideoligion identity, and animal training details in pawn reads when requested with full detail or targeted `include` sections.
- Request body size limit for command payloads.
- MIT license, contributor licensing note, and RimWorld/Ludeon EULA notice.

### Changed

- Refactored bridge dispatch to a unified method-aware route table shared by read and command endpoints.
- Simplified MCP proxy endpoint definitions with method-aware metadata and templated paths.
- Moved map, pawn, and def resolution into shared command helpers where appropriate.
- Removed `sinceTick`/`notModified` read controls so reads always return current game state.
- Reduced allocation work in zone and resource reads by avoiding unnecessary cell/resource rescans.
- Removed the hard-coded local RimWorld managed DLL path from the mod project.

## [0.2.0] - 2026-05-25

### Added

- HTTP read endpoints for production workshops and available bills
- MCP tools for production workshops and available bills

## [0.1.0] - 2026-05-25

### Added

- Initial RimWorld mod bridge exposing a token-protected local HTTP endpoint.
- Bundled MCP stdio proxy for MCP-compatible clients.
- Shared read response envelope with schema version, tick, map id, truncation metadata, and structured data payloads.
- Core colony inspection tools: game context, colony status, pawns, resources, work, production, bills, zones, environment, power, research, quests, world, threats, buildings, and defs.
- Detail, include, pagination, map selection, and ids-only controls for supported read tools.
- RimWorld mod settings flow for copying MCP client configuration.

[2.2.0]: https://github.com/silentpickle/rimcp/releases/tag/v2.2.0
[1.2.0]: https://github.com/rakanssh/rimcp/releases/tag/v1.2.0
[1.1.0]: https://github.com/rakanssh/rimcp/releases/tag/v1.1.0
[1.0.0]: https://github.com/rakanssh/rimcp/releases/tag/v1.0.0
[0.5.4]: https://github.com/rakanssh/rimcp/releases/tag/v0.5.4
[0.5.3]: https://github.com/rakanssh/rimcp/releases/tag/v0.5.3
[0.5.2]: https://github.com/rakanssh/rimcp/releases/tag/v0.5.2
[0.5.1]: https://github.com/rakanssh/rimcp/releases/tag/v0.5.1
[0.5.0]: https://github.com/rakanssh/rimcp/releases/tag/v0.5.0
[0.4.0]: https://github.com/rakanssh/rimcp/releases/tag/v0.4.0
[0.3.0]: https://github.com/rakanssh/rimcp/releases/tag/v0.3.0
[0.2.0]: https://github.com/rakanssh/rimcp/releases/tag/v0.2.0
[0.1.0]: https://github.com/rakanssh/rimcp/releases/tag/v0.1.0
