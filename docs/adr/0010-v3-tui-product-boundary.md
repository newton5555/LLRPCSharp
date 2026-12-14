# ADR 0010: V3 interactive terminal product boundary

Status: accepted design direction (Grill with Docs, round 1, 2026-12-10); detailed interaction contracts remain open. Not an implementation claim.

## Decision

The maintainer approved all five round-one recommendations:

- Inherit Grok's general-purpose application-level interaction system as well as its reusable terminal components; replace AI-specific behavior with LLRP workflows. Do not merely imitate its appearance or fork the entire agent product.
- Make command-driven interaction primary, with contextual completion, pickers and parameter editors as assistance, rather than a menu-first or dual-mode product.
- Make the Rust TUI the intended formal interactive entry, while retaining C# CLI one-shot automation and script/JSON behavior. Share the existing CLI business layer and public SDK; do not maintain independent device-control implementations.
- One TUI instance manages one reader connection at a time. Multiple reader sessions use separate terminal instances; simultaneous multi-reader management is outside the initial product scope.
- Retain proven renderer, editing, list, IPC and deployment components from the prototype, but permit replacement of application state, input routing and temporary SDK Host code. Prototype layout and behavior do not constrain the formal design.

## Consequences

Continue on feature/v3-tui until product-level workflow acceptance. Preserve the frozen SDK public API and V3 resource authority contract. The prototype remains a runnable reference, not a product acceptance baseline. Device discovery remains a separate optional concern outside the SDK core. Integration with the advancing next/v3 branch must preserve one-shot command compatibility and avoid changing its active worktree. Detailed UI decisions will follow the design tree; no implementation of unsettled choices is authorized by this ADR.

## Round 2: Core interaction model (accepted 2026-12-10)

- Q6: Inline is the default presentation; temporarily enter a full-screen viewer or editor when complexity warrants it, then restore the inline session and its history.
- Q7: Completion assists typing, never silently executes an untyped operation. Enter submits a complete valid command; incomplete input receives completion or usage assistance. Tab and navigation keys can explicitly accept suggestions.
- Q8 (revised by maintainer): The interactive command names, hierarchy, parameters, defaults, aliases and local slash-command organization may be redesigned. Review the command surface separately rather than treating the existing Live Shell grammar as immutable. C# business logic may be reorganized, but keep the frozen SDK public API and existing one-shot automation/JSON contracts unless a separate review explicitly changes them. The exact division between business commands and local commands is still a design question.
- Q9: Monitoring visibility, keyboard focus and Reader inventory lifetime are independent. Closing or hiding a monitor does not stop inventory; users can issue commands while observing telemetry.
- Q10: One interaction routing model determines key ownership, focus transitions and context-sensitive shortcut hints. Define the detailed key precedence and cancellation semantics in a later round; do not hard-code the illustrative priority order from the discussion.

These are product behavior decisions, not acceptance evidence for the current prototype. No implementation started by this round.

## Round 3: Command organization (accepted 2026-12-10)

- Q11: Group interactive commands by LLRP business domain; retain discoverable short entrypoints for common operations. Candidate names and exact grammar remain subject to review.
- Q12: Slash commands are interactive entrypoints, not exclusively local Rust actions. They may open a device workflow using the same C# business operations as deterministic text commands; presentation must not create a second device-control implementation.
- Q13: Defined incomplete-command cases may open a picker or parameter editor; complete commands submit directly subject to validation and explicit confirmation. Do not infer missing mutation parameters or invent intent. Undefined incomplete cases display usage.
- Q14: Interactive configuration editing uses a local draft by default. Editing and device application are distinct; preview, validation and explicit application precede writes. Explicit direct-write commands remain available. Preserve the distinction between configuration writes and inventory preparation.
- Q15: Ordinary and expert actions share the same reader session, separated by command hierarchy rather than a runtime mode switch. Existing resource authority, conflict and takeover contracts still apply.

Exact command names, draft scope and lifecycle, connection replacement, inventory source selection and confirmation policy are open decisions. The one-shot CLI grammar and JSON contract remain unchanged. No implementation changes are authorized by this round alone.

## Round 4: Business command and execution contracts (accepted 2026-12-10)

