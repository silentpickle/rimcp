"""Build the save the fixture_cases replay suite runs on, through the built stdio helper.

  uv run tests/Replay/make_fixture.py [--discard-colony] [--overwrite] [--proxy PATH]

It starts a new Lost Tribe colony from the main menu, builds a prison cell and a ritual spot, makes one colonist the
executioner and another a prisoner, checks that the game would start both rituals, saves, loads the save again and
writes what the suite needs to know about it to fixture.json. It never touches a loaded colony unless
--discard-colony is given, and stops at the first step the game refuses.

Needed in game: Ideology, development mode, English, "Pause on load", and RimMCP's Test incidents setting. Without
Unattended game setup, the player approves the colony on screen. The world and map come from a fixed seed, but the
game rolls colonists and ids anew each time. How to record the suite: docs/verification.md.
Why: docs/DESIGN.md#the-replay-fixture
"""

from __future__ import annotations

import argparse
import json
import sys
import uuid
from pathlib import Path
from typing import Any, NoReturn

from replay import (
    ASKING,
    DEFAULT_PROXY,
    FAILED,
    FIXTURE,
    LOAD_WAIT_SECONDS,
    Helper,
    Proxy,
    ReplayError,
    bridge_env,
    read_buttons,
    settled,
)

Json = Any
Facts = dict[str, Json]

SAVE = "RimMCP replay fixture"
SEED = "rimmcp-replay"
SCENARIO = {"scenario": "Lost Tribe", "category": "FromDef"}
STORYTELLER = {"storyteller": "Phoebe", "difficulty": "Peaceful", "commitmentMode": False}
COVERAGE_PERCENT = 5
WORLD = {
    "seed": SEED,
    "coverage": COVERAGE_PERCENT,
    "rainfall": "Normal",
    "temperature": "Normal",
    "population": "Normal",
}
# Mild enough all day that nobody refuses an outdoor ritual for the temperature.
SITE = {
    "biomes": ["TemperateForest", "AridShrubland"],
    "hilliness": ["Flat", "SmallHills"],
    "river": False,
    "coastal": False,
    "minTemperature": 15,
    "maxTemperature": 24,
    "avoidEncroaching": True,
    "limit": 1,
}
MAP_SIZE = 250
SEASON = "Spring"

# The five who start, by slot: the name each fact has, and what the game must let them do.
PEOPLE: tuple[tuple[str, str, tuple[str, ...]], ...] = (
    ("executioner", "Executioner", ("Warden", "Hunting")),
    ("speaker", "Speaker", ()),
    ("prisoner", "Prisoner", ()),
    ("first_watcher", "Watcher", ()),
    ("second_watcher", "Witness", ()),
)
FAMILY_NAME = "Fixture"
MIN_AGE = 20
MAX_AGE = 50
REROLLS = 200

# The cell, from its south-west corner: a 5x5 wall with a door in the south side and a sleeping spot inside.
ROOM = 5
DOOR = (2, 0)
BED = (2, 2)
# Outside, south of the door.
RITUAL_SPOT = (2, -5)
# The rectangle W1A_placement_rectangle searches: open ground and the wall's west end.
SEARCH = (0, -3)
WOOD = "WoodLog"
# Where to try the cell: this far from the middle of the map, clear of where the colonists stand.
DISTANCES = (15, 25, 35, 45)
DIRECTIONS = ((1, 0), (0, 1), (-1, 0), (0, -1), (1, 1), (-1, 1), (-1, -1), (1, -1))

REPLY_BYTES = 32768
# Characters of a refusal to print.
SHOWN = 600
SAVES_LISTED = 200
# One waits up to LOAD_WAIT_SECONDS, so the player has ten minutes to answer.
ASK_POLLS = 20
START_WINDOWS = 5
SEDATED_PERCENT = 100
ARREST_HOURS = 0.5
ARREST_RUNS = 6
RUN_WAIT_SECONDS = 60
RUN_POLLS = 10
# What the bridge answers a spawn with no def, once the setting and development mode are on.
SPAWN_READY = "thing needs def"


def stop(tool: str, why: Json) -> NoReturn:
    """Stop at a step that did not happen, with the game's answer."""
    text = why if isinstance(why, str) else json.dumps(why, ensure_ascii=False)
    message = f"{tool} stopped the fixture: {text[:SHOWN]}"
    raise ReplayError(message)


