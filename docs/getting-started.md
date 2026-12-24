# RimMCP getting started

Open RimWorld with the mod enabled. In **Connection → Copy MCP config**, copy the stdio settings into your MCP client and keep the token private. Start with `get_game_context` to confirm the game state, map, load ID, and build. For a loaded colony, use `get_colony_status` or `get_turn_digest` for a compact first read. Drill down only when a decision needs more detail. Try new workflows on a disposable save first.

## Keep the game moving

One agent can play alone. When several share a colony, **main** plays and the others answer questions or keep one thing in order. Share the load ID, map ID and tick with every assignment, and send work in the background so that play goes on. `RIMCP_ROLE` labels a proxy in the Agent log, and `RIMCP_TOOL_GROUPS` or `RIMCP_TOOLS` limit what it can do.

- **Main** alone runs the clock, answers dialogs and letters, saves, drafts, gives combat and rescue orders, commits trades and caravans, and submits blueprints.
- **Steward** has a standing assignment: work priorities, schedules and bed owners. It changes those, returns the receipts, and leaves everything else, and it changes nothing while hostiles or a home fire are present. Send it when shelter and food are in place, someone joins, dies or is hurt, a couple changes, or colonists idle.
- **Scribe** writes the diary and handoffs from main's checkpoint rows, decisions and receipts. Zero live reads is normal, and each fact keeps its own tick. When a missing event matters, it uses `get_events` with the last processed cursor on the same load.
- **Tactician** plans a fight, a triage or an assault before contact, from about six reads: firing cells tested with `preview_fight` and a way back, a treatment order, or a war band and its odds. It gives no orders.
- **Land advisor** compares candidate sites for soil, resources, access and defence, and returns a previewed `place_blueprint` payload for the better one. Main previews again and submits.
- **Researcher** answers one question from the loaded definitions first, then the wiki or the game's source, with the source and what stays unverified. Main chooses the project.

Anyone who isn't main reports once, the decision first. Recheck the one fact an action depends on before acting on a report: orders change a paused game too.

**The clock.** Give every `advance_time` a `speed`, because without one it runs at Superfast. Normal suits everyday play, since agents read and order while it runs, and Fast suits quiet days. Read the dangers first: stops fire on what changes after the run starts. Give at most 24 hours, or `untilStopped: true` with a `speed`, and a `stopOn` list; your list replaces the default stops. Ask for `digest: true` and follow a run with `get_advance`. No stop covers a raider already on the map walking closer, so use short runs then. Pause when the player asks.

## Keep the colony alive

Dangers are defined once. The digest's `risks` count them (its `more` names the rest by code, severity and count), `get_colony_status` `topRisks` and `list_threats` `dangers` list them worst first with examples and what to read next, and the `breakRisk` and `temperature` stop conditions pause a run when one turns serious. Fires count only in the home area, as the game's Fire in home area alert counts them; `firesMapWide` counts a wildfire far off.

At each checkpoint, check the few settings that decide survival, and fix them before turning to projects:

- **Work.** Turn on manual priorities once roles differ (a 1–4 priority does it) and match each pawn's work to skills and current health. A pawn in bed rest does no work; the sweep marks it `patient`, and the `uncoveredWork` danger names vital work (firefighting, doctoring, cooking, harvesting) that is needed now and that nobody up and free can do. `workMismatch` names a botched construction, food poisoning from an incompetent cook or a failed taming in the last day by someone other than the best-skilled capable pawn, and names that pawn; `list_work` with `include: ["suggestions"]` suggests the best-skilled capable pawn for uncovered work and for work it is four or more levels better at than everyone doing it. `billSkillFloor` names a bill whose skill range leaves out everyone with its work on. `list_work` with `sweep: true` shows each pawn's job, priorities and schedule in about 1 KB.
- **Schedules and allowed areas.** Keep sleep, work and recreation blocks, and use allowed areas to keep pawns out of danger (indoors during a raid or heat wave) or apart from each other. Restrict every pawn, downed ones included, or they walk back into danger when they wake. Make sure the area holds food they will eat: colonists never eat food in a prison cell, so stored food leaves it out (`prisonCellNutrition`), and `foodOnlyInPrison` warns when it is the only food.
- **Food, medicine and animals.** Watch stored days and the kind of food, and `medicineDays`: `medicineDays` is a Minor danger under 10 days at 0.2 medicine a colonist a day (a planning estimate; the game has no rate), and Major with none left while someone needs tending. Cooking every crop leaves no raw food, and taming, including wild people, needs raw food. Check pets and pens.
- **Temperature, rooms and health.** The `temperatureHarm` danger names heatstroke or hypothermia and its stage, and `unsafeTemperature` counts pawns standing somewhere hotter or colder than they can take, before harm starts. Read rooms with `get_environment`. Coolers need power and a conduit. A conduit that touches a building only diagonally does not connect, so check that `get_power` shows the cooler on the generator's grid. Keep a wood-fired generator fuelled: when it runs dry, every cooler stops. `fuelOut` reports a generator switched on with no fuel, `powerLoss` a cooler or heater switched on with no power, and `offGrid` a powered building on no grid.
- **Mood.** `breakRisk` uses each pawn's own minor, major and extreme break thresholds from the game, and names each at-risk pawn's top mood penalties as `causes`. `get_pawn` with `include: ["thoughts"]` lists every mood thought as the Needs tab shows it.
- **Moving a downed pawn.** Rescue carries them to a bed, even one in a hot room. To choose the place, draft a carrier, pick **Carry** from `list_pawn_actions`, walk there with `order_pawn` `move`, then press **Drop** with `use_gizmo`.
- **Orders that wait.** An order can come back `queued` behind a job the player cannot interrupt, such as resting or reading. It starts when that job ends, and drafting does not clear it, because the interrupted job returns to the front of the queue. Draft a pawn before giving combat orders. `unarmedFighter` names drafted or hunting colonists with no weapon, as after a downing. `repeatSubdue` names melee on someone below half health or downed within the last day, because each downing rolls the game's chance of death; an `attack` order's reply carries the same `warning`. `kidnapRisk` names a hostile carrying one of the colony's own.
- **Read stable things once.** Needs, mood and health change by the hour; read them at every checkpoint. Gear, backstory, traits and incapable work change only when something happens (a new colonist, new equipment, a fight), so read them once per pawn and again after a change. A prisoner's `prisoner` block shows whether anyone is recruiting. Wild people cannot be recruited, even as prisoners; tame them with `designate_animal`.
- **Stalled work.** Before changing priorities, ask why: `get_construction` separates missing or unusable material, obstacles builders clear themselves, and missing builders. A pawn's right-click menu (`list_pawn_actions`) gives the game's reason for a refused job, such as "Not enough food".

