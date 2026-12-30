"""Replay pinned tool calls against a live game and compare the replies with recorded ones.

  uv run tests/Replay/replay.py list
  uv run tests/Replay/replay.py run SUITE [--capture] [--load] [--proxy PATH]

A suite (tests/Replay/suites/SUITE.json) names the save and tick it needs and its cases: a tool, its arguments,
whether the case changes the game (mutates), and whether it reads what the cases before it changed (continues).
Each reply is kept whole, minus fields that change between identical reads, in tests/Replay/golden/SUITE.json;
`run` compares field by field and prints every difference, and `--capture` records anew.

After a case that changes the game, the save is loaded again before the next case that does not continue from it,
and once more at the end, so each case starts from the save and the game is left as it was found. Loading discards
unsaved changes, so the runner does that only with --load; without it, a suite that needs a load stops and says
which save to load. A button's revision changes on every load, so a use_gizmo or set_building_toggle case gives
"$revision" for it, and "$gizmo:LABEL" for the id of the button with that label; the runner reads them from
list_gizmos for the case's thingId just before the call. A suite marked "fixture" runs on the save that
make_fixture.py builds: "$fixture:NAME" stands for an id or cell of that save, which fixture.json holds for this
machine, and an id a reply quotes is put back as "$fixture:NAME", so a golden doesn't depend on the save's ids.

The bridge address and token come from RIMCP_URL and RIMCP_TOKEN, or else from the `rimcp` MCP server for this
repository in ~/.claude.json.
"""

from __future__ import annotations

import argparse
import json
import os
import re
import subprocess
import sys
import uuid
from dataclasses import dataclass, field
from pathlib import Path
from typing import IO, Any, Protocol

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent.parent
SUITES = HERE / "suites"
GOLDEN = HERE / "golden"
# What make_fixture.py wrote about the save it made on this machine; not committed.
FIXTURE = HERE / "fixture.json"
DEFAULT_PROXY = ROOT / "McpProxy" / "target" / "release" / "rimcp-proxy"
CLAUDE_CONFIG = Path.home() / ".claude.json"
PROTOCOL = "2025-06-18"
PROXY_EXIT_SECONDS = 10
LOAD_WAIT_SECONDS = 30
LOAD_POLLS = 10
FRESH = "$fresh"
# "$fresh:TAG" gives one id per tag, for cases that must not share the run's "$fresh" id.
FRESH_TAGGED = "$fresh:"
# Filled from list_gizmos just before the call: the buttons' revision, and a button's id by its label.
REVISION = "$revision"
GIZMO_LABEL = "$gizmo:"
BUTTONS_BYTES = 32768
FACT = re.compile(r"\$fixture:([a-z_]+)")
FINISHED = {"succeeded", "failed", "declined", "cancelled", "revoked", "interruptedByChange", "unverified"}
# A question in game, such as a mod list mismatch: only the player can answer it, so waiting longer cannot help.
ASKING = "awaitingConfirmation"
# Envelope fields that differ between identical reads of the same paused game; suites may add more.
VOLATILE = frozenset(
    {"loadId", "requestId", "revision", "generatedAt", "elapsedMs", "replyBytes", "observedAt", "build", "operationId"}
)
FAILED = 1

Json = Any


class ReplayError(Exception):
    """A replay that cannot go on: no proxy, wrong save, a failed load."""


@dataclass(frozen=True)
class Case:
    """One pinned tool call."""

    name: str
    tool: str
    arguments: dict[str, Json]
    mutates: bool
    continues: bool


@dataclass(frozen=True)
class Suite:
    """A save, the tick it must be at, and the calls pinned against it."""

    name: str
    save: str
    # None for a fixture suite when this machine has no fixture yet.
    tick: int | None
    cases: tuple[Case, ...]
    volatile: frozenset[str] = field(default=VOLATILE)
    facts: dict[str, Json] = field(default_factory=dict)

    @property
    def mutates(self) -> bool:
        """Say whether any case changes the game, so the save must be loaded between cases."""
        return any(case.mutates for case in self.cases)


def load_suite(name: str) -> Suite:
    """Read tests/Replay/suites/NAME.json."""
    raw = json.loads((SUITES / f"{name}.json").read_text(encoding="utf-8"))
    cases = tuple(
        Case(
            case["name"],
            case["tool"],
            case.get("arguments", {}),
            mutates=bool(case.get("mutates", False)),
            continues=bool(case.get("continues", False)),
        )
        for case in raw["cases"]
    )
    names = [case.name for case in cases]
    if len(set(names)) != len(names):
        message = f"suite {name} repeats a case name"
        raise ReplayError(message)
    made: dict[str, Json] = read_fixture() if raw.get("fixture") else {"tick": int(raw["tick"]), "facts": {}}
    volatile = VOLATILE | frozenset(raw.get("volatile", []))
    return Suite(name, raw["save"], made["tick"], cases, volatile, made["facts"])


