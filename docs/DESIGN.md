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

## Construction warnings

- **A closed way out is found on the planned map, not from the shapes in the request.** Walls,
  corridors, porches and large machines all close a way in the same sense, so the check marks each
  cell open or closed as it will be once the plan and every queued blueprint are built, splits the
  map into the parts people can walk around in, and compares that with the map without the plan. No
  list of risky layouts is needed.
- **Only what this plan closes is reported.** Earlier blueprints count as built on both sides of the
  comparison, so a place they already closed is not blamed on every later plan. Previewing the same
  plan again still warns, because its own blueprints are left out of the starting map.
- **The largest piece left is "the rest of the map".** Every other piece that holds a room, bed,
  person or stockpile is reported. An empty sealed gap, such as the space in a double wall, is not.
- **It warns and does not refuse.** Sealing something in can be the point, and a door may come in the
  next call.
- **Lost power is found by working out the grids again without the buildings.** The game's own grid
  only shows what is there now. The same two rules rebuild it: carriers join edge to edge, and a
  building whose wire went reaches for the nearest carrier within 6 cells. A building is listed when it
  is fed worse than before, so removing the last generator warns as well as cutting a line.
- **A generator counts while it is switched on, whatever it makes now.** Otherwise every solar line
  would look dead at night. Whether a grid has too little is judged on what it makes and uses now.
- **The deconstruct order is given, then warned about.** It can be cancelled until a colonist does the
  work, and `designate` has no preview.

## Plan stages

- **Rooms are found on the planned map.** A room is a part of the map closed in by walls, rock and
  doors once the plan is built, so partitions, rooms built from lines and rooms that only get
  furniture are all listed, not just `perimeter` entries. A room with an opening left empty is not
  closed, and its buildings are listed under `outsideRooms`.
- **Each building is listed once.** A wall two rooms share goes to the first, so the stages add up to
  the plan's material.
- **It is asked for, not always given.** Most previews are small and don't need it.
