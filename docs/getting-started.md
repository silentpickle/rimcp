# RimMCP getting started

Open RimWorld with the mod enabled. In **Connection → Copy MCP config**, copy the stdio settings into your MCP client and keep the token private. Start with `get_game_context` to confirm the game state, map, load ID, and build. For a loaded colony, use `get_colony_status` or `get_turn_digest` for a compact first read. Drill down only when a decision needs more detail. Try new workflows on a disposable save first.

## Keep the game moving

Use one proxy per agent against the same game and confirm the advertised tools before assigning work. Use `RIMCP_ROLE` for attribution and `RIMCP_TOOL_GROUPS` or `RIMCP_TOOLS` to set permissions. Share the load and map IDs with every assignment.

- **Main** owns the clock, dialogs, and saves. Review current risks before starting `advance_time` with `untilStopped: true` and selected watchers. Request `digest: true`, and follow a running advance with `get_advance` and `digest: true`. Respect player pause requests and blocking dialogs. Send the digest and receipts to the other roles at meaningful stops.
- **Steward** reviews work, schedules, bed ownership (couples share a bed or room; check on joins, deaths and relationship changes) and stalled jobs from main's evidence (`list_work` sweep, `get_construction`), reads the assigned area when one fact is missing, and applies only delegated changes. Use a stable `requestId` on retries. Return the outcome and receipt to main.
- **Scribe** writes from main's digest and receipts while play continues. Zero live reads is normal. Preserve evidence ticks and gaps. When a missing event matters, use `get_events` with the last processed cursor on the same load.
- **Sentinel** triages watcher stops, checks relevant threats or alerts, and escalates urgent changes with map and tick. Main owns the run and any response.
- **Land advisor** compares candidate sites for soil, resources, access, and defensibility. Record the load, map, tick, and site constraints. Use read-only game tools.
- **Builder** previews one approved construction assignment, reports material and placement blockers, and submits approved orders when granted the tools. Verify finished work separately from placement receipts.
- **Researcher** checks current research and loaded definitions, then consults RimSage or reference material as needed. Return prerequisites and evidence to main for a project decision.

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

**Building.** Build big in one previewed `place_blueprint` call: a perimeter with `openings`, its doors, interior partition lines and `columns: true` once both interior sides are over 12. Check rejections, columns, material budget and roof support, then submit the same call with `preview: false` and a `requestId`. Plan coolers and heaters before roofing, with a slot in an outer wall and clear ground on the exhaust side. Never open an outer wall during a heat wave or cold snap: the room becomes outdoors. Put a temporary wall on the exhaust cell first, then remove it when the cooler is built. Check rooms with `get_environment`, where a room with beds opened to the outdoors shows `openToOutdoors: true`, and stalled sites with `get_construction`.

The host starts and coordinates the agents. Prefer one watcher-driven run and shared evidence over repeated whole-map polling by each role. Reads and delegated orders can run while the clock is moving when the game permits them.

## References

- [Usage manual: how the tools fit together](https://github.com/silentpickle/rimcp/blob/main/docs/manual.md)
- [Tool reference: every tool and parameter](https://github.com/silentpickle/rimcp/blob/main/docs/tool-reference.md)
- [Install and connect RimMCP](https://github.com/silentpickle/rimcp#using-the-mod)
- [Set up separate role connections](https://github.com/silentpickle/rimcp/blob/main/docs/wave-5-roles.md)
- [Verify a build](https://github.com/silentpickle/rimcp/blob/main/docs/verification.md)
- [Research versioned game code and definitions with RimSage](https://github.com/silentpickle/rimcp/blob/main/docs/source-research.md)
- [RimWorld Wiki](https://rimworldwiki.com/wiki/Main_Page) for general mechanics and [RimWorld](https://rimworldgame.com/) for official game information. If your workspace provides Rimdex Reference, it can search an offline wiki snapshot.
