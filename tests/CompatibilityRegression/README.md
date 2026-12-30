# Compatibility regression checks

This .NET Framework console harness loads the built `RiMCP.dll` and a real game's
assemblies: RimWorld 1.6 on Windows or under Mono, or an installed 1.7. It checks the shared 1.6/1.7 mod without starting
RimWorld, opening a bridge connection, or accessing player configuration or saves.
No game API stubs are used. Definitions and bill objects are created only inside
the test process.

Build the mod first using the repository README. Then, from the repository root:

```powershell
$managed = 'C:\path\to\RimWorld-1.6\Data\Managed'
dotnet build tests/CompatibilityRegression/CompatibilityRegression.csproj -c Release "-p:RimWorldManagedPath=$managed"
& tests/CompatibilityRegression/bin/Release/net472/CompatibilityRegression.exe $managed (Resolve-Path RiMCP/Assemblies/RiMCP.dll).Path
```

Use the same retained 1.6 reference directory used to build the mod. It must
include `Assembly-CSharp.dll` and the corresponding Unity managed dependencies.

## On the installed RimWorld 1.7

One command builds the mod and the harness against the 1.6 references and runs them on
the installed 1.7's own assemblies, on macOS:

```bash
RimWorldManagedPath=/path/to/1.6/references scripts/game-harness.sh [other checkout]
```

`../GameRuntimeHost` loads the same `CompatibilityRegression.exe` and `RiMCP.dll` on
.NET, finds the game's assemblies where Steam installed them, and sends the old
`UnityEngine.*` names to their 1.7 replacement by the game's own redirect table. It never
starts the game and writes nothing to its folder, and it runs with an empty `HOME`, so a
check can't reach the player's options or saves. Set `RimWorldGamePath` when the game is
somewhere else. The Unity-only `U` checks pass here. The reference package is enough to
build against, so no 1.6 installation is needed.

Values that rightly differ on 1.7 are in `NetGoldens.cs`. A check that must fail there goes
in `../GameRuntimeHost/expected-failures.txt` with the reason (none today); any other
failure fails the script.

The same command then scans `RiMCP.dll` for what 1.7 no longer has, and prints a `MISSING`
line for each:

- `types` the runtime can't build, and `references` to a type, method or field that is gone
  or changed its signature (a `MissingMethodException` in play);
- `overrides` of a method the game no longer declares, which nothing would call;
- `handles` and `names`: private members looked up by name, either kept in a static field or
  as `typeof(T).GetField("name")`;
- `texts`: a `"Key".Translate()` whose key isn't in the game's English files;
- `enums`: values the compiler copied from 1.6 that are different now.

It doesn't see a name passed to one of the mod's own lookup helpers (`SetupController`,
`IdeoEditor`, `DifficultySettings`), or the key of a `Translate` with arguments.

This proves the C# against 1.7's code, not the running game: there is no loaded map or
drawn window, and the game's own runtime is laxer than .NET about old mods.

## On RimWorld 1.6

On macOS, run the same executable with Mono (`brew install mono`), using the
game's own managed directory:

```bash
managed="$HOME/Library/Application Support/Steam/steamapps/common/RimWorld/RimWorldMac.app/Contents/Resources/Data/Managed"
dotnet build tests/CompatibilityRegression/CompatibilityRegression.csproj -c Release "-p:RimWorldManagedPath=$managed"
mono tests/CompatibilityRegression/bin/Release/net472/CompatibilityRegression.exe "$managed" RiMCP/Assemblies/RiMCP.dll
```

Under Mono, the three checks that construct the game's commands (`U1_action_origins`,
`U2_audited_origins`, `U3_composed_audit`) fail in `Verse.Command`'s static constructor,
which needs Unity's native runtime, and Mono prints a warning that its class libraries
are out of sync. Every other check should pass. `scripts/check-rimcp.sh` accepts exactly
three failures with a `U` code and that error; give any new Unity-only check a `U` code.

When using the repository-local dependency cache:

```powershell
$env:DOTNET_CLI_HOME = Join-Path $PWD '.dotnet-home'
$env:NUGET_PACKAGES = Join-Path $PWD '.nuget/packages'
dotnet restore tests/CompatibilityRegression/CompatibilityRegression.csproj --source $env:NUGET_PACKAGES "-p:RimWorldManagedPath=$managed"
```

`Program.cs` is the runner: `Run` calls every `Register...Checks()` in order, since some checks
depend on state that earlier ones leave, and the helpers all of them use follow it. The checks sit
in one `*Checks.cs` file per subject. The oldest, such as `MainMenuChecks.cs`, `DialogChecks.cs`,
`AdvanceRunChecks.cs`, `OperationChecks.cs` and `MapSurveyChecks.cs`, cover:

