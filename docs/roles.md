# Role connections

Run one RimMCP stdio proxy per role against the same game instance. The main role controls time, decisions, and saves. Give a maintenance role the reads and mutations needed for its assignment. Start a new client session after changing a proxy's settings.

For the role labels in the table below, the proxy returns role-specific startup guidance. Every role can read `rimcp://guide/getting-started` or open the [getting-started guide](getting-started.md). The host still assigns work and passes results between roles.

## Proxy settings

| Variable | Behavior |
| --- | --- |
| `RIMCP_ROLE` | Optional label carried alongside the MCP client name and proxy session. Use 1–32 ASCII letters, digits, underscores, or hyphens. It is an activity label. |
| `RIMCP_TOOL_GROUPS` | Optional comma-separated group IDs. Valid IDs are `observe`, `diagnostics`, `time`, `administration`, `orders`, `pawnControl`, `decisions`, `gameSettings`, `gameSetup`, and `presentation`. |
| `RIMCP_TOOLS` | Optional comma-separated exact MCP tool names. Use this to give a role just a few tools, including diagnostic reads such as `get_game_log`. |

When both scope variables are present, their tools are combined. Omit an unused variable. Empty and unknown entries stop startup. Unscoped clients keep the original behavior. The proxy lists the intersection of its scope and the mod's enabled tools. If the game is offline, it advertises only its local scope. A direct call outside that scope is refused before any game request. The mod still enforces global access for every forwarded call.

Keep the bridge token and broad proxy configuration in the trusted runner. The local scope is enforced on requests through that proxy. A client with its own bridge credential or access to a broader proxy can use the access available there. Give each role only its assigned MCP connection.

| Role | `RIMCP_TOOL_GROUPS` | `RIMCP_TOOLS` |
| --- | --- | --- |
| Main | `observe,time,administration,decisions,orders,pawnControl,gameSetup` | Omit when groups cover the assignment |
| Steward (`steward`) | Omit | `get_game_context,list_threats,list_work,list_pawns,get_pawn,get_construction,list_production,list_buildings,get_environment,set_work_priorities,set_pawn_assignment,assign_owner` |
| Scribe | Omit | `get_game_context,get_turn_digest,get_events,get_colony_status,get_advance,get_operation,list_saves,get_game_log` |
| Tactician (`tactician`) | Omit | `get_game_context,list_threats,list_pawns,get_pawn,get_map_view,get_map_survey,list_buildings,get_environment,find_things,preview_fight,preview_fire,preview_rescue,list_world,list_caravans,get_caravan_candidates,preview_caravan_draft,preview_caravan_route` |
| Land advisor (`land-advisor`) | Omit | `get_game_context,get_map_survey,get_map_view,get_environment,list_buildings,list_resources,list_zones,find_things,check_placement,place_blueprint`. `place_blueprint` can also submit, so tell the role to keep `preview: true`. |
| Researcher (`researcher`) | Omit | `get_game_context,get_research,search_defs,get_def,get_info,list_mods`. Connect RimSage or a wiki server separately if you use one. |

For scribe sessions with no diagnostics assignment, omit `get_game_log` from the comma-separated list. An exact list avoids enabling other diagnostic commands, including `export_reference`.

Main trades through its `observe` and `orders` groups (`preview_trade`, `commit_trade`), gifts included. No role gets `spawn_test_incident`: it sits in `diagnostics` but stays hidden unless the player turns on **Test incidents** and development mode, and a test session should name it in `RIMCP_TOOLS` on a disposable save only.

Most maintenance roles can work from evidence supplied by main. Give them live reads for specific gaps, and grant mutations for explicitly assigned actions. A scribe that receives a sufficient brief and receipts can work without any game connection. If evidence spans several ticks, record the individual ticks and any gaps while play continues.

Send the steward its first sweep once the colony has shelter and food. Give it current jobs, work flags, schedules, pending work and known blockers, which main can gather with `list_work` (`sweep: true`) and `get_construction`. "Change nothing" is a good answer: a stall is often a missing material and not a priority.

Send a specialist when a specific question comes up, and none while someone is in contact, bleeding or fighting a home fire: the answer would come too late. What each role does is in the [getting-started guide](getting-started.md#keep-the-game-moving), and the [agent kit](../RiMCP/Agents/README.md) has a ready-made file for each one.

Assignments and reports should carry load ID, map ID, and evidence ticks. A role identifies the tick of each consequential observation or action receipt and, when available, its latest context tick and pause state before reporting. Main compares that evidence with current context and intervening actions before using it. Same-tick mutations can occur while paused; a timestamp alone does not establish freshness. Send urgent warnings immediately, and recheck action-specific preconditions. When a load changes, discard earlier evidence; for a report spanning several ticks, give each observation its own tick.

## Connect a client

Use **Connection → Copy MCP config** in the running mod for the command, arguments, URL, and token. Keep the token in private settings or pass it from a trusted local process. The following examples use an absolute path to the native executable, with `RIMCP_URL` and `RIMCP_TOKEN` already in the launching process's environment.

**Codex.** Put the relevant entry in the role session's private MCP configuration. Confirm its MCP tool list before handing it work. Use the active client configuration to disable any other RimMCP connection for that session. [Codex MCP configuration](https://learn.chatgpt.com/docs/extend/mcp?surface=cli)

```toml
[mcp_servers.rimcp]
command = "/absolute/path/to/RiMCP.McpProxy"
env_vars = ["RIMCP_URL", "RIMCP_TOKEN"]

[mcp_servers.rimcp.env]
RIMCP_ROLE = "scribe"
RIMCP_TOOLS = "get_game_context,get_turn_digest,get_events,get_colony_status,get_advance,get_operation,list_saves,get_game_log"
```

**Claude Code.** Save the selected entry in a private MCP JSON file and start the role session with `claude --strict-mcp-config --mcp-config /path/to/role-mcp.json`. Check the connection in `/mcp`. [Claude Code MCP configuration](https://code.claude.com/docs/en/mcp)

```json
{
  "mcpServers": {
    "rimcp": {
      "type": "stdio",
      "command": "/absolute/path/to/RiMCP.McpProxy",
      "env": {
        "RIMCP_URL": "${RIMCP_URL}",
        "RIMCP_TOKEN": "${RIMCP_TOKEN}",
        "RIMCP_ROLE": "scribe",
        "RIMCP_TOOLS": "get_game_context,get_turn_digest,get_events,get_colony_status,get_advance,get_operation,list_saves,get_game_log"
      }
    }
  }
}
```

## Verify a role

1. On a disposable copy, read `get_game_context` first and verify the load ID, map, DLL hash, and proxy version. Inspect the advertised tools for your role. For the scribe, `get_turn_digest` should be listed and `advance_time` and `save_game` should be absent.
2. In a test client, call a known tool outside the proxy scope by exact name. A tool-scope error confirms the proxy refused it. Also test with an allowed group globally disabled in the mod. The tool disappears from discovery and the mod rejects a forwarded call to it.
3. Compare allowed main and steward mutations in RimMCP's in-game **Agent log**. Attribution shows the configured role, MCP client name, and proxy session. Keep a mutation's original `requestId` when retrying it.
4. For each connected role, read `get_game_context` and inspect `data.playMetrics.proxyRole`. It reports the role, successful call count, and original bridge reply bytes for the active load in that proxy process. The sample counts replies that carry a load ID and tick. Use before/after samples from the same process to measure a checkpoint. A restarted proxy starts a new sample.
