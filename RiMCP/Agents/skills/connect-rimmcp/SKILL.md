---
name: connect-rimmcp
description: Connects an MCP client to a running RimWorld game through the RimMCP mod, and finds out why nothing answers. Use when setting RimMCP up, when the rimcp tools are missing, or when calls to them fail or time out.
---

# Connect to RimWorld

## Set it up

1. The player enables **RimMCP Campaign Fork** in RimWorld's mod list and restarts the game. The original RimMCP must be
   off: both use the same port.
2. In **Options → Mod settings → RimMCP → Connection** they click **Copy MCP config**. It holds the command, the address
   and the token. It has the shape most clients use, a `rimcp` entry under `mcpServers`.
3. Add that entry to your client's own MCP settings and keep the name `rimcp`. For Codex, write the same values as TOML
   under `[mcp_servers.rimcp]`. Put it in the user's private settings, never in a file that gets committed or shared, and
   don't repeat the token in chat.
4. Restart the client, or start a new chat, so that it loads the tools.
5. The player turns on RimWorld's **Run in background** option. Without it, calls are refused while another window is in front.
   Suggest the Harmony mod too: without it, agents can't read most of the game's windows.
6. Call `get_game_context`. It says whether the game is at the main menu, in new-game setup, or playing.

## When it doesn't work

| What you see | What to check |
| --- | --- |
| No `rimcp` tools at all | The client hasn't loaded the server. Check the entry, then start a new chat. On macOS and Linux the helper must be executable |
| macOS blocks the helper | It was downloaded with a browser. The player can clear the mark with `xattr -dr com.apple.quarantine "<mod folder>"` |
| Tools are listed but every call fails | RimWorld isn't running, the mod is off, or **Agents on** is off at the top of its settings |
| "Missing or invalid bearer token" | The token changed. Copy the config again |
| Calls time out, or fail with 503 or 504 | **Run in background** is off, or the game is loading, saving or busy |
| "needs the Harmony mod" | The player adds Harmony above RimMCP in the mod list and restarts the game |
| A tool is missing | It is off on the mod's **Access** tab, or `RIMCP_TOOL_GROUPS` or `RIMCP_TOOLS` on this connection leaves it out |
| A tool is refused in Multiplayer | Changes are refused in a Multiplayer session. Reads work |

More: [troubleshooting](https://github.com/silentpickle/rimcp/blob/main/docs/manual.md#troubleshooting).
