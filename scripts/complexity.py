"""The complexity ratchet for the C# mod, the harness and the Rust helper.

  uv run scripts/complexity.py            # the guard (pre-commit and CI)
  uv run scripts/complexity.py --update   # rewrite the baseline from the code as it is now
  uv run scripts/complexity.py --report   # every function over the soft limit, worst first

Complexity is lizard's cyclomatic number; nesting is lizard's count of control structures inside one another.
Thresholds, the baseline path and the source folders come from [complexity] in config.toml.

Any function over `hard` fails, in the baseline or not, and --update writes nothing while there is one.
A function not in the baseline warns over `soft` or when it nests deeper than `depth`. A function in the baseline
may stay or shrink, never grow: growth fails. A renamed or moved function counts as new. The baseline is every
function over `soft` or deeper than `depth`, keyed "path::name"; overloads that share a name are a sorted list.
Raising an entry by hand is a reviewed edit, and can't lift it over `hard`.
"""

from __future__ import annotations

import argparse
import json
import subprocess
import sys
import tomllib
from collections import defaultdict
from dataclasses import dataclass
from pathlib import Path

import lizard  # type: ignore[import-untyped]

ROOT = Path(__file__).resolve().parent.parent
EXTENSIONS = (".cs", ".rs")
NESTING_EXTENSION = "ns"
FAILED = 1


@dataclass(frozen=True)
class Limits:
    """The thresholds and paths from config.toml."""

    soft: int
    hard: int
    depth: int
    baseline: Path
    sources: tuple[str, ...]


@dataclass(frozen=True)
class Score:
    """One function's complexity and nesting."""

    complexity: int
    nesting: int

    def as_list(self) -> list[int]:
        """Return the score as it is stored in the baseline."""
        return [self.complexity, self.nesting]


Scores = dict[str, list[Score]]


def load_limits() -> Limits:
    """Read [complexity] from config.toml."""
    with (ROOT / "config.toml").open("rb") as handle:
        section = tomllib.load(handle)["complexity"]
    return Limits(
        soft=int(section["soft"]),
        hard=int(section["hard"]),
        depth=int(section["depth"]),
        baseline=ROOT / str(section["baseline"]),
        sources=tuple(str(source) for source in section["sources"]),
    )


def source_files(sources: tuple[str, ...]) -> list[str]:
    """List the C# and Rust files under the source folders: tracked ones, and new ones git does not ignore."""
    listed = subprocess.run(  # noqa: S603 - fixed git arguments; the sources come from config.toml
        ["git", "ls-files", "--cached", "--others", "--exclude-standard", "--", *sources],  # noqa: S607 - git is a required tool here
        cwd=ROOT,
        check=True,
        capture_output=True,
        text=True,
    ).stdout.splitlines()
    return sorted({path for path in listed if path.endswith(EXTENSIONS) and (ROOT / path).is_file()})


def measure(sources: tuple[str, ...]) -> Scores:
    """Score every function in the tracked source files."""
    scores: Scores = defaultdict(list)
    extensions = lizard.get_extensions([NESTING_EXTENSION])
    for path in source_files(sources):
        result = lizard.FileAnalyzer(extensions).analyze_source_code(path, (ROOT / path).read_text(encoding="utf-8"))
        for function in result.function_list:
            key = path + "::" + function.name
            scores[key].append(Score(function.cyclomatic_complexity, function.max_nested_structures))
    for values in scores.values():
        values.sort(key=lambda score: (score.complexity, score.nesting))
    return scores


def is_listed(score: Score, limits: Limits) -> bool:
    """Say whether a score belongs in the baseline."""
    return score.complexity > limits.soft or score.nesting > limits.depth


def baseline_from(scores: Scores, limits: Limits) -> dict[str, list[list[int]]]:
    """Build the baseline: every function over soft or deeper than depth."""
    baseline: dict[str, list[list[int]]] = {}
    for key, values in sorted(scores.items()):
        listed = [score.as_list() for score in values if is_listed(score, limits)]
        if listed:
            baseline[key] = listed
    return baseline


def read_baseline(path: Path) -> dict[str, list[Score]]:
    """Read the committed baseline, or an empty one when there is none yet."""
    if not path.exists():
        return {}
    raw: dict[str, list[list[int]]] = json.loads(path.read_text(encoding="utf-8"))
    return {key: [Score(complexity, nesting) for complexity, nesting in values] for key, values in raw.items()}


