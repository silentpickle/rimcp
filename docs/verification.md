# Verifying a RimMCP build

How to check a change to RimMCP before relying on it: the automated checks, confirming which build
the game is running, the pinned live replays, and live checks for each area. For how the tools
work, see the [usage manual](manual.md).

## Rules for every change

- Before a refactor, pin the current behaviour in its own test commit. Keep that test unchanged and
  passing through the refactor commit.
- Run the automated checks below.
- Verify the normal MCP path on a disposable save, never the colony a handoff points to. Record the
  build, save name, load ID, tick and what you saw.
- When changing a read, compare UTF-8 payload sizes for the same call under the same conditions,
  with the game paused.

Tool schemas live in the [shared manifest](../Shared/ToolManifest.cs), routes in the
[bridge router](../RiMCP/Source/Bridge/BridgeRouter.cs), and compatibility checks in the
[harness](../tests/CompatibilityRegression/Program.cs).

## Automated checks

Run [`scripts/check-rimcp.sh`](../scripts/check-rimcp.sh) from the repo root on macOS, Linux or Windows
(Git Bash), optionally with the path to RimWorld 1.6's `Data/Managed` folder. Only macOS has been
tested so far. It:

1. runs the static checks below;
2. builds the mod DLL against the game's assemblies;
3. runs the proxy tests (`cargo test --locked`);
4. checks that [the tool reference](tool-reference.md) matches the manifest (rebuild it with
   `python3 scripts/tool-reference.py`);
5. builds and runs the compatibility harness. With RimWorld 1.7 installed on macOS (or
   `RimWorldGamePath` set), [`scripts/game-harness.sh`](../scripts/game-harness.sh) runs it on that game's own
   assemblies without starting the game, and any failure not listed in
   `tests/GameRuntimeHost/expected-failures.txt` fails the script. It then fails on any game member, text or enum
   value the DLL uses that 1.7 no longer has. Otherwise it runs under Mono outside Windows,
   where three checks need Unity's runtime; the script accepts exactly those three (codes `U1`–`U3`).
   [Harness notes](../tests/CompatibilityRegression/README.md)

To check another branch's worktree, run `scripts/game-harness.sh /path/to/it`. A green harness shows the mod's C#
runs against 1.7's code. It doesn't replace the live checks below.

Rebuild the proxy as well as the DLL whenever the manifest changes.

## Static analysis

[`scripts/static-checks.sh`](../scripts/static-checks.sh) is the first step of `scripts/check-rimcp.sh`, which is
the gate: run it before landing work. It is also a CI job, but CI is not enabled on this fork. The pre-commit hook
(`git config core.hooksPath .githooks`) runs the same checks as advice: it reports problems and commits anyway.

Claude Code agents get the complexity ratchet as they work: a `PostToolUse` hook in
[`.claude/settings.json`](../.claude/settings.json) runs
[`.claude/hooks/complexity-check.sh`](../.claude/hooks/complexity-check.sh) after every edit to a C# or Rust file,
tells the agent at once when the edit breaks a limit, and passes warnings along. It never blocks a commit.

The static checks run:

- the complexity ratchet, [`scripts/complexity.py`](../scripts/complexity.py): lizard's cyclomatic complexity and
  nesting for every C# and Rust function. A new function fails over 20 and warns over 15 or nesting deeper than 2;
  a function in `scripts/baselines/complexity.json` may shrink but never grow. `--report` lists them worst first.
- `ruff format --check`, `ruff check` (every rule) and `mypy --strict` on the Python scripts. Existing ruff hits
  carry `noqa` comments and existing scripts are in mypy's `exclude` list in `pyproject.toml`; both only shrink.
- ShellCheck at style level on every shell script.
- `cargo fmt --check` and `cargo clippy --all-targets -D warnings` with the pedantic group on (`McpProxy/Cargo.toml`).
- the .NET analyzer ratchet, [`scripts/analyzers.py`](../scripts/analyzers.py): both C# projects rebuilt with
  `RiMCPAnalyze=true` (every analyzer rule), warnings counted per file and rule against
  `scripts/baselines/analyzers.json`. Counts are exact on the SDK named in `config.toml`.

After a reviewed change that should move a baseline, rewrite it with `--update` and commit it with the change.

## Confirm the build under test

1. Start a fresh MCP client against the proxy built from the same checkout.
2. Check that `tools/list` advertises the tools and parameters you changed.
3. Call `get_game_context`. Compare `data.build.modSha256` with
   `shasum -a 256 RiMCP/Assemblies/RiMCP.dll`, and check `proxyVersion` and `enabledGroups`. A
   rebuilt proxy can keep the same version string, so the hash is the reliable check.
4. Record the save name, `loadId` and tick. If tools are missing, check the client's proxy path, the
   mod's **Access** tab and the proxy's `RIMCP_TOOL_GROUPS`/`RIMCP_TOOLS`.

## Pinned live replays

[`tests/Replay/replay.py`](../tests/Replay/replay.py) replays pinned tool calls against the running game,
through the built stdio proxy, and compares each reply with a recorded one. It covers what the Mono
harness can't: code that needs a loaded map.

