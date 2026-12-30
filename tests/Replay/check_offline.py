"""Check the replay tools without the game: replies come from a fake helper, so no RimWorld and no bridge are needed.

  python3 tests/Replay/check_offline.py

The fake's replies are written by hand after the mod's C#. A pass shows that the scripts ask for the right things in
the right order and stop when they should, not that a live game answers this way.
"""

from __future__ import annotations

import sys
from typing import TYPE_CHECKING, Any, cast

import replay

if TYPE_CHECKING:
    from collections.abc import Callable

Json = Any
Call = tuple[str, dict[str, Json]]
SUITE_TICK = 101
WRONG_TICK = 102
OPERATION = "op-1"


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
    return helper, lambda: replay.load_save(cast("replay.Proxy", helper), suite)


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
    message = stopped(lambda: replay.load_save(cast("replay.Proxy", helper), suite))
    expect("message", message, """loading 'Sample save' ended None: {"error": "No save."}""")
    expect("calls", helper.names(), ["load_game"])


def rl6_wrong_tick() -> None:
    """Stop when the save opens at another tick."""
    _, load = loading(["succeeded"], WRONG_TICK)
    expect("message", "the game is at 102 after loading it" in stopped(load), want=True)


CHECKS: dict[str, Callable[[], None]] = {
    "RL1_load_waits": rl1_load_waits,
    "RL2_load_asks": rl2_load_asks,
    "RL3_load_fails": rl3_load_fails,
    "RL4_load_endless": rl4_load_endless,
    "RL5_load_refused": rl5_load_refused,
    "RL6_wrong_tick": rl6_wrong_tick,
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