- Survey group clustering at the distance boundary and heading relative to the colony.
- Survey tile routing and edge clipping, overview priority, and connected
  regions with fog borders and dominant background.
- Scaled map tiles with partial edges and deterministic ties, plus exact counts
  from the original cells.
- The advance watchers, including simultaneous stop priority, threat-letter
  aliasing, per-event fields, and the last recorded event before overflow.
- Byte budgets on paged reads, including UTF-8 width, an exact size boundary,
  and cursor recovery when a row is too large.
- Running wall time as a share of elapsed wall time, including pauses, with
  independent samples after each load.

- Main-menu research listing, definition lookup, and definition search, including
  absence of invented `finished`/`progress` values and blockers, and `availableOnly`
  refused without a colony.
- Empty quests, ideology enumeration, and world data without a loaded game; quest tabs
  other than available, active and historical refused; and events refused without a game.
- History paging on entries made in the test: the latest entries without a cursor, then
  every new entry exactly once across pages, including a quest letter numbered before
  others but arriving later and a letter arriving at the cursor's own tick; a message the
  game repeats reported once as repeated; a cursor from another load starting over; and
  gaps flagged from recorded losses after the cursor, but not before it.
- The History watch on the game's own `Archive`, which culls as entries arrive: an arrival
  that culls an entry already read is seen go without a gap; more arrivals between two looks
  than the archive keeps, one culled before the watch saw it, flag a gap for a reader caught
  up before them (and only because of the unseen one); and a reader caught up after them is
  not told again while nothing changes.
- Dialog answers on a scripted dialog: a new page for each question with numbers never
  reused, an answer naming an earlier page refused on a later one with the same buttons,
  changed, disabled, counting-down and covered options refused before anything is chosen,
  and the player answering or closing first, cancel where allowed, and revoked access
  ending the interaction.
- A count dialog taking a value only within its range, and other dialogs taking none.
- A player's answer that leaves a dialog open ending the agent's part, the agent's own answer
  not mistaken for the player's, and changed options making a new page to read.
- Dialog answers keeping their receipts after the dialog is no longer kept, and a mod's dialog
  refused while mods' content is off.
- An answer to a page whose options shrank before it arrived refused with a controlled 409
  before the answer's code is looked up, choosing nothing.
- The agent log: one entry per change with the client that made it; a refusal named by what was
  asked, with the reason; a failure kept apart from a refusal, as it may have partly run; a partial
  batch saying what was applied and what was rejected, and a batch that applied nothing refused;
  a retry answered from its receipt and a busy game adding nothing; and only the newest entries kept.
- Entries waiting on an operation, an advance, or a dialog finishing in place when it ends, without
  polling: a save done, a cancelled load cancelled, an advance ending with what stopped it, work that
  ends before its call is recorded still finishing the entry, and a dialog answered or closed.
- Dialog answers through the router logged once with their client, a retry adding nothing, a
  refused answer logged with what was asked, and a listener of the log that fails never failing
  the call; the log reads back newest first from `/v1/agent-log`.
- Notes limited to one every 10 seconds of real time across loads, and 3 letters per in-game day
  per loaded game, a plain note still allowed when letters are used up; notes logged as the agent's
  words apart from actions; and notes refused without a game or over 280 characters.
- A press that fails after starting targeting: the targeting cancelled, the failure reaching the
  caller, and the dialog settled on a new page so the answer is not taken for the player's; and
  no press run, or targeting touched, while the player is choosing a target. Targeting is
  simulated through the replaceable check and cancel, since the harness has no targeter.
- Letter revisions differing between loaded games.
- Every right-click menu provider and every kind of button in the game present in the
  audit, and the audit naming none the game lacks.
- Options and buttons counted as the game's own only when their code is: a game provider
  running a mod's code, a button with a mod's callback, and a button whose own press handling
  is a mod's are mod content; trading and designator buttons are refused.
- The audit tables naming launching, royal permits, and comms calls run in the faction or ship called,
  and a mod's verb inside a stock button counted as mod content.
- Ability parts that open the ritual window can be pressed, since `answer_dialog` answers it.
- Composed game buttons and options refused by the code they run: an action button running a sealable's code, one
  running a bed's owner code (by its base type's entry), and a thing's option running a
  faction's code (a comms call); an ordinary game button is not refused. A `Command_Ability`
  cannot be made outside the game, since its static fields load textures, so its ability is
  given to the button audit apart.
- A controlled 409 research-command rejection without a game.
- A numeric cursor roundtrip through actual endpoint JSON, including distinct
  subsequent pages and termination on the last page.
