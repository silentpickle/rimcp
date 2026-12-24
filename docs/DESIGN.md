# Design

Why RimMCP is shaped the way it is. One section per decision, kept as the design is now.

## One map model

Every map read is one query with four settings: where (selector), what (layers), in what shape
(projection), and at what zoom (scale). A new layer or a new way to name a place then works in every
read at once, where a tool per question would each need its own.

- **Several tools, shared arguments.** Agents pick a tool by its name and description, and one tool
  that did everything would be harder to call right. The tools stay separate and the arguments are
  shared.
- **Only what a player can see.** A fogged cell gives its coordinates and nothing else, and no read
  counts hidden things.

### Shared selectors

- **One parser.** `ReadArea` and the `filter` section read where and what for buildings, things,
  plants and placement: a rectangle, a circle, a room, a zone or the whole map. Before, each tool had
  its own keys, limits and errors.
- **The old flat keys stay.** `x`, `z`, `width`, `height` and `radius` still work, so existing prompts
  and pinned replays don't break.
- **`fields` picks the row.** An id, a def and a cell cost about 60 bytes, a full building row about
  280. Lists are the largest replies, so the caller chooses.

### Map layers

- **A layer is a row in a table** (`MapLayerRegistry`): a name, a symbol for a cell, a legend and an
  exact value. The caller checks fog once, before any layer reads the cell.
- **Two kinds of cost.** Ground, use and thing layers read the game's grids on every call. `soilPatch`,
  `ore`, `buildSite`, `reach` and `chokepoints` need the whole map, so `DerivedMapLayers` copies the
  grids on the main thread, works them out on another, and keeps the result for a short game time or
  until `refreshDerived`. A timer is simpler than watching every change that could matter, and
  `derivedTick` says how old the answer is.
- **`effects` is captured, not computed.** The game already draws a cooler's sides, a lamp's reach and
  a turret's range for the player. `EffectCapture` records those `GenDraw` calls through Harmony, so a
  mod's building works without code for it. Without Harmony only this layer is refused.

### The whole-map survey

- **It comes first because a window can't show what you didn't think to look for.** A 225 by 225 map
  took 36 full views and 256 KB. The survey gives ruins, ore, water, soil and movement in one call.
- **A fixed grid of tiles, not a quadtree.** Soil changes every few cells, so quadtree leaves split
  down to the smallest size and cost more than a plain grid. Fixed tiles also have stable names
  (`x4z2`) that `get_map_view` takes.
- **A block shows what matters, not what is most common.** Colonists, hostiles and structures win over
  ground, or one wall in soil would vanish. Water and rock need a quarter of the block.
- **Large regions only.** A map has over a thousand connected patches. The largest are listed, and a
  class that covers most of the map is called the background.
- **What stands out is found by rule.** Movers and notable things come from body size, faction,
  behaviour and visibility, never from a list of names, so mod content shows up too.

## Watching while time runs

- **A table of watchers.** Each stop condition is a row in `AdvanceWatchers`: what to sample, how to
  compare two samples, and the words for the stop. Row order is stop priority. A new condition is a
  new row and can be tested on two samples without a game.
- **Compared, not polled by agents.** A run compares each frame with the last inside the game, so the
  clock keeps moving while the agent thinks. Rows share a sample, and watch counts and ids, never grids.
- **Every row records, only chosen rows stop.** The run's events and summary stay complete whatever
  `stopOn` says. Conditions that are common or harmless (`letter`, `pawnIdle`, `built`) are opt-in.
- **Only changes count.** A danger present at the start stops nothing. Otherwise a run could never
  start during a siege.

## Reply budget

- **Bytes are the scarce thing, not CPU.** A read takes milliseconds. A 30 KB reply fills a client's
  context within a few turns and leaves the game paused while the model reads it.
- **A small default, raised on request.** `ReplyLimits` holds the default and the bounds of `maxBytes`.
  The mod cuts whole fields or rows, never text in the middle, and says what it left out and how to
  get it. The proxy has a second, higher ceiling for anything that slips past.
- **Commands keep their receipt.** A capped command reply still says what changed. An agent that lost
  that would order it twice.
- **Changes instead of repeats.** `trackRevision` returns only what differs from a reply the client
  already has. A capped reply is never such a baseline, because its missing rows would look removed.

## Unfamiliar things

- **What a player can see or do, an agent can too, through one generic channel.** The game must show
  every mod's building to a player: inspect text, the info card, drawn effects, buttons, the right-click
  menu. `inspectText`, `get_info`, `effects`, `use_gizmo`, `set_stepper` and `choose_pawn_action` read
  and press exactly those, so most mod content needs no tool of its own.
