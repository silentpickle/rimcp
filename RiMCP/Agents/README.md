# RimMCP agent kit

Ready-made instructions for the agent that plays your colony, and for five helpers it can send out. They come with the
mod, in its `Agents` folder, and are also at <https://github.com/silentpickle/rimcp/tree/main/RiMCP/Agents>.

You don't need any of this to start. Any MCP client that has the RimMCP connection gets a short guide from the mod
itself. The kit is for longer games, where it helps to keep notes and to hand questions to a second agent.

| File | What it is |
| --- | --- |
| [AGENTS.md](AGENTS.md) | The rules of play, for any client |
| [skills/play-rimworld](skills/play-rimworld/SKILL.md) | How to start, resume, check on and stop a colony |
| [skills/connect-rimmcp](skills/connect-rimmcp/SKILL.md) | How to connect a client, and what to check when nothing answers |
| [agents/steward.md](agents/steward.md) | Keeps work, schedules and beds matched to the people |
| [agents/tactician.md](agents/tactician.md) | Plans a fight, a fire, a triage or an assault. Gives no orders |
| [agents/land-advisor.md](agents/land-advisor.md) | Compares building sites and returns a checked plan |
| [agents/researcher.md](agents/researcher.md) | Answers one question about how the game works |
| [agents/scribe.md](agents/scribe.md) | Writes the colony's diary and the notes for the next session |

## Connect first

In RimWorld, open **Options → Mod settings → RimMCP → Connection** and click **Copy MCP config**. Add it to your client,
or paste it to your agent and ask it to add it. Keep the server's name, `rimcp`: the agents' tool lists use it. The
config holds a token, so keep it out of anything you share or commit.

## Claude Code

```text
/plugin marketplace add silentpickle/rimcp
/plugin install rimmcp@rimmcp
```

To use the copy that came with the mod instead, start Claude Code with `claude --plugin-dir "<mod folder>/Agents"`.

Then ask it to play, for example "Play my RimWorld colony", or type `/rimmcp:play-rimworld`. The helpers show up as
`rimmcp:steward`, `rimmcp:tactician` and so on.

## Codex and other clients

Make a folder for the colony and copy `AGENTS.md`, `agents` and `skills` into it. Start your client there. Codex and most
others read `AGENTS.md` by themselves, and it names the other files.

A client that can't limit an agent's tools can limit the connection: give each role its own proxy, as in
[Role connections](https://github.com/silentpickle/rimcp/blob/main/docs/roles.md).

## Change it

These are plain text files. Copy them into your own folder and edit them there, because an update of the mod or the
plugin replaces the originals. Better wording is welcome as a pull request:
[how to contribute](https://github.com/silentpickle/rimcp/blob/main/docs/CONTRIBUTING.md).
