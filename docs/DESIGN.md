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

## Trade windows

- **A window an agent opened is never left without a way out.** Answering "Trade" to a caravan met on
  the road opens the trade window over the question, and both hold the clock. `answer_dialog` can
  close the trade window, and any other clock-stopping window an agent's call opened that Escape
  would close.
- **The window's trader is a trader like any other.** The game keeps a met caravan only in the
  question's own code, so the open window is the one place to find it. `preview_trade` lists its
  trader first, and `commit_trade` trades and then closes the window, as the Accept button does.
- **The deal is worked out beside the window's own.** The session goes back to the window after each
  call, so numbers the player has typed there survive a preview.
- **Only the window's trader can be traded with while it is open.** Another deal would change goods
  the window is already showing.
- **An open window is what counts, not an active session.** The game never closes its trade session,
  so after one trade by hand `TradeSession.Active` stays true for good.
- **Windows the player opened are not offered for closing**, except the trade window: they are the
  player's to finish.

## Royal favor traders

- **The seller names who gets the favor.** Favor belongs to one person, buys their titles and can't be
  moved, so `commit_trade` asks for `negotiatorId` instead of picking the best trader. In an open
  trade window the game has already chosen.
- **A sale worth less than 1 favor is refused.** The game rounds favor down and takes the goods
  anyway, as it does with a small gift.
- **They buy only.** The game gives such a trader no price in favor for its own goods, so rows leave
  out `buyPrice` and a positive count is refused.

## Caravan cargo

- **Dropping needs `destroy: true`.** The game leaves nothing on the ground: what a caravan drops is
  gone. The player confirms that in a window, so the tool refuses first, naming the goods and the
  load that would be left.
- **The game's own button does it.** The Items tab's count slider is opened and answered in one step,
  so whatever the game or a mod does with abandoned goods, such as wastepacks polluting the tile,
  still happens.
- **Rows are the Items tab's rows.** Goods that differ in quality, material or wear are separate, so
  a def that fits several is refused and an id is asked for.
- **No tool moves goods between carriers or forbids them.** The game shares cargo out by itself and
  has no such order for a caravan.

## Caravan orders

- **One tool for the caravan's other buttons.** Pause, resume, stop, merge and split each take few
  arguments, so `order_caravan` has an `action` for each. Travel stays in `set_caravan_route`, which
  previews a route, and dropping cargo stays apart because it destroys things.
- **Merging goes through the world selection.** The game merges the caravans that are selected, so
  they are selected for the call and the player's own selection is put back. Its question before one
  of two shuttles is destroyed then still comes, for `answer_dialog`.
- **Splitting fills in the game's split window without showing it**, as caravan drafts do.
- **`press` covers the rest by one rule.** The place a caravan stands at, royal permits and mods add
  buttons of their own, so they are read from the game and pressed by label rather than each getting
  a tool. Handing over goods a settlement asked for is one. A button that has its own tool, such as
  trading or attacking a settlement, is refused and names that tool.

## Mech control groups

- **Their own tools.** The game draws a control group as a gizmo that isn't a `Command`, with no
  single action to press, so `list_gizmos` and `use_gizmo` can't carry it. `list_gizmos` points at
  `list_mech_groups` when it leaves the groups out.
- **Mechs move before the mode changes.** Setting Escort while the mechanitor is forming a caravan
  adds the group's mechs to that caravan. A mech moved in afterwards would be left behind.
- **The refusals are the game's.** A mechanitor who is downed, imprisoned, in a mental state or off
  the map can't change groups in the game (`CanControlMechs`), so the tool refuses with that reason.