def ask(helper: Helper, tool: str, arguments: dict[str, Json] | None = None) -> dict[str, Json]:
    """Call a tool and return its data, or stop when it is refused."""
    result = helper.tool(tool, {**(arguments or {}), "maxBytes": REPLY_BYTES})
    reply = result["reply"]
    data = reply.get("data") if isinstance(reply, dict) else None
    if result["isError"] or not isinstance(data, dict):
        stop(tool, reply)
    return data


def fresh(arguments: dict[str, Json]) -> dict[str, Json]:
    """Add a request id, so nothing is done twice if the helper retries."""
    return {**arguments, "requestId": f"fixture-{uuid.uuid4().hex}"}


def operate(helper: Helper, tool: str, arguments: dict[str, Json]) -> dict[str, Json]:
    """Start an operation, wait for it, and return its result; stop unless it succeeded."""
    sent = {**fresh(arguments), "waitSeconds": LOAD_WAIT_SECONDS, "maxBytes": REPLY_BYTES}
    reply, state = settled(helper, helper.tool(tool, sent))
    if state == ASKING:
        print(
            f"{tool} waits for an answer in game: {json.dumps(reply['reply']['data'].get('confirmation'))}", flush=True
        )
        reply, state = answered(helper, reply)
    if state != "succeeded":
        stop(tool, reply["reply"])
    result = reply["reply"]["data"].get("result")
    return result if isinstance(result, dict) else {}


def answered(helper: Helper, reply: dict[str, Json]) -> tuple[dict[str, Json], str | None]:
    """Wait for the player to answer the game's question and for the operation to end."""
    state: str | None = ASKING
    again = {"operationId": reply["reply"]["data"]["operationId"], "waitSeconds": LOAD_WAIT_SECONDS}
    for _ in range(ASK_POLLS):
        if state != ASKING:
            break
        reply, state = settled(helper, helper.tool("get_operation", {**again, "maxBytes": REPLY_BYTES}))
    return reply, state


def check_ready(helper: Helper, *, discard: bool, overwrite: bool) -> None:
    """Stop before anything changes: a loaded colony, a save of this name, or a setting that is off."""
    state = ask(helper, "get_game_context").get("programState")
    if state != "Entry" and not discard:
        message = (
            f"a colony is loaded ({state}). Save it and go to the main menu, or pass --discard-colony to drop its "
            "unsaved changes."
        )
        raise ReplayError(message)
    saves = ask(helper, "list_saves", {"limit": SAVES_LISTED}).get("saves", [])
    if not overwrite and SAVE in [save.get("name") for save in saves]:
        message = f"there is already a save named {SAVE!r}; pass --overwrite to replace it"
        raise ReplayError(message)
    if ask(helper, "get_game_settings")["current"]["global"].get("pauseOnLoad") is not True:
        message = "turn on Pause on load in the game's options: the suite needs the save to open at one tick"
        raise ReplayError(message)
    check_spawning(helper)


def check_spawning(helper: Helper) -> None:
    """Stop unless test incidents are on: a spawn without a def changes nothing and says which it is."""
    result = helper.tool("spawn_test_incident", {"kind": "thing"})
    if SPAWN_READY not in json.dumps(result["reply"]):
        stop("spawn_test_incident", result["reply"])


def revision(helper: Helper, stage: str) -> dict[str, Json]:
    """Return the setup's revision as an argument, or stop when another screen is open."""
    setup = ask(helper, "get_setup")
    if setup.get("stage") != stage:
        hint = "; the fixture needs Ideology" if stage == "ideoligion" else ""
        stop("get_setup", f"expected the {stage} screen, got {setup.get('stage')}{hint}")
    return {"expectedRevision": setup["revision"]}


def set_up_colony(helper: Helper, *, discard: bool) -> Facts:
    """Go through the new-game screens and start the colony; return the colonists' ids."""
    operate(helper, "start_setup", {**SCENARIO, "discardUnsaved": True} if discard else SCENARIO)
    ask(helper, "set_setup_storyteller", {**STORYTELLER, **revision(helper, "storyteller")})
    operate(helper, "generate_world", {**WORLD, **revision(helper, "world")})
    sites = operate(helper, "find_starting_sites", SITE).get("sites", [])
    if not sites:
        stop("find_starting_sites", "no tile of this world fits the fixture")
    tile = {"tileId": sites[0]["tileId"], "mapSize": MAP_SIZE, "startingSeason": SEASON}
    print(f"seed {SEED!r}, tile {tile['tileId']}", flush=True)
    operate(helper, "choose_starting_site", {**tile, **revision(helper, "site")})
    ask(helper, "set_setup_ideoligion", {"mode": "classic", **revision(helper, "ideoligion")})
    people = choose_people(helper)
    operate(helper, "start_game", revision(helper, "pawns"))
    return people


