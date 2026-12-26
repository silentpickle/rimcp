#!/usr/bin/env bash
# Every static analysis check. scripts/check-rimcp.sh, the gate, runs it first; the pre-commit hook
# (.githooks/pre-commit) runs it as advice and commits anyway. Pass RimWorld 1.6's Data/Managed folder, or set RimWorldManagedPath, for the C# analyzer ratchet.
set -euo pipefail

repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
# shellcheck source=scripts/rimworld-managed.sh
source "$repo/scripts/rimworld-managed.sh"

shell_scripts() {
    git ls-files '*.sh' .githooks RiMCP/Tools/McpProxy/rimcp-proxy
}

main() {
    local managed
    managed=$(rimworld_managed_dir "${1:-}")
    cd -- "$repo"

    uv run --locked scripts/complexity.py
    uv run --locked ruff format --check .
    uv run --locked ruff check .
    uv run --locked mypy
    shell_scripts | xargs shellcheck --severity=style --external-sources
    cargo fmt --manifest-path McpProxy/Cargo.toml --check
    cargo clippy --locked --manifest-path McpProxy/Cargo.toml --all-targets -- -D warnings
    uv run --locked scripts/analyzers.py "$managed"
}

main "$@"
