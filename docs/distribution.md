# Releasing

How a version of RimMCP Campaign Fork gets to players, and what has and hasn't been tried.

## Identity

The fork is its own mod: package ID `silentpickle.rimcp`, name **RimMCP Campaign Fork**, author silentpickle. The original
is `rakanssh.rimcp`, credited in the README, `About.xml`, the Workshop text and `LICENSE`. Both use the same port, so only
one can be on. Never upload over the original's Workshop item (3809698070).

## Make a release

1. **Set the version** in all four places. The packager stops if they don't match.
   - `modVersion` in `RiMCP/About/About.xml`
   - `version` in `McpProxy/Cargo.toml`, then `cargo update --manifest-path McpProxy/Cargo.toml -p rimcp-proxy` for the
     lock file
   - `version` in `RiMCP/Agents/.claude-plugin/plugin.json`
   - a dated heading in `CHANGELOG.md`

   Then run `python3 scripts/tool-reference.py`.
2. **Check it:** `scripts/check-rimcp.sh`, and the [live checks](verification.md) for what changed.
3. **Build the four helpers** from the commit you will release. In a new fork, turn Actions on in its **Actions** tab first.

   ```sh
   gh workflow run "Build MCP helpers" --ref <branch>
   gh run download <run id> --dir helpers
   ```

   Unzip each `<platform>.zip` into one folder, so that it holds `win-x64/`, `linux-x64/`, `osx-x64/` and `osx-arm64/`.
4. **Build the DLL:** `dotnet build RiMCP/Source/RiMCP.csproj -c Release -p:RimWorldManagedPath=...`.
5. **Package it:** `python3 scripts/package-release.py --proxy-root <that folder> --output-dir <new folder>`. It writes the
   mod folder, the zip and its SHA-256.
6. **Merge to `main` first,** and check the links there. The Workshop text and the plugin install both read `main`.
7. **GitHub:** tag the commit `v<version>`, and attach the zip and its `.sha256` to the release.
8. **Workshop:** the next section.

## Before the first Workshop upload

- **Ludeon's rules** ([EULA](https://rimworldgame.com/eula/), "Mods" and "Things you create"): the mod stays free, holds no ads and
  no request for donations, and shows Ludeon's disclaimer. The README, `About.xml` and the Workshop text have it word for word,
  so keep it there.
- **Rights:** Steam asks the uploader to have the rights to everything in the item. The MIT license gives them for rakanssh's
  part, as long as `LICENSE` ships with the mod. The packager puts it in.
- **AI:** Steam's AI disclosure is part of the survey for games, and says nothing about Workshop items. The Workshop text has a
  short **Made with AI** section all the same. Nexus Mods and some RimWorld communities do require one.
- **Pictures:** `About/Preview.png` is the thumbnail and must be under 1 MB. Add screenshots by hand on the item's page.

## Upload to the Workshop

RimWorld uploads the mod itself, from the Steam account that is signed in. That account must own the item to update it.

1. Save the colony and quit. Put the packaged `RiMCP` folder in the `Mods` folder in place of the installed copy, under the
   folder name you already use, and keep the old copy somewhere outside `Mods`.
2. Start RimWorld through Steam and turn on **Development mode** in the options.
3. In **Mods**, select **RimMCP Campaign Fork**, open its menu and choose **Upload to Steam Workshop** (**Update on Steam
   Workshop** once it exists). Confirm that you wrote it. Steam then opens the item's page.
4. **The first time only,** on the Steam page:
   - accept the Workshop agreement if Steam asks;
   - paste [`workshop/description.bbcode`](../workshop/description.bbcode) as the description. The game sends the plain text
     from `About.xml`, and only on the first upload;
   - set the visibility to Public.
5. **After the first upload,** the game has written `About/PublishedFileId.txt` in the installed copy. Copy it to
   `RiMCP/About/` and commit it. Without it the next upload makes a second item. Then put the item's link in the README's
   install section, which says the mod isn't on the Workshop yet, and make it the repository's website on GitHub.
6. Write the change note on the item's **Change Notes** tab.

Later uploads change the files, title, preview and tags. Edit the description on Steam by hand.

## What has been tried

| What | State |
| --- | --- |
| Playing, macOS on Apple silicon, RimWorld 1.7 | Tried, at length |
| The harness on RimWorld 1.7's code | Passes, on macOS |
| Helpers for all four platforms | Built and tested by GitHub on each platform. Only the Apple silicon one has played a game |
| Installing from the zip on a clean machine | **Not tried**, on any platform |
| `check-rimcp.sh` on Linux and Windows (Git Bash) | **Not tried.** Linux runs the harness under Mono. On Windows the three checks that need Unity may fail |
| Notarized macOS helpers | **None.** The repository has no `APPLE_*` secrets, so the helpers have an ad hoc signature. That is enough for a Steam download. A zip from a browser needs the `xattr` step in the [README](../README.md#install-this-fork) |

## Good to know

- **Saves from before 2.0.0** list `rakanssh.rimcp`, so RimWorld asks about the mod mismatch when it loads them. Saving once
  clears it. Settings carry over, because RimWorld names the settings file after the mod's folder. A Workshop copy is in
  another folder, so somebody who moves to it from a local copy starts with fresh settings and a new token.
- **Turn off the local copy** when you test the Workshop one. RimWorld lists both under the same package ID.