- Def search by a def subclass kind, whose defs live in the ancestor's database.
- A main-thread dispatcher that spreads a burst of requests across frames and
  records each request's main-thread time; a request that times out while queued
  never runs and says so, and one already started returns its own reply.
- Receipts and ended dialogs of another game dropped once it is gone, so the old
  game is not kept in memory.
- An `include` section a read tool does not list refused with the sections it has,
  in any case, and any section refused by a tool that has none.
- The `advance_time` run lifecycle, driven by synthetic observations: completion at
  the target tick, interruption by an outside pause or another game, stops on
  changes during the run but not on the starting state, and severity order when
  several things happen in one frame, and a window that forces a pause ending the
  run with endReason dialog (`advance_dialog_blocks`). Observing a live game is a
  live-game test.
- `advance_time` retries recognised across recent runs, with matching arguments
  required for a reused request id.
- `advance_time` stopping when stored food drops below the Low food threshold
  during a run, but not when it was already low.
- Waiting stays bound to one run: `get_advance` answers for the requested run id,
  and a waiting request returns when that run ends, through the real bridge
  dispatch with the test thread acting as the main thread.
- An injected observation failure ends the run and pauses the game, while a pause by
  someone else does not trigger another pause.
- `get_advance` only defaults to a run from the loaded game.
- Load ids that change with every loaded game, and the router refusing a command
  whose `expectedLoadId` names an earlier load.
- Access groups on every tool, preset groups, migration from Allow changes, the
  router refusing disabled groups while the access endpoint stays reachable, and
  turning off Time ending and pausing a running advance.
- Single tools turned on or off as exceptions to their group: dropped when they agree
  with it, a group flipping when all its tools do, presets recognised again, and the
  access endpoint and the router following them.
- Cell rectangles bounded, clipped to the map and de-duplicated; rejected cells
  all counted but listed up to a cap; and request ids: a retry returns the first
  result whatever its outcome (alreadySatisfied and rejected too) without the command
  running again, so it cannot undo what a player did in between; a failed request
  keeps nothing; and a reused id with other arguments or on another map is refused
  before anything runs. Applying zones, designations and orders to a map is a
  live-game test.
- List query fields split on commas, with unknown defNames refused.
- Storage `accepts` by top-level category, leaving out categories the storage
  cannot hold, counting a category as partly or not accepted when a special filter that
  is off refuses some or all of it, naming the storage's and the building's own
  special-filter refusals that could apply to what it holds, and giving the hit point
  and quality ranges where settings and building overlap.
- Growing zones reading each plant's growth, nightly rest, and light from the game's
  own members rather than the fallbacks.
- Map view layers that leave out their rows when they mark no cell, with rows
  running north to south and a legend of only the symbols shown.
- `order_pawn` offering exactly the orders it handles, with `queue`, `x`, and `z` in its
  schema and body, and orders that cannot be queued refused before anything changes.
- Every order class in the game sorted for `designate`: a short name, another tool's, or its
  own with what it takes, needs and what undoes it. Then how one is given, with the test's
  own tools: which cells and things are asked about, what counts as done, when the click
  ends, the reasons for the game's silent refusals, and a mod's order under the player's
  switch and selection. The game's own marking throws dust that needs the engine, so orders
  the game accepts are a live-game test.
- Placement rotations parsed by name, and blockers keeping their kind first and
  dropping empty fields.
- Food trends that wait for six hours of samples and run over the last three days.
- Bill states (active, done, suspended) worked out without changing the bill.
- Storage edits that keep special filters, such as allowing rotten food, as the player
  set them, and report a change to the accepted items even when their count is the same.
- Storage entries that change a special filter only when it is named, refuse ones the
  game or the building fixes, and say which special filters still refuse what an entry
  allows.
- Single-kind ingredients that need one kind with enough, while mixed ones add up.
- `repeatCount` in both summary and full bill serialization, independently of
  `targetCount`.
- Bill settings that the bill dialog cannot produce: non-finite or sub-minimum
  ingredient radii, and unpause thresholds at or above the target. Also checks that
  changing the target moves the unpause threshold as the dialog does.
- Pawn and work reads that leave uninitialized work settings untouched.
- Permanent game conditions without duration lookups.
- Medical care parsing that rejects numeric and comma-separated enum values.
- Real research progress and completion values when a research manager exists.
- Session operations: one at a time, one step per frame, cancelled or revoked only at a
  safe step and after any native step, with the last 32 finished operations kept.
  Retries return the original operation, or an expired answer once its details are
  evicted, for the last 1,000 requests.
