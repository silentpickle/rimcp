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

## From another fork

### Bring over what `eduardoalvara2/rimcp` can do and we can't

- **Where:** <https://github.com/eduardoalvara2/rimcp>, branch `main`, read on 2026-12-25 at `a2d52d0` (50 commits past
  upstream; its `CHANGELOG.md` describes each one). Upstream itself, `rakanssh/rimcp`, had nothing new but a README edit.
- **How this was compared:** by its changelog and tool list, and a search of our source for each feature. None of its
  code was run, and its changelog marks most of these "not yet tried in game".
- **How to bring it over:** write each one our way; don't merge. Its code grew from upstream's 1.1.0 and no longer
  lines up with ours. It is MIT, so where code is copied, keep its notice. Check each gap in our source again first.
- **Missing here, and useful in any colony:**
  - Take up a built floor: `Designator_RemoveFloor`. Its `remove_floor` is in `a049a7d`; ours could be a `designate`
    kind.
  - Remove a roof: the game's no-roof area. Its `set_area` with `noRoof` is in `c3ab66e`. We have only `build_roof`.
  - Say whether a downed stranger would join if rescued, and whether a prisoner can be recruited, before anyone is
    spent on them: its `guest` object, `64acb73` and `d86ca09`. We read a prisoner's resistance.
  - Say who is a quest lodger and when they leave: `4798ff3`, corrected in `14bf791` and `a2d52d0`.
  - Say whose bed is whose, and which beds are free for a newcomer, a prisoner or a patient: its `bed` object, `64acb73`
    and `d86ca09`.
- **Compare before deciding, because ours does part of it:**
  - `list_rooms` (`2c5a3ad`, `048d346`): walls one cell thick that leak heat, dark cells, doors and contents by room.
    Ours has `get_environment` with `roomStats`, and the `light` and `roof` map layers.
  - The `stuck` stop (`f1f554d`, `358f0b0`): a colonist who can reach no bed or food for an hour. Our `cutOff` danger
    compares colonists with each other, so it can't see one who is alone, or all of them shut in together.
- **Needs Odyssey:** fishing zones (`682f925`, `1afde51`), and `prepare_gravship_launch` (`5eba547` to `b38eab7`),
  which fills the launch window but leaves Begin to the player. Ours already reads and answers that window.
- **Left out unless the owner asks:** its in-game chat (`2be2706` onward). It is for a player at the keyboard.
- **Already here:** trading, surgery, mechanitor groups, planning marks, laying floors, naming windows, calls to trade
  ships, test incidents, and why a research project can't start.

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

