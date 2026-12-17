# V3 inline TUI experiment

> **Historical prototype record — superseded for current behavior.** This is the pre-release experiment, not the V3.0.0 console contract. Intermediate queue limits, test counts and unported components are dated evidence; Q26 removed queued execution. See [Reader Console](../guides/reader-console.md), [product boundary ADR](../adr/0010-v3-tui-product-boundary.md) and [current status](../status.md).

Status: framework checkpoint; experimental, not a replacement CLI contract.
Branch feature/v3-tui. The original CLI and frozen SDK remain unchanged.
The default Rust frontend uses the extracted Grok inline renderer, TextArea,
ListPane and picker components; the C# child communicates over protocol-v2 NDJSON.
Simulation and a limited SDK connection/inventory mode are implemented. The
current SDK host is deliberately temporary and is not full CLI parity.
Inventory is aggregated in the C# host before publication (200 ms snapshots).
Native scrollback is retained; mouse capture is conditional on active UI.
The iterations below are historical evidence, not the current feature list.

## Run (PowerShell, repository root)

    dotnet build src/LlrpCli.Host/LlrpCli.Host.csproj
    cargo run --manifest-path src/LlrpCli.Tui/Cargo.toml -- src/LlrpCli.Host/bin/Debug/net10.0/LlrpCli.Host.dll

Try inventory start, monitor frames, status, inventory stop, monitor none, exit.
Type while frames arrive. Check terminal scrollback and resize manually.

## Initial experiment gates (historical)
- Compare Grok xai-ratatui-inline dependency closure; no Grok source copied yet.
- Validate terminal scrollback, narrow widths, Unicode, paste, exit and panic recovery.
- Add loss policy and request cancellation/timeout, graceful real-host shutdown,
  IPC tests, command history redaction, bounded display history and frame logging.
- Integrate command catalog and handlers only after next/v3 changes are committed.
- No changes to the original worktree or solution.

## Initial local verification (historical)
- Worktree base 95d4f2dc30380be3f8701ea4029042bb5680ffc7.
- Upstream reference: xai-org/grok-build at 2bdd1d6a6369de0e8c68132ea4539e9abd9e14a8 (Apache-2.0); sparse checkout outside this worktree. Its xai-ratatui-inline production dependencies are anstyle-parse 0.2, crossterm 0.28, ratatui 0.29, unicode-width 0.2. No Grok code imported into this prototype.
- .NET 10.0.401: Host build succeeded with zero warnings/errors; request/response and async inventory/frame IPC smoke passed.
- Rust compilation and interactive terminal acceptance are not yet verified.

## Renderer extraction
Rust toolchain now lives at F:\Tools\RustToolchain (1.96.0); no persistent PATH changes.
The pinned Grok renderer is isolated under src/LlrpCli.Tui/vendor/xai-ratatui-inline.
See UPSTREAM.md there for the precise local modifications, source revision and licenses.
The original Frame conversion relies on transmute between Rust-layout structs;
the experimental fork replaces it with a safe frame type and forbids unsafe code.
The upstream resize_purge_rerender function clears all native history and must not
be invoked by the LLRP front end. It is retained for source comparison only.
The extracted Grok renderer is now enabled by default; the standard Ratatui backend remains available with --no-default-features.
Use tools/Test-InlineTui.ps1 -Vendor to build and test both candidates on Windows.

## Verification of the integrated prototype
- Rust baseline: first compile and completion test passed.
- Extracted xai-ratatui-inline: 67 upstream unit tests passed (standalone
  src tests; upstream external differential tests and benches not imported).
- Default Grok renderer and stock Ratatui variant: 2/2 application tests each.
- Default debug executable built successfully with Cargo offline.
- Windows ConPTY smoke test: 11 assertions passed. Simulated inventory,
  frame stream, command completion during async output, resize and exit.
  Transcript contained neither alternate-screen entry nor scrollback erase.
- This is a simulated prototype; real reader/SDK integration and human visual
  terminal acceptance remain pending. The original CLI is unchanged.