def over_hard(key: str, score: Score, limits: Limits) -> list[str]:
    """Judge any function, baselined or not: it fails over hard."""
    if score.complexity > limits.hard:
        return [f"{key}: complexity {score.complexity} is over the hard limit {limits.hard}"]
    return []


def judge_new(key: str, score: Score, limits: Limits) -> list[str]:
    """Judge a function the baseline does not hold: warn over soft or depth. Over hard it has failed already."""
    warnings: list[str] = []
    if limits.soft < score.complexity <= limits.hard:
        warnings.append(f"{key}: complexity {score.complexity} is over {limits.soft}")
    if score.nesting > limits.depth:
        warnings.append(f"{key}: nesting {score.nesting} is deeper than {limits.depth}")
    return warnings


def judge_known(key: str, score: Score, allowed: Score) -> list[str]:
    """Judge a baselined function: it fails when either number grew."""
    if score.complexity > allowed.complexity or score.nesting > allowed.nesting:
        return [
            (
                f"{key}: grew from complexity {allowed.complexity}, nesting {allowed.nesting} "
                f"to {score.complexity}, {score.nesting}"
            ),
        ]
    return []


def judge_key(key: str, values: list[Score], allowed: list[Score], limits: Limits) -> tuple[list[str], list[str]]:
    """Pair a name's listed scores with its baseline entries, worst with worst, and judge each."""
    listed = sorted((score for score in values if is_listed(score, limits)), key=lambda s: (s.complexity, s.nesting))
    failures = [failure for score in listed for failure in over_hard(key, score, limits)]
    warnings: list[str] = []
    known = allowed[-len(listed) :] if listed else []
    unmatched = len(listed) - len(known)
    for score in listed[:unmatched]:
        warnings += judge_new(key, score, limits)
    for score, entry in zip(listed[unmatched:], known, strict=True):
        failures += judge_known(key, score, entry)
    return failures, warnings


def guard(scores: Scores, limits: Limits) -> int:
    """Compare the code with the baseline and print what failed or warns."""
    baseline = read_baseline(limits.baseline)
    failures: list[str] = []
    warnings: list[str] = []
    for key, values in sorted(scores.items()):
        failed, warned = judge_key(key, values, baseline.get(key, []), limits)
        failures += failed
        warnings += warned
    for line in warnings:
        print("warning: " + line)
    for line in failures:
        print("FAIL: " + line)
    if failures:
        print("Split the function. After review, --update takes one that grew, but none over the hard limit.")
        return FAILED
    print(f"Complexity ratchet passed ({len(baseline)} baselined names, {len(warnings)} warnings).")
    return 0


def report(scores: Scores, limits: Limits) -> int:
    """Print every function over soft or deeper than depth, worst first."""
    rows = [(score, key) for key, values in scores.items() for score in values if is_listed(score, limits)]
    rows.sort(key=lambda row: (-row[0].complexity, -row[0].nesting, row[1]))
    for score, key in rows:
        print(f"{score.complexity:4d} {score.nesting:3d}  {key}")
    return 0


def update(scores: Scores, limits: Limits) -> int:
    """Rewrite the baseline from the code as it is now, unless a function is over hard."""
    failures = [
        line for key, values in sorted(scores.items()) for score in values for line in over_hard(key, score, limits)
    ]
    if failures:
        for line in failures:
            print("FAIL: " + line)
        print(f"Wrote nothing: split what is over the hard limit {limits.hard} first.")
        return FAILED
    limits.baseline.parent.mkdir(parents=True, exist_ok=True)
    text = json.dumps(baseline_from(scores, limits), indent=1, sort_keys=True) + "\n"
    limits.baseline.write_text(text, encoding="utf-8")
    print(f"Wrote {limits.baseline.relative_to(ROOT)}.")
    return 0


def main() -> int:
    """Run the guard, the report or the update."""
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--update", action="store_true", help="rewrite the baseline from the code")
    mode.add_argument("--report", action="store_true", help="list every function over the soft limit")
    arguments = parser.parse_args()
    limits = load_limits()
    scores = measure(limits.sources)
    if arguments.update:
        return update(scores, limits)
    if arguments.report:
        return report(scores, limits)
    return guard(scores, limits)


if __name__ == "__main__":
    sys.exit(main())
