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

## Order warnings

- **The order is given, then warned about.** The game gives such an order without a word, and an
  agent may mean it. The warning comes in the same reply, so the order can be replaced at once.
- **The warned job is found by comparing job ids before and after.** One rule covers every order,
  menu option and mod option, whatever job it turns into. A repeated order adds no job, so it gives
  no warning again.
- **Reach is the game's own answer.** A turret's or sleeper's gun is asked whether it could hit the
  cell (`Verb.CanHitTargetFrom`), so walls, range and minimum range count. Waking uses the radius of
  the sleeper's own trigger or of a proximity activator.
- **The whole way is checked, at the cost of one path per target.** The path is worked out only when
  a turret or sleeper is on the map. It is the shortest path now; the pawn may take another.
- **Left out:** mortars, which reach the whole map from anywhere, awake hostile pawns, which move and
  are in `list_threats`, walking out of reach, and the hostile the order itself targets.

## Options that ask for a target

- **The option is chosen, then its question is answered.** The game starts targeting from the
  option's own code, so choosing it and giving the aim to the targeter runs every check the game or
  mod makes, with no rule copied here. This covers any option, known or not.
- **The game's rejection message is the refusal.** Some options check the target only once it is
  given and say no in a message. The game drops a message that is still on screen, so those showing
  are set aside while the target is given and put back after.
- **A game option with no aim is an error, a mod's is a reply.** The game's options do nothing before
  they ask, so nothing has changed. A mod's may have, so its reply says that targeting was cancelled.
- **`caution` repeats the game's own warning.** A few of these options do something serious with no
  confirmation. The game explains it on the thing's button, which an agent reading the menu does not
  see, so the menu and the refusal without an aim give that text.
- **`asksTarget` is a hint, not a gate.** Some types give one option that asks and one that doesn't
  (an outfit stand), so an unmarked option can still ask.

## Fight chances

- **The game's own figure where it has one.** From the pawn's own cell the chance is `ShotReport`'s.
  It measures only from there, so a candidate cell gets the same factors worked out from that cell.
  A factor the game adds later has to be added here too; the live check compares the two.
- **Light belongs to the target, smoke to the line.** The game's light bonus depends on where the
  target stands, so it is the same from every cell. Smoke counts when any cell on the line has it.
- **Melee is one figure for each target.** The game's hit and dodge rolls don't depend on where the
  pawn stands or which attack it uses. They are read from `Verb_MeleeAttack` itself, by reflection,
  because the methods are private. Asking the game to pick an attack would change which one the pawn
  uses next.