def read_fixture() -> dict[str, Json]:
    """Return the tick and facts of the fixture save made on this machine, or no tick when there is none."""
    if not FIXTURE.exists():
        return {"tick": None, "facts": {}}
    made: dict[str, Json] = json.loads(FIXTURE.read_text(encoding="utf-8"))
    return made


class Helper(Protocol):
    """Anything that answers tool calls as the helper does; the offline checks have a fake one."""

    def tool(self, name: str, arguments: dict[str, Json]) -> dict[str, Json]:
        """Call a tool and return its result: isError and the reply body."""


class Proxy:
    """A stdio MCP client for one proxy process."""

    def __init__(self, binary: Path, env: dict[str, str]) -> None:
        """Start the proxy and complete the MCP handshake."""
        if not binary.exists():
            message = f"no proxy at {binary}; build it with cargo build --release --manifest-path McpProxy/Cargo.toml"
            raise ReplayError(message)
        self.process = subprocess.Popen(  # noqa: S603 - the proxy path is the caller's own build
            [str(binary)], stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True, env=env
        )
        self.next_id = 0
        client = {"name": "rimcp-replay", "version": "1"}
        self.call("initialize", {"protocolVersion": PROTOCOL, "capabilities": {}, "clientInfo": client})
        self.send({"jsonrpc": "2.0", "method": "notifications/initialized"})

    def pipes(self) -> tuple[IO[str], IO[str]]:
        """Return the proxy's stdin and stdout."""
        if self.process.stdin is None or self.process.stdout is None:
            message = "the proxy has no pipes"
            raise ReplayError(message)
        return self.process.stdin, self.process.stdout

    def send(self, message: dict[str, Json]) -> None:
        """Write one JSON-RPC message."""
        stdin, _ = self.pipes()
        stdin.write(json.dumps(message) + "\n")
        stdin.flush()

    def call(self, method: str, params: dict[str, Json]) -> dict[str, Json]:
        """Send a request and return its reply, skipping notifications."""
        self.next_id += 1
        self.send({"jsonrpc": "2.0", "id": self.next_id, "method": method, "params": params})
        _, stdout = self.pipes()
        while True:
            line = stdout.readline()
            if not line:
                message = f"the proxy exited during {method}"
                raise ReplayError(message)
            reply: dict[str, Json] = json.loads(line)
            if reply.get("id") == self.next_id:
                return reply

    def tool(self, name: str, arguments: dict[str, Json]) -> dict[str, Json]:
        """Call a tool and return its result: isError and the reply body."""
        reply = self.call("tools/call", {"name": name, "arguments": arguments})
        if "error" in reply:
            message = f"{name}: {reply['error']}"
            raise ReplayError(message)
        result: dict[str, Json] = reply["result"]
        return {"isError": bool(result.get("isError", False)), "reply": body_of(result)}

    def close(self) -> None:
        """Close stdin and wait for the proxy to exit."""
        stdin, _ = self.pipes()
        stdin.close()
        self.process.wait(timeout=PROXY_EXIT_SECONDS)


def body_of(result: dict[str, Json]) -> Json:
    """Return the reply's JSON: structuredContent, or the JSON after the proxy's one-line summary."""
    if "structuredContent" in result:
        return result["structuredContent"]
    text = "".join(part.get("text", "") for part in result.get("content", []))
    start = text.find("{")
    return json.loads(text[start:]) if start >= 0 else {"text": text}


def bridge_env() -> dict[str, str]:
    """Return the environment for the proxy, with the bridge address and token."""
    env = dict(os.environ)
    if env.get("RIMCP_URL") and env.get("RIMCP_TOKEN"):
        return env
    if not CLAUDE_CONFIG.exists():
        message = "set RIMCP_URL and RIMCP_TOKEN (no ~/.claude.json to read them from)"
        raise ReplayError(message)
    projects = json.loads(CLAUDE_CONFIG.read_text(encoding="utf-8")).get("projects", {})
    server = projects.get(str(main_checkout()), {}).get("mcpServers", {}).get("rimcp")
    if server is None:
        message = f"set RIMCP_URL and RIMCP_TOKEN (~/.claude.json has no rimcp server for {main_checkout()})"
        raise ReplayError(message)
    env.update(server.get("env", {}))
    return env


