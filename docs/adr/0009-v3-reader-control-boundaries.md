# ADR 0009: Reader control boundaries and inventory authority

Status: accepted design direction for v3; detailed contracts remain open.
Baseline: 010ae5290a9dcf1150a2bd66dbafda04420c0d2d (v2.0.6 release line).

## Context

The v2 facade combines managed Settings, expert resource services, typed/raw transactions and shared state. Raw actions can invalidate a whole inventory session; reverse projection is not lossless. Some readers support only one ROSpec. Requiring a caller to manage the entire lifecycle merely to customize one protocol parameter defeats the purpose of a high-level SDK.

## Decision

- Keep one Reader facade and one logical connection. Preserve simple top-level customer workflows and complete typed/raw protocol access.
- Distinguish resource definition authority from lifecycle authority. Support SDK-generated/SDK-managed, caller-authored/SDK-managed, and caller-authored/caller-managed resources.
- Separate compiling, editing, deploying, controlling and observing inventory. An editable plan must preserve its version-specific protocol definitions. A high-level projection is not an authoritative replacement for those definitions.
- Do not assume multiple ROSpec slots or concurrent execution. Never silently delete foreign resources or overwrite caller-authored definitions to restore previous intent.
- Distinguish Desired, Applied, Observed and Runtime. Known read-only protocol queries must not terminate inventory.
- Make mutations to a resource managed by an active SDK operation explicit and coordinate them according to the agreed conflict contract. Unknown effects require conservative observation rather than pretending to know the device state.
- Observing an existing resource does not inherently grant control over it.
- CLI and demos consume the same public SDK API as customers; no duplicated business/resource control logic.
- Preserve existing generated protocol definitions and version-explicit boundaries unless a demonstrated protocol defect requires change.

The maintainer defines v3 as an architecture reorganization, not incremental preservation of the v2 internals. Reorganize responsibilities and replace obsolete paths where doing so improves the design; retain protocol correctness and verified behavior, not historical implementation structure.

## Consequences

A single-ROSpec device remains a first-class case. Custom protocol definitions can be deployed by the managed controller. Runtime complexity moves behind deep modules rather than into customer code. The maintainer explicitly authorizes redesigning v3 public APIs, including breaking changes to types, signatures, and behavioral contracts. The v2 line remains separate; migrate CLI and demos to the v3 API, document customer migration, and avoid compatibility wrappers that reintroduce the old state coupling. Exact method/type names, reconnect recovery, and report semantics still require design decisions and tests. No change to the v2 public contract is implied by this ADR alone.

Alternatives rejected: device-wide managed/expert mode switching; unconditional automatic restoration of intent; mandatory lossless reverse conversion of arbitrary protocol resources into Settings.
