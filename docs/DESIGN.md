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

## What stops a run

- **A stop is a change, never a state.** `advance_time` compares two frames, so a danger that was
  there when the run began doesn't end it. That is what lets an agent carry on through a fight.
- **A blaze is one event.** Fires within a spark's reach of each other are one blaze, and a fire near
  an earlier one is that blaze spreading. One stop per burning cell would end every run at once.
- **An attack is what the game calls one.** Its group stages already say which are high danger
  (`ForceHighStoryDanger`), and mods' stages say it too. Staging and sieges are the two that say so
  while still gathering, so they are left out; a short list adds the entity and hive attacks that
  don't say it.
- **Hostiles' losses are recorded, not stopped on.** A fight has dozens, and each stop costs the agent
  a turn. Those in one frame share an event, and all together they may fill only half of the event
  list, so the colony's own events always have room. The summary counts them all.

## What `get_events` leaves out

- **Every section gets some room.** The shared reply budget drops the largest section whole, which
  here is the letters or the history the caller came for, along with the cursor. So `get_events`
  picks its own row counts before the shared budget sees the reply.
- **Alerts give way first, by naming fewer culprits.** They are the same on every call and the count
  stays. Letters come next, keeping five history entries, because a letter can run out of time.
  History takes what is left, because its cursor loses nothing.
- **Letters are paged by id, not by position.** An agent answers and dismisses letters between pages,
  which would shift positions and skip some.
