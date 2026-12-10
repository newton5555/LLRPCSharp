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
