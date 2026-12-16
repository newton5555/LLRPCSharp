# v3 decision map (Wayfinder)

Historical design navigation (pre-release). V3.0.0 is released and this map is not an open work list; see [status](../status.md), [roadmap](../roadmap.md), and [public API](../guides/v3-public-api.md) for current guidance.

Baseline: v2.0.6 / 010ae529. This map is a temporary navigation aid until tracked work is placed in the agreed issue tracker; do not duplicate detailed issue checklists here.

## Accepted direction

See [ADR 0009](../adr/0009-v3-reader-control-boundaries.md) and [GLOSSARY](../../GLOSSARY.md). Simple public facade, one connection, editable protocol plans, independent definition/lifecycle authority, single-ROSpec compatibility, explicit resource conflicts, separate intent and facts, same SDK for CLI and applications.

The maintainer permits breaking public API redesign in v3; v2 API compatibility is not a design constraint. Preserve protocol correctness and provide migration guidance.

## Historical design questions, in dependency order

1. Settings and configuration: writable intent vs read-only status; defaults and partial update semantics.
2. Inventory plan: immutable versus editable representation, protocol version, validation, ID allocation, extension preservation, edited plan identity.
3. State model: precise Desired/Applied/Observed/Runtime boundaries and observation scope.
4. Authority and capacity: conflict, release/takeover, unknown effects, failed or cancelled transactions, device-global effects.
5. Connection/reconnect: report continuity, generation identity, explicit versus automatic recovery.
6. Report delivery: session versus connection observers, ordering, overflow, callbacks, disposal.
7. Public API and vendor extension contract: minimal facade, discovery, version-specific types and migration.
8. CLI and demos: command mapping to public SDK, state display, script compatibility.
9. Acceptance: compatibility scope, Windows/Linux and physical-device matrix, performance baseline and thresholds.

Resolve each decision against existing source/tests, record only durable decisions as ADR/glossary changes. Use a small issue or focused task for each implementation slice, with observable acceptance tests. Ask the owner for material unresolved product/compatibility choices; do not invent semantics.

## Historical execution order

- Establish clean v2 baseline and focused regression tests.
- Stabilize inventory/session ownership and server transport/report loops; preserve v2 behavior except demonstrated fixes.
- Implement a minimal end-to-end managed slice with a compiled or caller-edited plan and one ROSpec slot.
- Extend state/authority coordination, exact protocol access, reconnect and reports.
- Adapt version/vendor implementations, migrate CLI and demos using public API.
- Measure and improve performance; run independent review, package and hardware acceptance before release.

No v3 feature is accepted solely because this document exists.