**Trading.** `preview_trade` without `traderId` lists ships in orbit, trader pawns and settlements a caravan is visiting, with what blocks each (a ship needs a powered comms console and orbital trade beacon). Preview one for its tradeables, prices and both sides' silver, then `commit_trade` lines with `count` positive to buy and negative to sell, and a `requestId`. Bought goods from a ship land by drop pod near the beacons. Both calls take `gift: true` to give goods or silver for goodwill, with every `count` positive.

**Operations.** `list_operations` with a patient's `pawnId` shows what is booked and what the Health tab offers now. Preview with `set_operation` `action: "add"`, `preview: true`, read the `warnings`, then book it with a `requestId`. Drugs for a patient who can't get up are operations too.

**Mechs.** `list_mech_groups` reads each mechanitor's control groups, and `set_mech_group` sets a group's work mode or moves mechs into it. Set Escort before a caravan forms, or the mechs stay home.

**Beyond the map.** Call a faction with `list_pawn_actions` on a powered comms console and `choose_pawn_action`; the talk opens when the pawn arrives, ends the `advance_time` run, and takes `answer_dialog`. Load and launch transport pods or a shuttle with `preview_launch` and `commit_launch`. A caravan's own shuttle flies on with `caravanId`. Send a caravan to a bare tile with `set_caravan_route` `travel`, and found a colony there with `settle_caravan`. Attacking a faction that is not hostile starts a war and needs `declareWar: true`; read the preview's `war` first.

**Building.** Build big in one previewed `place_blueprint` call: a perimeter with `openings`, its doors, interior partition lines and `columns: true` once both interior sides are over 12. Check rejections, columns, material budget and roof support, then submit the same call with `preview: false` and a `requestId`. Plan coolers and heaters before roofing, with a slot in an outer wall and clear ground on the exhaust side. Never open an outer wall during a heat wave or cold snap: the room becomes outdoors. Put a temporary wall on the exhaust cell first, then remove it when the cooler is built. Check rooms with `get_environment`, where a room with beds opened to the outdoors shows `openToOutdoors: true`, and stalled sites with `get_construction`.

Prefer one run with stops and shared evidence over each agent polling the whole map. Reads and orders work while the clock moves.

## References

- [Usage manual: how the tools fit together](https://github.com/silentpickle/rimcp/blob/main/docs/manual.md)
- [Tool reference: every tool and parameter](https://github.com/silentpickle/rimcp/blob/main/docs/tool-reference.md)
- [Install and connect RimMCP](https://github.com/silentpickle/rimcp#using-the-mod)
- [Set up separate role connections](https://github.com/silentpickle/rimcp/blob/main/docs/wave-5-roles.md)
- [Verify a build](https://github.com/silentpickle/rimcp/blob/main/docs/verification.md)
- [Research versioned game code and definitions with RimSage](https://github.com/silentpickle/rimcp/blob/main/docs/source-research.md)
- [RimWorld Wiki](https://rimworldwiki.com/wiki/Main_Page) for general mechanics and [RimWorld](https://rimworldgame.com/) for official game information. If your workspace provides Rimdex Reference, it can search an offline wiki snapshot.
