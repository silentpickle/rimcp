# Working on RimMCP

For an agent changing this repository. To play the game with RimMCP, read [the agent kit](RiMCP/Agents/README.md) instead.

## Map

| Path | Holds |
| --- | --- |
| `RiMCP/` | The mod as it is installed. `Source/` is the C# bridge: `Bridge/` serves HTTP, `Read/` answers reads, `Command/` gives orders |
| `RiMCP/Agents/` | The agent kit that ships in the mod and is the Claude Code plugin |
| `McpProxy/` | The Rust helper that MCP clients start |
| `Shared/` | The tool manifest, which the mod and the helper are both built from. `ToolManifest.cs` lists every tool: name, description, route. `Manifest/` holds their parameters, one file per access group |
| `tests/CompatibilityRegression/` | Checks that run on the game's own code, without starting the game |
| `tests/Replay/` | Recorded calls to a running game, for live checks |
| `docs/` | [Manual](docs/manual.md), [design](docs/DESIGN.md), [verification](docs/verification.md), [backlog](docs/backlog.md) |

## Rules

- **Read [DESIGN.md](docs/DESIGN.md) before you change how something works,** and edit its section in the same commit when
  a decision changes. Reasons go there, not in code comments.
- **Only what a player can see.** No read gives away fogged cells or hidden things.
- **The game decides.** An order goes through the game's own designator, menu option or dialog, with its own checks and its
  own refusal text. Don't write a second copy of a rule.
- **A new or changed tool** touches the manifest, the [bridge router](RiMCP/Source/Bridge/BridgeRouter.cs), a check in the
  harness, the [manual](docs/manual.md), the README's tool table and the [changelog](CHANGELOG.md). Then run
  `python3 scripts/tool-reference.py`, which writes `docs/tool-reference.md`. Don't edit that file by hand.
- **`docs/getting-started.md` is compiled into the helper** and sent to every client. Keep it short, and rebuild the helper
  after changing it.
- **Small functions:** complexity under 15, never over 20, nesting at most 2. Named constants for numbers. Limits are in
  `config.toml`, and the baselines in `scripts/baselines/` only go down.
- **Never use the original's identity.** This fork is `silentpickle.rimcp`. The original's package ID and Workshop item
  belong to rakanssh.
- Never commit game files, a bridge token, or a client config that holds one.

## Check

Building needs RimWorld 1.6's reference assemblies: [Building from source](README.md#building-from-source).

```sh
scripts/check-rimcp.sh /path/to/RimWorld-1.6/Data/Managed   # everything; run it before you hand work over
scripts/static-checks.sh /path/to/RimWorld-1.6/Data/Managed # the static checks alone
cargo test --locked --manifest-path McpProxy/Cargo.toml     # the helper alone
python3 scripts/tool-reference.py --check                   # is the tool reference current?
```

A green run doesn't show that a tool works in a live game. Follow
[Verifying a build](docs/verification.md) on a throwaway save, never on somebody's colony, and say what you didn't run.
Installing a build needs a game restart: save first, and ask before you close somebody's game.

Releases: [distribution.md](docs/distribution.md).
