#!/usr/bin/env bash
# Run the static checks, build the mod, test the proxy, check the tool reference and the replay tools, and run the
# compatibility harness.
# Runs on macOS, Linux and Windows (Git Bash). Pass RimWorld 1.6's Data/Managed folder, or set
# RimWorldManagedPath; otherwise the platform's default Steam location is used. With RimWorld 1.7 installed on macOS,
# or named in RimWorldGamePath, the harness runs on that game's assemblies (game-harness.sh); otherwise natively on
# Windows and under Mono elsewhere, which needs a real 1.6 folder rather than the reference package.
set -euo pipefail

repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
# shellcheck source=scripts/rimworld-managed.sh
source "$repo/scripts/rimworld-managed.sh"

is_windows() {
    case "$(uname -s)" in
        MINGW* | MSYS* | CYGWIN*) return 0 ;;
        *) return 1 ;;
    esac
}

# Mono can't run the checks that need Unity's native runtime (harness codes U1, U2, U3); accept exactly those.
accept_mono_unity_failures() {
    local log=$1 status=$2
    local harness_failed=1 expected=3 failures unity_failures
    [[ "$status" == "$harness_failed" ]] || return 1
    failures=$(rg -c '^FAIL ' "$log" || true)
    unity_failures=$(rg -c "^FAIL U[0-9]+_[a-z]+_[a-z]+.*TypeInitializationException: The type initializer for 'Verse.Command' threw an exception[.]$" "$log" || true)
    [[ "$failures" == "$expected" && "$unity_failures" == "$expected" ]] || return 1
    printf 'Compatibility checks accepted with the three expected Unity-native failures under Mono.\n'
}

run_harness() {
    local managed=$1
    if rimworld_game_dir >/dev/null 2>&1; then
        RimWorldManagedPath=$managed scripts/game-harness.sh
        return
    fi
    run_harness_on_1_6 "$managed"
}

run_harness_on_1_6() {
    local managed=$1 log status=0
    local exe=tests/CompatibilityRegression/bin/Release/net472/CompatibilityRegression.exe
    if is_windows; then
        "$exe" "$managed" RiMCP/Assemblies/RiMCP.dll
        return
    fi
    log=$(mktemp)
    mono "$exe" "$managed" RiMCP/Assemblies/RiMCP.dll >"$log" 2>&1 || status=$?
    cat -- "$log"
    if [[ "$status" == 0 ]] || accept_mono_unity_failures "$log" "$status"; then
        rm -f -- "$log"
        return 0
    fi
    rm -f -- "$log"
    return "$status"
}

main() {
    local managed
    managed=$(rimworld_managed_dir "${1:-}")
    cd -- "$repo"

    scripts/static-checks.sh "$managed"
    dotnet build RiMCP/Source/RiMCP.csproj -c Release "-p:RimWorldManagedPath=$managed"
    cargo test --locked --manifest-path McpProxy/Cargo.toml
    python3 scripts/tool-reference.py --check
    python3 tests/Replay/check_offline.py
    dotnet build tests/CompatibilityRegression/CompatibilityRegression.csproj -c Release "-p:RimWorldManagedPath=$managed"
    run_harness "$managed"
}

main "$@"
