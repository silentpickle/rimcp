# Backlog

Known problems and small jobs that are worth doing but not urgent. Add an item when you find something you won't fix now;
delete it when it lands, and name the commit that fixed it in that commit's message.

Each item says where it is, what is wrong, why it matters, and roughly what the fix is.

## Bugs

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

### Delete the old mod backup

- **Where:** `RimWorldMac.app/Mods/RimMCP-Campaign-Fork.bak-2026-11-29`, next to the installed mod.
- **What:** a copy of the mod as installed before the 2026-11-29 cleanup build went in. The new build has run fine with
  all replay suites passing, so it is only a rollback copy now.
- **Fix:** delete the folder once you no longer want the rollback. Outside the repo; the owner's call.