- **Suites** (`tests/Replay/suites/*.json`) name a save, the tick it loads at, and their cases: a tool,
  its arguments, `mutates` when the case changes the game, and `continues` when it reads what the cases
  before it changed. Argument values of `"$fresh"` become ids unique to the run, because the bridge
  remembers request ids across loads. Every `"$fresh"` in a run is the same id, which suits a retry case;
  `"$fresh:TAG"` gives one id per tag, so independent changes don't collide. Use and button cases give
  `"$revision"` and `"$gizmo:LABEL"`, which the runner reads from `list_gizmos` just before the call.
- **Goldens** (`tests/Replay/golden/*.json`) hold each reply whole, minus fields that differ between
  identical reads (`loadId`, `revision`, `build`, timings, and any a suite adds under `volatile`). A
  difference prints its path with the old and new value.
- **Reloads**: after a case that changes the game, the save is loaded again before the next case that
  doesn't continue from it, and once more at the end, so each case starts from the save and the game is
  left as it was found. Loading discards unsaved changes, so the runner loads only with `--load`;
  without it, it stops and names the save to load.

The suites use **Replay - Tedshobrad 628831**, a copy of *Tedshobrad - heat wave prisoner* saved with
the current mod list, so loading it asks no questions. Turn on **Pause on load**: the game then runs one
tick and pauses, which is why the suites expect tick 628833 for a save made at 628832. The bridge
address and token come from `RIMCP_URL` and `RIMCP_TOKEN`, or from the repository's `rimcp` MCP server in
`~/.claude.json`.

```sh
cargo build --release --manifest-path McpProxy/Cargo.toml
uv run tests/Replay/replay.py list
uv run tests/Replay/replay.py run dangers --load
uv run tests/Replay/replay.py run reload_check --load
```

| Suite | Pins |
|---|---|
| `dangers` | the reads that report a danger to the colony: turn digest, colony status, threats in full, environment, the work sweep |
| `selectors` | `list_buildings`, `find_things`, `list_plants` and `check_placement`: paging, filters, nearest and radius, edges and refusals |
| `map_layers` | `get_map_view` grids: layers, fog and map edges, one cell, limits |
| `reload_check` | the runner itself: a stockpile made, seen by the case continuing from it, and gone after the reload |
| `zones_pin` | `set_zone` and `set_storage` entries: zones created, grown, shrunk, renamed and deleted, cells refused for each reason, refusals, a retry, and storage entries of each outcome. Not a split: which piece the game keeps follows its per-load cell shuffle |
| `designate` | `designate`: every kind by thing ids and by rectangle, ids that match nothing, refusals, and the id and rectangle caps |
| `place_blueprint` | `place_blueprint`: walls, beds, spots and doors placed, materials, rotation, rooms and cooler warnings, compact replies, and each refusal |
| `plan_preview` | `place_blueprint` with `preview`: costs, existing rooms and blueprints, overlaps, doors, effects, pens, columns and roof support, power |
| `pawn_health` | the health section of `get_pawn` and `list_pawns`: missing parts, tends, scars, addictions, animals, a prisoner |
| `growing_summary` | a growing zone's summary in `list_zones`, `get_zone` and `set_growing_zone`: sown and sowable cells, crops that need more skill, sowing off, a cell nothing can grow on |
| `rituals` | `preview_ritual` and `start_ritual`: refusals, target blockers, a ritual spot built and used, role changes, spectators and their filter |
| `pawn_rows` | a pawn's row in `get_pawn` and `list_pawns`: each detail level by role, each include, projected fields, batch and list reads |
| `derived_layers` | `get_map_view`'s derived layers: whole-map counts, the build-site margins on each edge, colony, fog, water and ore grids, the farmable fertility edge |
| `pen_preview` | pens in a `place_blueprint` preview: enclosed, leaking, closed by a door, gate or wall, the map edge, built rooms and frames, growing zones, the 3600-cell limit on each side |
| `map_symbols` | the symbol `get_map_view` draws for each kind of cell, the fertility edges, and the survey's no-items view |
| `info_cards` | `get_info`: things, defs of each kind, materials, stat queries and paging, and every refusal |
| `find_things` | `find_things` filters `selectors` doesn't reach: the filter section, categories, queries, forbidden and stored, areas, distance ties |
| `bill_settings` | `set_bill` and `add_bill_to_workshop`: every setting, the unpause and skill edges, stockpile choices and every refusal |
| `areas_storage` | `set_area` and `set_storage`: Home and allowed areas painted, created up to the limit, renamed and deleted, storage priority and filters, refusals |
| `gizmos` | `use_gizmo`: toggles, actions, targeted buttons, repeats up to the limit, and every refusal |
| `assign_owner` | `assign_owner`: assign, move, replace and unassign, and who can't own what |
| `prisoner_interaction` | prisoner interaction modes on the save's wild prisoner: refusals and the modes that apply |
| `pawn_orders` | `order_pawn` and `order_pawns`: equip and wear, queued orders, drafted moves and attacks, disabled options, a mixed batch |

`--capture` records a suite's replies as its golden, for a reviewed change or a new suite. The replies
come from the mod the game loaded, so install the build under test first.

## Live checks by area

Run the checks for the areas a change touches, on a disposable save.