def choose_people(helper: Helper) -> Facts:
    """Reroll the five starters until they fit their parts, name them, and return their ids."""
    rerolls = [reroll(slot, can_do) for slot, (_, _, can_do) in enumerate(PEOPLE)]
    names = [{"slot": slot, "first": nick, "last": FAMILY_NAME} for slot, (_, nick, _) in enumerate(PEOPLE)]
    result = operate(helper, "set_starting_pawns", {"rerolls": rerolls, "names": names, **revision(helper, "pawns")})
    unmet = [row for row in result["rerolls"] if row.get("matched") is not True]
    if unmet:
        stop("set_starting_pawns", unmet)
    ids = {row["slot"]: row["id"] for row in result["roster"]}
    return {name: ids[slot] for slot, (name, _, _) in enumerate(PEOPLE)}


def reroll(slot: int, can_do: tuple[str, ...]) -> dict[str, Json]:
    """Return one starter's criteria."""
    criteria: dict[str, Json] = {"slot": slot, "minAge": MIN_AGE, "maxAge": MAX_AGE, "maxAttempts": REROLLS}
    return {**criteria, "canDo": list(can_do)} if can_do else criteria


def hold_clock(helper: Helper) -> None:
    """Close the scenario's opening text and pause."""
    for _ in range(START_WINDOWS):
        blocking = ask(helper, "get_game_context")["time"].get("blockedBy")
        if not blocking:
            break
        close_window(helper, blocking[0])
    ask(helper, "set_game_speed", {"speed": "Paused"})


def close_window(helper: Helper, window: dict[str, Json]) -> None:
    """Press a window's only button; one that offers a choice is not the opening text, so stop."""
    dialog = window.get("dialog") or {}
    options = dialog.get("options") or []
    if len(options) != 1:
        stop("answer_dialog", f"a window needs the player: {json.dumps(window, ensure_ascii=False)}")
    answer = {"interactionId": dialog["interactionId"], "page": dialog["page"], "option": options[0]["id"]}
    ask(helper, "answer_dialog", fresh(answer))


def plan(x: int, z: int) -> list[dict[str, Json]]:
    """Return the cell and the ritual spot as placements, with the cell's south-west corner at x and z."""
    door = {"x": x + DOOR[0], "z": z + DOOR[1]}
    room = {"shape": "perimeter", "width": ROOM, "height": ROOM, "openings": [door]}
    return [
        {"def": "Wall", "stuff": WOOD, "x": x, "z": z, **room},
        {"def": "Door", "stuff": WOOD, **door},
        {"def": "SleepingSpot", "rotation": "north", "x": x + BED[0], "z": z + BED[1]},
        {"def": "RitualSpot", "x": x + RITUAL_SPOT[0], "z": z + RITUAL_SPOT[1]},
    ]


def find_ground(helper: Helper) -> tuple[int, int]:
    """Return the first corner where the game would let the player build all of it."""
    middle = MAP_SIZE // 2
    corners = [(middle + far * dx, middle + far * dz) for far in DISTANCES for dx, dz in DIRECTIONS]
    for x, z in corners:
        preview = ask(helper, "place_blueprint", {"preview": True, "placements": plan(x, z)})
        if preview.get("rejectedCount") == 0 and preview.get("alreadySatisfied") == 0:
            return x, z
    stop("place_blueprint", f"none of {len(corners)} places near the middle has room for the cell")


def spawn(helper: Helper, arguments: dict[str, Json]) -> dict[str, Json]:
    """Put something into the game with the test tool, or stop when the game would not."""
    data = ask(helper, "spawn_test_incident", fresh(arguments))
    if data.get("fired") is not True:
        stop("spawn_test_incident", {**arguments, "declined": data.get("declined")})
    return data


def build(helper: Helper, def_name: str, x: int, z: int, stuff: str | None = None) -> str:
    """Put up a finished building and return its id."""
    material = {"stuff": stuff} if stuff else {}
    return str(spawn(helper, {"kind": "thing", "def": def_name, "x": x, "z": z, **material})["thing"])


