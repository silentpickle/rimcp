"""Check the replay tools without the game: replies come from a fake helper, so no RimWorld and no bridge are needed.

  python3 tests/Replay/check_offline.py

It covers how replay.py follows a load and fills in a fixture's facts, the calls make_fixture.py makes and where it
stops, and that the fixture suite and those calls fit the tool manifest, which it exports with dotnet. The replies are
written by hand after the mod's C#. A pass shows that the scripts ask for the right things in the right order and stop
when they should, not that a live game answers this way.
"""

from __future__ import annotations

import contextlib
import functools
import io
import json
import sys
import tempfile
from pathlib import Path
from typing import TYPE_CHECKING, Any

import make_fixture
import replay
from fake_game import LOADED_TICK, FakeGame, finished, load_manifest, problems, refusal

if TYPE_CHECKING:
    from collections.abc import Callable

Json = Any
Call = tuple[str, dict[str, Json]]
SUITE_TICK = 101
WRONG_TICK = 102
OPERATION = "op-1"
SUITE = "fixture_cases"
# Every tool the fixture calls, in order, with repeats in a row as one.
SEQUENCE = [
    "get_game_context",
    "list_saves",
    "get_game_settings",
    "spawn_test_incident",
    "start_setup",
    "get_setup",
    "set_setup_storyteller",
    "get_setup",
    "generate_world",
    "find_starting_sites",
    "get_setup",
    "choose_starting_site",
    "get_setup",
    "set_setup_ideoligion",
    "get_setup",
    "set_starting_pawns",
    "get_setup",
    "start_game",
    "get_game_context",
    "answer_dialog",
    "get_game_context",
    "set_game_speed",
    "place_blueprint",
    "spawn_test_incident",
    "list_gizmos",
    "use_gizmo",
    "answer_dialog",
    "set_pawn_work_priority",
    "spawn_test_incident",
    "set_pawn_drafted",
    "list_pawn_actions",
    "choose_pawn_action",
    "advance_time",
    "get_advance",
    "set_game_speed",
    "list_pawns",
    "set_pawn_drafted",
    "list_pawns",
    "get_ideoligion",
    "preview_ritual",
    "save_game",
    "load_game",
    "get_game_context",
]
# The corner find_ground tries first, on a map of 250: 15 cells east of the middle.
CORNER_X = 140
CORNER_Z = 125
WALLS_BUILT = 15
SIX = {
    "M4_execution_cast",
    "M4_execution_twice",
    "M4_execution_args",
    "M4_start_role",
    "M8_satisfied_existing",
    "W1A_placement_rectangle",
}


def expect(what: str, got: Json, want: Json) -> None:
    """Fail the check unless got equals want."""
    if got != want:
        message = f"{what}: got {got!r}, want {want!r}"
        raise AssertionError(message)


def stopped(action: Callable[[], object]) -> str:
    """Run an action that must stop with a ReplayError, and return its message."""
    try:
        action()
    except replay.ReplayError as error:
        return str(error)
    message = "nothing stopped it"
    raise AssertionError(message)


def operation_reply(state: str) -> Json:
    """Return an operation's reply in one state."""
    return {"data": {"operationId": OPERATION, "state": state}}


class Scripted:
    """A helper that gives each tool's replies in order and repeats the last one."""

    def __init__(self, replies: dict[str, list[Json]]) -> None:
        """Keep the replies and an empty record of the calls."""
        self.replies = {tool: list(each) for tool, each in replies.items()}
        self.calls: list[Call] = []

    def tool(self, name: str, arguments: dict[str, Json]) -> dict[str, Json]:
        """Record the call and return the tool's next reply."""
        self.calls.append((name, arguments))
        left = self.replies[name]
        return {"isError": False, "reply": left.pop(0) if len(left) > 1 else left[0]}

    def names(self) -> list[str]:
        """Return the tools called, in order."""
        return [name for name, _ in self.calls]


def loading(states: list[str], tick: int = SUITE_TICK) -> tuple[Scripted, Callable[[], None]]:
    """Return a helper whose load goes through these states, and the load to run on it."""
    helper = Scripted(
        {
            "load_game": [operation_reply(states[0])],
            "get_operation": [operation_reply(state) for state in states[1:]] or [operation_reply(states[0])],
            "get_game_context": [{"tick": tick, "data": {"programState": "Playing"}}],
        }
    )
    suite = replay.Suite("sample", "Sample save", SUITE_TICK, ())
    return helper, lambda: replay.load_save(helper, suite)


