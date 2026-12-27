#!/usr/bin/env bash
# Check the mod against the installed RimWorld 1.7's own assemblies, without starting the game: the compatibility harness,
# then that every game member the mod uses is still there.
# It builds the mod and the harness of one checkout (this one, or the one passed) against the RimWorld 1.6 references
# in RimWorldManagedPath, and runs them in tests/GameRuntimeHost. Nothing is written to the game's folder.
#   scripts/game-harness.sh [checkout]
# RimWorldGamePath names the folder with the game's Assembly-CSharp.dll when it isn't Steam's on macOS.
set -euo pipefail

repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
# shellcheck source=scripts/rimworld-managed.sh
source "$repo/scripts/rimworld-managed.sh"

host=$repo/tests/GameRuntimeHost
expected=$host/expected-failures.txt

# The names of the failed checks in a log, up to their first colon.
failed_checks() {
    sed -n -E 's/^FAIL ([^:]*):.*/\1/p' "$1" | sort
}

expected_checks() {
    awk -F '\t' '!/^(#|$)/ { print $1 }' "$expected" | sort
}

# Every failure must be on the list, every check on the list must fail, and the run must have reached its last line.
judge() {
    local log=$1 surprises gone
    rg -q '^[0-9]+ passed; [0-9]+ failed[.]$' "$log" || { printf 'The harness stopped before its end.\n' >&2; return 1; }
    surprises=$(comm -23 <(failed_checks "$log") <(expected_checks))
    gone=$(comm -13 <(failed_checks "$log") <(expected_checks))
    [[ -z "$surprises" ]] || printf 'Failed unexpectedly:\n%s\n' "$surprises" >&2
    [[ -z "$gone" ]] || printf 'Listed in %s but passed:\n%s\n' "$expected" "$gone" >&2
    [[ -z "$surprises$gone" ]]
}

main() {
    local checkout=${1:-$repo} game managed mod log home verdict=0
    checkout=$(cd -- "$checkout" && pwd)
    game=$(rimworld_game_dir)
    managed=$(rimworld_managed_dir "")
    dotnet build "$host/GameRuntimeHost.csproj" -c Release
    dotnet build "$checkout/RiMCP/Source/RiMCP.csproj" -c Release "-p:RimWorldManagedPath=$managed"
    dotnet build "$checkout/tests/CompatibilityRegression/CompatibilityRegression.csproj" -c Release "-p:RimWorldManagedPath=$managed"

    mod=$checkout/RiMCP/Assemblies/RiMCP.dll
    log=$(mktemp)
    # The game keeps its options and saves under HOME; an empty one keeps a check away from the player's.
    home=$(mktemp -d)
    HOME=$home dotnet "$host/bin/Release/GameRuntimeHost.dll" checks "$game" "$mod" \
        "$checkout/tests/CompatibilityRegression/bin/Release/net472/CompatibilityRegression.exe" >"$log" 2>&1 || true
    cat -- "$log"
    judge "$log" || verdict=$?
    # Last, so a missing member is what the output ends with.
    HOME=$home dotnet "$host/bin/Release/GameRuntimeHost.dll" members "$game" "$mod" "$managed" || verdict=$?
    rm -rf -- "$log" "$home"
    return "$verdict"
}

main "$@"