## Reproduce on Windows
Run tools/Test-InlineTui.ps1 -Vendor to compile/test both renderers and Host.
With pywinpty already installed, run python tools/Test-InlineTuiPty.py.
To try the actual UI from the repository root:
    .\src\LlrpCli.Tui\target\debug\llrp-tui.exe .\src\LlrpCli.Host\bin\Debug\net10.0\LlrpCli.Host.dll
## Interaction iteration 2
- Grok completion dropdown source reviewed (six visible rows, centered selected row, descriptions). Local implementation uses the same interaction principles, not copied pager code.
- Existing tui-textarea retained: the upstream xai-ratatui-textarea also depends on ratatui-core, textwrap and tui-scrollbar; evaluate separately before replacing.
- Host now sends completion hints, monitor state, cancellable diagnostic and multiline simulated frame detail. The IPC additions are experimental, not the public CLI JSON contract.
- Dynamic inline viewport grows and shrinks with completion rows; bounded in-memory history restores drafts. Ctrl+C cancels draft, diagnostic or frame monitor in that order, without stopping inventory. Exit waits for correlated host acknowledgement.
- Host build: 0 warnings/errors. Both renderer variants: 5/5 application tests each. Windows ConPTY: 19 checks passed, including fresh status response after cancel, multiline frame, monitor-only cancel and exit acknowledgement. Prior 67 renderer tests unchanged.
- Real hardware integration deferred: next/v3 still has uncommitted CLI/SDK changes. Mouse capture, visual verification in Windows Terminal, long-input/wrapping edge cases, IPC limits and full cross-platform acceptance remain pending.

## Interaction iteration 3
- Simulated C# Host now emits a bounded top-five EPC sample with antenna, reads and RSSI in the existing 200 ms inventory snapshot. No per-tag IPC events; figures are synthetic and not hardware measurements.
- Rust validates tag rows and dynamically allocates an optional telemetry table above the editor; F2 toggles it. Completion/input take priority over table rows when space is limited.
- Host build succeeded, zero warnings/errors. Default and stock renderer variants each passed 7 application unit tests. ConPTY smoke passed 23 checks, including EPC/RSSI presence and command submission during table and frame refresh; F2 key was exercised, visual toggle fidelity still needs manual verification.
- Grok xai-ratatui-textarea source extracted verbatim from pinned upstream into vendor/xai-ratatui-textarea; original notices and standalone Cargo manifest retained. Its independent test run resolved 132 packages but stalled downloading dependencies and was explicitly stopped to release shared Cargo cache. Partial downloads retained. No source-level build result or integration yet. Existing tui-textarea remains enabled.
- Resume editor validation with the migrated Rust environment and cargo test --manifest-path src/LlrpCli.Tui/vendor/xai-ratatui-textarea/Cargo.toml. The app build remains offline-capable with its current cached dependencies.
- next/v3 committed baseline remains 95d4f2d. No original worktree edits, real device commands, commits or pushes performed in this iteration.

## SDK mode and Grok presentation migration
- SDK mode is opt-in via `--sdk`; connect, status, managed inventory start/stop, disconnect, help and exit now call frozen SDK APIs directly. Uses PreserveForeign, bounded aggregated reports; real hardware remains untested. Sim mode stays available. SDK command cancellation, physical device fault and broader CLI workflow remain open.
- User direction: port Grok interaction and visual presentation, not a new generic Ratatui design. The default text editor is now the actual xai-ratatui-textarea (unmodified source at pinned upstream revision). 72 missing crates fetched and SHA-256 validated against Cargo.lock; offline build works. All 382 upstream textarea tests pass.
- Extracted original GrokNight, TokyoNight theme API and terminal palette; original completion dropdown drawing and original scrollbar drawing with local dependency boundaries. Prompt chrome adapted from upstream draw(): rounded corners, actual prefix, padding, embedded title/info and ghost suffix. Agent model/permission/file/image logic omitted; native cursor and wrapped text are rendered by the upstream textarea. Source provenance and Apache-2.0 notice preserved in src/grok_ui. No claim of full pager parity. Color detection and native mouse capture/routing still incomplete; actual Windows Terminal visual acceptance pending. Theme choice currently default GrokNight, environment override LLRP_TUI_TERMINAL_THEME uses terminal native palette.
- Completion accepts a partial candidate on Tab or Enter without submitting it; explicit command submission follows. SDK ConPTY test verifies c + Enter, then connection arguments and actual virtual-reader connection. Simulation ConPTY 23 checks, SDK ConPTY 16 checks, both renderer configurations 8/8; latest application build zero warnings. No new physical device operations or main worktree modifications.
 
