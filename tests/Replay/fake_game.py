"""A stand-in for the helper and the game behind it, for check_offline.py.

It checks every call against the tool manifest and answers as the mod's C# does for the one path make_fixture.py
takes. It knows no rules of the game: a fixture built on it shows nothing about a live one.
"""

from __future__ import annotations

import importlib.util
from pathlib import Path
from typing import TYPE_CHECKING, Any

import replay

if TYPE_CHECKING:
    from collections.abc import Callable

Json = Any
Call = tuple[str, dict[str, Json]]
TOOL_REFERENCE = Path(__file__).resolve().parent.parent.parent / "scripts" / "tool-reference.py"
TYPES: dict[str, tuple[type, ...]] = {
    "string": (str,),
    "boolean": (bool,),
    "integer": (int,),
    "number": (int, float),
    "array": (list,),
    "object": (dict,),
}
LOADED_TICK = 1501
PEOPLE_ON_SCREEN = 8
OPERATIONS = {
    "start_setup",
    "generate_world",
    "find_starting_sites",
    "choose_starting_site",
    "set_starting_pawns",
    "start_game",
    "save_game",
    "load_game",
}
# The screen each setup step opens.
OPENS = {
    "start_setup": "storyteller",
    "set_setup_storyteller": "world",
    "generate_world": "site",
    "choose_starting_site": "ideoligion",
    "set_setup_ideoligion": "pawns",
}


def load_manifest() -> dict[str, Json]:
    """Return each tool's input schema by name, exported from Shared/ToolManifest.cs as the tool reference does."""
    spec = importlib.util.spec_from_file_location("tool_reference", TOOL_REFERENCE)
    if spec is None or spec.loader is None:
        message = f"cannot load {TOOL_REFERENCE}"
        raise replay.ReplayError(message)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    export: Callable[[], dict[str, Json]] = module.export_manifest
    return {tool["name"]: tool["inputSchema"] for tool in export()["tools"] if tool["exposeAsMcp"]}


def problems(schema: dict[str, Json], value: Json, path: str) -> list[str]:
    """Return what the schema does not allow in a value."""
    kind = schema.get("type")
    if kind is not None and not fits(kind, value):
        return [f"{path} is not a {kind}: {value!r}"]
    if isinstance(value, dict):
        return object_problems(schema, value, path)
    if isinstance(value, list):
        inner = schema.get("items", {})
        found = [line for index, item in enumerate(value) for line in problems(inner, item, f"{path}[{index}]")]
        return found + size_problems(schema, len(value), path, ("minItems", "maxItems"))
    if "enum" in schema and value not in schema["enum"]:
        return [f"{path} is not one of the choices: {value!r}"]
    if isinstance(value, str):
        return size_problems(schema, len(value), path, ("minLength", "maxLength"))
    return size_problems(schema, value, path, ("minimum", "maximum"))


def fits(kind: str, value: Json) -> bool:
    """Say whether a value has the schema's type; Python's True is an int, JSON's is not."""
    return isinstance(value, TYPES[kind]) and (kind == "boolean" or not isinstance(value, bool))


def size_problems(schema: dict[str, Json], size: float, path: str, limits: tuple[str, str]) -> list[str]:
    """Return the limits a number, a length or a count breaks."""
    low, high = (schema.get(limit) for limit in limits)
    under = [f"{path} is under {low}"] if low is not None and size < low else []
    return under + ([f"{path} is over {high}"] if high is not None and size > high else [])


def object_problems(schema: dict[str, Json], value: dict[str, Json], path: str) -> list[str]:
    """Return an object's unknown, missing and wrong fields."""
    known = schema.get("properties", {})
    found = [f"{path}.{key} is unknown" for key in value if key not in known]
    found += [f"{path}.{key} is missing" for key in schema.get("required", []) if key not in value]
    choices = schema.get("oneOf") or []
    if choices and sum(set(choice["required"]) <= set(value) for choice in choices) != 1:
        found.append(f"{path} fits none, or more than one, of its argument sets")
    return found + [line for key in value if key in known for line in problems(known[key], value[key], f"{path}.{key}")]