| Area | Check |
| --- | --- |
| Survey and map | `get_map_survey` with and without `include: ["movers","notable"]`; `get_map_view` on a named tile matches the same explicit rectangle; a surveyed building's `sampleId` round-trips through `get_building`; a fully fogged tile's `list_buildings` with `scope: "map"` returns no rows. |
| Cells and controls | An `as: "cells"` read at a cooler gives the same ID as `get_building`; `get_info` explains its Power stat; `set_stepper` changes its target by one large and one small step; replaying the `requestId` changes nothing. The food `unforbid` hint moves nutrition from forbidden to allowed. |
| Construction | Place blueprints, then `advance_time` with `stopOn: ["built"]` and a scoped `watch` stops when that building is built; the cell's new building ID matches. `get_construction` verdicts and shortfalls match what's on the map. |
| Closed ways out | On a base with a bedroom corridor: preview a wall across its only opening; `warnings` has one `closesOnlyWayOut` row whose rooms, beds and colonists are the ones behind it. Add a `Door` placement in that wall, or leave a cell open: no such row. Place half the wall, then preview the other half: the row is back. Preview a wall in open ground, and one across a fenced pen's gate: no row. Forbid a room's only other door, then preview closing the first: the room is reported. Time a preview on the largest map you have. *Not run yet.* |
| Plan stages | Preview a perimeter with a door, a partition with a door and a bed in each half, with `stages: true`: two rooms, whose `cells` match `get_environment` once built, and whose materials add up to `materialEstimate`. With too little wood for all of it, `short` first appears at the stage where the wood runs out. Without `stages` the reply is as before. *Not run yet.* |
| Cut power lines | On a grid where a switched-off generator or a battery stands in the line: `designate` `deconstruct` on it; `warnings` has one `cutsPower` row, `losesPower` names the buildings beyond it, and `get_power` shows the same buildings unpowered once it is gone. `cancel` the order. Lay a conduit around it, then order again: no row. Order a wall or a lamp: no row. Mark one of two parallel conduits, then the other: only the second order warns. *Not run yet.* |
| Cut power lines | On a grid where a switched-off generator or a battery stands in the line: `designate` `deconstruct` on it; `warnings` has one `cutsPower` row, `losesPower` names the buildings beyond it, and `get_power` shows the same buildings unpowered once it is gone. `cancel` the order. Lay a conduit around it, then order again: no row. Order a wall or a lamp: no row. Mark one of two parallel conduits, then the other: only the second order warns. *Not run yet.* |
| Map order targets | `designate` `forbid` with the ids of a steel stack and a silver stack and `defName: "Steel"`: the steel is forbidden, the silver is rejected with the reason. With a ripe cocoa tree and a grown oak: `harvest` over a rectangle holding both marks only the cocoa, and again gives `alreadySatisfied`; `cut` with the oak's id is rejected in favour of `chopWood`. *Not run yet.* |
| Uninstall | `designate` `uninstall` a bed: `applied`, again `alreadySatisfied`, and once done `find_things` lists the packed bed. A wall is refused as only deconstructible; a building marked to be deconstructed is refused until that is cancelled. *Not run yet.* |
| Time and dialogs | On a copy with research nearly done, advance once with `stopOn: []` and once with `["researchDone"]`; answer the completion window through `answer_dialog`; the next advance moves the clock. A retry with the same `requestId` returns `changed: false`; a fresh ID on the answered page is refused. |
| Digest and revisions | `get_turn_digest` stays under 2 KiB, including at a blocking window. A `list_pawns` read with `trackRevision` gives an empty delta when repeated; drafting one pawn upserts only that row; a reload gives `reset`. |
| Rituals | On an Ideology save, preview a role change, try an invalid target or cast, start the valid cast, replay the `requestId`, and advance until the role holder changes. |
| Naming windows | On a disposable copy: when the game asks for the faction and settlement names, `answer_dialog` `accept` with two `names` names both; one name, a name over `maxLength` and a name the game refuses each come back with the reason and the window stays. `use_gizmo` on an animal's or a pen marker's rename button gives a dialog of kind `naming`; `names` renames it, `cancel` doesn't. After a birth, the baby letter's **Name baby** answered with `answer_letter` gives one with `suggested` last names. *Not yet run.* |
| Funerals | On an Ideology save where nobody waits for a funeral: `preview_ritual` with the funeral's id at any cell, and at a grave, is `blocked` with "no eligible obligation" and no error; replay suite `rituals` passes (its `M4_funeral_blocked` golden was written by hand). After a colonist's burial, the same call at the grave previews the cast. *Not yet run.* |
| Save names | A fresh MCP client's `tools/list` gives `maxLength` 40 on `save_game` `name` and on `saveFirst`; a 41-character name is refused by the client or with "at most 40 characters". *Not yet run.* |
| Small planet | At the world screen with development mode off: `get_setup` lists `5` among the coverages, `generate_world` with `coverage: 5` ends at the starting site screen with `coverage: 5` and far fewer `tiles` than at 30, `find_starting_sites` finds sites, and `coverage: 10` is refused with the sizes. *Not yet run.* |
| New-game setup | From the main menu, `start_setup`, `set_setup_storyteller` and `generate_world`: the **Agent log** tab lists each with the clock's time, and `get_game_log` has no "the agent log failed" warning. *Not yet run.* |
| Ritual window | On a disposable save with a bestower waiting: `list_gizmos` on the bestower gives **Begin ceremony** with no `unsupported`, or the game's reason in `disabledReason` when the throne room fails; `use_gizmo` returns a dialog of kind `ritual` whose roles, spectators and quality match the window on screen; option `cast` with `spectatorIds` changes the window; `begin` starts the ceremony and the psylink arrives; replaying the `requestId` changes nothing. The same for a psychic ritual (cast its invoker and target first, `begin` is refused with the game's reason until then), a throne speech, anima linking by `choose_pawn_action`, and a birth. `cancel: true` closes the window and starts nothing. *Not yet run.* |
| Scenarios | `preview_scenario` for Crashlanded and Naked Brutality at the main menu and while a colony is paused; the paused clock doesn't move. |
| Caravans | Draft, commit and replay the commit (one formation); refuse a stale draft and an overweight plan; travel, answer a home dialog that stops travel, arrive, and return to the loaded home map. |
| Peace talks | On a copy of a save with an active peace talks site and a caravan on the world map: `list_world` shows the site; `preview_caravan_route` with `action: "peaceTalks"` is `accepted`, and with `visit` or `enter` it is refused; `preview_caravan_draft` accepts the site as `targetId`; `set_caravan_route` makes it the caravan's `arrivalAction`; replaying the `requestId` changes nothing; on arrival the site is gone and a letter gives the outcome. *Recorded 2026-12-23 on 1.7.5041 rev1065, fork `3556560`, on a Dominion save:* the preview, the refused `visit`, the order, the replay, the arrival and the letter all passed. Not run: `enter`, and the draft with the site as `targetId`. |
| Attacks and war | On a disposable save with a caravan near a neutral settlement: `preview_caravan_route` with `action: "attack"` is `accepted` and has `war` with the faction's goodwill now and after; `set_caravan_route` without `declareWar` is refused and says the cost, and goodwill has not moved; with `declareWar: true` the caravan goes, and on arrival a map opens, the letter says relations are now hostile, and `list_world` gives about the goodwill the preview named. At an already hostile settlement there is no `war` and no `declareWar` is needed. *Not yet run.* |
| Settling | On a disposable save with the game's limit on colonies set to 2 or more and a caravan on the world map: `preview_caravan_route` with `action: "settle"` on a tile next to a settlement is refused with the game's reason and lists `canSettleNearby`; `set_caravan_route` with `action: "travel"` and one of those tiles gets the caravan there; `settle_caravan` without `confirm` is refused with the same warnings the game's window shows; with `confirm: true` the operation succeeds, its `mapId` opens with `get_colony_status`, the caravan is gone from `list_caravans`, and replaying the `requestId` founds nothing more. With the limit at 1 it is refused with the game's reason. *Not yet run.* |
| Transport pods | On a disposable save with two fueled pods side by side on launchers, a third apart, colonists, meals, a neutral and a hostile settlement in range: `preview_launch` lists the pods with the fuel and range the game shows; a load over capacity is refused with the game's reason, and so is a group with the pod that stands apart; no loading window is left open or flashes. `commit_launch` `load` with a colonist and meals starts loading, both go aboard as time passes, and replaying the `requestId` changes nothing. `launch` before that is refused and names what is missing. Once loaded, the arrivals at the neutral settlement match the game's menu, both attacks have `war`, and the gift has `loses` with the colonist's name; each is refused without its argument. On the colony's own second map, landing takes `x` and `z`. Launch to an empty tile to form a caravan, and to the hostile settlement to attack at the edge. `cancel` puts a load back. With Odyssey, load and launch a passenger shuttle and answer the question it asks at a settlement. *Not yet run.* |
| World | `list_world` gives `goodwill` equal to the Factions tab's for each listed faction and none for hidden ones, `defeated: true` for a faction with no bases left, and `tilesFromHome` 0 for the home map and a plausible distance for a known settlement. *Recorded 2026-12-23 on 1.7.5041 rev1065, fork `3556560`, on a Dominion save:* passed, with goodwill compared to the comms console's menu instead of the Factions tab. |
| Mood thoughts | With a pawn who is addicted but not yet in withdrawal (the thought's first stage is invisible and has no label): `list_threats`, `get_colony_status` and `get_pawn` with `include: ["thoughts"]` all answer, and none of them names that thought, which the Needs tab hides too (**this last part not yet run**). *An earlier build, which listed the thought by its def name, recorded 2026-12-23 on 1.7.5041 rev1065, fork `3556560`, on a Dominion save:* passed for a captive with `PsychiteWithdrawal`. |
| Trading | On a disposable save with a powered comms console and orbital trade beacon, silver and a sellable stack beside the beacon: turn on development mode and **Test incidents**; `spawn_test_incident` `orbitalTrader` gives a `traderId`; `preview_trade` lists it with no `blockedBy`, then gives the negotiator, both sides' silver and the rows; `commit_trade` buying one of a row and selling one of another changes silver by the previewed prices, a drop pod lands by the beacons, and replaying the `requestId` changes nothing; a line over the trader's count and a deal over the colony's silver are refused. Save as **Tradetest - ship in orbit**. With **Test incidents** off, `spawn_test_incident` is missing from `tools/list`. *Recorded 2026-11-29 on 1.6.4871 rev597, fork `9160e4f`, with a trader caravan instead of a ship:* the trader list, the preview, buying one and selling one (silver 921 to 873), the `requestId` replay, the refusal of an unaffordable deal, and the ship refused without a comms console all passed. *Recorded 2026-11-29 on fork `23520ac`, on the disposable Tradetest colony:* the ship deal (buy a component, sell an animal: silver 2000 to 2034, the component by drop pod beside the beacon), a line the trader won't buy refused as the preview's `willTrade: false` said, and settlement trade after a caravan `visit` (silver 300 to 310, goods in the caravan's inventory) all passed. Silver counts only within the beacon's radius, so the fixture keeps it in a silver-only stockpile there. Saved as **Tradetest - ship in orbit**. Hiding the tool with the setting off is not yet verified live. |
| Trade windows | On a disposable save with a caravan on the road and development mode on, fire the **CaravanMeeting** incident on the caravan (debug actions, world view): `answer_dialog` "Trade" answers with two `dialogs`, the question and one of kind `trade`; `preview_trade` lists the met caravan first with `windowOpen: true`; with its `traderId` it gives the rows and `chosen: "tradeWindow"`; `commit_trade` changes silver and cargo, answers `windowClosed: true`, and `blockingDetails` has the question; "Move on" lets `advance_time` move the clock. Meet another and close the trade window with `answer_dialog` `close` instead. Then trade once by hand with any trader and close the window: `preview_trade` still works afterwards. *Not yet run.* |
| Caravan orders | On a disposable save with a caravan of two colonists and an animal on the road: `order_caravan` `pause` shows `paused: true` in `list_caravans` and the caravan stays put over an `advance_time`; `resume` moves it; `stop` clears `hasRoute`. `split` with one colonist and part of a stack in `lines` gives `newCaravanId`, and the two caravans' cargo adds up to what it was; naming every colonist is refused. `merge` puts them together again (`merged: true`), the world selection is as it was, and replaying each `requestId` changes nothing; two caravans on different tiles are refused. `travel` in `list_caravans` matches the caravan's gizmo. *Not yet run.* |
| Caravan buttons | On a disposable save with a trade request quest and a caravan carrying the goods: `set_caravan_route` `visit` to the settlement; `list_caravans` with `include: ["buttons"]` lists **Fulfill trade offer** with a `description`, and Trade, Attack, Split and Settle as `unsupported` with where to go instead; `order_caravan` `press` with that label answers with the game's question, `answer_dialog` takes the goods, and the quest completes. Without enough goods the button has a `disabledReason` and the press is refused with it. On an empty tile, pressing **Camp** makes a map and the caravan enters it. *Not yet run.* |
| Royal favor | On a disposable Royalty save not hostile to the Empire, with gold in storage and a colonist whose title permits trading with its caravans: `spawn_test_incident` `traderCaravan` with `traderKind` `Empire_Caravan_TributeCollector`; `preview_trade` lists it with `pays: "royalFavor"`; with its `traderId` the rows give gold's favor each and no `buyPrice`. `commit_trade` without `negotiatorId` is refused; selling 1 gold is refused as worth less than 1 favor; selling 200 gives that colonist the favor the reply says (compare the Bio tab's honor), takes the gold, and replaying the `requestId` changes nothing. `gift: true` is refused. *Not yet run.* |
| Caravan cargo | On a disposable save with a caravan on the world map: `list_caravans` with `include: ["inventory"]` gives the rows of the caravan's Items tab, heaviest first, and `massUsed` as its gizmo shows. `drop_caravan_cargo` without `destroy` is refused, naming the goods and the load after, and the cargo is unchanged. With `destroy: true` and a count under a stack, then a count across two stacks, the rows and `load` fall by that much, no window stays open, and replaying the `requestId` changes nothing. An overweight caravan (`immobilizedByMass`) moves again once under its capacity. *Not yet run.* |
| Trader quests | On an Odyssey save with a trader caravan whose trader shows a quest mark: `commit_trade` with it answers `questReceived: true`, `list_quests` has the new quest, and a second trade gives none. *Not yet run.* |
| Gifts | On a disposable save with a trader of a neutral faction on the map: `preview_trade` with `gift: true` lists it; with its `traderId` it gives the faction's `standing` and the rows, silver among them; `commit_trade` with `gift: true` raises goodwill by what the gift window shows for the same goods, takes them from the colony, and replaying the `requestId` changes nothing; a gift of 1 silver is refused and takes nothing. With a caravan: `set_caravan_route` `giveGifts` is refused for a neutral settlement, takes the caravan to a hostile one without opening a window or starting a fight, and `commit_trade` gives there. *Recorded 2026-12-23 on 1.7.5041 rev1065, fork `0e5567e`, on a copy of a Dominion save:* passed at a neutral settlement (goodwill 4 to 14 for goods worth 455) and a hostile one (−60 to −50 for 400 silver). Not run: a trader on the map, a ship in orbit, and a comparison with the figure the gift window shows. |
| Mech control groups | On a save with a mechanitor and mechs, which the automated checks can't fake: `list_mech_groups` matches the groups the game draws, and leaves out colonists without a mechlink; `set_mech_group` moves a mech to another group and back; setting a group that has a mech to Recharge or Escort changes what the mech does; with the mechanitor downed it is refused with the game's reason; a caravan draft takes a mech whose id is in `pawnIds`, and Escort alone does not add it. *Recorded 2026-12-23 on 1.7.5041 rev1065, fork `0e5567e`, on a copy of a Dominion save:* passed for moves, Recharge, Escort, the refusals and the caravan draft. Not run: a comparison with the groups the game draws, a downed mechanitor, Escort set while a caravan is forming, and a mech drafted without its mechanitor. |
| Pawn settings | On a disposable save with a colonist in a mental break and a rescued guest in a colony bed: `set_pawn_assignment` `allowedArea` for the first gives `respectedNow: false` and a `note` naming the break, and the Schedule tab shows the area; `medicalCare` `Best` for the guest shows on its Health tab; `allowedArea` for the guest is refused and names `medicalCare` and the food policy; a visitor walking past is refused `medicalCare`. *Not yet run.* |
| Certainty | On an Ideology save with a prisoner: `get_pawn` gives `ideoligion.certainty` equal to the Social tab's for the prisoner, a colonist and a guest; after `prisonerInteraction` `Convert`, `prisoner.convertTo` is the ideoligion the Prisoner tab shows. Capture `pawn_rows` again afterwards: `certainty` is new in its rows. *Not yet run.* |
| Schedule | `set_pawn_assignment` `schedule` with Sleep 0 to 6 and 22 to 24 replies with `previousSchedule` and `schedule` as blocks, under 1 KB, that match the Schedule tab; the same call again gives `changed: false` and `changedHours: 0`. Capture `pawn_rows` again: its `schedule` rows are now blocks. *Not yet run.* |
| Bill workers | On a disposable save with two colonists who cook: `set_bill` with `worker` set to one's pawn id; `get_bill` shows `worker` and `workerName`, and the game's bill window shows the same name; only that colonist takes the bill. A colonist who can never cook is refused with the game's words. `anyone` clears it, and `worker` leaves the reply. `slaves` works with Ideology; `mechs` is refused for a recipe no work mech can do. `add_bill_to_workshop` with `worker` adds one restricted bill, and replaying its `requestId` adds no second. *Not yet run.* |
| Gestators and holders | On a save with Biotech, a mechanitor and a gestator: start a resurrect or gestate bill and add a second; `get_bill` on the first shows `forming` with the stage, cycles and time the inspector shows; the second has the blocker `workbenchBusy` naming the first; `get_building` on the gestator lists the mech or corpse in `contents` and the `activeBill`. After it finishes with wastepacks inside, the next bill shows `wasteContainerFull`. With too little bandwidth, `noWorker` gives the game's reason. `get_building` on an occupied cryptosleep casket, growth vat, biosculpter pod and subcore scanner lists who is inside, and `status` matches the inspector. *Not yet run.* |
| Operations | On a disposable save with a prisoner, a colony animal, some medicine and a drug: `list_operations` for a colonist matches the Health tab's Add bill menu line for line, greyed lines and their reasons too; for a guest who can walk it gives `noOperations`. `set_operation` `add` with `preview: true` changes nothing; adding a drug to a downed patient books it, a doctor gives it, and it leaves `booked`; replaying the `requestId` changes nothing. Harvesting a kidney from a prisoner is refused with `losesPart` (and `angersFaction` for a non-hostile faction), then booked with `accept: true`; `move`, `suspend`, `resume` and `remove` match the tab. With no colonist skilled enough, booking opens no window and warns `noSkilledDoctor`. `successPercent` matches the doctor's Medical Surgery Success Chance times the recipe's and bed's factors. *Not yet run.* |
| Pawn filters | On a save with a mechanitor's mechs: `list_pawns` with `filter: "mechs"` lists the ones the Mechs tab does and `get_colony_status` counts them as `colonyMech`; `babies` lists a baby in its crib and in a parent's arms (`heldBy` the parent); put a colonist in a cryptosleep casket: `core` and `held` list it with `heldBy` the casket, and `get_pawn` answers for it; no pawn in a sealed ancient casket is ever listed. *Not yet run.* |
| Screen | With a colony on screen: `get_screen` names the center cell under the middle of the screen, its room and zoom, and lists the pawns a person sees there and no others; drag the camera, and `player.movedCameraSecondsAgo` counts up; select a colonist and open Health, and `selected` and `inspectTab` say so; open the Work tab, then a trade or letter window, then the world view, and `mainTab`, `windows` and `view` follow; look at a fogged area, and no pawns under it are listed. *Not yet run.* |
| Log | With two colonists who have talked and one who has fought: `get_pawn` with `include: ["log"]` gives the same lines, in the same order, as that pawn's Log tab, and the battle's heading as `battle`; `get_colony_log` gives the latest entries; let the game run a minute and read again with `since`, and only new entries come back, oldest first, with none missing against the tabs; read with a small `maxBytes` until `more` is false and check no entry repeats or is skipped; reload, and the old cursor gives `reset`. *Not yet run.* |
| Updated mod, open chat | With a chat connected through the new proxy, quit the game, install a build with one more tool, and start it again without restarting the chat: within a few seconds the next reply names the new tool, `get_game_context` has `build.toolListOutdated`, a client that follows `list_changed` can call the tool, and after it lists again the note is gone. Turning a tool off on the **Access** tab gives the same note with `removedTools`. *Not yet run.* |
| Startup guidance | A new chat's first instructions (or `initialize` through the proxy) name main, steward, scribe, tactician, land advisor and researcher, not sentinel or builder, and say to give `advance_time` a speed. *Not yet run.* |
| Assign many | `set_pawn_assignments` with `assignmentKind: "allowedArea"`, an `areaId` and `filter: "colony"` names every colonist and tame animal in `applied`, and pen animals under one reason in `rejected`; the Schedule and Animals tabs show the area; replaying the `requestId` answers the same with `changed: false`; `prisonerInteraction` `Release` is refused. *Not yet run.* |
| Forced apparel | `order_pawn` `wear` an item, then `get_pawn` with `include: ["assignments"]` lists it in `forcedApparel` and the Assign tab shows Clear; `set_pawn_assignment` `clearForcedApparel` names it in `cleared` and the button goes; again gives `changed: false`. *Not yet run.* |
| Inspect tabs | `focus_camera` with `inspect` opens `log` and `bio` on a colonist, `prisoner` on a prisoner, `training` on a colony animal, `bills` on a stove, `storage` on a shelf and on a stockpile zone, and `caravanHealth` on a caravan by `worldObjectId`; each time the tab is on screen and `get_screen` gives it as `inspectTab`. `bills` on a colonist gives `inspectTabs` and a reason, and opens nothing. `inspect: "none"` closes the pane on the map and in the world view. The colony is unchanged. *Not yet run.* |
| Player's camera | Zoom in to `closest`, hold an arrow key for a second, and call `focus_camera` within 5 seconds: it is `held`. Leave the camera alone for 10 seconds, and it moves. *Not yet run.* |
| Food flow and crops | On a save with a sown food field and a cook: `get_colony_status` `food.standingCrops` matches a count of the field, its ripe plants and the `x% grown` on a plant; after six in-game hours `flow` appears, and its eaten, cooked and harvested figures match the change in the pawns' **Records** tabs over that time. A colonist who comes back from a caravan does not make a jump. *Not yet run.* |
| Anomaly | On a save with Anomaly and a held entity: `get_anomaly` gives the monolith's level and what the next needs as its inspector and quest do; `codex` lists what the Entities tab has discovered and nothing hidden; the platform's strength, the strength needed, escape days, activity and study match the entity's inspector and stats; `study` lists the monolith or an obelisk with the hours to its next study. Without the expansion it refuses. *Not yet run.* |
| Research list | `get_research` on a colony mid-game lists only projects the research window lets you start, with its cost and progress, and `counts` add up to the whole tree; `availableOnly: false` pages through every project; `detail: "normal"` still gives prerequisites. *Not yet run.* |
| Reference export | `export_reference` writes seven files; `traits.json` has the four Industriousness degrees with their work speed; `xenotypes.json` lists the loaded xenotypes with genes and is an empty list without Biotech; a project's `unlocks` in `research.json` matches the research window. With Biotech, a xenogerm's or embryo's implant button through `use_gizmo` and `answer_dialog` books it on a prisoner. *Not yet run.* |
| Fight | On a disposable save with armed colonists and `spawn_test_incident` `raid`: draft one; `preview_fight` from its own cell and two or three candidate `cells` gives each shot's `distance` and `hitPercent`, or `noLineOfSight` with `blockedBy`, `outOfRange` for far targets, `fogged` or `standable: false` for bad cells, and `noWeapon` for an unarmed colonist; an `attack` order through a wall is refused with the game's label, then the explanation as its own sentence, and a `shot` row. *Recorded 2026-11-29 on fork `23520ac`, Tradetest:* all of it passed except the refusal's wording, which ran into the game's label; fixed in `127d0ae` and rechecked. |
| Pawn orders in bulk | On a disposable save with a mechanitor and two drafted mechs: `order_pawns` with `move` for both mechs to cells far outside the mechanitor's range, and one drafted colonist to a near cell: `given` is 1, `refused` is 2, and `refusals` has one row with both mechs' names, the game's out-of-range reason and `orders` with their places. Not yet run. The `pawn_orders` replay golden needs recording again: `refusals` and any `warnings` are new fields. |
| Order warnings | On a copy of a save with a sleeping mechanoid cluster: `order_pawn` `move` of a drafted colonist to a cell in a cluster turret's range and sight gives `warnings` with `hostileInReach`, the turret's name, `asleep`, and the range its info card shows; a move to the far side of a wall gives none; a move whose path crosses the range says "The way there passes"; `choose_pawn_action` repairing a mech beside the cluster warns too; near a proximity activator the code is `wakesHostiles`; `order_pawns` lists them at the top with `order`. The orders are all given. Not yet run. |
| Blazes | On a disposable save with development tools, start three separate fires, one in the home area and two outside at different distances: `get_environment` `hazards` has three `blaze` entries, the home one first and then the closer, whose `fires` add up to `summary.fires` and whose `bounds` hold every burning cell on `get_map_view`; `nearestColonyBuilding.distance` is right for each. **Not yet run.** |
| No research project | On a disposable save with a research bench, let a project finish, or start with none chosen: `list_threats` and the digest's `risks.more` have a minor `noResearchProject` row while the game shows its Need research project alert; it goes after `set_research_project`, and a colony with no bench never has it. **Not yet run.** |
| Supply dangers | On a disposable save with 3 colonists and no stored food: the `lowFood` row's `count` is 12 and its label reads 0 stored and a threshold of 12; storing 5 nutrition makes the count 7. The `medicineDays` row's `count` equals `list_resources` `summary.medicine` with some medicine lying outside storage. **Not yet run.** |
| Mech recharging | On a disposable save with a mechanitor, mechs and rechargers: with development tools set a mech's energy to 10%, then in turn fill its rechargers with waste, cut their power, put them outside its allowed area, and set its group to Escort: each time `list_mech_groups` gives the matching `notRecharging.why`, and `list_threats` has a major `mechsNotCharging` row, and a `rechargersFull` one while they are full. With everything put right the mech goes to recharge and both go. **Not yet run.** |
| Bleeding | On a disposable save, damage a colonist with a development tool so that it bleeds but still walks, with nobody free to tend: `list_threats` and `get_colony_status` have a `bleeding` row whose `ticksToBleedOut` matches `get_pawn`, major under a day; the digest's `risks.bleeding` is 1; both go once every wound is tended. **Not yet run.** |
| Hostile sites | On a disposable save with development mode, spawn a mechanoid cluster away from the base: `list_threats` has one `hostileSite` row with `state: "dormant"` (or `countdown` with `ticksLeft` near the game's own text), the turrets' cells and `turretRange` equal to a turret's range circle; `detail: "full"` gives each thing's id; the `hostileSites` danger is minor. Wake it: the row reads `active` and major, and its mechanoids get rows of their own. A map with no hostile buildings has `hostileSites: 0` and no row. **Not yet run.** |
| Options with a target | On a disposable save with a colonist in a hospital bed and spare trousers on the floor: `list_pawn_actions` for a doctor on the trousers gives "Force target to wear" with `asksTarget`; choosing it without an aim is refused with what it takes; with `aimId` of a wild animal it is refused; with the patient's id the doctor's `job` is `ForceTargetWear` and the patient ends up wearing them; with apparel for a missing body part the refusal is the game's message, and again on a second try at once. With Anomaly: **Transfer** an entity to another platform by `aimId`. Not yet run. |
| Waiting orders | On a disposable save, order a pawn in a job the player can't interrupt (vomiting, or deathresting in its last stage): `order_pawn` returns `jobIssued` with `waitsBehind` naming that job and the reason, and the order starts when it ends. The same order to a working pawn, and one given with `queue: true`, have no `waitsBehind`. Not yet run. |
| Fight chances | In the **Fight** setup: give one candidate cell and note its `hitPercent`, move the colonist there with the game paused as soon as they arrive, and `preview_fight` again: `here` gives the same `hitPercent` for a target that hasn't moved, in the open, at night, and with a smoke launcher's cloud between them (`smoke: true` both times). A colonist with a melee weapon has `melee` rows; they match Melee Hit Chance times (1 − the target's Melee Dodge Chance) from the info cards, and 100 for a downed target. Not yet run. |
| Roles | Follow [Verify a role](wave-5-roles.md#verify-a-role). |
| Attack starting | With `spawn_test_incident` `raid` until one stages (or on a save with a siege): `advance_time` with default `stopOn` past the letter ends with `assault`, whose detail goes from `LordToil_Stage` to an attack stage, as `get_map_survey` movers' `stage` then shows. The next run doesn't stop for the same group. *Not yet run.* |
| Hostile losses | On a save with a raid in sight and armed colonists: `advance_time` through the fight lists `hostileDown`, `hostileDied` and `hostileFled` events with names, and the `summary` counts match what the game shows. `stopOn: ["hostileDown"]` ends the run at the first raider down or dead; `["hostilesCleared"]` ends it when the last one is dead, down or running. A raider captured alive is in none of them. *Not yet run.* |
| The dead | `get_pawn` with the id of a raider a run's `hostileDied` event named gives `dead: true` and a `corpse` at the cell the game shows; after the body is buried, `corpse.in` names the grave; in a batch with a living pawn, both rows have data; an id that never existed is still "Pawn not found." *Not yet run.* |
| Baby fits | On a save with a baby at home, `advance_time` runs a day with no `mentalBreak` event while `get_pawn` shows the baby's `mentalState` as `Crying` or `Giggling` at some point. A real break still stops the run. *Not yet run.* |
| Kidnapping | With `spawn_test_incident` `kidnapRaid` and a colonist left to go down near the raiders: `advance_time` ends with `downed`, then a later run with `kidnapping`, naming the colonist and the carrier, before they reach the map's edge. *Not yet run.* |
| Long event replies | On a colony with a dozen or more letters: `get_events` with `limit: 100` at the default `maxBytes` and at 32768 has `letters`, `history.entries` and `history.cursor` each time, within the limit; paging with `lettersAfter` and `since` reaches every letter and entry once, also after dismissing a letter between pages; `letters: "waiting"` lists exactly the letters with `options` or `answeredBy: "player"`. *Not yet run.* |
| Home fires | With `spawn_test_incident` `fire` in the home area, `advance_time` (default `stopOn`) ends with `homeFire` and a cell that burns. A second run goes on while that blaze spreads. A second fire far from the first stops it again. *Not yet run.* |

## Earlier results

Dated results from the November 26–27 waves are kept in git history:
[Wave 2](https://github.com/silentpickle/rimcp/blob/c2b4896/docs/wave-2-workflow.md#recorded-results),
[Wave 3](https://github.com/silentpickle/rimcp/blob/c2b4896/docs/wave-3-workflow.md#recorded-results),
[Wave 4](https://github.com/silentpickle/rimcp/blob/c2b4896/docs/wave-4-campaign.md#recorded-live-verification),
[survey](https://github.com/silentpickle/rimcp/blob/c2b4896/docs/survey-workflow.md), and the
[roadmap's package log](https://github.com/silentpickle/rimcp/blob/c2b4896/docs/roadmap-detail.md#progress).
Wave 5 results are in [role connections](wave-5-roles.md#november-27-verification).
