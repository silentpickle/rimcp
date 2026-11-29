"""Pin the harness's checks for the Program.Run refactor: every PASS or FAIL line, in order, as today.

  python3 tests/CompatibilityRegression/registration_pin.py <harness log>

A temporary characterization test: it holds while Program.Run's inline checks move into named methods, then goes.
"""

from __future__ import annotations

import sys
from pathlib import Path

GOLDEN = Path(__file__).with_name("registration.golden")
RESULT_PREFIXES = ("PASS ", "FAIL ")
FAILED = 1
USAGE = 2


def results(log: Path) -> list[str]:
    """Return the harness's PASS and FAIL lines in order."""
    lines = log.read_text(encoding="utf-8", errors="replace").splitlines()
    return [line for line in lines if line.startswith(RESULT_PREFIXES)]


def main() -> int:
    """Compare a harness log's results with the golden."""
    if len(sys.argv) != USAGE:
        print(__doc__)
        return USAGE
    actual = results(Path(sys.argv[1]))
    expected = GOLDEN.read_text(encoding="utf-8").splitlines()
    if actual == expected:
        print(f"Harness registration pin passed ({len(actual)} checks).")
        return 0
    missing = [line for line in expected if line not in actual]
    extra = [line for line in actual if line not in expected]
    print("FAIL: harness results differ from the registration pin (order, names or outcomes).")
    for line in missing:
        print("  missing: " + line)
    for line in extra:
        print("  new:     " + line)
    return FAILED


if __name__ == "__main__":
    sys.exit(main())