## Grok interaction and activity iteration
- Original SuggestionController and HistorySearchState imported; Nucleo matcher pinned to Grok's revision 5b74652e482f7c07d827f18c6d21e7540c242c69 (MPL-2.0 notice preserved). Composer adapts command catalog and key routing; original history is in-memory only.
- Task status adapted from Grok views/turn_status.rs and glyphs.rs: braille spinner, elapsed timer, queued count, cancellable stop hit area; idle row absent. Escape hints rather than cancels an active task after overlays decline it. Ctrl+C clears a draft first and then cancels a cancellable connection. SDK operations are serialized; queue limit 16, dependent queued commands discarded on failure/cancellation. No arbitrary user cancellation during resource deployment/cleanup.
- Host result emitted only after operation task completion, concurrent stdin and SDK worker; connection cancellation supported. Existing operation deadline remains 15 seconds. Host build 0 warnings/errors; Rust 119 tests, 23 simulated ConPTY checks, 16 SDK virtual-reader checks. Additional stalled loopback connection ConPTY verifies Esc hint, queued status, Ctrl+C cancellation and continued host use; split terminal diffs require separate assertions for hint fragments. Two upstream Nucleo lifetime warnings remain. No physical device tested. Full Grok pane focus and queue panel still pending; activity visuals are adapted, not complete upstream turn status.
 
## Scrollback focus and search iteration
- Original Grok scrollback/search.rs daemon, search/matcher.rs, search/mod.rs, and input/line_editor.rs extracted. Search-state corpus adapter maps bounded plain-text lines instead of RenderBlock; original scrollback integration tests depend on agent block models and were replaced by local tests. Original matcher and editor tests retained. Regex 1.12.4 locked; transitive versions resolved in local lockfile.
- Tab on an empty composer enters an inline output snapshot, Tab/Space returns, alphabetic typing forwards into the composer, Ctrl+F or /find opens smart-case regex search, Enter accepts, n/N and arrows navigate matches, Esc dismisses search then returns. Up/Down, PageUp/PageDown, Ctrl+J/K/U/D, Home/End and mouse wheel navigate the snapshot. Focused/unfocused prompt borders use upstream palette fields. This is a local bounded snapshot adapter, not the complete Grok block viewer or live scrollback state. Native scrollback is never cleared or rewritten by this search; snapshot excludes output arriving after opening until reopened. Limits: 2000 lines, 1 MiB, each indexed line max 16384 UTF-8 bytes.
- 138 Rust unit tests pass, simulated ConPTY 23 checks, virtual SDK ConPTY 16 checks, search ConPTY 8 printed checks (query result count/wrapping verified by unit tests). Cancel test now asserts distinctive Ctrl+C hint prefix; raw differential output does not contain unchanged character runs. No physical reader or visual screenshot acceptance. Queue pane and shortcut registry remain pending.

## Queue and shortcuts iteration
- Reviewed Grok queue_pane.rs, queue_mutation.rs, app/agent_view/queue.rs, actions/defaults.rs and shortcuts_help.rs. Implemented a local queue adapter using original three-row viewport convention, #N prefix, original e/Enter, x/Delete/Backspace and J/K mutation bindings, upstream LineEditor, local command-only model. Queue edit pauses dispatch, Esc rolls back, Enter commits. No agent interjection or send-now: SDK operations cannot be bypassed. Original ListPane and full ActionRegistry/ShortcutsHelp picker remain dependencies to assess rather than claiming a verbatim port. Ctrl+; / Ctrl+apostrophe and /queue toggle/open panel; Ctrl+. / Ctrl+X and F1 or /keys open a contextual shortcut reference. F1 is an LLRP fallback for terminals that swallow control punctuation. Mouse selection implemented, not visually tested. Queue edit/reorder/escape unit tests passed; live stalled-loopback queue deletion and shortcuts ConPTY scenario passed. SDK resource serialization unchanged. Two upstream Nucleo lifetime warnings remain. No physical device test or Windows Terminal screenshot. No commit or merge.

