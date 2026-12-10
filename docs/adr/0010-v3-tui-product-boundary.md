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
- Q26: Keep input available while serializing device operations; observation runs independently. Queue entries can be edited/reordered/removed; revalidate context at dispatch. Failure pauses dependent work rather than silently clearing or running it. Old-generation entries cannot execute after reconnect without explicit review. Cancel waiting/connection when safe; resource mutations need safe completion/cleanup and uncertain outcomes remain explicit. Cancel does not mean stop inventory. Detailed key routing follows the Grok application-layer review.
- Q27: Return structured business results, errors, diagnostics and observations with semantic data; Rust renders reusable output blocks, tables, trees, diffs and progress plus specialized workflows. Keep native scrollback, independently updated monitors and selectable/searchable output. Never parse rendered Spectre text as business results; preserve existing one-shot JSON contracts via adapters.

These are accepted product decisions, not claims of implementation. Phase one starts with a source-derived capability matrix and incremental shared business extraction; exact command grammar, file formats, IPC versioning and interaction state machines remain implementation specifications. The frozen SDK and main V3 worktree are unchanged.