def rl1_load_waits() -> None:
    """Follow a load until it succeeds, then read the tick."""
    helper, load = loading(["queued", "running", "succeeded"])
    load()
    expect("calls", helper.names(), ["load_game", "get_operation", "get_operation", "get_game_context"])
    arguments = dict(helper.calls[0][1])
    expect("request id", str(arguments.pop("requestId")).startswith("replay-load-"), want=True)
    wait = replay.LOAD_WAIT_SECONDS
    expect("load", arguments, {"name": "Sample save", "discardUnsaved": True, "waitSeconds": wait})
    expect("poll", helper.calls[1][1], {"operationId": OPERATION, "waitSeconds": wait})


def rl2_load_asks() -> None:
    """Stop at once at a question in game, since only the player can answer."""
    helper, load = loading([replay.ASKING])
    reply = '{"data": {"operationId": "op-1", "state": "awaitingConfirmation"}}'
    want = (
        "loading 'Sample save' waits for the player to answer a question in game "
        f"({reply}). Answer it, then run again without --load."
    )
    expect("message", stopped(load), want)
    expect("calls", helper.names(), ["load_game"])


def rl3_load_fails() -> None:
    """Say how a failed load ended."""
    _, load = loading(["running", "failed"])
    want = """loading 'Sample save' ended failed: {"data": {"operationId": "op-1", "state": "failed"}}"""
    expect("message", stopped(load), want)


def rl4_load_endless() -> None:
    """Give up a load that never ends after LOAD_POLLS more reads."""
    helper, load = loading(["running"])
    expect("message", stopped(load).startswith("loading 'Sample save' ended running: "), want=True)
    expect("polls", helper.names().count("get_operation"), replay.LOAD_POLLS)


def rl5_load_refused() -> None:
    """Do not poll after a reply that names no operation."""
    helper = Scripted({"load_game": [{"error": "No save."}]})
    suite = replay.Suite("sample", "Sample save", SUITE_TICK, ())
    message = stopped(lambda: replay.load_save(helper, suite))
    expect("message", message, """loading 'Sample save' ended None: {"error": "No save."}""")
    expect("calls", helper.names(), ["load_game"])


def rl6_wrong_tick() -> None:
    """Stop when the save opens at another tick."""
    _, load = loading(["succeeded"], WRONG_TICK)
    expect("message", "the game is at 102 after loading it" in stopped(load), want=True)


@functools.cache
def manifest() -> dict[str, Json]:
    """Return the tools' schemas, exported once."""
    return load_manifest()


def build(game: FakeGame, *, discard: bool = False, overwrite: bool = False) -> dict[str, Json]:
    """Run the fixture script on a fake game and return what it wrote."""
    with tempfile.TemporaryDirectory() as folder:
        path = Path(folder) / "fixture.json"
        with contextlib.redirect_stdout(io.StringIO()):
            make_fixture.make(game, path, discard=discard, overwrite=overwrite)
        written: dict[str, Json] = json.loads(path.read_text(encoding="utf-8"))
        return written


def rf1_whole_sequence() -> None:
    """Build the fixture from the main menu: each call in order, and the facts written."""
    game = FakeGame(manifest())
    made = build(game)
    expect("calls", game.names(), SEQUENCE)
    expect("save and tick", (made["save"], made["tick"]), (make_fixture.SAVE, LOADED_TICK))
    facts = made["facts"]
    expect("wall", (facts["wall_x"], facts["wall_z"]), (CORNER_X, CORNER_Z))
    people = [facts[name] for name, _, _ in make_fixture.PEOPLE]
    expect("people", people, ["Human0", "Human1", "Human2", "Human3", "Human4"])
    spawned = [arguments.get("def") for arguments in game.sent("spawn_test_incident")]
    expect("walls", spawned.count("Wall"), WALLS_BUILT)
    expect("doors", spawned.count("Door"), 1)
    expect("discard", "discardUnsaved" in game.sent("start_setup")[0], want=False)


def rf2_colony_loaded() -> None:
    """Refuse a loaded colony after one read, before anything else is asked."""
    game = FakeGame(manifest())
    game.program = "Playing"
    expect("message", "a colony is loaded" in stopped(lambda: build(game)), want=True)
    expect("calls", game.names(), ["get_game_context"])


def rf3_colony_discarded() -> None:
    """Replace a loaded colony only when told to, and say so to the game."""
    game = FakeGame(manifest())
    game.program = "Playing"
    build(game, discard=True)
    expect("discard", game.sent("start_setup")[0]["discardUnsaved"], want=True)


def rf4_name_taken() -> None:
    """Stop at a save of the fixture's name, unless told to replace it."""
    game = FakeGame(manifest())
    game.saves = [make_fixture.SAVE]
    expect("message", "already a save named" in stopped(lambda: build(game)), want=True)
    expect("no setup", "start_setup" in game.names(), want=False)
    build(game, overwrite=True)
    expect("overwrite", game.sent("save_game")[0]["overwrite"], want=True)