- Replacing a loaded colony only with a save first or an explicit discard, and
  commitment mode keeping the game's rules.
- Save verification: a file written by this save, complete, and plain XML with its
  header; the log watch counting errors on the saving thread and seeing its marker;
  and save headers giving version, mods (matched as the game checks) and commitment
  mode.
- Only operation status answering while a game is replaced, and cancelling an
  operation needing its own group.
- Starting sites filtered on a tile's own facts (biome, hilliness, temperature and
  rainfall bounds including their ends, river and road, never water), longest growing
  period first, then the temperature nearest the range asked for.
- Setup commands refused without an open setup, without `expectedRevision`, or with
  a stale one, changing nothing; and `answer_confirmation` refused in visible setup
  and for any question but the one asked, and answered only once. Driving the setup screens
  is a live-game test.
- Settlement distances bounding the nearest counted settlement, with a maximum needing one;
  and custom difficulty settings rounding to their steps and reading and writing as the
  panel shows them (the reciprocal disease interval, fixed wealth time in twelfths, inverted
  checkboxes), checked on a copy.
- Ideoligion names, adjectives, member names and precept names limited to the dialogs'
  lengths and characters, and precept defs sorted into the custom ideoligion screen's
  sections by class.

The newer files (this list has some of them) are registered from `Run` too (the danger rows
and probes from `DangerChecks.cs`), with test names of the form `<CODE>_<word>_<word>`:

- `AdvanceChoiceChecks.cs`: advance stopping on choice letters, threat choices, the default
  stop conditions and letter counting.
- `BridgeServerChecks.cs`: the bridge's listen loop ending, and reporting itself stopped, when its
  listener closes under it.
- `BuildingPlanChecks.cs`: room and building plan expansion against a golden, column edges,
  refused plans and the expansion limit, partitions and line openings.
- `CameraChecks.cs`: zoom levels and edges, the player's camera hold, focus arguments, pan
  duration and the map edge.
- `CaravanOrderChecks.cs`: which arguments each `order_caravan` action takes, who must stay in a split,
  which caravan buttons are pressed, and a merge that waits for an earlier one's question.
- `CaravanCargoChecks.cs`: `drop_caravan_cargo`'s arguments, the row each line names, and the warning that
  dropped goods are destroyed.
- `CaravanArrivalChecks.cs`: which arrival each caravan action makes at a target, peace talks included, the
  refusals, and what counts as a destination.
- `ConstructionChecks.cs`: cooler sides, power reach and powered kinds, blocked builders and
  open rooms.
- `DangerChecks.cs`, `DangerRowChecks.cs` and `DangerProbeChecks.cs`: mental break and harm
  levels, danger stops and order, the danger rows against a golden, and the probes (medicine
  days, prison food, fighters, kidnap risk, power faults, work and skill mismatches).
- `ErrorClarityChecks.cs`: refusals that say what to change (save names, research
  prerequisites, unbuilt workshops, pawn fields, ignored stuff, wild prisoners, trait names).
- `FightPlanChecks.cs`: fight preview ranges, reasons, hit chances, list caps, cell parsing,
  outranging, refusal text and the default fighters.
- `HarnessFollowUpChecks.cs`: the naming dialog, stop history and schedule blocks.
- `PawnOrderChecks.cs`: who a batch refused and why, danger warnings and when they apply, options that
  ask for a target, why an order waits, and light, execution and melee chances.
- `FirePlanChecks.cs`: how near a fire is and how bad that makes it, whether fires grow, and the patches for the home area.
- `GlanceChecks.cs`: which way threats move, the race with an illness, and the stop for hostiles that come close.
- `AccessChecks.cs`: who is cut off from food, a bed or the way out: the least change that opens it, how bad it is, the
  row and the stop, and which door is on the way, on the game's own regions laid out by hand.
- `RoomReadChecks.cs`: a room's bounds, the room a cell is in, and whether a door is open or held open.
- `FaithBuildingChecks.cs`: whose altar or ideogram a placement is, and what the reply says of it.
- `NotificationChecks.cs`: which letters `clear_notifications` leaves for an answer, and its arguments.
- `RescueRaceChecks.cs`: whether a rescue beats bleeding out, and its edges.
- `TestIncidentChecks.cs`: the developer gate on test incidents, the setting that hides them,
  their arguments, and a wanderer joining.
- `StayChecks.cs`: who is here only for a quest, what ends their stay, which of the game's timers are told and which
  stay hidden, a quest's countdowns, and a colonist on loan.
- `JoiningChecks.cs`: whether an outsider would join for each way of taking them in, a prisoner's numbers as the
  Prisoner tab gives them, and the refusal that names Offer help.
