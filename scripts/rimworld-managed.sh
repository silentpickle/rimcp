#!/usr/bin/env bash
# Sourced by the check scripts: rimworld_managed_dir prints RimWorld 1.6's Data/Managed folder from its first
# argument, else RimWorldManagedPath, else the platform's default Steam location. rimworld_game_dir prints the
# installed RimWorld 1.7's folder from RimWorldGamePath, else Steam's on macOS.
set -euo pipefail

steam_managed_dir() {
    case "$(uname -s)" in
        Darwin) printf '%s\n' "$HOME/Library/Application Support/Steam/steamapps/common/RimWorld/RimWorldMac.app/Contents/Resources/Data/Managed" ;;
        Linux) printf '%s\n' "$HOME/.steam/steam/steamapps/common/RimWorld/RimWorldLinux_Data/Managed" ;;
        MINGW* | MSYS* | CYGWIN*) printf '%s\n' "/c/Program Files (x86)/Steam/steamapps/common/RimWorld/RimWorldWin64_Data/Managed" ;;
        *) printf '\n' ;;
    esac
}

rimworld_managed_dir() {
    local managed=${1:-${RimWorldManagedPath:-$(steam_managed_dir)}}
    if [[ ! -f "$managed/Assembly-CSharp.dll" ]]; then
        printf 'Pass RimWorld 1.6 Data/Managed as an argument or set RimWorldManagedPath (looked in: %s)\n' "$managed" >&2
        return 1
    fi
    (cd -- "$managed" && pwd)
}

rimworld_game_dir() {
    local game=${RimWorldGamePath:-$HOME/Library/Application Support/Steam/steamapps/common/RimWorld/RimWorld.app/Contents/MacOS}
    if [[ ! -f "$game/RimWorld.runtimeconfig.json" ]]; then
        printf 'Set RimWorldGamePath to the RimWorld 1.7 folder with Assembly-CSharp.dll (looked in: %s)\n' "$game" >&2
        return 1
    fi
    (cd -- "$game" && pwd)
}