- Q16: Organize canonical interactive commands by business domain, with short aliases mapped to the same operation. Slash entrypoints use the same business operations. Exact grammar remains a detailed specification task.
- Q17: Context-aware connection replacement. Same endpoint/policies is a no-op; idle replacement may proceed, but active inventory or unsaved edits require confirmation. Critical operations cannot be interrupted for switching. Unconfirmed cleanup blocks automatic replacement. Reconnect is a new connection lifetime, never automatic inventory restore or resource adoption.
- Q18 (revised): Configuration set is a direct operation with read/merge/validate/preview/confirm/apply/readback. A complex editor owns a temporary local draft only during its workflow; no session-wide configuration draft, undo history or version management. Detect changed readback before applying and request refresh; no atomic compare-and-set is implied. Save/export and explicit file apply remain distinct.
- Q19: Keep one current inventory intent. Edits affect the next start, not the running graph. Start uses the confirmed matching deployment when possible, otherwise validates and deploys the latest intent. Prepare remains explicit and does not start. Stop retains intent and confirmed ordinary resources; clear removes managed device resources but retains local intent. Do not silently replace a Plan or foreign resources.
- Q20: Keep one editable, version-specific Plan, tied to the current connection. Compile, edit and import do not deploy. Intent edits do not rewrite the Plan. Default stop removes deployed resources but keeps the local definition; explicit retain preserves the confirmed graph. Release relinquishes authority without deleting. No automatic cross-connection restoration or silent replacement. Exact serialization and validation limits require source review.
- Q21: Expert ROSpec/AccessSpec creation supports shortcut arguments, protocol-tree editing and file import. Distinguish direct start, SDK-controlled run and observation-only attach/detach. Share the protocol tree with Plan editing. All resource mutations retain SDK conflict and ownership contracts.
- Q22: Tag operations use explicit target selection; missing targets may open a picker using existing observation data or manual entry. Recent selection is assistance, not an implicit mutation target. Confirm target and payload for writes and irreversible operations; mask credentials in history/logs, and do not automatically retry uncertain mutations.
- Q23: Group offline and online protocol tools under protocol, retaining common shortcuts. Offline work needs no reader; online work uses the same connection and negotiated version. Typed and exact raw operations share the protocol tree viewer/editor; do not rewrite raw bytes. Unknown effects require confirmation and conservative observation.
- Q24: Risk-based confirmation, not blanket prompting. Reads, local edits, normal inventory and explicit routine control execute directly; configuration writes, tag writes, individual deletion and unknown raw mutations require review. Destructive takeover/delete-all, permanent lock and kill require strong confirmation not bypassed by ordinary --yes. Confirmations bind exact operation, arguments and connection generation; never bypass SDK validation/authority. Preserve one-shot confirmation/JSON behavior. Detailed risk classification and strong authorization encoding remain to be specified.
- Q25: C# owns structured operation identity, canonical paths, aliases, typed parameters, availability, completion sources, interaction and confirmation policy, sensitivity and result types. Rust owns interaction/presentation, not a duplicate business schema or remotely described layout. Dynamic completion uses cached observations with freshness rather than per-keystroke wire traffic.
- Q26 (revised 2026-12-10, user-approved simplification): One explicit command in flight in SDK mode; keep input available for an unsent editable draft, with no automatic command queue, batch scheduling, pause/resume or cross-connection migration. Busy Enter retains the draft; a fresh Enter after the current result is required. On a reader connection change, review an existing draft before submitting and reject stale confirmation commands until a fresh preview. SDK/Host validates current authority and operation availability at dispatch. Observation runs independently. Cancel waiting/connection when safe; resource mutations need safe completion/cleanup and uncertain outcomes remain explicit. Ctrl+C with an active operation preserves the draft. Cancel does not mean stop inventory. Detailed key routing follows the Grok application-layer review.
- Q27: Return structured business results, errors, diagnostics and observations with semantic data; Rust renders reusable output blocks, tables, trees, diffs and progress plus specialized workflows. Keep native scrollback, independently updated monitors and selectable/searchable output. Never parse rendered Spectre text as business results; preserve existing one-shot JSON contracts via adapters.

These are accepted product decisions, not claims of implementation. Phase one starts with a source-derived capability matrix and incremental shared business extraction; exact command grammar, file formats, IPC versioning and interaction state machines remain implementation specifications. The frozen SDK and main V3 worktree are unchanged.


## Round 5: Q28 Grok UX Alignment (accepted 2026-12-11)

All sixteen decisions below select C: selectively inherit the upstream Grok application and reusable UI architecture, adapted to LLRP. These are accepted design decisions, not claims of implementation.

