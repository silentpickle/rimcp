# Design

Why RimMCP is shaped the way it is. One section per decision, kept as the design is now.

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

## Hostile sites

- **A site is what stands close together.** The game keeps no list of a mechanoid cluster's parts
  once it has landed, so things within 12 cells of each other are joined. One rule covers clusters,
  turret nests, hives and siege guns, and a big cluster stays one entry.
- **Only what can attack or wake is listed.** Attack targets, the game's own mech cluster threats
  (`GenHostility.IsDefMechClusterThreat`) and buildings that sleep, count down, watch for movement
  or change the weather. A hostile base's walls and beds are not dangers.
- **What attacks decides the state.** A cluster's climate adjuster runs while its turrets sleep, so
  the site reads `dormant` until something that shoots or bites is awake.
- **What can do no harm now is no danger.** A site of unpowered turrets is listed without a danger row,
  and a spent activator left behind by a destroyed cluster is not listed at all.
- **A sleeping mechanoid belongs to its site.** It has no row of its own, so `total` counts rows.
  `hostiles` still counts it, as it did before, because stop conditions and pacing read that number.

## Mech recharging

- **One reason per mech, taken in the order a player fixes them.** The game only answers whether a
  mech may use a recharger (`CanPawnChargeCurrently`) and never says which check failed, so each
  check is read by itself and the first that fails is that recharger's reason.
- **A mech stopped by its orders names those first.** In Escort or dormant mode, or when drafted, no
  recharger would help. A mech still above its group's range names a lasting recharger fault if there
  is one, as it will meet that fault once it drops below.
- **The danger row leaves out what the player chose or waiting settles:** a drafted or dormant mech,
  one above its group's range, a queue for a busy recharger, and one about to go to a free one.
- **Low is 25% of full.** This is RimMCP's number. A group sends its mechs at 5% unless changed, too
  late to learn that no recharger works.

## Blazes

- **Fires are read as blazes.** One wildfire is hundreds of cells, and a cell list cut at a limit
  hid where the rest burned. What an agent decides is where to send people, so each blaze gives its
  size, bounds and the closest thing the colony could lose.
- **Fires in the home area rank first.** Colonists fight only those, and the game's alert counts
  only those. Among the rest, the closest to a colony building comes first, then the biggest.
