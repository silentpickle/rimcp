# Fork it, change it, send it back

RimMCP is MIT licensed. You can fork it, change it and publish your version, on the Workshop too. This is how to do that
without stepping on anyone's toes, and how to send a change back here.

## Make your own fork

1. **Fork** <https://github.com/silentpickle/rimcp/fork>, then clone your copy.
2. **Build it** once unchanged, as in [Building from source](../README.md#building-from-source), so you know your setup
   works.
3. **Give it its own identity** before you publish it. RimWorld and Steam tell mods apart by these:

   | What | Where |
   | --- | --- |
   | Package ID, name and author | `packageId`, `name` and `author` in [`RiMCP/About/About.xml`](../RiMCP/About/About.xml) |
   | Workshop item | Delete `RiMCP/About/PublishedFileId.txt` if it is there. The first upload writes your own |
   | Folder name | Players' copies go in a `RiMCP` folder, as the original's do. `package-release.py` sets it |
   | Links | `url` and the description in `About.xml`, [`workshop/description.bbcode`](../workshop/description.bbcode), the README, and the guide links in [`getting-started.md`](getting-started.md) |
   | Agent kit | The names and links in [`plugin.json`](../RiMCP/Agents/.claude-plugin/plugin.json), [`marketplace.json`](../.claude-plugin/marketplace.json) and the kit's own texts, with the `/plugin` lines in the README and the Workshop text |
   | Harmony IDs | `silentpickle.rimcp...` in [`DrawPatches.cs`](../RiMCP/Source/Command/DrawPatches.cs) and [`EffectCapture.cs`](../RiMCP/Source/Read/Effects/EffectCapture.cs) |
   | Picture | [`workshop/artwork/preview.py`](../workshop/artwork/preview.py) draws "Campaign Fork" on it |
   | Zip name | `RimMCP-Campaign-Fork` in [`package-release.py`](../scripts/package-release.py) |

   `rg -n --hidden 'silentpickle|Campaign Fork'` finds what is left.

4. **Keep the license.** [`LICENSE`](../LICENSE) names rakanssh, who wrote the original, and silentpickle. Add your own line
   and leave theirs. A credit in your Workshop text is good manners too.
5. **Keep Ludeon's disclaimer** in your README and Workshop text, and keep the mod free. Their [EULA](https://rimworldgame.com/eula/) asks
   for both.
6. **Tell players to enable only one.** Every fork listens on the same port, so two at once compete for it.
7. **Release it:** [distribution.md](distribution.md).

To follow this fork, add it as a remote: `git remote add upstream https://github.com/silentpickle/rimcp.git`. The original
is <https://github.com/rakanssh/rimcp>.

## Send a change back

Bug reports and pull requests are welcome. For something large, open an issue first.

**A bug report** needs the RimMCP version, the RimWorld version, your other mods, what the agent called and what came back.
The **Agent log** in game shows the calls, and `get_game_context` gives the versions. Leave your token out.

**A pull request:**

1. Branch from `main`. One change per pull request.
2. Follow the rules in [AGENTS.md](../AGENTS.md#rules). They are the same for people and agents.
3. Add a check for what you changed, and a line under **Unreleased** in the [changelog](../CHANGELOG.md).
4. Run `scripts/check-rimcp.sh`. If you can't run all of it, say which parts you ran.
5. Say whether you tried it in a live game, on which version, and what you saw.

Using an agent to write the change is fine. Say so, and read it before you send it.

**No game of your own to test with?** Changes to the docs and the [agent kit](../RiMCP/Agents/README.md) need none.

The [backlog](backlog.md) lists known problems and small jobs.