- **A special tool has to earn its place.** It is worth adding when the generic way takes several calls
  for something done every session, or when the game never shows the value.

## Unattended play

- **One rule for every window.** The game has more than 50 kinds of window that stop the clock and
  mods add their own, so a list of windows to answer would never be complete. They all stop it
  through `Window.forcePause`, so that is what is cleared.
- **The hold is cleared, the window is not answered.** A name or a trait is the player's choice, and
  a wrong one can't be undone. The window stays open and the choice waits.
- **The grace counts from the player's last input in the game.** A player reading a trade window
  keeps the pause they expect.
- **A run waits through a window only the player can answer.** Ending it would pause the game and
  leave nobody to start the next one. A window agents can answer ends the run as before.
- **A letter on its last tick is taken off the list once its window is open.** The game opens such a
  letter whenever nothing holds the clock, and does it again before the tick can pass, so letting go
  of the window alone never moves the clock. The game drops the letter one tick later anyway, and the
  open window keeps its choices. The reopened copy gets its own grace, so these take two.

## Gifts

- **One tool for trades and gifts.** The game gives gifts through the same trade deal with
  `TradeSession.giftMode` on, so `preview_trade` and `commit_trade` take `gift` instead of a second
  pair of tools. The session closes after each call, so a later trade is never read as a gift.
- **A gift worth less than 1 goodwill is refused.** The game takes the goods anyway and gives
  nothing for them, and its window shows the player that number first. An agent would only find out
  afterwards. The same goes for goodwill that is full or can't rise now.
- **Counts are positive only.** In a trade, positive buys and negative sells. A gift has one
  direction, so a negative count is a mistake and is refused, not turned round.
- **Silver is a row.** In a trade it is the payment and is worked out from the lines. In a gift it
  is one of the goods.
- **Hostile settlements are found separately.** A trade needs a settlement the caravan can visit,
  and a hostile one can't be visited. The game's own gift arrival opens a window that waits for a
  person, so `giveGifts` sends the caravan there without that arrival, and `commit_trade` gives the
  gift once it stands on the tile.

## Mech control groups

- **Their own tools.** The game draws a control group as a gizmo that isn't a `Command`, with no
  single action to press, so `list_gizmos` and `use_gizmo` can't carry it. `list_gizmos` points at
  `list_mech_groups` when it leaves the groups out.
- **Mechs move before the mode changes.** Setting Escort while the mechanitor is forming a caravan
  adds the group's mechs to that caravan. A mech moved in afterwards would be left behind.
- **The refusals are the game's.** A mechanitor who is downed, imprisoned, in a mental state or off
  the map can't change groups in the game (`CanControlMechs`), so the tool refuses with that reason.

## Bills and what buildings hold

- **One `worker` field.** The game's bill window has one worker menu that sets a pawn or a group, and
  setting one clears the other. One field can't ask for two at once. The colonists come from the
  game's own menu, so who is offered and who is greyed out is the game's rule.
- **Contents through `IThingHolder`.** Every building that holds something implements it, or has a comp
  that does, in mods too. A list of building types would always miss one.
- **Time left in the game's words.** Vats, pods, scanners and extractors each keep their timer in a
  private field, and there is no shared interface for it. Their inspector text gives it, so `status`
  carries that text. Only autonomous workbenches get numbers, because a bill's blockers depend on them.

## A proxy older than the mod

- **The mod's list wins.** A chat keeps its proxy process for days, across installs. Everything the
  proxy needs for a call (method, path, keys, schema) is data in the manifest, so it takes the running
  mod's list and calls the new tools without a restart.
- **Compared by fingerprint.** Version strings don't change between local builds. Both sides hash the
  same shared code's list (`ToolManifest.Fingerprint`), carried by the access poll that already runs.
- **Said once, then kept in the context.** Many clients ignore `list_changed`, so the agent is told in
  words. Repeating it on every reply would cost more than it helps.

## Food: stock, flow and crops

- **Three figures, kept apart.** A rising stock can be a harvest, a trade or people going hungry. The
  stock's trend, what people did, and what is still in the ground answer different questions.
- **Flow comes from the game's pawn records.** They already count what each pawn ate, cooked and
  harvested. The hourly food sample takes their change, so nothing is patched into the game. Changes
  are taken pawn by pawn: a sum over everyone would jump when someone joins or leaves.
- **Crop days assume light and warmth.** A plant's present rate is zero every night, so the game's own
  estimate says "never" for half of each read. The zone reads say what is not growing now, and why.

## Anomaly

- **One read.** The monolith, the codex, dark research and the platforms are four windows in the game,
  but each decision (activate, study, strengthen a cell) needs two or three of them together.
- **Nothing hidden is named.** Undiscovered entities are counted, as the codex window shows them.
