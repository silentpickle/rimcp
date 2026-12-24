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

## Ritual window

- **The window is the preview.** Every ritual that asks for a cast opens the same game window
  (`Dialog_BeginLordJob`), whichever expansion it is from. `answer_dialog` shows that window's roles,
  blockers and quality and changes its cast, so a ritual the game or a mod adds later needs no code
  here. A list of rituals would always miss one.
- **The cast changes on its own answer.** `begin` takes no cast. A ritual can kill its target or spend
  a cooldown, so the page with the final cast and its blockers is always read before it starts.
- **`start_ritual` stays for ideoligion rituals.** It works on any map without a button and is the only
  way to pick the role a role change gives, which the window does in a menu drawn by its own code.
- **The bestower's button is checked apart.** The game decides whether it can be pressed while it draws
  it, which never happens for an agent (`DrawnButtons`).

## Naming windows

- **Three kinds of window, one dialog.** The game has a base for naming the faction and settlement
  (`Dialog_GiveName`), one for renaming things (`Dialog_Rename<T>`) and one window for pawns
  (`Dialog_NamePawn`). They share no base, so each says how its fields are read, checked and accepted
  (`NamingWindow`), and the rest is common.
- **`names` goes with `accept`.** The window's validator judges the names given before anything is
  written, so a refused name leaves the window as the player sees it.
- **The accept code is repeated, not called.** The OK buttons act inside the game's drawing code. What
  they do is copied for each kind, and the checks fail when an update renames a member they use.

## Choice windows

- **Picks are always the caller's.** A trait or a passion can't be taken back, so nothing is chosen by
  default: `accept` without the full number of `picks` is refused, and the page lists every choice with
  what the game says about it.
- **`answer_letter` opens, `answer_dialog` answers.** A growth moment is a letter without options, so
  `open: true` shows its window the way clicking the letter does. The same window also opens by itself on
  the letter's last tick, and then the same answer works.
- **One shape for windows that tick boxes.** `PickWindow` holds what differs. Windows that build a list of
  goods or change an ideoligion are not picks; they need a tool of their own.

## Mech control groups

- **Their own tools.** The game draws a control group as a gizmo that isn't a `Command`, with no
  single action to press, so `list_gizmos` and `use_gizmo` can't carry it. `list_gizmos` points at
  `list_mech_groups` when it leaves the groups out.
- **Mechs move before the mode changes.** Setting Escort while the mechanitor is forming a caravan
  adds the group's mechs to that caravan. A mech moved in afterwards would be left behind.
- **The refusals are the game's.** A mechanitor who is downed, imprisoned, in a mental state or off
  the map can't change groups in the game (`CanControlMechs`), so the tool refuses with that reason.
