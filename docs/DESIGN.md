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

## Attacks and war

- **The game is not asked twice.** The game's own menu warns before an attack on a faction that is
  not hostile, then runs the same arrival as for an enemy. An agent has no menu, so the preview
  carries that warning with the goodwill it costs, and the order needs `declareWar`.
- **Some sites count as an attack too.** The game starts a war when a party enters them and gives no
  warning at all, so `visitSite` there needs `declareWar` as well.
- **The cost is an estimate.** Goodwill changes when the caravan arrives, not when it is sent, so it
  can move on the way. The figures use the game's own sums (`GoodwillToMakeHostile`,
  `CalculateAdjustedGoodwillChange`) at the time of the preview.

## Settling

- **An operation of its own.** The game builds the new map over many frames, and a reply can't wait
  that long, so `settle_caravan` is an operation like a load. Its preview is `preview_caravan_route`,
  because the first question is whether the caravan can get to the tile.
- **`travel` takes a tile.** Every other route ends at a world object, and a colony can only be
  founded where there is none.
- **A refusal offers tiles.** The game shows a player the map around the caravan. An agent sees one
  tile at a time, so a refused tile comes with the nearest ones the same check accepts.
- **The game's own warning is read, not rebuilt.** The two methods that write it are private, so they
  are found by name. If a game update hides them, settling is refused rather than done unwarned.

## Transport pods and shuttles

- **The game's loading window does the work.** Which pods can go together, what may be loaded, the
  mass and how a load is split between pods are all in that window and its button. A call presses the
  button, fills in the window's own list, accepts, and takes the window off the screen again before
  a frame is drawn. The player's own window is never touched: a call is refused while it is open.
- **Loading and launching are one tool with two actions.** Colonists take hours to load, so they can't
  be one call, and they share the pods, the target and the refusals.
- **The arrivals are the game's menu.** Every kind of world object adds its own options, and mods add
  more, so the options are read from the game and chosen by label, never listed here.
- **What can't be undone is agreed to by name.** The game launches an attack from a pod without the
  warning it gives a caravan, and says nothing about people sent as a gift. The kind of arrival is
  read from the option before it is pressed and checked again when the game makes the launch.
- **A shuttle that can't fly back is only a warning.** The shuttle can be refueled, so nothing is lost.

## Windows that open later

- **What decides is the window, not when it opens.** Some orders open a window only once the pawn has
  walked there: a call to a faction, the last colonist's casket. They used to be
  refused for that alone. Every such window stops the clock, so it ends the run and is handed to
  `answer_dialog`, and an order is refused only when `answer_dialog` can't drive its window.
- **The conversation is the game's.** The options, their costs and their reasons come from the faction's
  own dialog tree, so a new option in an update or a mod works without a change here.
- **Ships stay refused.** A call to one opens the trade window, which is not a dialog; the trade tools
  do the same deal.
- **The void monolith stays refused past its first level.** Its job asks nothing before most levels, and
  a level can't be taken back.
- **Development options are closed.** With development mode on, the game adds options to a call that
  change goodwill for nothing. They are not part of play.