def main_checkout() -> Path:
    """Return the main checkout, which ~/.claude.json keys MCP servers by, also from a worktree."""
    common = subprocess.run(
        ["git", "rev-parse", "--path-format=absolute", "--git-common-dir"],  # noqa: S607 - git is required here
        cwd=ROOT,
        check=True,
        capture_output=True,
        text=True,
    ).stdout.strip()
    return Path(common).parent


def stable(value: Json, volatile: frozenset[str]) -> Json:
    """Drop the volatile fields at every depth."""
    if isinstance(value, dict):
        return {key: stable(item, volatile) for key, item in value.items() if key not in volatile}
    if isinstance(value, list):
        return [stable(item, volatile) for item in value]
    return value


def fresh_id(key: str, value: Json, run_id: str) -> Json:
    """Return this run's id for a "$fresh" value (shared by every case) or a "$fresh:TAG" one (shared by that tag)."""
    if value == FRESH:
        return f"replay-{run_id}-{key}"
    if isinstance(value, str) and value.startswith(FRESH_TAGGED):
        return f"replay-{run_id}-{value[len(FRESH_TAGGED) :]}"
    return value


def fresh_ids(arguments: dict[str, Json], run_id: str) -> dict[str, Json]:
    """Replace "$fresh" argument values with ids unique to this run, since the bridge replays a seen requestId."""
    return {key: fresh_id(key, value, run_id) for key, value in arguments.items()}


def with_facts(value: Json, facts: dict[str, Json]) -> Json:
    """Fill "$fixture:NAME" from the fixture: a value that is only that keeps the fact's type."""
    if isinstance(value, dict):
        return {key: with_facts(item, facts) for key, item in value.items()}
    if isinstance(value, list):
        return [with_facts(item, facts) for item in value]
    if not isinstance(value, str):
        return value
    whole = FACT.fullmatch(value)
    return fact(whole, facts) if whole else FACT.sub(lambda match: str(fact(match, facts)), value)


def fact(match: re.Match[str], facts: dict[str, Json]) -> Json:
    """Return the fact a "$fixture:NAME" names."""
    if match[1] not in facts:
        message = f"the fixture has no {match[1]!r}; make it again with make_fixture.py"
        raise ReplayError(message)
    return facts[match[1]]


def without_facts(value: Json, facts: dict[str, Json]) -> Json:
    """Put "$fixture:NAME" back wherever a reply quotes one of the fixture's ids. Cells are numbers and stay."""
    names = {item: name for name, item in facts.items() if isinstance(item, str)}
    if not names:
        return value
    ids = re.compile(rf"(?<![A-Za-z0-9])(?:{'|'.join(re.escape(item) for item in names)})(?![A-Za-z0-9])")
    return replaced(value, ids, names)


def replaced(value: Json, ids: re.Pattern[str], names: dict[str, str]) -> Json:
    """Replace each id in every string of a reply with the fact it is."""
    if isinstance(value, dict):
        return {key: replaced(item, ids, names) for key, item in value.items()}
    if isinstance(value, list):
        return [replaced(item, ids, names) for item in value]
    return ids.sub(lambda match: f"$fixture:{names[match[0]]}", value) if isinstance(value, str) else value


def wants_buttons(value: Json) -> bool:
    """Say whether an argument value is filled from the thing's buttons."""
    return isinstance(value, str) and (value == REVISION or value.startswith(GIZMO_LABEL))


def read_buttons(proxy: Helper, thing_id: Json) -> dict[str, Json]:
    """Return list_gizmos' data for the thing: its revision and buttons as they are now."""
    arguments = {"thingId": thing_id, "fields": ["revision", "gizmos"], "maxBytes": BUTTONS_BYTES}
    result = proxy.tool("list_gizmos", arguments)
    reply = result["reply"]
    data = reply.get("data") if isinstance(reply, dict) else None
    if result["isError"] or not isinstance(data, dict):
        message = f"list_gizmos {thing_id} failed: {json.dumps(reply, ensure_ascii=False)[:300]}"
        raise ReplayError(message)
    return data


def button_value(value: Json, buttons: dict[str, Json]) -> Json:
    """Return the revision or the labelled button's id for a value that asks for one, else the value."""
    if not wants_buttons(value):
        return value
    if value == REVISION:
        return buttons.get("revision")
    label = str(value)[len(GIZMO_LABEL) :]
    ids = [gizmo.get("id") for gizmo in buttons.get("gizmos", []) if gizmo.get("label") == label]
    if not ids:
        message = f"no button labelled {label!r}"
        raise ReplayError(message)
    return ids[0]


