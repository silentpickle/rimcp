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
5. builds and runs the compatibility harness, under Mono outside Windows. Three checks need Unity's
   runtime and fail under standalone Mono; the script accepts exactly those three (codes `U1`–`U3`).
   [Harness notes](../tests/CompatibilityRegression/README.md)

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
| Time and dialogs | On a copy with research nearly done, advance once with `stopOn: []` and once with `["researchDone"]`; answer the completion window through `answer_dialog`; the next advance moves the clock. A retry with the same `requestId` returns `changed: false`; a fresh ID on the answered page is refused. |
| Digest and revisions | `get_turn_digest` stays under 2 KiB, including at a blocking window. A `list_pawns` read with `trackRevision` gives an empty delta when repeated; drafting one pawn upserts only that row; a reload gives `reset`. |
| Rituals | On an Ideology save, preview a role change, try an invalid target or cast, start the valid cast, replay the `requestId`, and advance until the role holder changes. |
| Scenarios | `preview_scenario` for Crashlanded and Naked Brutality at the main menu and while a colony is paused; the paused clock doesn't move. |
| Caravans | Draft, commit and replay the commit (one formation); refuse a stale draft and an overweight plan; travel, answer a home dialog that stops travel, arrive, and return to the loaded home map. |
| Peace talks | On a copy of a save with an active peace talks site and a caravan on the world map: `list_world` shows the site; `preview_caravan_route` with `action: "peaceTalks"` is `accepted`, and with `visit` or `enter` it is refused; `preview_caravan_draft` accepts the site as `targetId`; `set_caravan_route` makes it the caravan's `arrivalAction`; replaying the `requestId` changes nothing; on arrival the site is gone and a letter gives the outcome. *Recorded 2026-12-23 on 1.7.5041 rev1065, fork `3556560`, on a Dominion save:* the preview, the refused `visit`, the order, the replay, the arrival and the letter all passed. Not run: `enter`, and the draft with the site as `targetId`. |
| World | `list_world` gives `goodwill` equal to the Factions tab's for each listed faction and none for hidden ones, `defeated: true` for a faction with no bases left, and `tilesFromHome` 0 for the home map and a plausible distance for a known settlement. *Recorded 2026-12-23 on 1.7.5041 rev1065, fork `3556560`, on a Dominion save:* passed, with goodwill compared to the comms console's menu instead of the Factions tab. |
| Mood thoughts | With a pawn who is addicted but not yet in withdrawal (the thought's first stage is invisible and has no label): `list_threats`, `get_colony_status` and `get_pawn` with `include: ["thoughts"]` all answer, and the thought's `label` is its def name. *Recorded 2026-12-23 on 1.7.5041 rev1065, fork `3556560`, on a Dominion save:* passed for a captive with `PsychiteWithdrawal`. |
| Trading | On a disposable save with a powered comms console and orbital trade beacon, silver and a sellable stack beside the beacon: turn on development mode and **Test incidents**; `spawn_test_incident` `orbitalTrader` gives a `traderId`; `preview_trade` lists it with no `blockedBy`, then gives the negotiator, both sides' silver and the rows; `commit_trade` buying one of a row and selling one of another changes silver by the previewed prices, a drop pod lands by the beacons, and replaying the `requestId` changes nothing; a line over the trader's count and a deal over the colony's silver are refused. Save as **Tradetest - ship in orbit**. With **Test incidents** off, `spawn_test_incident` is missing from `tools/list`. *Recorded 2026-11-29 on 1.6.4871 rev597, fork `9160e4f`, with a trader caravan instead of a ship:* the trader list, the preview, buying one and selling one (silver 921 to 873), the `requestId` replay, the refusal of an unaffordable deal, and the ship refused without a comms console all passed. *Recorded 2026-11-29 on fork `23520ac`, on the disposable Tradetest colony:* the ship deal (buy a component, sell an animal: silver 2000 to 2034, the component by drop pod beside the beacon), a line the trader won't buy refused as the preview's `willTrade: false` said, and settlement trade after a caravan `visit` (silver 300 to 310, goods in the caravan's inventory) all passed. Silver counts only within the beacon's radius, so the fixture keeps it in a silver-only stockpile there. Saved as **Tradetest - ship in orbit**. Hiding the tool with the setting off is not yet verified live. |
| Gifts | On a disposable save with a trader of a neutral faction on the map: `preview_trade` with `gift: true` lists it; with its `traderId` it gives the faction's `standing` and the rows, silver among them; `commit_trade` with `gift: true` raises goodwill by what the gift window shows for the same goods, takes them from the colony, and replaying the `requestId` changes nothing; a gift of 1 silver is refused and takes nothing. With a caravan: `set_caravan_route` `giveGifts` is refused for a neutral settlement, takes the caravan to a hostile one without opening a window or starting a fight, and `commit_trade` gives there. *Recorded 2026-12-23 on 1.7.5041 rev1065, fork `0e5567e`, on a copy of a Dominion save:* passed at a neutral settlement (goodwill 4 to 14 for goods worth 455) and a hostile one (−60 to −50 for 400 silver). Not run: a trader on the map, a ship in orbit, and a comparison with the figure the gift window shows. |
| Mech control groups | On a save with a mechanitor and mechs, which the automated checks can't fake: `list_mech_groups` matches the groups the game draws, and leaves out colonists without a mechlink; `set_mech_group` moves a mech to another group and back; setting a group that has a mech to Recharge or Escort changes what the mech does; with the mechanitor downed it is refused with the game's reason; a caravan draft takes a mech whose id is in `pawnIds`, and Escort alone does not add it. *Recorded 2026-12-23 on 1.7.5041 rev1065, fork `0e5567e`, on a copy of a Dominion save:* passed for moves, Recharge, Escort, the refusals and the caravan draft. Not run: a comparison with the groups the game draws, a downed mechanitor, Escort set while a caravan is forming, and a mech drafted without its mechanitor. |
| Bill workers | On a disposable save with two colonists who cook: `set_bill` with `worker` set to one's pawn id; `get_bill` shows `worker` and `workerName`, and the game's bill window shows the same name; only that colonist takes the bill. A colonist who can never cook is refused with the game's words. `anyone` clears it, and `worker` leaves the reply. `slaves` works with Ideology; `mechs` is refused for a recipe no work mech can do. `add_bill_to_workshop` with `worker` adds one restricted bill, and replaying its `requestId` adds no second. *Not yet run.* |
| Gestators and holders | On a save with Biotech, a mechanitor and a gestator: start a resurrect or gestate bill and add a second; `get_bill` on the first shows `forming` with the stage, cycles and time the inspector shows; the second has the blocker `workbenchBusy` naming the first; `get_building` on the gestator lists the mech or corpse in `contents` and the `activeBill`. After it finishes with wastepacks inside, the next bill shows `wasteContainerFull`. With too little bandwidth, `noWorker` gives the game's reason. `get_building` on an occupied cryptosleep casket, growth vat, biosculpter pod and subcore scanner lists who is inside, and `status` matches the inspector. *Not yet run.* |
| Updated mod, open chat | With a chat connected through the new proxy, quit the game, install a build with one more tool, and start it again without restarting the chat: within a few seconds the next reply names the new tool, `get_game_context` has `build.toolListOutdated`, a client that follows `list_changed` can call the tool, and after it lists again the note is gone. Turning a tool off on the **Access** tab gives the same note with `removedTools`. *Not yet run.* |
| Startup guidance | A new chat's first instructions (or `initialize` through the proxy) name main, steward, scribe, tactician, land advisor and researcher, not sentinel or builder, and say to give `advance_time` a speed. *Not yet run.* |
| Food flow and crops | On a save with a sown food field and a cook: `get_colony_status` `food.standingCrops` matches a count of the field, its ripe plants and the `x% grown` on a plant; after six in-game hours `flow` appears, and its eaten, cooked and harvested figures match the change in the pawns' **Records** tabs over that time. A colonist who comes back from a caravan does not make a jump. *Not yet run.* |
| Anomaly | On a save with Anomaly and a held entity: `get_anomaly` gives the monolith's level and what the next needs as its inspector and quest do; `codex` lists what the Entities tab has discovered and nothing hidden; the platform's strength, the strength needed, escape days, activity and study match the entity's inspector and stats; `study` lists the monolith or an obelisk with the hours to its next study. Without the expansion it refuses. *Not yet run.* |
| Def kinds | With Anomaly, `search_defs` with `kind: "creepJoinerFormKind"` finds only those defs, each with kind `pawnKind`, and `kind: "pawnKind"` finds them among the rest; an unknown kind's refusal lists each example once. *Not yet run.* |
| Research list | `get_research` on a colony mid-game lists only projects the research window lets you start, with its cost and progress, and `counts` add up to the whole tree; `availableOnly: false` pages through every project; `detail: "normal"` still gives prerequisites. *Not yet run.* |
| Reference export | `export_reference` writes seven files; `traits.json` has the four Industriousness degrees with their work speed; `xenotypes.json` lists the loaded xenotypes with genes and is an empty list without Biotech; a project's `unlocks` in `research.json` matches the research window. *Not yet run.* |
| Fight | On a disposable save with armed colonists and `spawn_test_incident` `raid`: draft one; `preview_fight` from its own cell and two or three candidate `cells` gives each shot's `distance` and `hitPercent`, or `noLineOfSight` with `blockedBy`, `outOfRange` for far targets, `fogged` or `standable: false` for bad cells, and `noWeapon` for an unarmed colonist; an `attack` order through a wall is refused with the game's label, then the explanation as its own sentence, and a `shot` row. *Recorded 2026-11-29 on fork `23520ac`, Tradetest:* all of it passed except the refusal's wording, which ran into the game's label; fixed in `127d0ae` and rechecked. |
| Roles | Follow [Verify a role](wave-5-roles.md#verify-a-role). |

## Earlier results

Dated results from the November 26–27 waves are kept in git history:
[Wave 2](https://github.com/silentpickle/rimcp/blob/c2b4896/docs/wave-2-workflow.md#recorded-results),
[Wave 3](https://github.com/silentpickle/rimcp/blob/c2b4896/docs/wave-3-workflow.md#recorded-results),
[Wave 4](https://github.com/silentpickle/rimcp/blob/c2b4896/docs/wave-4-campaign.md#recorded-live-verification),
[survey](https://github.com/silentpickle/rimcp/blob/c2b4896/docs/survey-workflow.md), and the
[roadmap's package log](https://github.com/silentpickle/rimcp/blob/c2b4896/docs/roadmap-detail.md#progress).
Wave 5 results are in [role connections](wave-5-roles.md#november-27-verification).
