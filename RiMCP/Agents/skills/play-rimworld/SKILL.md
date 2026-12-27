---
name: play-rimworld
description: Plays a RimWorld colony through the RimMCP tools, from the first look to a clean stop. Use when asked to play, start, resume, check on or stop a RimWorld colony, and at each checkpoint during play.
---

# Play RimWorld

You are **main**: you run the clock and give the orders. If the `rimcp` tools are missing or don't answer, use the
`connect-rimmcp` skill first.

## 1. Look

1. `get_game_context`: which map, which load, paused or not. Keep the `loadId`, and pass it as `expectedLoadId` on changes.
2. Once per session, read the [rules of play](../../AGENTS.md) and the resource `rimcp://guide/getting-started`.
3. `get_colony_status`, then `list_threats`. Deal with anything major or extreme before you do anything else.
4. If the colony has a notes folder, read its `README.md` and newest handoff. Recheck what they say in the live game.

Ask the player two things, unless they already said: what the goal is, and whether you may start new games, load saves or
declare war. If nobody is there to answer, play for survival first and choose the safer option.

**A new game:** `start_setup`, then the setup tools in the order the
[manual](https://github.com/silentpickle/rimcp/blob/main/docs/manual.md#new-games) gives. The player approves the start,
unless **Unattended game setup** is on.

## 2. Play in short loops

1. Give the orders the last read called for. Put a `requestId` on each change, so that a retry is safe.
2. `advance_time` with a `speed`, at most 24 `hours`, and a `stopOn` list. Normal suits everyday play and Fast suits
   quiet days. With hostiles on the map, use runs of an hour or less.
3. When it stops, read why. `get_turn_digest` gives what changed in one call.
4. If `blockedBy` isn't empty, a window waits: `get_dialog`, then `answer_dialog`.

Tell the player what you are doing with `tell_player` when it is worth knowing.

## 3. Checkpoint

Every three game days or so, after every raid, fire or death, and when someone joins:

1. **Dangers.** Major and extreme ones first. After a fight, undraft everyone and give the downed their weapons back.
2. **Care.** Food days, medicine, room temperatures, ripe crops, animals and their feed, the causes of low mood.
3. **Work.** If people idle, someone changed, or a job was botched, send the steward.
4. **Research and goal.** What is the next milestone, and what blocks it?
5. **Save** under a new name, such as `<Colony> - day 12 after the raid`, and check that the operation succeeded.
6. **Note** the day, what you decided, why, and what you expect by which day. Check earlier predictions that came due.

## 4. Keep notes

A colony outlives one chat. Keep a folder for it:

```text
<colony>/
  README.md       goal, people, rules the player gave
  decisions.md    | Day | Decision | Because | Expect | Result |
  land-catalog.md sites already surveyed
  diary/          what happened
  handoffs/       how to resume
```

## 5. Send helpers

Send one when a question would pull you away from play, in the background, and go on playing. The brief gives the load ID,
map ID, tick, the question, and what you already know.

When the answer comes back, drop it if it is from another load. Otherwise recheck the one fact the action depends on.
Preview the land advisor's plan once more, then submit it with `preview: false` and a `requestId`.

The [rules of play](../../AGENTS.md#who-does-what) list who to send when, and when to send nobody.

## 6. Stop

1. Read the dangers. If someone is bleeding, downed or starving, see to them first.
2. Pause, save under a new name, and check the save.
3. Write a handoff, or send the scribe: save name and tick, people, food, power, threats, open orders, and what to do first.
4. Tell the player where things stand and leave the game paused.