- `ThoughtLabelChecks.cs`: a mood thought the game cannot label named by its def, other failures surfacing.
- `WarDeclarationChecks.cs`: when an attack needs `declareWar`, what its refusal says, and the
  goodwill limits.
- `CaravanSettleChecks.cs`: which actions take a tile, tile ids, the search for tiles nearby, and
  `settle_caravan`'s refusal without `confirm`.
- `LaunchChecks.cs`: load lines and counts, a second load refused, launch range, choosing an arrival, reading its kind from the
  game's option, and what is still to load.
- `BillWorkerChecks.cs`: which workers a bill's menu offers for a recipe, and how a restriction reads.
- `AutonomousBillChecks.cs`: when a gestator's bill keeps the others waiting, a cycle's time left, and
  finding what a building holds.
- `ToolListChecks.cs`: the tool list's fingerprint, which tells an old proxy its list is out of date.
- `FoodFlowChecks.cs`: food eaten, cooked and harvested per day, pawns joining, and days to grow.
- `AnomalyChecks.cs`: the edge of safe containment, and entities that can't escape.
- `ReferenceCatalogChecks.cs`: a trait's degrees in the reference export.
- `AreaKindChecks.cs`: every kind of area `set_area` paints: names, what each refuses, the two roof areas taking cells
  from each other, work left, the map layer's letters, and `build_roof`'s switch. The game's snow, sand and pollution
  under an area need a running game.
- `CommsCallChecks.cs`: which orders open a window `answer_dialog` can drive, how a call is titled, and
  its closed options.
- `MechGroupChecks.cs`: `set_mech_group`'s refusals, finding a group and a mech, group rows, and which
  requests change nothing. Moving a mech needs a running game.
- `SurgeryChecks.cs`: `set_operation`'s arguments, which warnings need `accept`, places in the order, how
  offered rows are worded and grouped, the warnings about a lost part, a death and a lasting change, and that
  the game's private checks it calls exist.
- `OverlordChecks.cs`: what the presentation tools read and show: the order of pawns on screen, the player's
  camera, inspect tab names, the log feed's cursor and paging, camera and follow arguments, when a
  follow gives way, captions, and when a hidden interface comes back. The rest needs a running game.
- `ChoiceWindowChecks.cs`: which picks answer a window that lists choices, and the members those windows are driven by.
- `NamingInputChecks.cs`: names given to a naming window, their limits, locked fields and the window's refusal.
- `NewGameSetupChecks.cs`: the agent log's entry for a change made while a new game is being set up,
  the planet sizes `generate_world` takes, and the save-name limit in the schemas.
- `SetupPinChecks.cs`: the whole output of new-game setup's branching functions, on setup screens and a small
  planet made in the test: what each screen's fingerprint holds, the custom difficulty's values and refusals, what
  `set_starting_pawns` refuses and hands to its operation, and which starting sites a search finds, keeps and
  pauses at. It runs only on the installed 1.7, and is skipped on 1.6.
- `RitualDialogChecks.cs`: what a ritual window's cast is refused for, the window's members the mod reads,
  and the inputs a dialog's answer may give. Filling a cast and beginning a ritual need a running game.
- `TradeGiftChecks.cs`: gift arguments, gift rows and lines, and the trade session's gift mode.
- `TradeChecks.cs` and `TradeCommitChecks.cs`: tradeable rows, the trade session,
  negotiator choice, trade lines and their refusals, colony and trader silver, and commit
  refusals.
- `TradeFavorChecks.cs`: traders that pay royal favor: rows, lines, rounding, and who gets the favor.
- `TradeWindowChecks.cs`: an open trade window's session, trader and refusals, a session left behind by
  the game, and which windows an agent can close.
- `WorldDistanceChecks.cs`: the nearest home's distance, and none without a home.
- `ZonePinChecks.cs`: `set_zone`'s refusals and their order, what the agent log is told a call is about, its
  receipts' keys, and every outcome of a storage entry, on a game made without its constructor.

The ideology check calls the real private `Ideos()` enumerable shared by both
ideology endpoints. Full endpoint invocation would initialize `ModsConfig` and
native game systems, so expansion activation and endpoint integration remain
live-game tests. The populated research test bypasses `Game`'s native-engine
constructor, attaches a real `ResearchManager`, and seeds its actual progress
dictionary. It does not emulate research calculations.

Exit code 0 means all checks passed; 1 means a regression failed; 2 means setup
failed. To verify the tests detect regressions, run the same executable with a
saved pre-fix mod DLL as its second argument: the checks for each fix should fail
against the DLL built before it, and the controls (such as colony research) should
still pass.
