#!/usr/bin/env bash
# Claude Code PostToolUse hook: after an agent edits a C# or Rust file, run the complexity ratchet and tell the
# agent at once if the edit broke it (exit 2 feeds stderr back to the agent). Warnings are passed along as context.
# It never blocks a commit; the owner runs scripts/check-rimcp.sh before landing work.
set -euo pipefail

BROKEN=2
input=$(cat)
file=$(printf '%s' "$input" | python3 -c 'import json, sys; print(json.load(sys.stdin).get("tool_input", {}).get("file_path", ""))')
case "$file" in
    *.cs | *.rs) ;;
    *) exit 0 ;;
esac

root=${CLAUDE_PROJECT_DIR:-$(git -C "$(dirname "$file")" rev-parse --show-toplevel)}
cd "$root"
if ! report=$(uv run --quiet --locked scripts/complexity.py 2>&1); then
    printf 'The complexity ratchet fails after this edit (limits in config.toml [complexity]):\n%s\n' "$report" >&2
    printf 'Split the function into smaller ones. Do not raise its baseline entry.\n' >&2
    exit "$BROKEN"
fi
warnings=$(printf '%s\n' "$report" | rg '^warning: ' || true)
if [[ -n "$warnings" ]]; then
    printf '%s' "$warnings" | python3 -c 'import json, sys; print(json.dumps({"hookSpecificOutput": {"hookEventName": "PostToolUse", "additionalContext": "Complexity warnings after this edit:\n" + sys.stdin.read()}}))'
fi