def build_all(helper: Helper) -> Facts:
    """Put up the cell and the ritual spot; return their ids and cells."""
    x, z = find_ground(helper)
    door = (x + DOOR[0], z + DOOR[1])
    edge = range(ROOM)
    ring = [(x + dx, z + dz) for dx in edge for dz in edge if dx in (0, ROOM - 1) or dz in (0, ROOM - 1)]
    walls = {cell: build(helper, "Wall", *cell, WOOD) for cell in ring if cell != door}
    facts: Facts = {"wall": walls[x, z], "wall_x": x, "wall_z": z}
    facts |= {"door": build(helper, "Door", *door, WOOD), "door_x": door[0], "door_z": door[1]}
    facts |= {"search_x": x + SEARCH[0], "search_z": z + SEARCH[1]}
    facts["bed"] = build(helper, "SleepingSpot", x + BED[0], z + BED[1])
    facts["ritual_spot"] = build(helper, "RitualSpot", x + RITUAL_SPOT[0], z + RITUAL_SPOT[1])
    return facts


def find_option(tool: str, options: list[dict[str, Json]], words: str) -> str:
    """Return the id of the one usable option whose text has these words."""
    found = [str(each["id"]) for each in options if words in str(each.get("text")).lower() and not each.get("disabled")]
    if len(found) != 1:
        stop(tool, f"wanted one option with {words!r} in {json.dumps(options, ensure_ascii=False)}")
    return found[0]


def make_prison(helper: Helper, bed: str) -> None:
    """Set the sleeping spot for prisoners, from the menu its owner button opens."""
    buttons = read_buttons(helper, bed)
    labelled = [each["id"] for each in buttons.get("gizmos", []) if each.get("label") == "For colonists"]
    if len(labelled) != 1:
        stop("list_gizmos", f"the sleeping spot has no 'For colonists' button: {json.dumps(buttons)}")
    press = {"thingId": bed, "gizmo": labelled[0], "revision": buttons["revision"]}
    dialogs = ask(helper, "use_gizmo", fresh(press)).get("dialogs") or []
    if not dialogs:
        stop("use_gizmo", "the owner button opened no menu")
    option = find_option("use_gizmo", dialogs[0].get("options") or [], "for prisoners")
    menu = {"interactionId": dialogs[0]["interactionId"], "page": dialogs[0]["page"], "option": option}
    ask(helper, "answer_dialog", fresh(menu))


def take_prisoner(helper: Helper, executioner: str, prisoner: str) -> None:
    """Sedate the colonist, so the arrest can't be resisted, then have the executioner arrest them."""
    sedative = {"kind": "hediff", "pawnId": prisoner, "def": "Anesthetic", "count": SEDATED_PERCENT}
    if spawn(helper, sedative).get("downed") is not True:
        stop("spawn_test_incident", "the anesthetic did not put the prisoner under")
    ask(helper, "set_pawn_drafted", {"pawnId": executioner, "drafted": True})
    pair = {"pawnId": executioner, "targetId": prisoner}
    menu = ask(helper, "list_pawn_actions", pair)
    option = find_option("list_pawn_actions", menu.get("options") or [], "arrest")
    ask(helper, "choose_pawn_action", fresh({**pair, "revision": menu["revision"], "option": option}))
    wait_for_prisoner(helper, prisoner)
    ask(helper, "set_pawn_drafted", {"pawnId": executioner, "drafted": False})


def wait_for_prisoner(helper: Helper, prisoner: str) -> None:
    """Run the clock until the prisoner lies in the cell and nobody carries them."""
    for _ in range(ARREST_RUNS):
        advance(helper)
        rows = ask(helper, "list_pawns", {"filter": "prisoners", "fields": ["id", "heldBy"]}).get("pawns", [])
        if any(row.get("id") == prisoner and not row.get("heldBy") for row in rows):
            return
    stop("choose_pawn_action", f"nobody was in the cell after {ARREST_HOURS * ARREST_RUNS} hours")


def advance(helper: Helper) -> None:
    """Run the clock for a while and pause it."""
    run = ask(helper, "advance_time", fresh({"hours": ARREST_HOURS, "stopOn": [], "waitSeconds": RUN_WAIT_SECONDS}))
    for _ in range(RUN_POLLS):
        if run.get("status") != "running":
            break
        waited = ask(helper, "get_advance", {"runId": run["id"], "waitSeconds": RUN_WAIT_SECONDS})
        run = waited.get("run") or {}
    if run.get("status") == "running" or run.get("blockedBy"):
        stop("advance_time", run)
    ask(helper, "set_game_speed", {"speed": "Paused"})


