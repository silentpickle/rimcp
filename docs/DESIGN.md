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
- **Once let go, the player's own window is offered to agents.** The player has been away for the whole
  grace by then. See [Any window](#any-window).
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
  close the trade window. Any other window an agent's call opened is read by [what it draws](#any-window),
  and without Harmony it can at least be closed if Escape would close it.
- **The window's trader is a trader like any other.** The game keeps a met caravan only in the
  question's own code, so the open window is the one place to find it. `preview_trade` lists its
  trader first, and `commit_trade` trades and then closes the window, as the Accept button does.
- **The deal is worked out beside the window's own.** The session goes back to the window after each
  call, so numbers the player has typed there survive a preview.
- **Only the window's trader can be traded with while it is open.** Another deal would change goods
  the window is already showing.
- **An open window is what counts, not an active session.** The game never closes its trade session,
  so after one trade by hand `TradeSession.Active` stays true for good.
- **Windows the player opened are not offered for closing**, except the trade window and one that
  Unattended play has let go of: they are the player's to finish.
## Questions about a save

- **One setting covers a new game and a save.** The game asks before it loads a save made with other mods or on
  another version, and nothing else happens until someone answers. The colony is played with nobody there, so
  **Unattended game setup** lets agents answer that too, through the same `answer_confirmation`. With it off the
  question stays the player's.
- **A yes changes nothing on disk.** The file is only read. What the missing mods added is left out of the loaded
  game, so save under a new name afterwards.

## Loading with a tab open

- **An open tab is closed before a save loads or the game is left.** The game frees the old map on another thread
  while it still draws the tab. The Social tab then asks for a path across that map and reads freed memory: once in
  ten loads with the tab open. The narrator opens tabs all day, so on a stream this would come up.
- **RimMCP's own look at open dialogs and tours waits for the load too,** for the same reason.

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
  has no such order for a caravan. Weapons and apparel are given to a member with
  [`order_caravan`](#caravan-gear).
## Caravan gear

- **The Gear tab does the moving.** A tab of our own is given the item as if it were being dragged and lets
  go of it, so the game's checks, what it says when it refuses, and where replaced gear goes are all its
  own. The player's open tab, and anything being dragged in it, is left alone.
- **Only people's gear can be named.** The tab has rows for colonists and prisoners. A combat mech's gun is
  built in, and a mech can't be given it back.
- **A persona weapon is asked about first.** The tab would ask in a window whose answer reads the caravan
  selected at that moment, which an agent's later answer can't promise. So the question comes back as a
  refusal, and `accept` presses Yes while the caravan is still selected.
- **Banishing is a pawn setting, not a caravan order.** The game has one act with two buttons, the Bio
  card's and the caravan tabs', so `set_pawn_assignment` has one kind that works in both places and is
  refused where neither button is shown. The game's question, with what goes along and who minds, is
  the refusal until `accept`.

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

## Caravan orders

- **A caravan formed with a destination only travels there.** As it leaves, the game gives it the first option the
  world map offers at the destination: attacking a hostile town, entering a site, holding peace talks. A player reads
  that order in a message; an agent that named a town as a way point would start a battle. So RimMCP drops the order
  the moment the caravan leaves, and an arrival is always asked for with `set_caravan_route`. The watch is not saved: a
  game loaded while the caravan packs keeps the game's own order, which `list_caravans` shows as `arrivalAction`.
- **One tool for the caravan's other buttons.** Pause, resume, stop, merge and split each take few
  arguments, so `order_caravan` has an `action` for each. Travel stays in `set_caravan_route`, which
  previews a route, and dropping cargo stays apart because it destroys things.
- **Merging goes through the world selection.** The game merges the caravans that are selected, so
  they are selected for the call and the player's own selection is put back. Its question before one
  of two shuttles is destroyed then still comes, for `answer_dialog`. The game keeps one shared list for
  that question and merges whatever is in it when it is answered, so another merge is refused until then.
- **Splitting fills in the game's split window without showing it**, as caravan drafts do.
## Naming windows

- **Three kinds of window, one dialog.** The game has a base for naming the faction and settlement
  (`Dialog_GiveName`), one for renaming things (`Dialog_Rename<T>`) and one window for pawns
  (`Dialog_NamePawn`). They share no base, so each says how its fields are read, checked and accepted
  (`NamingWindow`), and the rest is common.
- **`names` goes with `accept`.** The window's validator judges the names given before anything is
  written, so a refused name leaves the window as the player sees it.
- **The accept code is repeated, not called.** The OK buttons act inside the game's drawing code. What
  they do is copied for each kind, and the checks fail when an update renames a member they use.
- **`press` covers the rest by one rule.** The place a caravan stands at, royal permits and mods add
  buttons of their own, so they are read from the game and pressed by label rather than each getting
  a tool. Handing over goods a settlement asked for is one. A button that has its own tool, such as
  trading or attacking a settlement, is refused and names that tool.

## Choice windows

- **Picks are always the caller's.** A trait or a passion can't be taken back, so nothing is chosen by
  default: `accept` without the full number of `picks` is refused, and the page lists every choice with
  what the game says about it.
- **`answer_letter` opens, `answer_dialog` answers.** A growth moment is a letter without options, so
  `open: true` shows its window the way clicking the letter does. The same window also opens by itself on
  the letter's last tick, and then the same answer works.
- **One shape for windows that tick boxes.** `PickWindow` holds what differs. Windows that build a list of
  goods or change an ideoligion are not picks; they are read by [what they draw](#any-window).

## Any window

- **What a window draws is the one thing every window has.** The game has more than 150 kinds and mods add
  more, so an adapter for each would never be finished. All of them draw through the same few widgets.
  `DrawPatches` stands in front of those (labels, buttons, tick boxes, text boxes, sliders, ranges, tabs,
  colors, tooltips, scroll views), and one reader covers them all. The adapters written earlier keep
  priority: they know the rules of their window and check an answer before it is given.
- **The window draws itself again, unseen.** Right after its own turn on the screen, its drawing code is
  run again (`WindowPasses`) under an event that is neither Layout nor Repaint. Nothing reaches the screen
  or the mouse, and code that leaves out rows or work on Layout still runs in full. The mouse counts as
  far away.
- **Scrolled-out rows are read by scrolling.** Many lists draw only the rows in view. Each pass moves every
  scroll view one page on, and a last pass puts them back where they were, within one frame. A place is
  kept in the scroll view's own coordinates, so a row is the same row on every page. Some windows pick
  the rows to draw from where the list stood before the pass, so each page starts with a pass that only
  moves the list, and so does an answer.
- **A second pass counts everything as under the mouse.** Many icon buttons have a name only in a tooltip
  drawn on hover, and a few buttons exist only then.
- **An answer is a real click.** In one more pass, one widget call returns pressed, or returns the text,
  tick or number given. The window's own code does the rest, with its checks, sounds and confirmations.
  No rule is copied here.
- **Ids come from words, not places.** An id is made from the kind of control, what is written on it, what
  its line starts with, and its number among exact twins. Digits are left out, so counts may change.
- **Nothing is pressed on a window that changed.** The window is read again in the same frame as the press.
  A control added or gone since the agent's page, or another label, refuses the answer.
- **Every answer repeats the control's text.** Which buttons delete something can't be told from outside,
  so the rule holds for all of them. It also catches an id that was mixed up.
- **Only one window is touched, only while it is needed.** The patches go in when the first window is read
  and then cost one null check per widget. A window is joined through the delegate it draws with, which is
  put back as soon as nothing waits for it.
- **The reply waits for the screen.** Drawing happens in the game's next frame, so the reply is sent then,
  off the main thread. After 5 seconds without a turn, because the game is minimized, loading or not
  drawing, the answer lapses for good and the refusal says nothing was pressed.
- **The player's hands come first.** While a key or a mouse button is down in the game, no window is read
  or pressed.
- **Whose window it is.** One that opened within a second of a key or click is the player's. It is offered
  to agents only when it stops the clock, Unattended play is on and has let go of it. One that the game
  opened by itself and that stops the clock is offered like any question.
- **What stays closed.** Options, key bindings, mod settings, the mod list, save lists, the menu and
  development windows are barred by class name, up the line of base classes. If an agent's press opens one,
  it is closed again, since it would only hold the clock. RimMCP's settings also refuse to draw during a
  read, whatever window a mod shows them in. Development buttons are known by their labels. God mode adds
  some that have none, such as a bare "+" that trains an animal, so no tab or card opens while it is on.
- **Main tabs open every other window.** Policies, auto-slaughter, medical defaults, reward preferences and
  reforming an ideoligion hang on a button in a tab, so `open_window` opens tabs and needs no list of
  windows. A tab reaches what most tools do, so it needs every tool for running the colony to be on.
  Otherwise it would be a way around a tool that was turned off. The information card and inspect tabs
  follow the same rule, and so does a tab that another tool's press led to, and whatever opens from it
  (`WindowAccess`). A window that is one tool's work, such as the one that loads pods, needs that tool.
- **An id says which control, and its line says whose.** Ids leave numbers out, so that a count that changes
  does not end a page. Rows such as Muffalo 1 and Muffalo 2 then share an id key and are told apart by
  order, so an answer to one of them also needs the same name on its line as when it was read.
- **An inspect tab is read as the window the game draws it in.** The game has over 40 kinds of tab and mods add
  more, each with buttons no tool has, so they are read like any window. The game makes that window
  anew whenever it starts to draw a tab, so it is looked up (`WindowHandle`) and not kept. Tips, alerts
  and messages are drawn in the same kind of window and stay barred. The tab's own is told by the code
  that draws it: a method of the game's tab class that holds the very tab that is open.
- **A tab is the agent's only while the pane is as the agent left it.** The game draws a tab for whatever is
  selected, so the target has to be the player's selection. A player who selects something else or turns
  to another tab has taken the pane over: the dialog ends and nothing is put back. Closing it any other
  way gives back what they had selected. A tab that an agent's own press opens, as genes from a
  character's page, goes on as the same dialog.
- **Opening a tab never moves the camera.** Selecting something on another map, or a tile in the world view,
  would. So the place must be on the screen already, and `focus_camera`, which knows when the camera is
  the player's, is the only way there. A tab isn't opened in the seconds after the player moved the
  camera, or while they hold a key or button. Rows that jump to a relative or an item are put back after
  the press, camera and pan included.
- **Known limits.** Dragging, right-clicks and controls a window draws without the game's widgets are not
  seen. A button a mod adds to one of the game's own windows counts as the game's. The inspect pane under
  a tab is not read, nor the buttons in its corner, nor the second pane a caravan's tab opens for one member.

## Mech control groups

- **Their own tools.** The game draws a control group as a gizmo that isn't a `Command`, with no
  single action to press, so `list_gizmos` and `use_gizmo` can't carry it. `list_gizmos` points at
  `list_mech_groups` when it leaves the groups out.
- **Mechs move before the mode changes.** Setting Escort while the mechanitor is forming a caravan
  adds the group's mechs to that caravan. A mech moved in afterwards would be left behind.
- **The refusals are the game's.** A mechanitor who is downed, imprisoned, in a mental state or off
  the map can't change groups in the game (`CanControlMechs`), so the tool refuses with that reason.

## Harness on RimWorld 1.7

- **One harness binary for both games.** The mod is one DLL built for 1.6 that 1.7 loads as it is, so the
  harness is run the same way: a small .NET program loads the `net472` build. A second build against 1.7
  would test something players don't run.
- **The game's assemblies are read where Steam put them.** Nothing of the game's enters the repo, and the
  check always tests the version installed. The game's own table of renamed assemblies is read from its
  `RimWorld.runtimeconfig.json`, so a new entry there needs no change here.
- **It runs on plain .NET, not the game's own runtime.** That runtime skips access checks and tolerates
  changed signatures. Passing on the stricter one is the safer answer.
- **What 1.7 lost is found from the DLL, not from a list of calls.** The scan resolves every reference as
  the runtime would, so a new feature is covered without a check of its own. Names in strings are found by
  the shape of the lookup.
- **Expected failures are named.** A count would let a new failure hide behind one that was fixed.

## Null in C#

- **Nullable annotations are opt-in per file.** The projects keep `<Nullable>disable</Nullable>`, and a file starts with
  `#nullable enable`. Turning a whole project on at once would bury the real nulls under thousands of warnings.
- **Folders that have opted in:** `Shared/`, `RiMCP/Source/Util/`, `RiMCP/Source/Settings/`, `RiMCP/Source/Bridge/`. A new
  file in one of them starts with `#nullable enable`, and none of them has a CS86xx warning.
- **`?` says that null gets there, not that it might.** The game's and .NET Framework's assemblies carry no annotations, so
  the compiler is silent about what they return: check it against the game's code.
- **`!` is the last resort,** with a comment that says what rules the null out. .NET Framework has no `NotNullWhen`, so
  narrow a value with a pattern or split the method instead.
## Order warnings

- **The order is given, then warned about.** The game gives such an order without a word, and an
  agent may mean it. The warning comes in the same reply, so the order can be replaced at once.
- **An awake shooter or a mortar counts only when the order leads into its reach from outside.** In a
  fight every cell is in someone's reach, and a mortar's is the whole map, so repeating that for each order
  would hide what is new. A mortar reaches every cell but those under a mountain's roof.
- **The warned job is found by comparing job ids before and after.** One rule covers every order,
  menu option and mod option, whatever job it turns into. A repeated order adds no job, so it gives
  no warning again.
- **Reach is the game's own answer.** A turret's or sleeper's gun is asked whether it could hit the
  cell (`Verb.CanHitTargetFrom`), so walls, range and minimum range count. Waking uses the radius of
  the sleeper's own trigger or of a proximity activator, which notices nobody behind walls and closed
  doors.
- **The whole way is checked, at the cost of one path per target.** The path is worked out only when
  a turret or sleeper is on the map. It is the shortest path now; the pawn may take another.
- **Left out:** walking out of reach, the hostile the order itself targets, and shooters the player can't
  see or the game doesn't count as a threat.
- **An order that waits for an answer is neither given nor refused.** The pawn does nothing until the
  question is answered, so `order_pawns` counts it as `waiting`.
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
## Pawn settings

- **One rule per setting, not one per pawn.** "Managed by the colony" is no single thing in the game:
  a guest has medical care and no allowed area, and a colonist in a mental break keeps every setting
  though the player can't order them. Each rule is read from the tab that shows the setting.
- **A refusal names what can be set.** The same rules, run over the pawn, give the list.
- **Setting many pawns at once runs the single tool for each.** The checks can't drift apart, and one
  refused pawn doesn't stop the rest. Release and Execution are left out: neither can be taken back,
  and a filter can name a prisoner the caller didn't think of.
- **A pawn that is inside something is still listed.** A colonist in a casket or a baby being carried
  isn't on the game's list of standing pawns, so a filter that used only that list lost them. A pawn
  the player can't know of, such as one in a sealed ancient casket, stays out.
- **The area is set during a mental break, and the reply says it isn't obeyed.** The game stores it and
  ignores it until the break ends, which an agent keeping a pawn indoors has to know.

## Animals and captives

- **They are pawn settings.** The Animals, Prisoner and Slave tabs' controls are kinds of
  `set_pawn_assignment`, so one rule table says what each pawn takes, one refusal lists the rest, and
  `set_pawn_assignments` sets them for many. What the tabs mark on the map (slaughter, release) stays in
  `designate_animal`, and sterilizing in `set_operation`, because that is what each is in the game.
- **Auto-slaughter limits are named by an animal.** They belong to a species on a map, not to a pawn. Any
  animal of the species stands for it, which saves a tool and a list of species to choose from.
- **`accept` answers a question the game would ask, or a death.** The refusal says what would happen: a
  warden's execution, an animal of another faction killed or freed, or limits that mark animals for
  slaughter at once. The limits are tried, the game's own list is read, and they are put back when the
  answer is still missing, so the names in the refusal are the ones that would die.
- **Freeing needs no `accept`.** Release and Emancipate say what they do, and nothing happens until a
  warden acts, so the mode can still be changed. Both are still one person at a time.
- **A prisoner's checkboxes run the tab's own code.** Hemogen farm also books or drops an operation, and
  a mod's mode may do something else.
- **An entity on a platform and a baby take kinds of their own.** The Entity and Feeding tabs are pawn tabs like
  the others. Letting an entity loose needs `accept`, unlike freeing a prisoner, because it attacks.
- **There is no goal to set for resistance, will or suppression.** The game has none; it has modes that
  lower or raise them. The reads show how far along each is.

## People here for a quest

- **One fact on the pawn's row.** `stay` says what someone is to a quest, whose they are, what ends their stay
  and when. Lodgers read as colonists, because the game puts them in the colony's faction, and nothing else
  told them apart until an order was refused.
- **The role stays `colonist`.** A role of their own would drop lodgers from `core`, `colony` and every
  assignment given to many. `stay` is a field, and `staying` a filter.
- **A time is given when the game tells the player anywhere:** a countdown in the Quests tab, an alert, the
  inspect pane, or the quest's own text. A guest's visit and the wait of a landed ship are looked for in the
  description and the letters, where the game writes every length of time as one marked phrase. A delay that
  ends the stay and is told nowhere (helpers, a mutiny, an offer to betray) gives no `ticks`, and `ends`
  says `questEnds`.
- **A shuttle's arrival is not its arrival plus its wait.** The game calls the arrival itself the departure.
  Once the ship has landed, `ends` turns to `shuttleLeaves`.
- **Found by the parts a quest is made of, never by its name,** so a mod's quest works too. A table lists the
  parts that name people. One snapshot of them is taken per call, and `stay`, `joins`, `away` and the filter
  all read it, so they can't disagree and a large map doesn't search the quests for each pawn.
- **An attack to come is never told.** Raids belong to the same family of parts as visits. Attack parts,
  hidden quests and people of a hostile faction make nobody a guest. A lodger's hidden quest is marked
  `hidden`, without its name: that is a developer's, and one of them says what a stranger will turn into.
- **Visitors and traders have no `stay`.** Nothing on screen says when they go.
- **A colonist on loan is found by id only,** with `away` and who they are. The game opens no card of theirs, so
  their health and needs are left out.
- **`timers` repeats what the Quests tab draws,** by asking each part for its line as the tab does, instead of
  working out what kind of quest it is.

## Who would join

- **One object for every way of taking someone in.** `joins` is a table with one small rule per way, and each
  answers `yes`, `maybe` or `no`. A way that isn't open is left out, so an expansion's new way is one more row.
- **No chance is given.** Whether a rescued stranger stays is settled when they get up, and the game shows no
  number, so the answer is `maybe`. The roll is fixed per person and could be read; it never is.
- **Rescue and recruiting are separate questions.** The game never asks about loyalty when someone gets up, so
  a loyal stranger can be `ifRescued: maybe` beside `ifRecruited: no`. The answer for a rescue stays while
  they lie in the colony's care, which is when it matters.
- **`ifHelped` and `ifTalkedTo` stand alone.** The game puts Offer help in place of Rescue, and a stranger who
  waits to be spoken to joins by that and not by arrest.
- **`stay` goes first while the quest is under way.** Recruiting someone held or visiting for it then fails it, so
  `joins` leaves them out. A refugee left behind when the quest is over is a stranger like any other.
- **`ifFreed` goes by the home the game sends them to,** not by the faction a slave came from. A colonist under
  arrest is one of ours again as soon as they are released.
- **`ifRescued: no` tells a little more than the screen** for strangers whose faction the game hides. The row
  already names every pawn's faction, so nothing new is given away.
- **`rescue` is not widened to Offer help.** It is done when the patient lies in a bed and it looks for one, and
  neither fits someone who joins on the spot. The refusal names the option and the tools that choose it.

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

## What stops a run

- **A stop is a change, never a state.** `advance_time` compares two frames, so a danger that was
  there when the run began doesn't end it. That is what lets an agent carry on through a fight.
- **A blaze is one event.** Fires within a spark's reach of each other are one blaze, and a fire near
  an earlier one is that blaze spreading. One stop per burning cell would end every run at once.
- **A closing fire stops a run at each stage.** Near, in the home area and inside call for different
  answers, so one blaze can stop a run three times.
- **Hostiles already on the map stop a run when they come close.** Their arrival is one stop and says
  nothing about the walk in, so a raider once went from 160 cells away to 11 inside one run.
- **An attack is what the game calls one.** Its group stages already say which are high danger
  (`ForceHighStoryDanger`), and mods' stages say it too. Staging and sieges are the two that say so
  while still gathering, so they are left out; a short list adds the entity and hive attacks that
  don't say it.
- **Waking counts as an attack starting.** A mech cluster that wakes defends its ground first, which the
  game doesn't call high danger, and `hostiles` is silent while another fight goes on.
- **A hostile in the air still counts.** The game takes a leaping or thrown pawn off the map until it
  lands, so a fleshbeast that splits would read as the last threat gone.
- **Being cut off is asked with the stored food, not every frame.** See [Cut off](#cut-off).

## Bills and what buildings hold

- **One `worker` field.** The game's bill window has one worker menu that sets a pawn or a group, and
  setting one clears the other. One field can't ask for two at once. The colonists come from the
  game's own menu, so who is offered and who is greyed out is the game's rule.
- **Contents through `IThingHolder`.** Every building that holds something implements it, or has a comp
  that does, in mods too. A list of building types would always miss one.
- **Time left in the game's words.** Vats, pods, scanners and extractors each keep their timer in a
  private field, and there is no shared interface for it. Their inspector text gives it, so `status`
  carries that text. Only autonomous workbenches get numbers, because a bill's blockers depend on them.

## Owners and beds

- **One mechanism for everything with owners.** Beds, thrones, graves, meditation spots, deathrest caskets and mods'
  buildings share one part in the game (`CompAssignableToPawn`), so `ownership` reads it once, `freeFor` searches it and
  `assign_owner` sets it. `OwnerRead` holds the rule for who a building takes. The command refuses by it and the
  search filters by it, so a place that `freeFor` marks `assign` is one `assign_owner` accepts. Its reply gives the same
  `ownership` as the reads, so a client reads one shape.
- **Two numbers, because two questions.** `ownership.freeSlots` is what an order can fill. `bed.free` is how many more
  would lie down by themselves. They differ: an unowned double bed has two free slots and takes one stranger, because
  lying down makes the bed theirs and only a partner joins an owner. A medical bed has no owners at all and still has
  room. One merged number is wrong for one of the two questions.
- **A kind is a set of plain rules; a pawn's id asks the game.** `BedRead` has one small rule per kind of sleeper, on
  facts about the bed. It can't weigh body size, partners or ideoligion, because a kind has none. For an id the answer
  is the owner window's checks and then `RestUtility.CanUseBedNow`.
- **`colonist` means a healthy newcomer, and `patient` a medical bed for the free.** Someone downed is taken to a medical
  bed first, so an ordinary bed says nothing about them. A medical bed for prisoners, slaves, animals or babies is found
  by no kind, because none of them can stand in for another. A pawn's id finds it.
- **A match says how and what is wrong.** Assigned is not the same as used: a bed outside the pawn's allowed area can be
  assigned, and the pawn sleeps elsewhere and gives it up. Such places are listed with their `problems` rather than left
  out, since an order can fix most of them. A place the pawn owns already is listed too, or an empty answer would
  read as "nowhere to sleep".
- **A downed enemy is a prisoner to be.** The game offers no rescue for them, only capture, so their places are the
  prison beds, marked `ifCaptured`.
- **The route is not asked.** `freeFor` doesn't promise a way there. A reader that does ask for one takes the beds of
  a person's own type from `BedRead.IsTypeFor`, so which beds suit whom is decided in one place.
- **Only what the player can see.** The game shows owners on the colony's buildings, and on others only when an owner is
  the colony's. The reads ask the same test (`PlayerCanSeeAssignments`), so `scope: "map"` tells nothing of an enemy's
  beds. `freeFor` keeps to the colony's own, because `assign_owner` can set no other.
- **Shown when asked.** Owners come at `detail: "normal"`, by `fields`, and in the summary rows of a call that is about
  them (`category: "bed"` or `freeFor`). Every other summary stays as short as it was.

## Cut off

- **One rule for each colonist, not a comparison between them.** `cutOff` asks whether each colonist on a home map can
  get to food, a bed and the way out. It used to group colonists who could meet and name everyone outside the biggest
  group. That missed someone alone, a group shut in together and everyone behind a forbidden door, and named the wrong
  person when more were shut in than out.
- **Three needs, judged one by one.** A colonist walled into their own bedroom has a bed and still starves, so having
  one never excuses the lack of another.
- **The reason is the least change that would open it.** In order: `outsideAllowedArea`, `forbidden`, `forbiddenDoor`,
  `foodPolicy`, `lockedDoor`, `unreachable`. A place counts by its hardest fault and the person by their easiest
  place, so the word is what is left to do. The first four are one order away, and `thing` names what the order is for
  (only someone whose faith bars the food has to be fed something else). A locked door (hostile, jammed or
  not yet hacked) is opened by no order, so it counts as a wall does. The words are those a mech without a recharger
  gets, where they fit.
- **How bad it is follows from what happens next.** No way to food is major at once. Food that an order would open is
  minor until the colonist is hungry: hunger is the clock, so nothing has to be counted between reads. A bed out of
  reach is always minor, because people then sleep on the ground. No way out is major while someone else is outside, or when
  those inside have no food. Everyone shut in together with food is minor, because a base can be sealed on purpose. A
  forbidden door on the way out is minor too, as it is an order somebody gave.
- **Nothing of a kind on the map says nothing.** No food at all is `lowFood`'s to tell. Food that exists and is barred
  is not, so a policy that bars everything has its own word.
- **What counts is what the game would let them use.** Food is fresh, seen by the player and not in a prison cell. A
  paste dispenser that can dispense and what the colony's animals carry count too. Raw food counts, although people
  wait until they are very hungry to eat it. Beer doesn't: nobody eats it to live, whatever the policy allows. Food
  below a noble's title counts, because they eat it before they starve and the game has an alert of its own for it. A
  meal in the colonist's own pack or hands means food is at hand. A bed must be of
  their own type (`BedRead.IsTypeFor`) and theirs, free to them, or medical for a patient. A bed someone else owns is
  no bed for them.
- **Babies, patients and the downed are only asked for a way that nobody could walk.** Others bring them food and
  carry them, so an area or a forbidden mark doesn't matter. What a baby eats is left out. Someone who needs no food
  or no rest isn't asked about it. Prisoners are out of it: they eat only what is in their own cell.
- **The game's functions answer the walk, and not its search for a meal.** `CanReach` says who gets where. The game's
  own search for food or a bed also fails for reservations and food quality, and `IsForbidden(pawn)` also says yes for
  what a ritual holds. Those would be false alarms. RimMCP's own walk over the game's regions answers two
  things the game doesn't: whether a forbidden mark or a locked door is what stops them, and which door it is.
- **The map's edge is the way out.** Where no ground in sight touches the edge, as underground, on an island or in
  space, the biggest stretch of ground stands in for it. Rooms can't be asked: the game counts deep water and space at the
  edge as part of the outdoor room. The biggest stretch alone would call a colony on the smaller bank of a river cut off for good.
- **It is also a default stop, when someone's level becomes major.** The check needs every food on the map, so it runs
  every 250 ticks with the stored food and the answer is kept between. The danger row and the stop ask the same
  `ColonistAccess`.

## Rooms

- **No `list_rooms` tool.** `get_environment` lists the rooms. What a separate tool would add is already one call of
  an existing one: light, roof, floor, dirt and beauty are map layers, and buildings and items take a room as their
  area. What was missing was where a room is, so its row has `bounds`, and the calls can be aimed.
- **`bounds` holds the cells inside.** To the game a wall is in no room and a doorway is one of its own, so both stand
  one cell beyond. A read of a room's doors takes a rectangle one cell larger on each side. Putting walls into
  `area.room` would flood every other question about the room with them.
- **A cell leads to its room.** The `room` layer's exact value is the id that `get_environment` gives and `area.room`
  takes. It used to be the game's own number, which nothing else accepted.
- **Doors say `open` and `heldOpen`.** A door held open lets far more heat through than the walls around it. It was
  only to be found door by door in `list_gizmos`. `set_building_toggles` changes it.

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
  late to learn that no recharger works. A mech with no mechanitor, or in Recharge mode, has no range,
  and the game would send it at anything short of full, so only the 25% counts for it.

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

## Buildings of a faith

- **The menu has one button for each ideoligion's own building.** Its believers want that one, by name, and
  a plain one of the same def does nothing for them. So a placement is one of theirs whenever there is one.
- **The main ideoligion's is the default, and the reply says whose it is.** Most colonies have one, and an
  agent answering a minority's alert names that ideoligion.

## Moving buildings

- **A move is a placement, not a tool of its own.** `place_blueprint` takes a `thingId` where it takes a
  `def`, so a packed or standing building gets the same preview, warnings, receipts and place in a
  larger plan as a new one. `check_placement` takes it too, and leaves the building itself out of what
  is in the way.
- **The game's tool judges the spot, and the order is given without it.** The tool reads what it places
  from the selection, so the building is selected for the check and the player's selection put back. Its
  own way of placing also puts away whatever tool the player is holding, so the two calls it makes are
  made directly.
- **A new order replaces the old one only once it is accepted.** The game's button drops the earlier order
  as soon as it is pressed. A refused move would then lose an order that was fine, so an earlier order in
  the way is named in the refusal, to be cancelled on purpose.
- **Its old place opens and its power is gone.** Both checks count the building as taken away. It isn't
  counted as power at the new place, since what it joins there depends on the grid by then.
- **A standing building keeps its facing** unless a rotation is given. The game's button turns it to the
  usual facing, which a player sees and an agent doesn't.

## Blazes

- **Fires are read as blazes.** One wildfire is hundreds of cells, and a cell list cut at a limit
  hid where the rest burned. What an agent decides is where to send people, so each blaze gives its
  size, bounds and the closest thing the colony could lose.
- **The worst stage ranks first** ([fire stages](#fire-stages)), then the most fires in the home area,
  then the closest to a colony building, then the biggest.

## Fire stages

- **A fire is judged by what it can reach, not by the home area.** The game's alert counts home fires
  only, which is where colonists fight and not where the danger starts. A wildfire of 800 cells five
  cells from the bedrooms read as one or two fires. The stage comes from the distance to the nearest
  colony building: 10 cells is ground people can hold, and 35 leaves time to cut a firebreak.
- **Inside is its own stage.** A fire in a room heats it and traps whoever lies there, so people come
  before the fire.
- **Growth is a danger of its own.** A count says little, so the danger gives the count of a few hours
  ago too. Growth raises a near fire by one level and brings a far one to notice.
- **`preview_fire` offers patches, not a rectangle.** One rectangle round a long front would send people
  far into the burning ground between its ends. Each patch covers the fires in a square of 16 cells,
  with two cells to spare. The agent adds them, because the home area is the player's.
- **A firebreak leaves crops standing.** Only wild plants are offered. Cutting a field to save it is a
  decision for whoever plays.
- **Distances are kept for an hour.** Two sweeps over the map give every cell its distance at once, and a
  run asks about every fire on every frame.

## What a player sees at a glance

- **RimMCP says what a player would notice, and not what to do about it.** Someone watching the map sees
  that raiders are walking in, that a friend lies outside in the snow and that the game shows a red
  alert. A count hides all of that. So a danger names who, where, how near and which way it moves. The
  labels state facts, because the answer depends on the colony and belongs to whoever plays.
- **Nearness and trend come from one place.** Fires and hostiles use the same distance to a colony
  building, and the same 35 and 10 cells, so "near" means one thing.
- **Trends are watched, not guessed.** A sample every quarter hour, kept for two or three hours, says
  what a single read can't. After a load there is no trend until time has passed.
- **A bed's temperature is judged by who sleeps in it.** The rooms and their temperatures were all in
  `get_environment`, but a number says nothing until someone compares it with a body. A player sees the red
  overlay. Clothes don't count, because the game doesn't count them for sleep either. A cooler venting
  indoors is named only beside a bed that is too hot: in winter it can be the point.
- **An illness is a race.** Severity and immunity as numbers don't say who wins. The game's own daily
  rates do, for as long as tending and rest stay as they are.
- **The game's alerts are passed on as they read.** RimMCP can't name every danger, above all a mod's.
  The digest repeats what stands at the edge of the screen, the high and critical ones only.

## Options that ask for a target

- **One rule for everything pressed.** An option, a button, a dialog's answer and a caravan's button all
  take the same aims, because the game starts targeting from the action's own code whatever was pressed.
  Pressing it and giving the aim to the targeter runs every check the game or mod makes, with no rule
  copied here. This covers any action, known or not.
- **The aims are given as the game asks.** Some actions ask twice: who uses a psychic lance and on whom,
  or what a skip moves and where to. Each question takes the next aim, as each click would, and a
  question left without one cancels the rest. A place on the world map is its own aim, since a launch can
  ask for the place and then for the cell to land on.
- **The reason is looked for where the game puts it.** A click is refused in a message, in a label beside
  the mouse, or by a yes-or-no check whose reason is in a method of the same type that returns it.
- **The player's view comes back.** Picking a place shows the world map or another map. All of it happens
  between two frames, and the map, the world view, the open tab and the tool in hand are put back.
- **The player's tool is put back, not taken up again.** The game puts a tool down when a button is pressed
  or a window opens. Taking it up again turns a building to its usual facing and reads what is selected
  just then, which can fail after the press has acted. So the tool goes back into the game's own field as
  it was. A tool the press itself handed over, such as an area brush, is put away: an agent has no mouse,
  and the player's next click would paint with it. On another map the tool stays away, as in the game.
- **Installing is the same question asked another way.** The game hands the player a designator instead of
  its targeter, so the cell goes to that designator's own check and order. Taking the designator up turns
  it to the usual facing, so the facing that was checked is set again before the order, and the reply
  reads the blueprint's own.
- **A turret that takes no aim loses what was to follow.** Ending the game's targeting runs a last step
  even on Escape. For a rocketswarm launcher that step sends the pawn to fire whenever the launcher has
  a target, and it keeps the one from its last volley. So a refused aim drops that step first.
- **The game's rejection message is the refusal.** Some options check the target only once it is
  given and say no in a message. The game drops a message that is still on screen, so those showing
  are set aside while the target is given and put back after.
- **A game action with no aim is an error, a mod's is a reply.** The game's options and buttons do nothing
  before they ask, so nothing has changed. A mod's may have, so its reply says that targeting was
  cancelled.
- **`caution` repeats the game's own warning.** A few of these options do something serious with no
  confirmation. The game explains it on the thing's button, which an agent reading the menu does not
  see, so the menu and the refusal without an aim give that text.
- **`asksTarget` is a hint, not a gate.** Some types give one option that asks and one that doesn't
  (an outfit stand), so an unmarked option can still ask.

## What can't be undone

- **`irreversible: true` is asked for only where the game asks nothing.** Sealing a pit or using a
  neuroformer opens a confirmation, which is already a separate step. Waking the monolith, destroying the
  golden cube or sending a nociosphere starts at once, so the call has to say it means it.
- **The warning is the game's text.** Lists show it as `irreversible` and the refusal repeats it, so the
  read before the call is the preview.
- **Only these types are named, by hand.** The game does not mark what is permanent. A check fails if one
  of the names leaves the game.
- **An action counts by what it runs on, not only by where its code is.** The game writes the button and the
  option of every interactable part once, in their base type, so the code alone says nothing about
  whether it is an obelisk or a foam turret.
- **An arrival is judged by its kind.** A launch started by a button offers its arrivals in a menu.
  Attacking, or giving the load away, needs the same agreement there. So does landing at a site where the
  game counts entering as an attack on a faction that isn't hostile: the option keeps its tile, and the
  site on it says whose it is. `commit_launch` keeps its own arguments, which say which loss is accepted.

## What stays refused

- **A button with a tool of its own points to it.** Launching pods, owners, building copies, the orders of the
  Architect menu, forming or settling caravans and attacking a settlement each have a tool that previews, checks or
  asks first. The buttons would do the same with less. An order's button names the tool that gives it, by the same
  table as [`designate`](#any-order-of-the-architect-menu).
- **A button that does another tool's work goes by that tool's switch.** Some are allowed all the same,
  because the game's window gives a choice the tool doesn't: loading pods, moving a building, a caravan
  from a hitching spot, forbidding an item, a thermostat, pasting storage settings, starting a ritual.
  Players turn powers off by group, so a press under Pawn control must not give back what Orders or
  Administration withholds. `StandIns` names each with its tool, and the press is refused while that tool
  is off. A building's own toggles are left out: `set_building_toggle` presses those and is the tool for
  them. Bestowing and psychic rituals have no tool of their own, so they go by `use_gizmo` alone. `set_area`
  keeps the rule too: its roof areas go by `build_roof` ([painted areas](#painted-areas)).
- **Piloting a gravship.** Its destination comes from the game's tile picker and the ship is then placed on
  the new map by hand. Neither is a window, a targeter or a designator button.
- **Development buttons** are not part of play. They are told by their labels, which the game writes in
  English whatever its language. The debug part of the Quests tab has no common prefix, so its labels are
  listed, and count only while development mode is on: in play, a mod's button of the same name is left alone.
- **Hostiles' losses are recorded, not stopped on.** A fight has dozens, and each stop costs the agent
  a turn. Those in one frame share an event, and all together they may fill only half of the event
  list, so the colony's own events always have room. The summary counts them all.

## Family and other ties

- **`relations` follows the Social tab, not the game's stored list.** The game stores a tie on one side only: a child
  has parents, but the parents have no child, and siblings are worked out from the parents. The stored list also holds
  relatives the player has never met, whom the tab leaves out, and mechs, which have only a number for a name.

## Arguments a tool does not have

- **The proxy refuses a call with an argument its tool doesn't have, and lists those it does.** It used to drop it in
  silence, so a misspelled filter gave an unfiltered list that looked like the answer. The check sits in the proxy
  because the tool list there covers every tool at once, and a proxy test holds each tool's schema to what it sends.
- **The bridge refuses an unknown key in a command's body too.** Other callers reach it directly, and the serializer drops
  a key it doesn't know, so a misspelled `preview` would build. The keys are the manifest's `bodyKeys`; `expectedLoadId`
  and `requestId` pass for every tool, because the router reads them. Access is checked first. A harness check
  (`G3_body_keys`) reads each handler's code for the body it takes, and fails when the manifest and the body disagree.

## Serving HTTP

- **The token is read once per request and compared in full.** The settings window replaces it on the main thread while
  requests are checked on others. The comparison takes as long for a wrong token as for the right one, so its time
  doesn't tell how much was right. An empty token lets nobody in.
- **A body is parsed twice at most.** The router takes its own fields and the list of keys in one pass
  (`RequestEnvelope`), and the handler reads its typed body from the same text. JSON the router can't read is no
  preview, so it goes the way of a change: access first, then 400, with a line in the agent log.
- **A waiting reply holds no thread.** A call can wait up to 90 seconds for the game, several agents wait at once, and the
  map layers are worked out on the same pool, so a blocked worker for each wait could starve everything else. The reply
  looks every 20 ms whether what it waits for has come, on a timer. Waiting on the event itself
  (`ThreadPool.RegisterWaitForSingleObject`) is free on .NET, but on Mono, which RimWorld 1.6 runs on, each such wait
  keeps a worker of the pool: with 96 of them on 16 workers, other work took over 20 seconds. The short hop onto the
  main thread still blocks its worker.

## A covered game window

- **RimWorld 1.7 draws nothing while its window is covered, and one thing waits for the drawing.** The engine goes on
  updating the game. But a long event with a message, such as an autosave, starts only once the message has been drawn,
  so a covered window held an autosave until somebody brought it forward, and every tool was refused meanwhile.
- **An event that has waited half a second undrawn counts as shown.** A visible window draws the message within a frame
  or two, so nothing changes for a player who is looking. Forcing the engine to draw a covered window instead would
  wait on macOS for a picture nobody sees.
- **The mod tells macOS that the game is at work.** Covered, the clock once made 9 ticks in 85 seconds. App Nap, which
  slows an app nobody can see, may be the reason. Covering the window for a minute didn't bring the crawl back, with
  this guard or without it, so it is a precaution and not a proven cure. The engine does nothing against App Nap, so
  `AppNap` begins the system's own activity for it (`NSProcessInfo.beginActivity`) and holds it until the game
  quits. The kind it asks for still lets the Mac go to sleep by itself.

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

## Tours

- **The mod plays the list, not the agent.** A narrator that sends one `focus_camera` for each shot pays a
  model turn per cut, and its timing drifts with the network. `play_tour` takes the whole list and keeps
  time in the game's own frame loop.
- **Each shot is a `focus_camera` call.** The tour adds a hold and a caption to the same fields and runs the
  same code, so a target, zoom or inspect tab that works in one works in the other. What moves is held by
  `follow_camera`'s own follower.
- **The player's hands end it at once.** Other camera moves are noticed from the camera's position, which a
  pan hides until it lands. A tour pans often, so it also watches the camera keys, the wheel and the drag
  button. It never starts again by itself.
- **A missing target is passed over, not an error.** Every target is checked before the camera moves, so a
  wrong id is refused. One that dies or leaves during the tour is listed in `skipped`.
- **A bare cell belongs to the map shown at the start.** A shot can open another map, so a cell's map is
  fixed before the check, and the check and the shot mean the same place.

## Any order of the Architect menu

- **One argument names every order.** The game has dozens of orders and mods add more. A tool or a flag for
  each (`remove_floor`, `remove: true`) would give one action two or three names and still miss the mods'. So `kind`
  takes the class of the game's own tool, without `Designator_`. The label on the screen is translated, so it can't be
  the name.
- **The ten short kinds stay as they were.** They have rules the game's tools lack (`cut` leaves grown trees) and
  replies that agents rely on. The menu's own classes for them (`PlantsCut`) mean the short kind, so one order never
  behaves in two ways.
- **What is offered is read from the game when asked.** That is every order on a visible page of the menu, and those the
  game shows on a selected thing, as the scenario allows them. Nothing is listed here, so a mod's order, or one an update
  adds, works without a change. A check sorts every order class in the game, so a new one is noticed.
- **A mod's class with a name already in use goes by its full type name.** The game's order keeps the plain one, so a mod
  can't change what a name in the tool's description means.
- **An order another tool gives is refused, and the refusal says how to ask that tool.** Areas belong to `set_area`,
  zones and plans to `set_zone`: those are in another access group, take any map, and leave the player's selection and
  shared brush alone. `build_roof` also looks for a support. Smoothing only a floor or only walls has tools with a
  preview. `designate_animal` asks before another faction's animal is slaughtered or released, which the game's order
  does not.
- **A new tool of the class is used, not the menu's.** The menu's own may be in the player's hand, with their color on it.
- **Cells or things is read from the class, not from a list.** A tool that judges things by themselves gets one row for
  each thing. One for cells gets a count and the refusals by reason: a room of cells refused for the same reason is one
  row. The other cell tools keep a row for each cell.
- **What already holds is looked up before the game is asked.** The game refuses an order it already has, mostly without
  a word, and a few of its tools add a second mark and log an error. For paint the color counts too, on the mark or on
  the floor. `cancel`'s own test can't be used here: "the tool finds nothing to do" is success for a cancel, and a
  refusal for every other order.
- **What held before the call is told apart first.** One cell marks a whole vein of ore, so the rest of the vein in the
  rectangle counts as ordered by this call. A building's one mark counts once, whatever number of cells it covers.
- **The click is ended as the game ends it, once, and only after something was marked.** Hunting and taming give their
  warnings then, and `gameSays` repeats them. Ending a click that did nothing plays the failure sound and can show a
  refusal meant for a player. A tool that takes all its cells in one call has ended the click itself.
- **Reasons of our own only where the game has none, or a misleading one.** The game asks for "a removable floor" on a
  bridge, which needs `RemoveFoundation`. One order is refused although the game takes it: taking the paint off a floor
  that is marked to be painted. The two marks stop each other's work, and no colonist would do either.
- **A rectangle never takes the colony's own people.** The game's order to strip takes anyone who is down, so a rectangle
  drawn over a battlefield would undress the colony's wounded. They, its animals, its guests and its prisoners are
  ordered by id, and `leftOut` counts them. `Open` and `Adopt` take ids only: a rectangle could open every ancient
  casket, and an adoption can't be taken back.
- **`Claim` does not ask for agreement.** It acts at once, but a claimed building can be left alone or taken down.
- **The game's own orders do not wait for the player's targeting; a mod's do.** A mod's tool is pressed like any other of
  its buttons: under the player's switch for mods, with nothing selected, and with its windows, the tool in hand and the
  selection seen to afterwards. The game's own orders touch none of these, so a targeter left open on a screen nobody
  watches doesn't stop them.
- **`cancel` takes back the cells' own orders too, over rectangles.** The game keeps some orders on a cell and not on
  a thing: a floor to take up, smooth or paint. No id names them, so before this an agent could order them and never
  take them back. Explored rock stays with the things: its order is already counted there, one row for each rock, under
  the same cap. `defName` limits a cancel to things, so it leaves the cells alone.
- **`search_defs` lists the orders beside what a page builds.** An agent looking for a way to change a floor looks on the
  Floors page. The Orders page adds what no page shows. `cancel` and `deconstruct` are on every page of the game's menu,
  so the short kinds are listed on the Orders page alone.

## Orders on animals

- **The game's own tools judge and mark the animal.** `designate_animal` once repeated their rules by hand, so an update or
  a mod could have made it disagree with `designate`, which gives Hunt and Tame too. It keeps what the tools lack: the
  question about another faction's animal, asked once the order can be given, and the `warning` for a bonded one.
- **Our reasons only fill a silence.** The tools refuse mostly without a word. What the game says comes first; ours
  explains a refusal it has made and never makes one.
- **It works on any map, though the game's tools only know the one shown.** `ShownMap` names the animal's map as the shown
  one for the call and puts the player's back, below the setter that would move the camera and the sound.

## Planning marks

- **Plans go with zones.** A plan is a named patch of cells like a zone, so `list_zones`, `get_zone` and
  `set_zone` take it instead of three more tools. Its id is the game's own load id, which no zone shares.
- **Not the game's plan tool.** That tool works on the player's selection, and paints over other plans.
  The mod adds and removes the cells itself, leaves the selection alone, and refuses a cell in another plan:
  most plans are the player's notes. It never merges two plans that touch.
- **The game's split stands, and is reported.** Patches that don't touch become plans of their own, with the
  same name. The reply lists them, since an agent that deletes only the id it was given would leave the rest
  on the player's map.
- **Left out of the default list.** Plans order nothing, so `list_zones` gives them only with
  `include: ["plans"]`.

## Painted areas

- **One tool and one table for every area.** The roof, snow and pollution areas are cells to add and remove, as
  Home and the allowed areas are, with other rules. So each kind is a row in `AreaKinds`: its name, its rules, the
  work it orders and its letter on the map. The reads use the same rows, so a name works wherever an area is read
  or set. A `remove` flag on `build_roof` was turned down: it could mean "stop roofing" (out of `buildRoof`) or
  "take the roof off" (into `noRoof`), and those are two orders.
- **The mod writes the cells, not the game's tools.** Those act on the map on the screen and on the area the player
  picked, and `set_area` takes any map. So the table repeats their rules: the roof areas leave unexplored cells
  alone, a cell added to one roof area leaves the other, and the other areas take unexplored cells.
- **A thick roof is refused here because nothing else refuses it.** The game checks it only in its own tool. Its
  builders would take a mountain's roof off once the cell is painted.
- **`buildRoof` asks what `build_roof` asks.** The game would accept a cell no support reaches and never roof it. Both
  tools share one test, `PlanEvaluation.RoofSupportBlocker`. A cell kept open carries no roof on to the next, so
  `build_roof` counts the cells of its own request as roofed, and `set_area` tries the refused cells again while others
  leave `noRoof`. The order of the cells makes no difference to either.
- **The roof areas go by `build_roof`'s switch** as well as `set_area`'s, by the rule in
  [what stays refused](#what-stays-refused): that tool is an order, and a player who turned it off doesn't want
  roofs ordered by another way. The price is that an agent with `build_roof` and without `set_area` can order a roof
  and not take it back.
- **`cellsLeft` counts explored cells only.** Snow and pollution areas can lie over unexplored ground, and a count of
  every cell would tell what is there. It is the work left in one area, not a sign that a wall can go: a
  thick roof is never in it, and roofs outside the area may hang on the same wall.
- **An area of a mod's own kind is listed and never painted.** Its rules aren't known.
- **The map draws one letter for a cell in several areas.** The roof areas come first: they exclude each other, so
  their letters are always exact. `as: "cells"` names every area on the cell.

## What the screen shows

- **Each tab's own rule decides.** A read gives what the game would draw, by the same test: a graph only
  developers see, a condition hidden by another, a building research still locks, a hediff that isn't
  visible yet and the contents of an unopened casket are all left out.
- **One test for what is in sight.** `PlayerSight` weighs fog and creatures that have made themselves
  invisible. Reads of creatures, lookups by id, order targets and camera moves all ask it, so an id learned
  while a creature was in the open finds nothing once it hides, and the refusal is the one for an id that
  was never there.
- **Sections, asked for by name.** These reads are for one question now and then, so they are `include`
  sections of the tool an agent already uses. `get_history` is its own tool because a status reply is
  already near its byte budget.

## A proxy older than the mod

- **The mod's list wins.** A chat keeps its proxy process for days, across installs. Everything the
  proxy needs for a call (method, path, keys, schema) is data in the manifest, so it takes the running
  mod's list and calls the new tools without a restart.
- **Compared by fingerprint.** Version strings don't change between local builds. Both sides hash the
  same shared code's list (`ToolManifest.Fingerprint`), carried by the access poll that already runs.
- **Said once, then kept in the context.** Many clients ignore `list_changed`, so the agent is told in
  words. Repeating it on every reply would cost more than it helps.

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
- **Lost power is found by working out the grids again without the buildings.** The game's own grid
  only shows what is there now. The same two rules rebuild it: carriers join edge to edge, and a
  building whose wire went reaches for the nearest carrier within 6 cells. A building is listed when it
  is fed worse than before, so removing the last generator warns as well as cutting a line.
- **A generator counts while it is switched on, whatever it makes now.** Otherwise every solar line
  would look dead at night. Whether a grid has too little is judged on what it makes and uses now.
- **The deconstruct order is given, then warned about.** It can be cancelled until a colonist does the
  work, and `designate` has no preview.

## Transport pods and shuttles

- **The game's loading window does the work.** Which pods can go together, what may be loaded, the
  mass and how a load is split between pods are all in that window and its button. A call presses the
  button, fills in the window's own list, accepts, and takes the window off the screen again before
  a frame is drawn. The player's own window is never touched: a call is refused while it is open.
- **Loading and launching are one tool with two actions.** Colonists take hours to load, so they can't
  be one call, and they share the pods, the target and the refusals.
- **A load can't be changed, only canceled.** The game keeps its load button on pods that are loading,
  and accepting its window again puts out whatever the new list leaves out. A caller adding one
  forgotten item would lose the rest, so a second load is refused.
- **The arrivals are the game's menu.** Every kind of world object adds its own options, and mods add
  more, so the options are read from the game and chosen by label, never listed here.
- **What can't be undone is agreed to by name.** The game launches an attack from a pod without the
  warning it gives a caravan, and says nothing about people sent as a gift. The kind of arrival is
  read from the option before it is pressed and checked again when the game makes the launch.
- **The player's map comes back before their selection does.** A launch shows the map the pods stand on,
  and changing maps clears what is selected. The map is put back while the pods are still the ones
  selected, so the player's colonists stay selected and their inspect pane open.
- **A shuttle that can't fly back is only a warning.** The shuttle can be refueled, so nothing is lost.
- **Three kinds of craft, one flight.** Pods, a shuttle called with a royal permit and the shuttle a caravan
  travels with differ in fuel, range, arrivals and how they leave. Everything else about a launch is the
  same, so one tool covers them, and their own Launch buttons point to it.

## What `get_events` leaves out

- **Every section gets some room.** The shared reply budget drops the largest section whole, which
  here is the letters or the history the caller came for, along with the cursor. So `get_events`
  picks its own row counts before the shared budget sees the reply.
- **Alerts give way first, by naming fewer culprits.** They are the same on every call and the count
  stays. Letters come next, keeping five history entries, because a letter can run out of time.
  History takes what is left, because its cursor loses nothing.
- **Letters are paged by id, not by position.** An agent answers and dismisses letters between pages,
  which would shift positions and skip some.

## Clearing the screen

- **One call, not one per letter.** Nobody right-clicks letters in an unattended game, so a colony two
  months old had 150 on the stack. Clearing them one by one cost a call each and a revision to read.
- **Only what asks nothing goes.** A letter the game won't dismiss, or one with a choice beyond Close and
  the look-only options, stays and is named with its reason. A wrong guess there loses a joiner or a quest.
- **Lessons are marked learned, not hidden.** That is the game's own way to dismiss one, and it stops the
  same lesson coming back. The game keeps this for the player rather than the save, so it is written to
  file at once: a run that ends in a crash would otherwise bring them back.
- **Alerts are left alone.** They show what is wrong now and go when it is fixed.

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

## Plan stages

- **Rooms are found on the planned map.** A room is a part of the map closed in by walls, rock and
  doors once the plan is built, so partitions, rooms built from lines and rooms that only get
  furniture are all listed, not just `perimeter` entries. A room with an opening left empty is not
  closed, and its buildings are listed under `outsideRooms`.
- **Each building is listed once.** A wall two rooms share goes to the first, so the stages add up to
  the plan's material.
- **A cell in the game's no-roof area is not roofing left.** It is meant to stay open, and `build_roof` over it would
  take it out of that area.
- **It is asked for, not always given.** Most previews are small and don't need it.

## Windows that open later

- **What decides is the window, not when it opens.** Some orders open a window only once the pawn has
  walked there: a call to a faction, the last colonist's casket. They used to be
  refused for that alone. Every such window stops the clock, so it ends the run and is handed to
  `answer_dialog`, and an order is refused only when `answer_dialog` can't drive its window. The styling
  station's window has no Escape, so its order is refused when windows can't be read.
- **The conversation is the game's.** The options, their costs and their reasons come from the faction's
  own dialog tree, so a new option in an update or a mod works without a change here.
- **A call to a ship ends in the trade window,** as does walking up to a trader. The trade tools drive that
  window whatever opened it, so neither is refused.
- **Development options are closed.** With development mode on, the game adds options to a call that
  change goodwill for nothing. They are not part of play.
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

## The replay fixture

- **It is made with the tools an agent has,** through the helper, so anyone with the game can make it, and no save file
  goes into the repository. It uses no tool made for it.
- **An executioner is any colonist who does Warden work and can fight.** The game has no such pawn to spawn, so the
  script rerolls a starter who can do both and turns the work on.
- **The prisoner is one of the colonists, sedated and arrested.** The test tool only makes pawns of the colony's own, and
  a raider would have to be fought. An arrest can be resisted, but never by someone who is down, so nothing is left to
  chance.
- **The rituals are held outdoors in a mild place,** rather than in a heated room, which would need fuel, a roof and
  hours to warm up. The script asks the game whether both rituals could start, so a day that is too hot or cold stops it.
- **Lost Tribe,** because five people start, standing on the map: enough to watch once one is a prisoner. Crashlanded
  starts three, in drop pods.
- **The facts go to a file, not into the suite.** Ids and the tick differ for each save made, so the suite names them and
  the golden holds the names.