def with_buttons(proxy: Helper, arguments: dict[str, Json]) -> dict[str, Json]:
    """Fill "$revision" and "$gizmo:LABEL" values from the case's thing, read now since they change on load."""
    if not any(wants_buttons(value) for value in arguments.values()):
        return arguments
    buttons = read_buttons(proxy, arguments.get("thingId"))
    return {key: button_value(value, buttons) for key, value in arguments.items()}


def unfresh(value: Json, run_id: str) -> Json:
    """Put "$fresh" back for this run's ids wherever a reply quotes one, so a reply reads the same on every run."""
    if isinstance(value, str):
        return value.replace(f"replay-{run_id}-", f"replay-{FRESH}-")
    if isinstance(value, dict):
        return {key: unfresh(item, run_id) for key, item in value.items()}
    if isinstance(value, list):
        return [unfresh(item, run_id) for item in value]
    return value


def current_tick(proxy: Helper) -> int | None:
    """Return the loaded game's tick, or None at the main menu or when the game does not say."""
    result = proxy.tool("get_game_context", {})
    reply = result["reply"]
    if result["isError"]:
        message = f"get_game_context failed: {json.dumps(reply, ensure_ascii=False)[:300]}"
        raise ReplayError(message)
    tick = reply.get("tick") if isinstance(reply, dict) else None
    loaded = isinstance(reply, dict) and reply.get("data", {}).get("programState") == "Playing"
    return tick if loaded and isinstance(tick, int) else None


def operation_state(reply: Json) -> tuple[str | None, str | None]:
    """Return an operation reply's id and state."""
    data = reply.get("data", reply) if isinstance(reply, dict) else {}
    operation = data.get("operation", data) if isinstance(data, dict) else {}
    if not isinstance(operation, dict):
        return None, None
    return operation.get("operationId", operation.get("id")), operation.get("state")


def settled(proxy: Helper, reply: dict[str, Json], polls: int = LOAD_POLLS) -> tuple[dict[str, Json], str | None]:
    """Follow an operation until it ends, asks the player something or runs out of polls; return the last reply."""
    operation, state = operation_state(reply["reply"])
    for _ in range(polls):
        if state in FINISHED or state == ASKING or operation is None:
            break
        reply = proxy.tool("get_operation", {"operationId": operation, "waitSeconds": LOAD_WAIT_SECONDS})
        operation, state = operation_state(reply["reply"])
    return reply, state


def load_save(proxy: Helper, suite: Suite) -> None:
    """Load the suite's save, discarding unsaved changes, and check it opened at the suite's tick."""
    arguments = {"name": suite.save, "discardUnsaved": True, "waitSeconds": LOAD_WAIT_SECONDS}
    arguments["requestId"] = f"replay-load-{uuid.uuid4().hex}"
    reply, state = settled(proxy, proxy.tool("load_game", arguments))
    if state == ASKING:
        message = (
            f"loading {suite.save!r} waits for the player to answer a question in game "
            f"({json.dumps(reply['reply'], ensure_ascii=False)[:300]}). Answer it, then run again without --load."
        )
        raise ReplayError(message)
    if state != "succeeded":
        message = f"loading {suite.save!r} ended {state}: {json.dumps(reply['reply'], ensure_ascii=False)[:400]}"
        raise ReplayError(message)
    require_tick(proxy, suite, "after loading it")


def require_tick(proxy: Helper, suite: Suite, when: str) -> None:
    """Stop unless the game is at the suite's tick; a game that runs after loading needs Pause on load."""
    tick = current_tick(proxy)
    if tick != suite.tick:
        message = (
            f"{suite.name} needs {suite.save!r} at tick {suite.tick}; the game is at {tick} {when}. "
            "Load that save paused (turn on Pause on load), or pass --load to let the runner load it."
        )
        raise ReplayError(message)


def ready(proxy: Helper, suite: Suite, *, may_load: bool) -> None:
    """Make sure the suite's save is loaded at its tick, loading it only when allowed."""
    if suite.tick is None:
        message = f"{suite.name} runs on a save this machine doesn't have yet; make it with make_fixture.py"
        raise ReplayError(message)
    if suite.mutates and not may_load:
        message = f"{suite.name} changes the game between cases, so it reloads {suite.save!r}; pass --load"
        raise ReplayError(message)
    if current_tick(proxy) == suite.tick:
        return
    if not may_load:
        require_tick(proxy, suite, "now")
    load_save(proxy, suite)


