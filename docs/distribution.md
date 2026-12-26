# Distribution notes

Where a newcomer gets RimMCP Campaign Fork today, what has and hasn't been tested, and what to change
before calling it easy to install. Written November 28, 2026, at version 2.0.0.

## Where things are

| Need | Where |
| --- | --- |
| Install from source | [README: Install this fork](../README.md#install-this-fork) |
| Build requirements and commands | [README: Building from source](../README.md#building-from-source) |
| Connect a client and set access | [README: Using the mod](../README.md#using-the-mod) |
| How the tools work | [Usage manual](manual.md), [tool reference](tool-reference.md), [getting started](getting-started.md) |
| Check a build | [`scripts/check-rimcp.sh`](../scripts/check-rimcp.sh), [verification guide](verification.md) |
| Build the proxy for one platform | [`scripts/publish-mcp-proxy.py`](../scripts/publish-mcp-proxy.py) |
| Build the proxy for all four platforms | The **Build MCP helpers** workflow ([`sign-macos-proxy.yml`](../.github/workflows/sign-macos-proxy.yml)), run by hand |
| Package a release zip | [`scripts/package-release.py`](../scripts/package-release.py), from the four helpers |
| Workshop text and art | [`workshop/`](../workshop/README.md) |

## Identity

The fork is its own mod: package ID `silentpickle.rimcp`, name **RimMCP Campaign Fork**, author
silentpickle. The original is `rakanssh.rimcp` by rakan, credited in the README, `About.xml`, the
Workshop text and `LICENSE`. The two are the same bridge on the same port, so only one should be
enabled. The fork has no Workshop item; the original's Workshop ID file was removed so an upload
can't touch the original's listing.

## Status

| What | State |
| --- | --- |
| Prebuilt release | None. Newcomers must build from source, which needs the .NET 8 SDK, Rust, a C toolchain and Python 3. |
| Workshop item | None. |
| Install steps on a clean machine | **Not tested.** They were written from the working macOS setup. The Windows and Linux Mods paths follow the standard Steam layout and have not been tried. |
| `check-rimcp.sh` on macOS | Tested. |
| `check-rimcp.sh` on Linux and Windows (Git Bash) | **Not tested.** Linux runs the harness under Mono like macOS. Windows runs it natively and doesn't accept the three Mono-only failures; whether those three checks pass on Windows without Unity is unknown. |
| CI | Not enabled on this fork. The workflow builds the mod against the Krafs reference package and tests the proxy. |
| macOS helper signing | The fork repo has none of the `APPLE_*` secrets the helper workflow uses, so it can't sign or notarize macOS helpers yet. |

## Things to change

1. **Try the install on a clean machine** for each platform: a new user account or VM with only
   Steam and RimWorld. Follow [Install this fork](../README.md#install-this-fork) word for word and
   fix what breaks. Remove the "not tested" note from the README when each platform passes.
2. **Run `check-rimcp.sh` on Linux and on Windows Git Bash.** On Windows, `python3` may be
   `python`, and `rg` and `mono` aren't needed. If the three Unity-dependent checks fail there too,
   accept them the same way the Mono path does.
3. **Publish a GitHub release** so nobody has to build:
   - add the Apple signing secrets to the repo, or build the macOS helpers locally with
     [`scripts/sign-macos-proxy.sh`](../scripts/sign-macos-proxy.sh);
   - run **Build MCP helpers** and download the four helper artifacts;
   - run `scripts/package-release.py --proxy-root <helpers>`, which writes
     `RimMCP-Campaign-Fork-v<version>.zip` and its SHA-256;
   - attach both to a `v<version>` release and change step 1 of the install to "download the zip".
4. **Upload to the Workshop** as a new item. Commit the `RiMCP/About/PublishedFileId.txt` the first
   upload writes, and never reuse the original's ID (3809698070).
5. **Saves from before 2.0.0** list `rakanssh.rimcp`, so RimWorld asks about the mod mismatch when
   loading them. Saving once under 2.0.0 clears it. Settings carry over, because RimWorld names the
   settings file after the mod's folder, not its package ID.
