# Codebase Review & Recommendations

**Repository:** RimMCP Campaign Fork (`silentpickle.rimcp`, v2.2.0)  
**Date:** 2026-12-29  
**Scope:** C# RimWorld mod (`RiMCP/Source`), shared tool manifest (`Shared/`), Rust stdio MCP helper (`McpProxy/`), offline compatibility & IL scanners (`tests/`), live replay harness, static analysis ratchets (`scripts/`), CI workflows (`.github/`), and shipped agent kit (`RiMCP/Agents/`).

---

## 1. Executive Summary

RimMCP is an unusually well-engineered game-automation codebase (~93.7k lines across C#, Rust, Python, and Bash). Most LLM-to-game bridges suffer from brittle game-rule duplication, unbounded JSON payloads that blow up context windows, main-thread stalls, and untestable Unity coupling. RimMCP systematically solves each of those problems with explicit architectural invariants documented in [`docs/DESIGN.md`](DESIGN.md) and enforced mechanically through build-time code generation and monotonically shrinking quality baselines.

### Codebase Snapshot

| Subsystem | Scale | Primary Responsibility |
| --- | --- | --- |
| **C# Mod (`RiMCP/Source/`)** | 334 `.cs` files (`net472`) | In-game `127.0.0.1` HTTP bridge, frame-budgeted main-thread dispatcher, 10 access-controlled tool groups, read projection/budgeting/delta engine, IMGUI/Harmony generic window reader & clicker, and multi-frame stateful runners. |
| **Shared Manifest (`Shared/ToolManifest.cs`)** | 2,094 lines | Single source of truth for **139 bridge routes** (**133 exposed MCP tools** + internal `/v1/tools`, `/v1/access`, `/v1/agent-log` endpoints), schemas, HTTP bindings, and safety annotations. |
| **Rust MCP Helper (`McpProxy/`)** | ~3.2k lines (9 `.rs` files, 40 unit/golden tests) | Zero-async (`ureq` + `serde_json`) stdio JSON-RPC 2.0 server with 8 worker threads, strict argument validation, live mod-catalog adoption, byte-budget receipt preservation, and role-scoped workflows. |
| **Offline Harness (`tests/CompatibilityRegression/`)** | 109 `.cs` files, **751 checks** | Exercises routing, reads, command refusals, watchers, budgeting, and planners directly against RimWorld 1.6/1.7 assemblies without booting Unity. |
| **1.7 IL Scanner (`tests/GameRuntimeHost/`)** | 10 `.cs` files (.NET) | ECMA-335 metadata scanner verifying every compiled `net472` type/member token, virtual override, reflected `MemberInfo` handle, string lookup, translation key, and enum value against RimWorld 1.7 (.NET 10). |
| **Live Replay Harness (`tests/Replay/`)** | `replay.py` + 23 JSON suites & goldens | End-to-end golden tests executed through the compiled Rust stdio proxy against a live game save. |
| **Quality Ratchets (`scripts/`, `config.toml`)** | Python + Bash + GitHub Actions | Cyclomatic complexity (`soft=15`, `hard=20`, `depth=2`), Roslyn `AnalysisLevel=latest-all`, `cargo clippy` (`pedantic` + `-D warnings`), `ruff` (`ALL`), `mypy --strict`, and `shellcheck --severity=style`. |

**Overall Assessment:** The architecture exhibits strong **module depth** (high capability behind compact, consistent interfaces) and disciplined **seam placement**. The highest-leverage improvements are not rewrites; they are targeted fixes around thread-pool blocking during deferred waits, redundant request-body deserialization, decomposing three large monolith files (`ToolManifest.cs`, `main.rs`, `Program.cs`), finishing the last 7 complexity-baseline outliers, and making live verification portable beyond a single maintainer save and platform.

---

## 2. Architectural Strengths

### 2.1 Single-Source-of-Truth Manifest Seam
[`Shared/ToolManifest.cs`](../Shared/ToolManifest.cs) sits at the seam between the C# mod, the Rust helper, and user documentation:
1. `RiMCP.csproj` compiles it directly and [`BridgeRouter.cs`](../RiMCP/Source/Bridge/BridgeRouter.cs) calls `ToolManifest.Validate(Handlers.Keys)` in its static constructor so route drift fails immediately.
2. [`McpProxy/build.rs`](../McpProxy/build.rs) runs `Manifest/Export.csproj` at Cargo compile time to embed `manifest.json` into the Rust binary, while [`McpProxy/src/arguments.rs`](../McpProxy/src/arguments.rs) (`ag3_schema_sent`) proves every advertised schema property is actually wired to a path, query, or body key.
3. [`McpProxy/src/updates.rs`](../McpProxy/src/updates.rs) dynamically adopts `/v1/tools` whenever `/v1/access` reports a newer mod fingerprint, emitting `notifications/tools/list_changed` so hot-upgraded mod builds work without restarting the client's helper.
4. [`scripts/tool-reference.py`](../scripts/tool-reference.py) generates [`docs/tool-reference.md`](tool-reference.md) and CI enforces `--check`.

### 2.2 "The Game Decides" + Generic IMGUI/Harmony Window Adapter
Rather than maintaining fragile re-implementations of RimWorld's rules, commands drive the game's own designators, float-menu providers, targeters, and dialogs, returning the game's own rejection strings. Where RimWorld and mods expose 150+ custom `Window` subclasses, [`WindowTurns.cs`](../RiMCP/Source/Command/WindowTurns.cs), [`WindowPasses.cs`](../RiMCP/Source/Command/WindowPasses.cs), and [`DrawPatches.cs`](../RiMCP/Source/Command/DrawPatches.cs) form a remarkably deep module:
- Hooks only the target window's cached `innerWindowOnGUICached` delegate during `EventType.Repaint`, restoring it immediately afterward.
- Re-runs the window unseen under `EventType.Ignore` (with a 40-page / 300 ms cap) across scroll positions and simulated hover states to capture labels, tooltips, and controls, then injects a real click/value under `EventType.MouseUp` only after verifying the control layout has not changed.
- Yields immediately when the human player touches the mouse or keyboard (`WindowTurns.PlayerActing()`).

### 2.3 Context-Window & Main-Thread Budgeting
- **Two-tier byte budgets with receipt preservation:** [`ReadReplyBudget.cs`](../RiMCP/Source/Read/ReadReplyBudget.cs) binary-searches whole row counts and drops secondary fields cleanly so JSON is never truncated mid-token. If a reply still exceeds budget, [`McpProxy/src/reply_budget.rs`](../McpProxy/src/reply_budget.rs) strips bulk data while preserving critical mutation receipts (`changed`, `loadId`, `tick`, `operationId`, `runId`, `dialogs`) so agents do not double-submit non-idempotent actions.
- **Content-hashed delta reads:** [`ReadRevisions.cs`](../RiMCP/Source/Read/ReadRevisions.cs) tracks SHA-256 digests per section and row ID across `trackRevision` / `since`, returning compact `listDelta` upserts/removals and refusing to use byte-capped replies as baselines.
- **Frame-budgeted main-thread execution & off-thread analysis:** [`MainThreadDispatcher.cs`](../RiMCP/Source/Bridge/MainThreadDispatcher.cs) processes at least one item and caps bursts at 16 items or 4 ms per frame, while [`DerivedMapLayers.cs`](../RiMCP/Source/Read/Layers/Derived/DerivedMapLayers.cs) snapshots map grids on the main thread and computes connected patches, reachability, and Tarjan articulation regions (`ArticulationRegions`) on a background task via `DeferredReply`.

### 2.4 Multi-Agent & Human-Player Coexistence Guards
- **Stale-save & retry safety:** `GameContext.LoadId` tracks `Game` instances via `WeakReference<Game>` so even reloading the *same* save increments the load ID and rejects stale `expectedLoadId` mutations (`409 Conflict`), while `OperationRunner` retains 1,000 `RequestRecord` fingerprints for safe retries.
- **Concurrent human-edit detection:** [`SetupController.cs`](../RiMCP/Source/Command/SetupController.cs) fingerprints live new-game `Page` state every frame so human clicks increment `revision` with `lastChangeExternal = true` and cleanly halt multi-step setup operations (`interruptedByChange`).
- **Multiplayer & safety boundaries:** Mutations automatically refuse during `Multiplayer.API.MP.IsInMultiplayer`, and `DrawRecorder.Refuses()` prevents agents from reading or clicking RimMCP's own settings UI regardless of what mod hosts the settings window.

### 2.5 Cross-Version Binary Verification (1.6 → 1.7)
Compiling once against RimWorld 1.6 (`net472`) and verifying the exact shipped DLL against RimWorld 1.7 (.NET 10) via [`tests/GameRuntimeHost/MemberScan.cs`](../tests/GameRuntimeHost/MemberScan.cs) — checking metadata tokens, orphaned virtual overrides (`IdleOverrides`), null static `MemberInfo` fields (`EmptyHandles`), string reflection lookups, translation keys, and enum value shifts — is best-in-class defensive engineering for a game mod.

---

## 3. Findings & Recommendations

### Priority 1 — Reliability, Concurrency & Bridge Hardening

#### 1. Avoid blocking .NET `ThreadPool` workers during long `DeferredReply` waits
- **Where:** [`BridgeServer.cs`](../RiMCP/Source/Bridge/BridgeServer.cs#L116-L125) (`ThreadPool.QueueUserWorkItem`) and [`BridgeRuntime.cs`](../RiMCP/Source/Bridge/BridgeRuntime.cs#L104-L122) (`Settle`).
- **Issue:** Every HTTP request occupies a .NET `ThreadPool` worker for its entire lifetime. When a call returns a `DeferredReply` — up to **90 seconds** for `advance_time`, **5 seconds** for `WindowTurns`, or **3 seconds** for `DerivedMapLayers` — `BridgeRuntime.Settle` blocks that pool thread inside a `while (... && !deferred.Done.Wait(250))` loop. Each `McpProxy` process runs `WORKERS = 8` worker threads, and multi-agent setups (`main`, `steward`, `tactician`, `land-advisor`, `researcher`, `scribe`) run multiple proxy processes concurrently. Under concurrent calls or stalled background states, blocked HTTP workers compete for the same Unity/Mono `ThreadPool` used by `Task.Run(Analyze)` in [`DerivedMapLayers.cs`](../RiMCP/Source/Read/Layers/Derived/DerivedMapLayers.cs#L76).
- **Recommendation:**
  - Switch `BridgeRuntime.Settle` + `BridgeServer` to non-blocking waits using `ThreadPool.RegisterWaitForSingleObject(deferred.Done.WaitHandle, ...)` (with a 250 ms periodic check only for `MainThreadAvailable`), writing and closing `HttpListenerContext.Response` in the completion callback so waiting consumes **zero** pool threads.
  - Alternatively, cap concurrent in-flight deferred waiters (e.g., semaphore with `429 TooManyRequests`) or run long-lived `Settle` waits on dedicated lightweight background threads separate from compute `ThreadPool` workers.

#### 2. Parse command JSON bodies once and reject unknown body fields at the bridge seam
- **Where:** [`BridgeRouter.cs`](../RiMCP/Source/Bridge/BridgeRouter.cs#L226-L246) (`IsPreview`), [`BridgeRouter.cs`](../RiMCP/Source/Bridge/BridgeRouter.cs#L371-L382) (`ReadChangeGuard`), and [`CommandCommon.cs`](../RiMCP/Source/Command/CommandCommon.cs#L60-L82) (`CommandUtil.ReadBody<T>`).
- **Issue:**
  1. For any mutating route listed in `PreviewHandlers` (`place-blueprint`, `build-roof`, `place-floor`, `smooth-walls`, `set-operation`, `clear-notifications`), the UTF-8 request body is allocated into a `MemoryStream` and deserialized up to **three times** on the Unity main thread (`IsPreview` → `PreviewBody`, `ReadChangeGuard` → `LoadGuardBody`, handler → command DTO), constructing a fresh `new DataContractJsonSerializer(typeof(T))` each time.
  2. While `McpProxy` rejects unknown arguments via [`arguments.rs`](../McpProxy/src/arguments.rs), `DataContractJsonSerializer` silently drops unknown JSON keys if any caller (test script, custom client, or future helper) talks to the HTTP bridge directly — meaning a mistyped filter or safety flag on a direct HTTP call could silently be ignored.
- **Recommendation:**
  - Cache `DataContractJsonSerializer` instances per `Type` (e.g., `ConcurrentDictionary<Type, DataContractJsonSerializer>`), **or** parse the incoming JSON object once on `BridgeRequest` to extract envelope metadata (`preview`, `expectedLoadId`, `requestId`) in a single pass.
  - Validate top-level JSON body keys against `route.Spec.BodyKeys` (plus `requestId`) inside `ReadChangeGuard`, giving the HTTP bridge the exact same unknown-field protection (`400 BadRequest`) that `McpProxy` enforces on stdio.

#### 3. Add `volatile` synchronization and constant-time comparison to bearer token checks
- **Where:** [`BridgeServer.cs`](../RiMCP/Source/Bridge/BridgeServer.cs#L27-L66) (`token`, `UpdateToken`) and [`BridgeServer.cs`](../RiMCP/Source/Bridge/BridgeServer.cs#L303-L307) (`IsAuthorized`).
- **Issue:** `UpdateToken` mutates `this.token` from the Unity main thread when the player clicks **Regenerate token**, while `IsAuthorized` reads `token` on `ThreadPool` threads without `volatile` or a lock, and compares `"Bearer " + token` using standard short-circuiting `string.op_Equality`. (Cross-origin browser attacks are already well blocked by `127.0.0.1` binding, `IsOriginAllowed`, and the `Authorization` header requiring a CORS preflight that `BridgeServer` never grants, so severity is low.)
- **Recommendation:** Mark `private volatile string token;` (reading it into a local variable once in `IsAuthorized`) and compare UTF-8 bytes in constant time so regenerated tokens become visible immediately across threads without timing side channels.

---

### Priority 2 — Module Depth, Maintainability & Complexity Hotspots

#### 4. Split the three 2,000+ line monolith files along existing domain seams
While average file size across `RiMCP/Source` is ~200 lines, three files concentrate disproportionate churn and static-analyzer noise:

1. **[`Shared/ToolManifest.cs`](../Shared/ToolManifest.cs) (2,094 lines, 23 Roslyn warnings):**
   - Holds `ToolSpec`, `ToolGroups`, `ReadShape`, `ToolManifest.Validate`, and every schema builder for all 139 routes in one file.
   - **Recommendation:** Split `ToolManifest` into `partial class ToolManifest` files grouped by `ToolGroups` (e.g., `Shared/Manifest/ToolManifest.Observe.cs`, `ToolManifest.Orders.cs`, `ToolManifest.Setup.cs`) and include `../../Shared/**/*.cs` in `RiMCP.csproj` and `McpProxy/Manifest/Export.csproj` (plus `cargo::rerun-if-changed=../Shared` in `build.rs`). Locality improves sharply and parallel PRs stop conflicting in one file.
2. **[`McpProxy/src/main.rs`](../McpProxy/src/main.rs) (1,940 lines):**
   - Combines stdio framing and worker orchestration (`serve`, `read_requests`), role prompt templates (`ROLE_WORKFLOWS`), URL/path/selector query encoding (`build_path`, `append_query`, `escape`), HTTP transport (`ureq`), response summarization, and ~760 lines of tests.
   - **Recommendation:** Extract `bridge.rs` (path/query/body encoding + `ureq` transport) and `instructions.rs` (role prompts and guide resource handling), and move integration tests into `McpProxy/src/tests.rs` (parallel to `pins.rs`).
3. **[`tests/CompatibilityRegression/Program.cs`](../tests/CompatibilityRegression/Program.cs) (3,346 lines, 99 Roslyn warnings):**
   - Newer checks live in focused partial files (`StayChecks.cs`, `OwnerChecks.cs`, `AnyWindowChecks.cs`), whereas `Program.cs` still mixes the harness runner/reflection helpers with ~3,000 lines of early domain checks and accounts for nearly a quarter of the entire repo's Roslyn analyzer baseline (including 46 `CA1861` and 20 `CA2322` warnings).
   - **Recommendation:** Extract the early domain checks out of `Program.cs` into `AgentLogChecks.cs`, `DialogChecks.cs`, `HistoryChecks.cs`, and `DispatcherChecks.cs`, leaving `Program.cs` as the ~250-line test runner and assertion core.

#### 5. Eliminate the final 7 functions above the hard complexity limit (`20`) and lock the ratchet
- **Where:** [`scripts/baselines/complexity.json`](../scripts/baselines/complexity.json), [`scripts/complexity.py`](../scripts/complexity.py), and [`docs/backlog.md`](backlog.md#complexity).
- **Current state:** Out of 93.7k lines, only **7 functions** remain above the hard cyclomatic limit of 20:
  - `DecisionCommandService.AcceptQuest` (26, depth 2)
  - `SetupCommandService.SetStartingPawns` (26, depth 2)
  - `GameSettingsCommandService.SetSettings` (25, depth 2)
  - `SetupController.Fingerprint` (24, **depth 9**)
  - `SetupCommandService.CustomDifficulty` (23, depth 3)
  - `SiteSearch.Run` (23, depth 3)
  - `Confirmations.Await` (22, depth 3)
- **Concrete seams to unblock the pins and splits:**
  - **`SetupController.Fingerprint` ([`SetupController.cs:233-295`](../RiMCP/Source/Command/SetupController.cs#L233-L295)):** Replace the 6-branch `if / else if` ladder with a `Dictionary<Type, Action<Page, GameInitData, List<string>>>` table of per-page fingerprinters. Each handler becomes a 5–10 line pure helper with depth ≤ 2, testable offline on constructed `Page` instances.
  - **`GameSettingsCommandService.SetSettings`:** Introduce a small internal persistence seam (e.g., an injectable `Action` for `Prefs.Save` / storyteller apply) so `CompatibilityRegression` can pin all validation and mutation branches offline without touching the machine's real RimWorld `Prefs.xml`.
  - **Locking the gate:** Once those 7 drop to ≤ 20, update `judge_known` in [`scripts/complexity.py`](../scripts/complexity.py#L130-L139) to fail whenever *any* baselined function exceeds `limits.hard`, permanently sealing the ceiling at 20.

#### 6. Adopt C# Nullable Reference Types incrementally (`#nullable enable`)
- **Where:** [`RiMCP/Source/RiMCP.csproj`](../RiMCP/Source/RiMCP.csproj#L8) (`<Nullable>disable</Nullable>`) and [`Shared/ToolManifest.cs`](../Shared/ToolManifest.cs#L1).
- **Issue:** RimWorld's API returns `null` pervasively (`Find.CurrentMap`, `Current.Game`, `Thing.Faction`, `Pawn.Name`, `Pawn.guest`, `Building.PowerComp`). Today null safety relies entirely on reviewer vigilance, whereas [`GameRuntimeHost`](../tests/GameRuntimeHost/MemberScan.cs) already uses nullable annotations cleanly.
- **Recommendation:** Keep `<Nullable>disable</Nullable>` as the project default initially to avoid a flag-day diff, and opt in with `#nullable enable` module-by-module starting at the core seams: `Bridge/`, `Util/`, `Settings/`, and `Shared/`.

---

### Priority 3 — Verification Portability, CI Coverage & Edge-Case Polish

#### 7. Close the CI runtime-harness gap and create a reproducible replay bootstrap
- **Where:** [`.github/workflows/ci.yml`](../.github/workflows/ci.yml) and [`tests/Replay/`](../tests/Replay/).
- **Issue:**
  1. GitHub-hosted CI compiles against `Krafs.RimWorld.Ref` (metadata-only reference assemblies) and therefore **never executes** `CompatibilityRegression` (751 checks) or `GameRuntimeHost` (`MemberScan`).
  2. Live replays in `tests/Replay/` depend on an unshared personal save (`Replay 1.7 - Tedshobrad 628831`) with specific mod/DLC assumptions, and 6 replay cases (`M4_execution_cast`, `M4_execution_twice`, `M4_execution_args`, `M4_start_role`, `M8_satisfied_existing`, `W1A_placement_rectangle`) currently pin early refusal messages rather than their intended functionality (as documented in [`docs/backlog.md`](backlog.md#tests)).
  3. Only macOS Apple Silicon has been tested in a live game (`README.md`).
- **Recommendation:**
  - Add a scripted **fixture-save generator** (e.g., `scripts/make-replay-fixture.py`) that uses RimMCP's own `start_setup` (fixed seed, fixed tile, fixed scenario) + `spawn_test_incident` (executioner, spectator, warm room, blueprints, threats) to deterministically build a disposable test save on *any* contributor's Windows, Linux, or macOS installation.
  - Re-record the 6 early-stopping replay suites once the fixture includes an executioner/spectator and omits `rotation` on doors.

#### 8. Widen proxy `session_id()` to 32 bits and finish shrinking the `mypy` & backlog items
- **Where:** [`McpProxy/src/main.rs`](../McpProxy/src/main.rs#L922-L928), [`RiMCP/Bridge/AgentClients.cs`](../RiMCP/Source/Bridge/AgentClients.cs#L20), and [`pyproject.toml`](../pyproject.toml#L44-L50).
- **Details:**
  - **`session_id()` collision window:** `McpProxy` hashes `std::process::id()` and masks it to 16 bits (`{:04x}` — 65,536 values). When running 6 role-scoped proxies simultaneously across sessions, 16-bit IDs risk occasional collisions in `BridgeServer.recentClients` and the in-game Agent Log. `AgentClients.Describe` already allows up to 8 characters (`Clean(session, 8)`): widening `session_id()` to 8 hex characters (`{:08x}`) seeded from `(pid, SystemTime::now())` is a two-line improvement.
  - **Python typing baseline:** Only 5 standalone scripts remain in `pyproject.toml`'s `mypy` `exclude` list (`cache-game-source.py`, `package-release.py`, `publish-mcp-proxy.py`, `tool-reference.py`, `workshop/artwork/preview.py`). Typing those 5 allows deleting the `exclude` baseline completely.
  - **Known small backlog bugs:** Align `DefReadService.KindForDef` / `KindForType` for modded `ThingDef` subclasses, unify `OwnerCommandService` reply shape with `OwnerRead`, and deduplicate test ID prefixes `R0–R3` and `B1–B4` in `CompatibilityRegression`.

---

## 4. Prioritized Implementation Roadmap

| Phase | Action Item | Effort | Risk | Primary Files Affected |
| --- | --- | --- | --- | --- |
| **Quick Wins (1–2 days)** | Widen `session_id()` to 8 hex chars (`pid` + timestamp) | XS | Low | `McpProxy/src/main.rs` |
| **Quick Wins (1–2 days)** | Make `BridgeServer.token` `volatile` + constant-time token compare | XS | Low | `RiMCP/Source/Bridge/BridgeServer.cs` |
| **Quick Wins (1–2 days)** | Fix `DefReadService` subclass kind mismatch & `assign_owner` DTO shape | S | Low | `DefReadService.cs`, `OwnerCommandService.cs`, `ReadCoreChecks.cs` |
| **Quick Wins (1–2 days)** | Deduplicate `R0–R3` and `B1–B4` test codes; type remaining 5 Python scripts | S | Low | `tests/CompatibilityRegression/*.cs`, `scripts/*.py`, `pyproject.toml` |
| **Medium-Term (3–5 days)** | Single-pass command body parsing + bridge-level unknown-key refusal | S | Low | `BridgeRouter.cs`, `CommandCommon.cs` |
| **Medium-Term (3–5 days)** | Non-blocking `DeferredReply` waits in `BridgeRuntime.Settle` / `BridgeServer` | M | Medium | `BridgeRuntime.cs`, `BridgeServer.cs` |
| **Medium-Term (3–5 days)** | Split `ToolManifest.cs`, `McpProxy/src/main.rs`, and `Program.cs` along domain seams | M | Low | `Shared/`, `McpProxy/src/`, `tests/CompatibilityRegression/` |
| **Medium-Term (3–5 days)** | Refactor final 7 functions > complexity 20 and enforce hard cap in `complexity.py` | M | Low | `SetupController.cs`, `GameSettingsCommandService.cs`, `DecisionCommandService.cs`, `scripts/complexity.py` |
| **Strategic (1–2 weeks)** | Scripted deterministic fixture-save generator + fix 6 early-stopping replay suites | M | Low | `tests/Replay/`, `scripts/` |
| **Strategic (1–2 weeks)** | Incremental `#nullable enable` across `Bridge/`, `Util/`, `Settings/`, and `Shared/` | M | Low | `RiMCP/Source/`, `Shared/` |
