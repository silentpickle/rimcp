# Backlog

Known problems and small jobs that are worth doing but not urgent. Add an item when you find something you won't fix now;
delete it when it lands, and name the commit that fixed it in that commit's message.

Each item says where it is, what is wrong, why it matters, and roughly what the fix is.

## Bugs

### A funeral preview at a target with no obligation throws instead of refusing

- **Where:** `RiMCP/Source/Command/RitualCommandService.cs`, `AddTargetBlockers`: it adds the "no obligation" blocker
  but still calls `ritual.CanUseTarget(target, null)` and `new Command_Ritual(..., null)`.
- **What:** `preview_ritual` for a funeral (`Precept_393` / `Precept_394`) at a target with no obligation answers with a
  `NullReferenceException` rather than a blocked plan. Most likely the funeral's target filter reads the null
  obligation (not yet traced in the game's code).
- **Why it matters:** an agent asking whether it can hold a funeral gets a crash, not "nothing to hold one for".
- **Fix:** skip those two calls when there is no obligation and the ritual is not an anytime one. The replay case
  `M4_funeral_error` in `tests/Replay/suites/rituals.json` pins today's exception; the fix changes it, in its own `fix:`
  commit. Small.

### `designate` has three quirks

- **Where:** `RiMCP/Source/Command/DesignationCommandService.cs`, `Designate` and `DesignationRun`.
- **What:**
  1. With `thingIds`, an unknown `defName` is refused, but a valid one is silently ignored (it is resolved before the
     ids-or-rectangles choice).
  2. By ids, the kind's candidate rule is never checked, so `cut` by id can mark a grown tree, which the tool description
     says `cut` leaves to `chopWood`.
  3. The 301-ids refusal and the rectangle refusals come after the agent log's "About" entry is written, so a refused
     call still leaves an entry.
- **Fix:** decide what each should do; each is a small `fix:` commit. `tests/Replay/suites/designate.json` pins today's
  behaviour (`M6_forbid_ids`, `M6_cut_ids`, `M6_ids_over`, `M6_rect_wide`), so each fix re-records its cases.

### History cursors depend on the machine's number format

- **Where:** `RiMCP/Source/Read/EventHistory.cs`, `HistoryCursor`: `Decode` parses with `NumberFormatInfo.CurrentInfo`,
  and `Encode` writes ticks and ids with a plain `ToString()`.
- **What:** a cursor is written and read with the culture the game runs under, not a fixed one.
- **Why it matters:** a cursor is base64 text, written and read in the same game, so it still round-trips on one
  machine, and integers rarely format differently between the cultures .NET ships. It is unlikely to break today. But a
  cursor is meant to be an opaque token, and anything culture-dependent in it is a trap if the format ever gains a
  non-integer field.
- **Fix:** parse and format with `CultureInfo.InvariantCulture`. The pins `Q1_cursor_round` and `Q1_cursor_numbers` in
  `tests/CompatibilityRegression/ReadCoreChecks.cs` cover cursor round trips and should stay green. Small.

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
windows against `RiMCP/Source/Read`. Letters, alerts, messages, needs, thoughts, health, gear, skills, relations, the Log,
Bio, Genes and Records, quests, ideoligions, factions' goodwill, world objects, weather and conditions are read.

- **Rooms:** impressiveness, beauty, cleanliness, space and wealth, except for the room in the middle of the screen
  (`get_screen`). They belong in `get_environment`. Small.
- **Art and books:** what an artwork depicts, a book's title and contents (`CompArt`, `Book`). Small, in `get_info`.
- **Wealth and history:** colony wealth and the History tab's graphs and statistics. Small for wealth, medium for graphs.
- **Medical operations:** the bills on a pawn's Health tab. `list_production` reads only workbenches. Medium.
- **The dead:** a corpse's own person (health at death, relations, log); `get_pawn` finds only the living. Medium.
- **Contents:** who is in a cryptosleep casket, pod, growth vat or holding platform, and an entity's containment and
  study notes. The game hides some of these until opened, so each needs the tab's own rule. Medium.
- **Royalty:** honor, permits and the throne room's demands; `bio` gives only the title. Small.
- **Plans:** the player's own planning marks on the map. Small.
- **Factions:** how factions stand to each other. Small.
- **The tab itself:** `focus_camera` opens any inspect tab, but a mod's tab can't be read as text. No general way is known.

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

