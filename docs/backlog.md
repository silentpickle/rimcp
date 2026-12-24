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

## Not readable yet

What a player at the screen can see that no tool reads, from an audit on 2026-12-24 of the game's tabs, readouts and
windows against `RiMCP/Source/Read`. Everything else on that list is read.

- **The tab itself:** `focus_camera` opens any inspect tab, but a mod's tab can't be read as text. The game draws an
  open tab in an `ImmediateWindow`, which `WindowDialog` bars; letting `open_window` offer that one window would let
  the reader for [any window](DESIGN.md#any-window) read and press it. Medium.
- **Animals tab:** the auto-slaughter limits (`Map.autoSlaughterManager`) are neither read nor set. A master and the
  follow settings are read (`get_pawn` include `animal`) but can't be set. Small.
- **World tab:** a tile's own page (terrain, growing period, movement difficulty) for a tile with nothing on it. Small.

## Not settable yet

What a player can click on a pawn, a caravan or a tab that no tool does, from an audit on 2026-12-24 of the game's
`ITab_*`, `WITab_*` and `PawnColumnWorker_*` classes.

- **Policies themselves:** `set_pawn_assignment` picks an apparel, food, drug or reading policy; no tool makes or edits
  one. Medium: four windows, two of them with the storage filter `set_storage` already sets.
- **Bio card:** rename a colonist, and renounce a royal title. Small; `answer_dialog` already drives the name window.
- **Gear tab at home:** take off worn apparel, or drop something from a pawn's inventory (`ITab_Pawn_Gear.InterfaceDrop`).
  A weapon can be dropped from the right-click menu. Small, in `order_pawn`.
- **Pens:** which animals a pen takes, and what it auto-cuts (`ITab_PenAnimals`, `ITab_PenAutoCut`); a wind turbine's
  auto-cut is the same list. Small each.
- **Fishing zones:** the Fishing tab (`ITab_Fishing`). Small.
- **Contents tabs:** take one thing out of a transporter, portal, outfit stand, bookcase or gene bank
  (`ITab_ContentsBase`). Medium: each holder ejects in its own way.
- **Auto-slaughter for a species the colony has none of:** `autoSlaughter` is named by an animal, so a limit can't be set
  before the first one arrives. Small, if it is ever missed.

## Not doable yet

### Piloting a gravship

- **Where:** `RiMCP/Source/Command/GameActions.cs`, `CompPilotConsole` in `Origins`.
- **What:** after the launch ritual the game picks the destination with `TilePicker`, then the player places the whole
  ship on the new map with a designator of its own. Neither is a window or a targeter, so the console is refused.
- **Fix:** offer the tile picker as a dialog that takes `aimTile` (its validator gives the reason in a message), and the
  landing as one that takes a cell and `rotation`. Medium, and it needs an Odyssey save with a finished ship.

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

- `DecisionCommandService.AcceptQuest` (27): needs a quest open in a save.
- `SetupCommandService.SetStartingPawns` (26), `SetupCommandService.CustomDifficulty` (23), `SiteSearch.Run` (23) and
  `SetupController.Fingerprint` (24, nesting 9): new-game setup only, so offline pins only, as the ideoligion edit had.
- `GameSettingsCommandService.SetSettings` (25): writes the real prefs file, so the pin must not.
- `Confirmations.Await` (23): waits on a game dialog.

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