## Command palette and welcome iteration
- Extracted PickerState, PickerConfig input subset, PickerOutcome, original handle_picker_input, selection/scroll helpers and render_bordered_frame from Grok views/picker.rs at pinned revision. Removed system-clipboard bridge and unused shortcuts-bar references; bracketed paste remains. Local rendering binds catalog and original hit areas; Nucleo fuzzy ranking over command + description. Ctrl+P, ? on empty composer or scrollback, /commands. Ctrl+P remains previous-candidate/history navigation when those overlays have focus. Selecting a command inserts into composer; explicit second Enter dispatches (device safety). Esc restores existing draft; no-match Enter does nothing. Host hello refreshes an already-open picker without losing its query. Original complete ActionRegistry, full modal chrome and popup/fullscreen toggle not yet ported.
- Extracted welcome/menu.rs, removed Grok logo dependency, reused keyboard labels and hover styling; hero box adapted to LLRPCSharp branding, SDK/simulation label and width. Startup is inline and disappears on first submit or palette choice; menu mouse hit routing implemented, no mouse visual acceptance. No Grok auth/session/brand art. Native terminal scrollback retained.
- Rust tests 143 passed. Palette ConPTY verifies startup labels, selection without dispatch, explicit execution, no-match, draft restoration, /commands and no alternate screen/scrollback erase. Full regression invoked separately. No commit/push, no physical device test, no actual terminal screenshot. Two upstream Nucleo lifetime warnings remain.

## Output block detail iteration
- Reviewed upstream views/block_viewer/mod.rs, selection.rs, app/agent_view/viewer.rs and actions/defaults.rs. Original viewer depends on full ListPane, agent RenderBlock, clipboard, telemetry and modal state; implemented a plain-text LLRP adapter rather than claiming a verbatim BlockViewerPane port. Existing upstream ScrollbackSearchState and LineEditor are reused. Each history emission is a block; stable line IDs and bounded 2000-line / 1 MiB corpus preserved. A block whose start was evicted or line exceeded 16384 bytes is explicitly marked truncated. Detail viewer opens on Enter, returns to same selection on Esc/q or Ctrl+F; / searches current block, n/N navigate matches, j/k and g/G navigate, left/right pan long lines. Ctrl+F on parent remains existing global-search behavior (intentional divergence from upstream viewer binding). No quote-to-command, copy, full visual selection or raw-byte protocol viewer implemented. Simulated multiline KEEPALIVE detail is not a real reader capture. Native scrollback remains untouched. Full ActionRegistry and original ListPane extraction remain open.
- Rust tests: 146/146; block ConPTY passed (open detail, close, subsequent command and exit). Existing full regression invoked separately. Two upstream Nucleo lifetime warnings, physical reader and interactive screenshot not tested. All changes remain on feature/v3-tui, no commit or merge.

## Unified action registry iteration
- Extracted Grok's KeyShortcut matching/display implementation and ActionRegistry lookup/find/matches_id/hints/all methods. LLRP-specific definitions use explicit focus contexts and ordered bubbling; no AI-only actions. Main prompt dispatch, output navigation and queue operations share registry definitions. Help and palette local commands derive from the registry, and prompt/queue footer hints use registry priorities (shadowed key hints omitted). Context-specific editors and modal routing remain separate; this is not a verbatim full upstream ActionRegistry or ListPane port. Search composition receives input before global shortcuts so regex punctuation is not intercepted. Device safety/serialization rules unchanged.
- Default and stock renderer: 151 tests each before final search-routing correction; final default build/test 151 passed. Two existing Nucleo lifetime warnings remain. Fixed cancellation ConPTY assertion to reconstruct cursor-addressed footer cells (limited test helper, not a complete terminal emulator); full cancel hint, queue discard, operation cancellation and continued session verified. Full seven-suite regression invoked; no physical reader or visual acceptance. Work remains uncommitted on feature/v3-tui.

