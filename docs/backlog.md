# Backlog

Known problems and small jobs that are worth doing but not urgent. Add an item when you find something you won't fix now;
delete it when it lands, and name the commit that fixed it in that commit's message.

Each item says where it is, what is wrong, why it matters, and roughly what the fix is.

## Bugs

### A ThingDef subclass has one kind as a def and another as a type

- **Where:** `RiMCP/Source/Read/DefReadService.cs`, `KindForDef` and `KindForType`.
- **What:** a mod's subclass of a listed type, such as `class MyThingDef : ThingDef`, reads as kind `thing` for each of
  its defs (`KindForDef`), but its type is named for itself, `myThing` (`KindForType`), and sorts as unlisted.
- **Why it matters:** an agent that lists kinds and then searches by one can see `myThing` in one place and never find
  those defs under it, because they come back as `thing`.
- **Fix:** decide which name is right (probably the listed parent's, `thing`) and make both functions agree. The pin
  `Y1_def_kinds` in `ReadCoreChecks.cs` asserts today's split on purpose, so the fix changes that check, in its own fix
  commit. Small.

## Not doable yet

### Piloting a gravship

- **Where:** `RiMCP/Source/Command/GameActions.cs`, `CompPilotConsole` in `Origins`.
- **What:** after the launch ritual the game picks the destination with `TilePicker`, then the player places the whole
  ship on the new map with a designator of its own. Neither is a window or a targeter, so the console is refused.
- **Fix:** offer the tile picker as a dialog that takes `aimTile` (its validator gives the reason in a message), and the
  landing as one that takes a cell and `rotation`. Medium, and it needs an Odyssey save with a finished ship.

### Fishing zones

- **Where:** `RiMCP/Source/Command/ZoneCommandService.cs` (`set_zone` makes stockpiles and growing zones), and
  `OrderNames.cs`, which says no tool makes a fishing zone.
- **What:** the zone belongs to Odyssey, which is not on in the game, so it can't be tried. The fork
  [eduardoalvara2/rimcp](https://github.com/eduardoalvara2/rimcp) has one (`682f925`, `1afde51`), which its own
  changelog calls untried.
- **Fix:** a third kind for `set_zone` through the game's own fishing designator, once Odyssey is on. Its other
  orders and areas (foundations, sand clearing) already go through `designate` and `set_area`. Medium.

## Gaps

### Nothing warns before a roof falls

- **Where:** `RiMCP/Source/Command/DesignationCommandService.cs` and `AreaPaint.cs`.
- **What:** when a wall, column or rock that holds a roof goes, roofs left more than 6.9 cells from a support, or not
  joined to one, fall on what is below, and a thick mountain roof kills. `designate` warns about lost power only, and
  about nothing when mining. The game gives no warning of its own either.
- **Fix:** one helper that works from the cells or things marked, not from the kind of order, so it also covers
  `MineVein`, which marks a whole vein from one cell, and thick roofs that `noRoof` would cut off from their support. Medium.

### `designate` has no preview

- **Where:** `RiMCP/Source/Command/DesignationCommandService.cs`.
- **What:** an order is given and then reported. For orders that act at once (`Claim`, `Adopt`) an agent can't see
  beforehand what a call would take.
- **Fix:** a `preview` that stops before marking, for cells and things alike. Medium.

### Nothing says that a colonist has no bed

- **Where:** `RiMCP/Source/Read/DangerRooms.cs` would be the place.
- **What:** the game's own alert stops after day 30, and `cutOff` is silent when the map has no such bed at all. An agent
  finds out only by asking for `owns` or `freeFor`.
- **Fix:** a minor danger for colonists who need rest, own no bed and have no free one. Small.

### Prisoners walled in are not a danger

- **Where:** `RiMCP/Source/Read/ColonistAccess.cs`.
- **What:** `cutOff` leaves prisoners out. They eat only what is in their cell, so the check has to ask whether food is
  in the cell or a warden can walk to it.
- **Fix:** a second set of targets for prisoners. Small.

### `assign_owner` names owners in the longer form

- **Where:** `RiMCP/Source/Command/OwnerCommandService.cs`, `Result`.
- **What:** its reply gives owners as full id objects and has no `freeSlots`, while the reads use `{id, name}`.
- **Fix:** use `OwnerRead`'s row. It changes the `assign_owner` replay goldens. Small.

## Tests

### Test codes R0–R3 and B1–B4 are each used for two different things

- **Where:** `tests/CompatibilityRegression/`.
  - R0–R3: `DangerRowChecks.cs` and `DangerProbeChecks.cs` (danger rows and probes), and `RescueRaceChecks.cs` (rescue
    races).
  - B1–B4: `ErrorClarityChecks.cs` (error wording), and `ConstructionChecks.cs` and `BuildingPlanChecks.cs` (building).
- **What:** for example `B1_save_limit` and `B1_cooler_sides` share a code, as do `R2_not_bleeding` and
  `R2_unarmed_fighter`. The full names differ, so nothing breaks, but the code alone no longer identifies a check.
- **Fix:** give one family of each pair a new free letter, and rename it in every place the code appears (`Test(...)`
  name, docs, baselines). Pure renames. Small.

### Six replay cases are not recorded yet

- **Where:** `tests/Replay/suites/fixture_cases.json` has the six as they should be. The old ones are still in
  `tests/Replay/suites/`, with a golden of the same name for each:
  - `rituals.json`: `M4_execution_cast`, `M4_execution_twice` and `M4_execution_args` all stop at "You need an
    executioner", like `M4_execution_spot`; `M4_start_role` is blocked by the cold and the lack of a spectator.
  - `place_blueprint.json`: `M8_satisfied_existing`, and `selectors.json`: `W1A_placement_rectangle`, both stop at "Door
    cannot be rotated".
- **What:** each old one passes, but its golden is that early refusal. `fixture_cases` has no golden, so no replay casts an
  execution, starts a ritual, finds a placement already there, or searches a rectangle with a material yet.
- **Fix:** in a running game, make the save with `tests/Replay/make_fixture.py`, which no live game has tried, fix what
  it stops at, and record the suite ([how](verification.md#the-fixture-save)). Then take the six out of the old suites
  and goldens. Small, but it needs the game running.

## Housekeeping

### Delete the old mod backups

- **Where:** next to the installed mod in `RimWorldMac.app/Mods/`:
  - `RimMCP-Campaign-Fork.bak-2026-11-29`: the mod before the first cleanup build went in.
  - `RimMCP-Campaign-Fork.bak-2026-11-30`: the build from `main` at `75a0138`, before the split functions went in.
- **What:** rollback copies only. The build installed on 2026-11-30 passes every replay suite.
- **Fix:** delete them once you no longer want a rollback. Outside the repo; the owner's call.

## Complexity

### 7 functions are still over the hard limit of 20

Two batches on 2026-11-30 split the 26 worst, each pinned first. These are left, and each needs its own way to pin:

- `DecisionCommandService.AcceptQuest` (26): needs a quest open in a save.
- `SetupCommandService.SetStartingPawns` (26), `SetupCommandService.CustomDifficulty` (23), `SiteSearch.Run` (23) and
  `SetupController.Fingerprint` (24, nesting 9): new-game setup only, so offline pins only, as the ideoligion edit had.
- `GameSettingsCommandService.SetSettings` (25): writes the real prefs file, so the pin must not.
- `Confirmations.Await` (22): waits on a game dialog.

`uv run scripts/complexity.py --report` lists them with the functions between 16 and 20. When none is left over 20,
add a rule to `scripts/complexity.py` that fails any baseline entry over the hard limit.

### Some split functions are pinned only partly

- The ideoligion edit (`SetupCommandService.EditIdeoligion`, `ApplyEdit`, `IdeoEditor.AddOptions`) runs only in
  new-game setup, which a replay cannot reach, and `IdeoUIUtility` cannot load under Mono. Its offline golden covers
  every refusal and most outcomes; the listing of addable options, applied adds and replaces, randomize, applied memes,
  creating the first ideoligion and Next were moved unchanged but are not pinned.
- Not pinned anywhere: a zone split (the game keeps the piece holding its first cell, and shuffles cells per load),
  night-time `notGrowing` reasons (the game refuses `advance_time` right after a load), a running tend timer, an
  infection's rising immunity, bleed-out estimates, a pawn in bed, and the "Ideology is not active" refusal.
- From the second batch: `SerializePawn`, the derived map layers, `FindThings`, `GetInfo`'s found cards and the gizmo
  and order branches are pinned live only (Mono cannot load what they call). Not pinned anywhere: a drafted, downed or
  broken pawn's row, a slave, unexposed ore, a fogged pen boundary, a door held open, a repeat that stops part way,
  ability targets, a ranged pawn inside its minimum range, a wanted trait the pawn has, and building storage live.