def rf5_each_refusal() -> None:
    """Stop at once, naming the tool, whichever call is refused."""
    for tool in dict.fromkeys(SEQUENCE):
        game = FakeGame(manifest())
        game.instead = {tool: [refusal("The game said no.")]}
        message = stopped(functools.partial(build, game))
        expect(f"{tool} named", (tool in message, "The game said no." in message), (True, True))
        expect(f"last call after {tool}", game.calls[-1][0], tool)


def rf6_failed_operation() -> None:
    """Stop at an operation that ended without succeeding."""
    for tool in ("generate_world", "start_game", "save_game", "load_game"):
        game = FakeGame(manifest())
        failed = {"operationId": "op-9", "state": "failed", "message": "It broke."}
        game.instead = {tool: [{"isError": False, "reply": {"data": failed}}]}
        expect(tool, "It broke." in stopped(functools.partial(build, game)), want=True)
        expect(f"last call after {tool}", game.calls[-1][0], tool)


def rf7_accepted_nothing() -> None:
    """Stop where the call is accepted but the game did not do it."""
    unmet = {"rerolls": [{"slot": 0, "matched": False, "unmet": ["Warden"]}], "roster": []}
    cases: dict[str, Json] = {
        "find_starting_sites": finished("find_starting_sites", {"sites": []}),
        "set_starting_pawns": finished("set_starting_pawns", unmet),
        "list_gizmos": {"revision": "r1", "gizmos": []},
        "use_gizmo": {},
        "list_pawn_actions": {"revision": "m1", "options": [{"id": "b", "text": "Try to arrest", "disabled": True}]},
        "advance_time": {"id": 1, "status": "stopped", "blockedBy": [{"window": "Dialog"}]},
        "get_ideoligion": {"roles": [], "rituals": []},
        "preview_ritual": {"ready": False, "blockers": ["Too cold."]},
    }
    for tool, data in cases.items():
        game = FakeGame(manifest())
        game.instead = {tool: [{"isError": False, "reply": {"data": data}}]}
        stopped(functools.partial(build, game))
        expect(f"last call after {tool}", game.calls[-1][0], tool)
        expect(f"saved after {tool}", game.saves, [])


def rf8_spawn_declined() -> None:
    """Stop when the game declines to place a building."""
    game = FakeGame(manifest())
    declined = {"isError": False, "reply": {"data": {"fired": False, "declined": "There is no room."}}}
    game.instead = {"spawn_test_incident": [refusal("thing needs def."), declined]}
    expect("message", "There is no room." in stopped(lambda: build(game)), want=True)


def rf9_player_approves() -> None:
    """Wait while the player is asked to approve the colony, then go on."""
    game = FakeGame(manifest())
    asking = {"operationId": "op-9", "state": replay.ASKING, "confirmation": {"kind": "startColony"}}
    started = {"operationId": "op-9", "state": "succeeded", "result": {}}
    replies = [{"isError": False, "reply": {"data": data}} for data in (asking, asking, started)]
    game.instead = {"start_game": replies[:1], "get_operation": replies[1:]}
    build(game)
    expect("polls", len(game.sent("get_operation")), len(replies) - 1)


def rf10_pause_setting() -> None:
    """Stop before the setup when Pause on load is off."""
    game = FakeGame(manifest())
    game.pause_on_load = False
    expect("message", "Pause on load" in stopped(lambda: build(game)), want=True)
    expect("no setup", "start_setup" in game.names(), want=False)


def rf15_old_facts() -> None:
    """Drop the last fixture's facts only once its save is about to be replaced."""
    for tool, kept in (("preview_ritual", True), ("load_game", False)):
        game = FakeGame(manifest())
        game.instead = {tool: [refusal("The game said no.")]}
        with tempfile.TemporaryDirectory() as folder, contextlib.redirect_stdout(io.StringIO()):
            path = Path(folder) / "fixture.json"
            path.write_text("{}", encoding="utf-8")
            stopped(functools.partial(make_fixture.make, game, path, discard=False, overwrite=True))
            expect(f"old facts after {tool}", path.exists(), kept)


def rf11_suite_arguments() -> None:
    """Fill the suite from a built fixture: each call fits the manifest and each fact exists."""
    facts = build(FakeGame(manifest()))["facts"]
    suite = replay.load_suite(SUITE)
    expect("save", suite.save, make_fixture.SAVE)
    expect("cases", len(suite.cases), len(SIX))
    expect("names", {case.name for case in suite.cases}, SIX)
    for case in suite.cases:
        arguments = replay.fresh_ids(replay.with_facts(case.arguments, facts), "run")
        expect(case.name, problems(manifest()[case.tool], arguments, case.tool), [])