## ListPane extraction and block viewer integration
- Extracted upstream views/list_pane/{mod,layout,render,state/*}.rs plus original key macro, line wrapping, logical match painting and scrollbar geometry/hit-testing helpers. Retained original layout/state tests (126 additional tests), replaced render tests tied to tracing fixtures with application tests. Adapted module paths and theme, used existing safe buffer, disabled optional BiDi reordering and Apple-terminal newline modifier detection, replaced wrapping pointer offset unsafe block with checked address arithmetic. No new agent dependencies. Full list source is present but queue/history/parent scrollback still use their existing specialized adapters.
- Actual block detail now delegates to original ListPaneState and ListPane rendering with stable output IDs, search/filter, visual range selection, wrap toggle, goto line, and mouse/scrollbar interaction. Horizontal pan resets when entering search/filter/wrap and is disabled while a matcher or wrapping is active to keep match positions accurate. Parent scrollback retains asynchronous search and selection. Viewer receives key input before app-global palette actions; operation cancellation retains priority. Copy y uses upstream copy_selected and a capture provider; Windows explicit copy invokes System32/clip.exe with UTF-16LE input; internal fallback reported, non-Windows clipboard unavailable. Automated tests set LLRP_TUI_NO_SYSTEM_CLIPBOARD to avoid changing user's clipboard. Actual OS clipboard and mouse visual acceptance remain pending. No full Grok agent block model or real protocol capture. 279 Rust tests passed; default build produced EXE; updated block ConPTY tested range copy and close, full regression invoked separately. Existing two upstream Nucleo lifetime warnings and one local test-only import warning in build. No commit or merge.

## Queue ListPane and theme iteration
- Queue uses original ListPaneState/ListPane with a separate monotonically increasing command ID model. Duplicate text, head dispatch, edit by stable ID, reorder and adjacent selection after deletion verified. Existing serialized SDK execution, edit pause, queue limit and fail/cancel discard unchanged. Queue mouse now delegates wheel and selection to original ListPane; actual mouse acceptance remains pending.
- Copied original grokday.rs, rosepine.rs and oscura.rs, adding them to existing GrokNight/TokyoNight/Terminal palettes. Extracted ThemeKind names/aliases and quantized implementation, upstream nearest indexed and ANSI16 mapping. Local color detection is a conservative env/Windows adapter, not the full upstream terminal detection. LLRP_TUI_THEME and LLRP_TUI_COLOR startup overrides; legacy LLRP_TUI_TERMINAL_THEME preserved; NO_COLOR takes precedence. /theme lists and changes available palettes for current session; choice not persisted. Auto currently resolves to terminal-native palette, not system appearance probing. Theme is applied to inline surface and editor; native scrollback uses terminal default foreground, errors use named red when color enabled, to avoid polarity mismatch. No global terminal background changes or historical recolor. Palette includes /theme, not full upstream theme picker. 283 unit tests, theme ConPTY switching all six palettes and auto passed; queue and block/palette regression passed, full regression invoked separately. Two existing Nucleo lifetime warnings only. No physical reader, screenshot, or interactive mouse/system clipboard acceptance. Uncommitted feature/v3-tui only.

## Theme picker, preference and appearance iteration
- Reviewed original slash/commands/theme.rs, theme/env_appearance.rs and theme/system_appearance.rs. Reused extracted PickerState/input/render adapter for theme selection, active entry, alias filtering and transient preview; Enter commits, Esc restores. /theme and /t without argument open picker (intentional inline adaptation: upstream no-argument execution cycles themes and command argument suggestions support preview). Named themes remain direct commands.
- Theme preferences are atomically replaced in LOCALAPPDATA/LLRPCSharp/tui-theme.txt on Windows, XDG_CONFIG_HOME or HOME/.config on other platforms. LLRP_TUI_THEME_FILE supports isolated path or empty to disable persistence; startup environment overrides saved choice. Only a theme name is saved. Tests use temporary preferences and do not modify actual user settings.
- Auto uses a three-second appearance worker with read-only Windows registry AppsUseLightTheme query, environment hints and COLORFGBG fallback; unknown appearance uses terminal native palette. LLRP_TUI_APPEARANCE override supported. Actual remote registry returned 0x1; auto resolves light/dark in unit tests, no real Windows theme change performed. Linux/macOS desktop API and OSC11 detection not ported; env fallback only. No changes to system theme. Palette releases focus on Ctrl+C when a device operation is active; other modal routing remains separate.
- 286 Rust tests, eight ConPTY suites passed, including theme preview no-write, commit, fresh-process restore, invalid name rejection and native scrollback retention. Two upstream Nucleo lifetime warnings remain. Debug EXE 7,718,400 bytes, 2026-12-10 09:10:43 remote local time. No real screenshot, mouse/clipboard or physical-reader acceptance; no commit or merge.

## Framework checkpoint and integration gates

- Auxiliary focus is exclusive (Modal); nested history, output search and
  block selection keep their component state machines. Resize is routed first;
  clipped panels cannot confirm invisible choices. Active operation cancellation
  can close an auxiliary picker; click on Stop uses the common cancel route.
  Command queue saturation restores the submitted draft.
- Host readiness now follows the protocol hello, not the initial UI draw.
  ConPTY assertions reconstruct cursor-addressed status text using a shared
  limited screen helper, avoiding false negatives from differential rendering.
- Local default/stock application tests: 288 each before readiness-only change;
  default 288 after change. C# Host build: zero errors/warnings. Existing upstream
  Nucleo lifetime warnings remain. No hardware, visual, real clipboard or
  cross-platform acceptance implied. Keep feature/v3-tui separate from next/v3.

### Business integration (next gate, not implemented)

At checkpoint inspection both committed next/v3 and origin/next/v3 were
95d4f2dc30380be3f8701ea4029042bb5680ffc7. The other worktree has ongoing
uncommitted V3 CLI/SDK changes. Read-only inspection found CommandCatalog,
DeviceCommandResult, OneShotDeviceCommands, LiveSessionContext and decomposed
handlers for connection, inventory, configuration, GPIO, tag access and expert
operations. Do not import that uncommitted working tree or recreate its business
logic in SdkSession. After the maintainers commit their V3 changes, sync that
commit on this feature branch.

1. Extract a shared interactive session dispatcher, using the existing
   CommandCatalog and LiveCommandParser. Keep existing CLI syntax, aliases,
   validation and explicit destructive-operation confirmation. Use typed
   command results rather than guessing success from rendered console text.
2. Move the remaining Spectre.Console presentation and foreground monitor
   input out of the shared device handlers. Both Spectre and NDJSON adapters
   must share the same Reader lifetime and one report consumer per session;
   translate monitor/frame events without blocking the input loop.
3. Replace the temporary SdkSession implementation incrementally, beginning
   with connect/disconnect/status and inventory. Add parity tests against the
   virtual reader, then configuration/capabilities, GPIO, tag access, expert
   protocol and cancellation/failure paths. Keep the legacy CLI entry.
4. Before exposing write/lock/kill/raw commands, ensure secrets in command
   arguments are not retained or echoed in history/logs. Do not weaken
   confirmation or resource ownership checks. Require actual terminal, hardware
   and build/package acceptance before merging the feature branch.
5. Device discovery is a separate optional CLI-side project, not an SDK public
   API or merge prerequisite. No discovery implementation in this checkpoint.
- Final checkpoint Windows ConPTY: all nine suites passed, plus a repeat of
  the palette suite (ten successful executions); exit code 0. Default debug
  EXE 7,716,352 bytes, 2026-12-10 09:46:14 local. No physical-reader acceptance.

## Private Host protocol v2

- HostProtocol centralizes request parsing, hello, result and protocol-error emission for both simulated and SDK sessions. The wire protocol is private to the TUI and not the existing one-shot CLI JSON contract. Both frontend and DLL must be rebuilt together; v1 is intentionally rejected.
- Command requests are {id,command}; id must be positive and strictly increasing. Cancellation is {cancel:id} targeting an existing operation, without allocating a new ID. Commands are limited to 16384 UTF-16 units after trimming; control characters are rejected. Invalid or duplicate request IDs emit protocol_error, never a second correlated result. Host input still uses local Console.ReadLine; it is not an untrusted network transport.
- Hello is {type:hello,protocol:2,simulated,commands,hints}. Rust rejects absent/duplicate/mismatched hello, waits at most 15 seconds, preserves draft before readiness, validates catalog and deserializes typed events. Individual Host-to-TUI NDJSON lines are capped at 1 MiB; malformed or unterminated events stop the frontend. Protocol errors are separate from ordinary report-stream errors.
- Result is {type:result,id,code,text,data}, with code one of ok/cancelled/busy/invalid_command/failed; data is null or the typed status record {kind:status,simulated,connected,endpoint,inventory,frames}. Status display is derived from structured data, not parsed from text. Other commands retain human-readable text pending shared CLI business integration. Every sent request, including exit, must have exactly one matching result. SDK failure still clears pending queue; connection cancellation remains explicit and other operations retain safe completion policy.
- Tests: C# build zero errors/warnings; Rust 291 unit tests passed; direct Test-InlineTuiProtocol.py passed simulation/SDK hello, status, duplicate/invalid IDs, bad command length/control, invalid command, busy, cancel, continued session and exit. All nine Windows ConPTY suites passed including virtual LLRP 1.0.1 connection/inventory, cancellation, output and UI interactions. EXE 8,047,616 bytes, 2026-12-10 10:19:10 remote local time. Two upstream Nucleo lifetime warnings remain. No physical device or cross-platform runtime acceptance; no commit or merge. The temporary SDK command implementation is not full CLI parity.

## Windows x64 launcher and portable publish

- New launcher module locates host/LlrpCli.Host.exe relative to the frontend
  executable (not the current directory), with framework-dependent DLL
  fallback. Default mode is SDK with no implicit connection; --sim explicitly
  selects simulation. --host accepts an executable or DLL for development.
  The original positional DLL argument remains compatible with the test harness.
  --help and missing-Host diagnostics work outside an interactive terminal.
- Windows apphost is spawned without a second console; stdout/stdin remain
  private NDJSON pipes. A bounded 8 KiB stderr tail is drained and only displayed
  after terminal restoration on failure. Closing stdin signals shutdown; allow
  up to 30 seconds for normal host cleanup and terminate only on timeout.
  A forced OS termination can still bypass SDK graceful resource cleanup.
- Build with tools/Publish-InlineTui.ps1 (Windows x64, self-contained by default,
  Release Rust and .NET, no trimming). -Offline uses the local package cache;
  -RuntimeFrameworkVersion selects an explicit runtime patch. The script builds
  into a unique staging directory, refuses an existing destination and copies
  license/notice files. No system PATH, registry, service or SDK API changes.
- Local package: artifacts/llrp-tui/win-x64-preview/llrp.exe, with host directory.
  87,979,838 bytes total. For this local preview only, used cached .NET 10.0.12
  runtime to publish offline; refresh to a current runtime patch before public
  distribution. No signed installer or full cross-platform package yet.
- Tests: Rust 293/293; optimized build and self-contained publish succeeded.
  Test-InlineTuiPackagePty.py relocated the package to a path with spaces,
  launched from unrelated cwd without dotnet on PATH and with invalid DOTNET_ROOT,
  verified help/missing host, default SDK and --sim, exact child process path,
  correlated exit and no surviving child on normal exit or simulated terminal
  close. Physical reader cleanup on abrupt exit and human double-click visual
  acceptance not tested. Existing v2 protocol remains unchanged.