- Q28.1.1: Keep the terminal/Host IO loop distinct from ReaderConsole state, routing and rendering; reuse existing widgets rather than porting the Agent application or adding superficial wrappers.
- Q28.1.2: Inline console is the default; temporary full-screen professional views share the same process, reader session, draft and focus restoration. No permanent side panel or second TUI.
- Q28.1.3: Reuse Grok theme, chrome, spacing, selection, activity and hint conventions. Extend only for LLRP data and identity.
- Q28.8.1: One primary keyboard owner; explicit routing for composer, suggestions/history, picker, blocking review and viewer. Esc unwinds the active layer, global safety actions retain existing semantics.
- Q28.8.2: Reuse Grok action registry and context hints where applicable. Verify actual upstream bindings before finalizing; no AI-specific actions.
- Q28.8.3: Capability-aware local terminal fallbacks (color, Unicode, mouse, alternate screen); keyboard equivalents, resize safety and terminal restoration; no separate minimal application.
- Q28.2.1: Reuse Grok Composer, textarea and suggestion controller with Host command metadata and fresh cached capabilities/observations; no AI or per-keystroke device queries.
- Q28.2.2: Tab or Enter on a visible selected candidate accepts without dispatch; complete normal draft Enter explicitly dispatches. Preserve busy-draft and stale-context safeguards from Q26.
- Q28.3.1: Distinguish picker, confirmation, question, authorization and viewer while sharing presentation and routing. Questions are bounded parameter selection, not a multi-step wizard.
- Q28.3.2: Dropdown for completion, inline card for questions/reviews, modal for independent pickers and temporary full-screen for complex viewers. Default Cancel; never approve hidden/unreviewable risks. Host owns authority and expiry; strong phrases remain manual.
- Q28.4.1: Preserve typed Host data into semantic command/result/error/warning/table/tree/diff/protocol/event output blocks; reuse upstream rendering, search and selection foundations, retain native scrollback.
- Q28.4.2: Simple results complete, complex results summary plus details from the same bounded historical snapshot, no repeat device request. Never hide risks, errors or data loss; committed native scrollback is immutable.
- Q28.5.1: Reuse Grok activity presentation; separate command lifecycle from continuous inventory. Only show actual Host phases, cancellation, safe completion and uncertain outcomes; no fake progress, queue or retry.
- Q28.6.1: Compact default inventory summary, expandable bounded sample, temporary full-screen monitor; one observation source and consumer, no view-dependent device lifecycle.
- Q28.6.2: Lightweight monitor: bounded short-term rate trend, filtering, sorting, stable EPC identity, copy and read/write/TID draft preparation only. Distinguish sample, tracked count, full set and loss; any Host data extension needs separate review. No history database or multi-device dashboard.
- Q28.7.1: Reuse Grok welcome layout and menu with LLRP connect/discover/simulation and general shortcuts; existing command path, no automatic connection or startup wizard; respect existing Host mode/session contract.

### Implementation and acceptance order

1. Q28.1: Separate application state and frame layout/rendering incrementally, preserve Q18-Q27 behavior. Reference upstream xai-grok-pager app/event_loop.rs, app/agent_view/render.rs, views/agent.rs and views/prompt_widget; extend current console_layout and vendored inline/textarea.
2. Q28.8: Inspect key_owner.rs, action registry, terminal restore and mode_switch; unify routing and contextual hints, same-process view switch, resize and capability tests.
3. Q28.2/3: Reuse composer, suggestion_controller, completion_dropdown, picker, modal_window, permission/question patterns; adapt existing confirmation without importing AI authority or queue behavior.
4. Q28.4: Inspect scrollback/block.rs and shared rendering/selection; build on result_layout, output_log, block_viewer and output_pane with typed snapshots.
5. Q28.5/6: Reuse turn_status and dock layout ideas; existing activity and telemetry data path, bounded stable monitor; test loss and cancellation independently.
6. Q28.7: Reuse welcome/menu/prompt; compare real terminal views and complete hardware/package acceptance.

Acceptance requires actual terminal visual comparison against reference Grok source/version (local 2bdd1d6 at initial review), same terminal/font/theme/size where feasible. Capture baseline/candidate for welcome, idle/connected prompt, completion, picker, ordinary/strong confirmation, success/error/diff/tree, activity/cancel, inventory collapsed/expanded/fullscreen, resize and return to draft. Check wide/narrow windows, light/dark and Unicode/ASCII fallback; record screenshot evidence and any deviations. Automated Rust default/no-default, SDK/SIM ConPTY and package smoke are regression evidence, not substitutes for visual review. Real reader acceptance remains separate. Keep the fixed local test package at artifacts/llrp-tui/win-x64-test; stage and verify replacement before promotion. No public release or Git commit/push without authorization. Do not change frozen SDK API, business grammar, single-command execution or Host safety contracts.

### Q28 refinement (2026-12-11): remove interactive theme switching

User requested simplifying themes. Remove theme picker, command palette entry and runtime preference writes/reads. Former /theme and /t are local retirement notices, never Host commands. Default automatic appearance with terminal-native fallback; retain explicit startup environment override, light/dark rendering, color limits and NO_COLOR for compatibility and acceptance. Do not delete or migrate existing user preference files. Compact RFID telemetry is default, F2 expands/collapses bounded top sample without device requests.