def play(proxy: Helper, suite: Suite) -> dict[str, Json]:
    """Run every case from the save, or from the case before when it continues, and return the stable replies."""
    run_id = uuid.uuid4().hex[:12]
    replies: dict[str, Json] = {}
    dirty = False
    for case in suite.cases:
        if dirty and not case.continues:
            load_save(proxy, suite)
            dirty = False
        arguments = with_facts(case.arguments, suite.facts)
        result = proxy.tool(case.tool, with_buttons(proxy, fresh_ids(arguments, run_id)))
        replies[case.name] = without_facts(unfresh(stable(result, suite.volatile), run_id), suite.facts)
        dirty = dirty or case.mutates
    if dirty:
        load_save(proxy, suite)
    return replies


def differences(old: Json, new: Json, path: str = "") -> list[str]:
    """Every field that differs, as path: old -> new."""
    if isinstance(old, dict) and isinstance(new, dict):
        return [
            line
            for key in sorted(set(old) | set(new))
            for line in differences(old.get(key), new.get(key), f"{path}.{key}")
        ]
    if isinstance(old, list) and isinstance(new, list) and len(old) == len(new):
        return [
            line
            for index, pair in enumerate(zip(old, new, strict=True))
            for line in differences(*pair, f"{path}[{index}]")
        ]
    if old == new:
        return []
    return [f"{path}: {json.dumps(old, ensure_ascii=False)} -> {json.dumps(new, ensure_ascii=False)}"]


def compare(suite: Suite, replies: dict[str, Json]) -> int:
    """Compare replies with the suite's golden and print each case that differs."""
    golden_path = GOLDEN / f"{suite.name}.json"
    if not golden_path.exists():
        message = f"no golden for {suite.name}; record one with --capture"
        raise ReplayError(message)
    golden = json.loads(golden_path.read_text(encoding="utf-8"))
    changed = 0
    for name in sorted(set(golden) | set(replies)):
        lines = differences(golden.get(name), replies.get(name))
        if lines:
            changed += 1
            print(f"FAIL {name}")
            print("\n".join("  " + line for line in lines))
    if changed:
        return FAILED
    print(f"{suite.name}: {len(replies)} replies matched")
    return 0


def capture(suite: Suite, replies: dict[str, Json]) -> int:
    """Record the replies as the suite's golden."""
    GOLDEN.mkdir(exist_ok=True)
    path = GOLDEN / f"{suite.name}.json"
    path.write_text(json.dumps(replies, indent=1, sort_keys=True, ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"{suite.name}: recorded {len(replies)} replies in {path.relative_to(ROOT)}")
    return 0


def run(arguments: argparse.Namespace) -> int:
    """Replay one suite and compare or record its replies."""
    suite = load_suite(arguments.suite)
    proxy = Proxy(arguments.proxy, bridge_env())
    try:
        ready(proxy, suite, may_load=arguments.load)
        replies = play(proxy, suite)
    finally:
        proxy.close()
    return capture(suite, replies) if arguments.capture else compare(suite, replies)


def list_suites() -> int:
    """Print each suite with its save, tick and case count."""
    for path in sorted(SUITES.glob("*.json")):
        suite = load_suite(path.stem)
        changes = ", changes the game" if suite.mutates else ""
        where = "not made on this machine yet" if suite.tick is None else f"at tick {suite.tick}"
        print(f"{suite.name}: {len(suite.cases)} cases on {suite.save!r} {where}{changes}")
    return 0


def parser() -> argparse.ArgumentParser:
    """Build the command line."""
    command = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    actions = command.add_subparsers(dest="action", required=True)
    actions.add_parser("list", help="list the suites")
    replay = actions.add_parser("run", help="replay a suite")
    replay.add_argument("suite", help="a suite name, as list shows it")
    replay.add_argument("--capture", action="store_true", help="record the replies as the golden")
    replay.add_argument(
        "--load", action="store_true", help="load the suite's save as needed, discarding unsaved changes"
    )
    replay.add_argument("--proxy", type=Path, default=DEFAULT_PROXY, help="the built stdio proxy")
    return command


def main() -> int:
    """Run the command line."""
    arguments = parser().parse_args()
    try:
        return list_suites() if arguments.action == "list" else run(arguments)
    except ReplayError as error:
        print(f"replay: {error}", file=sys.stderr)
        return FAILED


if __name__ == "__main__":
    sys.exit(main())