def find_rituals(helper: Helper, member: str) -> Facts:
    """Return the ids of the execution, the role change and the leader's role in the colony's ideoligion."""
    rows = ask(helper, "list_pawns", {"filter": "colonists", "fields": ["id", "ideoligion"]}).get("pawns", [])
    ideoligions = [row["ideoligion"]["id"] for row in rows if row.get("id") == member and row.get("ideoligion")]
    if not ideoligions:
        stop("list_pawns", "the executioner has no ideoligion")
    view = ask(helper, "get_ideoligion", {"id": ideoligions[0], "view": "rituals"})
    rituals = {row["def"]: row["id"] for row in view.get("rituals", [])}
    leaders = [role["id"] for role in view.get("roles", []) if role.get("leader")]
    if not {"Execution", "RoleChange"} <= set(rituals) or not leaders:
        stop("get_ideoligion", "the ideoligion has no public execution, role change or leader")
    return {"execution": rituals["Execution"], "role_change": rituals["RoleChange"], "leader": leaders[0]}


def check_rituals(helper: Helper, facts: Facts) -> None:
    """Stop unless the game would start both rituals now: that is what the fixture is for."""
    cast = [f"executioner={facts['executioner']}", f"prisoner={facts['prisoner']}"]
    execution = {"ritualId": facts["execution"], "rolePawns": cast}
    role_change = {"ritualId": facts["role_change"], "pawnId": facts["speaker"], "roleId": facts["leader"]}
    for ritual in (execution, role_change):
        preview = ask(helper, "preview_ritual", {**ritual, "targetId": facts["ritual_spot"]})
        if preview.get("ready") is not True:
            stop("preview_ritual", {"label": preview.get("label"), "blockers": preview.get("blockers")})


def keep(helper: Helper, *, overwrite: bool) -> int:
    """Save under the fixed name, load that save, and return the tick it opens at."""
    operate(helper, "save_game", {"name": SAVE, "overwrite": True} if overwrite else {"name": SAVE})
    operate(helper, "load_game", {"name": SAVE, "discardUnsaved": True})
    time = ask(helper, "get_game_context").get("time") or {}
    if time.get("paused") is not True or not isinstance(time.get("ticksGame"), int):
        stop("load_game", f"the save did not open paused: {json.dumps(time)}")
    return int(time["ticksGame"])


def make(helper: Helper, path: Path, *, discard: bool, overwrite: bool) -> None:
    """Build the fixture, save it, and write its tick and facts to path."""
    check_ready(helper, discard=discard, overwrite=overwrite)
    facts = set_up_colony(helper, discard=discard)
    hold_clock(helper)
    facts |= build_all(helper)
    make_prison(helper, facts["bed"])
    work = {"pawnId": facts["executioner"], "workTypeDefName": "Warden", "priority": 1}
    ask(helper, "set_pawn_work_priority", work)
    take_prisoner(helper, facts["executioner"], facts["prisoner"])
    facts |= find_rituals(helper, facts["executioner"])
    check_rituals(helper, facts)
    # The old facts describe the save about to be replaced.
    path.unlink(missing_ok=True)
    tick = keep(helper, overwrite=overwrite)
    made = {"save": SAVE, "seed": SEED, "tick": tick, "facts": facts}
    path.write_text(json.dumps(made, indent=1, sort_keys=True) + "\n", encoding="utf-8")
    print(f"saved {SAVE!r}, which opens at tick {tick}; wrote {path}")


def parser() -> argparse.ArgumentParser:
    """Build the command line."""
    command = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    command.add_argument(
        "--discard-colony", action="store_true", help="leave a loaded colony, dropping unsaved changes"
    )
    command.add_argument("--overwrite", action="store_true", help=f"replace an existing save named {SAVE!r}")
    command.add_argument("--proxy", type=Path, default=DEFAULT_PROXY, help="the built stdio proxy")
    return command


def main() -> int:
    """Run the command line."""
    arguments = parser().parse_args()
    try:
        proxy = Proxy(arguments.proxy, bridge_env())
        try:
            make(proxy, FIXTURE, discard=arguments.discard_colony, overwrite=arguments.overwrite)
        finally:
            proxy.close()
    except ReplayError as error:
        print(f"make_fixture: {error}", file=sys.stderr)
        return FAILED
    return 0


if __name__ == "__main__":
    sys.exit(main())