def rf12_facts_replaced() -> None:
    """Put facts into arguments, and back out of replies, without touching a longer id."""
    facts = {"pawn": "Human64", "x": CORNER_X}
    arguments = {"pawnId": "$fixture:pawn", "x": "$fixture:x", "rolePawns": ["a=$fixture:pawn"]}
    expect(
        "filled", replay.with_facts(arguments, facts), {"pawnId": "Human64", "x": CORNER_X, "rolePawns": ["a=Human64"]}
    )
    reply = {"id": "Human64", "other": "Human643", "text": "Thing_Human64, Human64.", "x": CORNER_X}
    want = {"id": "$fixture:pawn", "other": "Human643", "text": "Thing_$fixture:pawn, $fixture:pawn.", "x": CORNER_X}
    expect("replaced", replay.without_facts(reply, facts), want)
    expect("no facts", replay.without_facts(reply, {}), reply)
    expect("unknown", "no 'nobody'" in stopped(lambda: replay.with_facts("$fixture:nobody", facts)), want=True)


def rf13_fixture_missing() -> None:
    """Send whoever has no fixture to the script, and whoever has no golden to --capture."""
    game = FakeGame(manifest())
    suite = replay.Suite(SUITE, make_fixture.SAVE, None, ())
    expect("message", "make_fixture.py" in stopped(lambda: replay.ready(game, suite, may_load=True)), want=True)
    expect("calls", game.calls, [])
    unrecorded = replay.Suite("no_such_suite", make_fixture.SAVE, SUITE_TICK, ())
    expect("golden", "--capture" in stopped(lambda: replay.compare(unrecorded, {})), want=True)


def rf14_schema_check() -> None:
    """Catch each kind of argument the manifest does not allow, so the checks above mean something."""
    schema = {
        "type": "object",
        "properties": {
            "name": {"type": "string", "maxLength": 3},
            "way": {"type": "string", "enum": ["north"]},
            "count": {"type": "integer", "minimum": 1, "maximum": 2},
            "ids": {"type": "array", "items": {"type": "string"}, "maxItems": 1},
        },
        "required": ["name"],
    }
    good = {"name": "abc", "way": "north", "count": 2, "ids": ["a"]}
    expect("good", problems(schema, good, "t"), [])
    bad: list[dict[str, Json]] = [
        {"name": "abcd"},
        {"way": "north"},
        {"name": "a", "way": "up"},
        {"name": "a", "count": 0},
        {"name": "a", "count": 3},
        {"name": "a", "count": True},
        {"name": "a", "ids": [1]},
        {"name": "a", "ids": ["a", "b"]},
        {"name": "a", "other": 1},
    ]
    for arguments in bad:
        expect(f"{arguments}", len(problems(schema, arguments, "t")), 1)


CHECKS: dict[str, Callable[[], None]] = {
    "RL1_load_waits": rl1_load_waits,
    "RL2_load_asks": rl2_load_asks,
    "RL3_load_fails": rl3_load_fails,
    "RL4_load_endless": rl4_load_endless,
    "RL5_load_refused": rl5_load_refused,
    "RL6_wrong_tick": rl6_wrong_tick,
    "RF1_whole_sequence": rf1_whole_sequence,
    "RF2_colony_loaded": rf2_colony_loaded,
    "RF3_colony_discarded": rf3_colony_discarded,
    "RF4_name_taken": rf4_name_taken,
    "RF5_each_refusal": rf5_each_refusal,
    "RF6_failed_operation": rf6_failed_operation,
    "RF7_accepted_nothing": rf7_accepted_nothing,
    "RF8_spawn_declined": rf8_spawn_declined,
    "RF9_player_approves": rf9_player_approves,
    "RF10_pause_setting": rf10_pause_setting,
    "RF11_suite_arguments": rf11_suite_arguments,
    "RF12_facts_replaced": rf12_facts_replaced,
    "RF13_fixture_missing": rf13_fixture_missing,
    "RF14_schema_check": rf14_schema_check,
    "RF15_old_facts": rf15_old_facts,
}


def passes(name: str, check: Callable[[], None]) -> bool:
    """Run one check and print how it went."""
    try:
        check()
    except (AssertionError, replay.ReplayError) as error:
        print(f"FAIL {name}: {error}")
        return False
    print(f"PASS {name}")
    return True


def main() -> int:
    """Run every check."""
    failed = [name for name, check in CHECKS.items() if not passes(name, check)]
    print(f"{len(CHECKS) - len(failed)} of {len(CHECKS)} offline replay checks passed")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