### Q29 (2026-12-11): fullscreen main view and centered overlays

The default palette is GrokNight with background `#0a0a0a`. Automatic light appearance is no longer the startup default. `LLRP_TUI_THEME` and `LLRP_TUI_TERMINAL_THEME` still override it.

Q29 supersedes only the presentation of Q6, Q28.1.2, and Q28.3.2. When the terminal allows an alternate screen, the session starts in Grok's fullscreen frame: one status row, app-owned scrollback, the composer pinned above a one-line shortcut bar. Dialogs use Grok's modal window: a square border, the title and `[x]` on the top border, a centered shortcut line inside the bottom, and no dimmed backdrop. The Build 1.0.106 reference frames supersede the initial half-width Commands estimate: Commands/Pick model are about 70% wide (104-column cap in the LLRP adapter); shortcuts/questions retain a narrower 80-column cap, review and scrollback remain wider. Fullscreen adopts the reference outer padding and shortcut gap, square prompt with one bottom-right mode/reader caption, and a vertically spaced full-width welcome menu; inline fallback retains its compact chrome. A 4-row margin lets the bottom meet the composer. They do not take layout rows and do not open a new window. A terminal that is too small to hold the popup paints nothing and does not accept a selection. Completion and history stay overlays on the composer. The block viewer and live monitor are layers in that same screen. `LLRP_TUI_NO_ALT_SCREEN` keeps the inline viewport and the temporary alternate viewer. Q16–Q27 and Q9 are unchanged: one in-flight command, Host confirmation authority, and no native-scrollback purge. The Grok Build 1.0.106 captures and the LLRP before/after frames are in `docs/images/tui-q29/`.

## Q30 — Consolidated reader console presentation (maintainer approved 2026-12-11)

Supersedes Q28.6.1's separate F2 expanded sample/F5 monitor entry points: F2 opens the session Dashboard (Overview and Tags, with a separate Diagnostics action); F5 is a compatibility shortcut to Tags in the same Dashboard, not another view. /dashboard is local and never dispatched to Host. Unsupported alternate-screen terminals retain F2 compact sample fallback. Keep Q9, Q26, Q28.6.2: observation is independent of inventory, sample is bounded, no implicit device queries, no automatic tag access; tag actions prepare drafts only after visible target checks. Overview/Diagnostics display only available ReaderConsole state, not guessed model, protocol or buffer metadata. Q27 presentation: fullscreen scrollback renders retained typed snapshots at current viewport width; original searchable text and native scrollback stay intact. Use width-aware tables, role-based diff display and command separation. Welcome and shortcuts simplification follow separately.

Q30 Welcome supersedes Q28.7.1: character-based LLRP brand mark only, no menu or F6–F8 actions, no automatic device access. Commands remains the function entry point. F1 shows curated global/prompt/scrollback shortcuts from ActionRegistry, not internal Monitor/BlockViewer navigation or retired keys; the latter remain context hints. F5 is compatibility-only and not advertised by F1.

Q30.1 — Diagnostics is an independent fullscreen observation view, accessible by local /diagnostics or d from Dashboard; Esc returns to Dashboard when opened there, otherwise to console. Dashboard has Overview and Tags only. Incoming frame events use a separate bounded log in fullscreen to prevent background streaming from displacing command results; native inline fallback retains the existing textual stream. No implicit start/stop or extra transport, no change to review and dispatch gates. Typed status, capabilities, configuration and GPIO use property/data tables in the console; preserve existing native/search text and the retained snapshot budget. Welcome uses a centered cell-native brand and version with a compact radio mark.


### Q30.2 — Application shell and observation focus (2026-12-12)

The fullscreen console owns history layout and the docked composer. Search, native output and copy retain their canonical text. Command times are local receipt times displayed in UTC. Host outcomes and elapsed durations appear only when available. Tables may preview a bounded subset with an explicit path to the retained block. Different projections must never change the stored order, authorization text or selected tag identity.

F2, the painted Dashboard target and local /dashboard open the same centered modal over the console. The existing F5 alias selects Tags. Only Overview and Tags are tabs. Local /diagnostics opens a separate fullscreen in-terminal observer. The d action opens it from Dashboard, with Esc returning one layer. Incoming frame and monitor notifications cannot close the observer or transfer focus. Event times identify local receipt, never a reader timestamp. No extra device request, automatic recovery, monitoring toggle, inventory change or OS process follows from these transitions. Unsupported terminals retain the compact/native behavior.

Keep explicit review and dispatch gates. Resize invalidates painted approval and tag evidence. Tag shortcuts prepare drafts only, and ordinary approval still requires contiguous visible review. Strong authorization remains manual. See the [Q30 evidence matrix](../images/tui-q30/README.md).
