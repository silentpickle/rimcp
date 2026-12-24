"""The Roslyn analyzer ratchet for the mod, the compatibility harness and its RimWorld 1.7 host.

  uv run scripts/analyzers.py /path/to/RimWorld-1.6/Data/Managed            # the guard (pre-commit and CI)
  uv run scripts/analyzers.py /path/to/RimWorld-1.6/Data/Managed --update   # rewrite the baseline

Each project is rebuilt with RiMCPAnalyze=true, which turns on every .NET analyzer rule (AnalysisLevel latest-all)
into a scratch output folder, so the mod's own Assemblies folder is untouched. Warnings are counted per file and rule;
a count may stay or go down, never rise, and a file or rule with no entry allows none. The baseline path comes from
[analyzers] in config.toml.
"""

from __future__ import annotations

import argparse
import json
import re
import subprocess
import sys
import tempfile
import tomllib
from collections import Counter
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
PROJECTS = (
    "RiMCP/Source/RiMCP.csproj",
    "tests/CompatibilityRegression/CompatibilityRegression.csproj",
    "tests/GameRuntimeHost/GameRuntimeHost.csproj",
)
WARNING = re.compile(r"^\s*(?P<path>[^\s(][^(\n]*)\(\d+,\d+\): warning (?P<rule>[A-Z]+\d+):", re.MULTILINE)
FAILED = 1

Counts = dict[str, dict[str, int]]


def settings() -> tuple[Path, str]:
    """Read the baseline path and the SDK it was written with from [analyzers] in config.toml."""
    with (ROOT / "config.toml").open("rb") as handle:
        section = tomllib.load(handle)["analyzers"]
    return ROOT / str(section["baseline"]), str(section["sdk"])


def warn_on_other_sdk(expected: str) -> None:
    """Say when this SDK differs from the baseline's, since its analyzers may count differently."""
    found = subprocess.run(
        ["dotnet", "--version"],  # noqa: S607 - dotnet is a required tool here
        cwd=ROOT,
        capture_output=True,
        text=True,
        check=True,
    ).stdout.strip()
    if found != expected:
        print(f"warning: the baseline was written with .NET SDK {expected}; this is {found}, so counts may differ.")


def build(project: str, managed: Path, output: Path) -> str:
    """Rebuild one project with every analyzer on and return the build log."""
    command = [
        "dotnet",
        "build",
        project,
        "-t:Rebuild",
        "-c",
        "Release",
        "-p:RiMCPAnalyze=true",
        f"-p:RimWorldManagedPath={managed}",
        f"-p:OutputPath={output}/",
        "-clp:NoSummary",
    ]
    finished = subprocess.run(command, cwd=ROOT, capture_output=True, text=True, check=False)  # noqa: S603 - fixed dotnet arguments
    if finished.returncode != 0:
        sys.stderr.write(finished.stdout + finished.stderr)
        message = f"dotnet build {project} failed"
        raise SystemExit(message)
    return finished.stdout


def count(log: str) -> Counter[tuple[str, str]]:
    """Count distinct warnings per (repository path, rule); MSBuild prints each one more than once."""
    seen: set[str] = set()
    counts: Counter[tuple[str, str]] = Counter()
    for match in WARNING.finditer(log):
        line = match.group(0).strip()
        if line in seen:
            continue
        seen.add(line)
        path = Path(match.group("path")).resolve()
        counts[(path.relative_to(ROOT).as_posix(), match.group("rule"))] += 1
    return counts


def measure(managed: Path) -> Counts:
    """Build every project and return warning counts as {path: {rule: count}}."""
    totals: Counter[tuple[str, str]] = Counter()
    for project in PROJECTS:
        with tempfile.TemporaryDirectory(prefix="rimcp-analyzers-") as output:
            totals += count(build(project, managed, Path(output)))
    counts: Counts = {}
    for (path, rule), number in sorted(totals.items()):
        counts.setdefault(path, {})[rule] = number
    return counts


def guard(counts: Counts, baseline: Counts) -> int:
    """Fail when any file and rule has more warnings than the baseline allows."""
    failures = [
        f"{path} {rule}: {number} warnings, baseline allows {baseline.get(path, {}).get(rule, 0)}"
        for path, rules in counts.items()
        for rule, number in rules.items()
        if number > baseline.get(path, {}).get(rule, 0)
    ]
    for line in failures:
        print("FAIL: " + line)
    if failures:
        print("Fix the new warnings (build with -p:RiMCPAnalyze=true to see them), or after review run --update.")
        return FAILED
    total = sum(number for rules in counts.values() for number in rules.values())
    allowed = sum(number for rules in baseline.values() for number in rules.values())
    print(f"Analyzer ratchet passed ({total} warnings, baseline {allowed}).")
    return 0


def main() -> int:
    """Run the guard or rewrite the baseline."""
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("managed", type=Path, help="RimWorld 1.6's Data/Managed folder")
    parser.add_argument("--update", action="store_true", help="rewrite the baseline from the code")
    arguments = parser.parse_args()
    path, sdk = settings()
    warn_on_other_sdk(sdk)
    counts = measure(arguments.managed.resolve())
    if arguments.update:
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(json.dumps(counts, indent=1, sort_keys=True) + "\n", encoding="utf-8")
        print(f"Wrote {path.relative_to(ROOT)}.")
        return 0
    baseline: Counts = json.loads(path.read_text(encoding="utf-8")) if path.exists() else {}
    return guard(counts, baseline)


if __name__ == "__main__":
    sys.exit(main())
