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

## Presentation

- **The narrator reads what a player could see.** Reads for the stream use the game's own lists and
  words, and leave out what is under fog or invisible to the player.
- **The screen is its own read.** `get_game_context` is read by every agent at the start and has to stay
  small. What is on screen changes by the second and matters to one or two readers.
- **Tab names come from the tabs.** An inspect tab is named by its own label key, or by the label drawn
  on it, so a tab the game or a mod adds later works without a change here.
- **The log feed's cursor is the entry's number.** The game numbers social and combat entries from one
  counter, so a single number marks what was read in both. The cursor covers only entries that fit the
  reply, so a small `maxBytes` makes more pages and never loses one.
- **A follow yields to any touch.** While following, the camera is put in place every frame, so anything
  that moved it since the last one is the player, down to a single light key press. A normal agent move
  allows half a cell of drift, because the game nudges the camera itself.
- **A follow never uses `SetRootPosAndSize`.** That method also clears the player's drag, so calling it
  every frame would lock them out.
- **Captions aren't notes.** A note is for the player, so it is logged, limited in number and can be a
  letter. A caption is for viewers and is out of date in seconds, so it is drawn over the game and
  forgotten. It is not a window: windows take clicks, and some stop the clock.
- **The hidden interface always comes back.** An agent that hides it can lose its connection a second
  later, so the game's side holds the timer, and anything the player might need ends it early.