class FakeGame:
    """The helper's tool interface over a game that goes along with everything it is told."""

    def __init__(self, manifest: dict[str, Json]) -> None:
        """Start at the main menu with no saves."""
        self.manifest = manifest
        self.calls: list[Call] = []
        # What a check changes: answers that replace the fake's own, by tool, once each.
        self.instead: dict[str, list[Json]] = {}
        self.program = "Entry"
        self.stage: str | None = None
        self.saves: list[str] = []
        self.pause_on_load = True
        self.opening_text = False
        self.revision = 0
        self.next_id = 100
        self.prisoners: list[str] = []
        self.answers: dict[str, Callable[[dict[str, Json]], Json]] = {
            "get_game_context": self.context,
            "list_saves": lambda _: {"saves": [{"name": name} for name in self.saves]},
            "get_game_settings": lambda _: {"current": {"global": {"pauseOnLoad": self.pause_on_load}}},
            "get_setup": lambda _: {"active": True, "stage": self.stage, "revision": self.revision},
            "find_starting_sites": lambda _: {"sites": [{"tileId": 4321}]},
            "set_starting_pawns": self.starters,
            "start_game": self.start,
            "answer_dialog": self.answer,
            "place_blueprint": lambda _: {"rejectedCount": 0, "alreadySatisfied": 0, "results": []},
            "spawn_test_incident": self.spawn,
            "list_gizmos": lambda _: {"revision": "r1", "gizmos": [{"id": "3", "label": "For colonists"}]},
            "use_gizmo": lambda _: {"dialogs": [self.owner_menu()]},
            "list_pawn_actions": lambda _: {"revision": "m1", "options": self.arrest_menu()},
            "choose_pawn_action": self.arrest,
            "advance_time": lambda _: {"id": 1, "status": "running"},
            "get_advance": lambda _: {"run": {"id": 1, "status": "completed"}},
            "list_pawns": self.pawns,
            "get_ideoligion": lambda _: self.rituals(),
            "preview_ritual": lambda _: {"ready": True, "blockers": []},
            "save_game": self.save,
            "load_game": lambda _: {},
        }

    def tool(self, name: str, arguments: dict[str, Json]) -> dict[str, Json]:
        """Record and check a call, then answer it."""
        self.calls.append((name, arguments))
        if name not in self.manifest:
            message = f"no tool {name} in the manifest"
            raise AssertionError(message)
        wrong = problems(self.manifest[name], arguments, name)
        if wrong:
            raise AssertionError("; ".join(wrong))
        if self.instead.get(name):
            answer: dict[str, Json] = self.instead[name].pop(0)
            return answer
        if name == "spawn_test_incident" and arguments == {"kind": "thing"}:
            return refusal("thing needs def.")
        data = self.answers[name](arguments) if name in self.answers else {}
        self.stage = OPENS.get(name, self.stage)
        self.revision += 1
        return {"isError": False, "reply": {"tick": LOADED_TICK, "data": finished(name, data)}}

    def names(self) -> list[str]:
        """Return the tools called, in order, with repeats of one tool in a row as one."""
        names = [name for name, _ in self.calls]
        return [name for index, name in enumerate(names) if index == 0 or names[index - 1] != name]

    def sent(self, tool: str) -> list[dict[str, Json]]:
        """Return the arguments of every call of a tool."""
        return [arguments for name, arguments in self.calls if name == tool]

    def context(self, _: dict[str, Json]) -> Json:
        """Answer get_game_context, with the scenario's opening text while it is open."""
        dialog = {"interactionId": "i1", "page": 1, "options": [{"id": "1", "text": "OK"}]}
        blocking = [{"window": "Dialog_NodeTree", "needsPlayer": False, "dialog": dialog}]
        time = {"ticksGame": LOADED_TICK, "paused": True, "blockedBy": blocking if self.opening_text else None}
        return {"programState": self.program, "time": time}

    def starters(self, arguments: dict[str, Json]) -> Json:
        """Answer set_starting_pawns: every reroll matches."""
        rows = [{"slot": each["slot"], "matched": True} for each in arguments["rerolls"]]
        return {"rerolls": rows, "roster": [{"slot": slot, "id": f"Human{slot}"} for slot in range(PEOPLE_ON_SCREEN)]}

    def start(self, _: dict[str, Json]) -> Json:
        """Open the colony with its opening text showing."""
        self.program = "Playing"
        self.opening_text = True
        return {"tick": 0}

    def answer(self, _: dict[str, Json]) -> Json:
        """Close the window that is open."""
        self.opening_text = False
        return {}

    def spawn(self, arguments: dict[str, Json]) -> Json:
        """Answer spawn_test_incident with a new thing, or the pawn it acted on."""
        if arguments["kind"] != "thing":
            return {"fired": True, "pawnId": arguments["pawnId"], "downed": True}
        self.next_id += 1
        return {"fired": True, "thing": f"{arguments['def']}{self.next_id}"}

    def owner_menu(self) -> Json:
        """Return the menu a sleeping spot's owner button opens."""
        texts = ("For colonists", "For prisoners", "For slaves")
        options = [{"id": str(index), "text": text} for index, text in enumerate(texts, start=1)]
        return {"interactionId": "i2", "page": 1, "options": options}

    def arrest_menu(self) -> Json:
        """Return the executioner's menu on the sedated colonist."""
        return [{"id": "a", "text": "Tend Prisoner"}, {"id": "b", "text": "Try to arrest Prisoner (100% chance)"}]

    def arrest(self, arguments: dict[str, Json]) -> Json:
        """Make the target a prisoner."""
        self.prisoners.append(arguments["targetId"])
        return {}

    def pawns(self, arguments: dict[str, Json]) -> Json:
        """Answer list_pawns for the prisoners or the colonists."""
        if arguments["filter"] == "prisoners":
            return {"pawns": [{"id": prisoner} for prisoner in self.prisoners]}
        return {"pawns": [{"id": "Human0", "ideoligion": {"id": "Ideo_1"}}]}

    def rituals(self) -> Json:
        """Answer get_ideoligion's rituals view."""
        return {
            "roles": [{"id": "Precept_7", "leader": True}],
            "rituals": [{"def": "Execution", "id": "Precept_5"}, {"def": "RoleChange", "id": "Precept_6"}],
        }

    def save(self, arguments: dict[str, Json]) -> Json:
        """Keep the save's name."""
        self.saves.append(arguments["name"])
        return {}


def finished(tool: str, data: Json) -> Json:
    """Wrap an operation's result as the bridge does once it has succeeded."""
    return {"operationId": f"op-{tool}", "state": "succeeded", "result": data} if tool in OPERATIONS else data


def refusal(why: str) -> dict[str, Json]:
    """Return a refused call, with data as well so that isError alone has to stop the script."""
    return {"isError": True, "reply": {"error": why, "data": {}}}
