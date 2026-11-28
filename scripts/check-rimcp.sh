#!/usr/bin/env bash
# Build the mod, test the proxy, check the tool reference, and run the compatibility harness.
# Runs on macOS, Linux and Windows (Git Bash). Pass RimWorld 1.6's Data/Managed folder, or set
# RimWorldManagedPath; otherwise the platform's default Steam location is used.
set -euo pipefail

steam_managed_dir() {
    case "$(uname -s)" in
        Darwin) printf '%s\n' "$HOME/Library/Application Support/Steam/steamapps/common/RimWorld/RimWorldMac.app/Contents/Resources/Data/Managed" ;;
        Linux) printf '%s\n' "$HOME/.steam/steam/steamapps/common/RimWorld/RimWorldLinux_Data/Managed" ;;
        MINGW* | MSYS* | CYGWIN*) printf '%s\n' "/c/Program Files (x86)/Steam/steamapps/common/RimWorld/RimWorldWin64_Data/Managed" ;;
        *) printf '\n' ;;
    esac
}

is_windows() {
    case "$(uname -s)" in
        MINGW* | MSYS* | CYGWIN*) return 0 ;;
        *) return 1 ;;
    esac
}

# Mono can't run three checks that need Unity's native runtime; accept exactly those.
accept_mono_unity_failures() {
    local log=$1 status=$2
    local harness_failed=1 expected=3 failures unity_failures
    [[ "$status" == "$harness_failed" ]] || return 1
    failures=$(rg -c '^FAIL ' "$log" || true)
    unity_failures=$(rg -c "^FAIL (options and buttons are the game's only when their code is|the audit tables name launching|game buttons and options are refused by the code they compose).*TypeInitializationException: The type initializer for 'Verse.Command' threw an exception[.]$" "$log" || true)
    [[ "$failures" == "$expected" && "$unity_failures" == "$expected" ]] || return 1
    printf 'Compatibility checks accepted with the three expected Unity-native failures under Mono.\n'
}

run_harness() {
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
    local repo managed
    repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
    managed=${1:-${RimWorldManagedPath:-$(steam_managed_dir)}}
    if [[ ! -f "$managed/Assembly-CSharp.dll" ]]; then
        printf 'Usage: %s /path/to/RimWorld-1.6/Data/Managed\n' "$0" >&2
        exit 1
    fi
    managed=$(cd -- "$managed" && pwd)
    cd -- "$repo"

    dotnet build RiMCP/Source/RiMCP.csproj -c Release "-p:RimWorldManagedPath=$managed"
    cargo test --manifest-path McpProxy/Cargo.toml
    python3 scripts/tool-reference.py --check
    dotnet build tests/CompatibilityRegression/CompatibilityRegression.csproj -c Release "-p:RimWorldManagedPath=$managed"
    run_harness "$managed"
}

main "$@"
