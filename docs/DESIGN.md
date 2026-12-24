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

## Operations

- **Their own tools, not `set_bill`.** A booked operation is a bill on a pawn, but it has a body part, a
  patient and warnings, and no repeat, radius or store settings. Sharing a tool would leave most of its
  arguments meaningless for one half.
- **The offered list is built again, not read from the tab.** The game builds it inside the code that draws
  the Health tab, so it can't be called. `SurgeryOptions` makes the same calls in the same order
  (`AvailableNow`, `AvailableReport`, `PotentiallyMissingIngredients`, `GetPartsToApplyOn`,
  `AvailableOnNow`). Who can be operated on is the tab's own check, called with the pawn selected.
- **Booking is the tab's call.** `HealthCardUtility.CreateSurgeryBill` does the rest, with its messages on, so
  a watching player sees what they would after a click. The exception is a colony where nobody has the
  skill: the game then opens a window that stops the clock, so the messages stay off and the
  `noSkilledDoctor` warning says it.
- **The game's questions become warnings.** A question left open in a window would stop the clock, and the
  caller would learn of it only after booking. The preview asks the same functions first.
- **`accept` covers more than the game asks about.** The game books an organ harvest or an execution at one
  click, because a player sees the label and the patient. An agent can pick a wrong part number, so
  whatever kills, takes a natural part or can't be taken back needs `accept`, as does harm to a faction.
- **The success chance runs on a bill that is never booked.** The game works it out from a bill and the
  medicine used. `SurgeryDoctors` makes one with the parameterless constructor, which takes no id from the
  game, and puts in the best allowed medicine. The same bill answers whether a doctor may do it, so booked
  and offered rows agree.

## Mech control groups

- **Their own tools.** The game draws a control group as a gizmo that isn't a `Command`, with no
  single action to press, so `list_gizmos` and `use_gizmo` can't carry it. `list_gizmos` points at
  `list_mech_groups` when it leaves the groups out.
- **Mechs move before the mode changes.** Setting Escort while the mechanitor is forming a caravan
  adds the group's mechs to that caravan. A mech moved in afterwards would be left behind.
- **The refusals are the game's.** A mechanitor who is downed, imprisoned, in a mental state or off
  the map can't change groups in the game (`CanControlMechs`), so the tool refuses with that reason.
