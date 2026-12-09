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

### V3 configuration entrypoints

Expose QueryConfigurationAsync and ApplyConfigurationAsync independently of the combined Settings workflow. These operate on device configuration, not inventory definitions or lifecycle authority. Apply is a validated full high-level configuration write, not an arbitrary partial-update contract; targeted writes such as SetGpoAsync remain distinct. Preserve inventory intent and confirmed deployment on an acknowledged configuration-only write; do not infer device state from a desired configuration. Read-only status remains in the current configuration projection for this slice; a separate status contract is still subject to API review.

### V3 explicit inventory redeployment

StartInventoryAsync() is a confirmed-definition start, not an intent reconstruction or destructive takeover. StartInventoryAsync(settings, policy) deploys explicitly supplied intent. RedeployInventoryAsync(policy) reconstructs retained Settings intent and requires an explicit policy; it does not rebuild caller-authored plans. Remove the former policy-only StartInventoryAsync overload rather than keep a compatibility wrapper. No implicit foreign resource recognition or recovery on reconnect.

### V3 applied source and observation scope

Keep submitted inventory source with the confirmed deployment identity, not a separate independently published CurrentInventorySettings cache. The wire graph remains authoritative for definition matching. Plan and attached sessions have no invented high-level intent. Foreign-resource presence must distinguish unknown/stale from observed absence. Runtime and observation records each have a coherent publication; no global atomic state or device lock is implied. Source intent is not deeply immutable.

### V3 standard peripheral observation contract

QueryConfigurationAsync returns ReaderConfigurationSnapshot; configuration and peripheral properties come from one GET_READER_CONFIG response. ReaderSettingsSnapshot also exposes the peripheral Status. Separate reported antenna properties and GPI state from the writable high-level configuration, without manufacturing RF configuration entries from status-only antenna parameters. This is a boundary of the SDK's supported high-level writes, not a claim that every field in AntennaProperties or GPIPortCurrentState is inherently read-only under LLRP. Vendor extension readback facts require their own contract review. The configuration/status snapshot is a readback, not a cached live view.

### V3 resource API consolidation

Use ObserveResourcesAsync as the only public paired resource-observation operation; remove SynchronizeStateAsync. Use DeleteAllResourcesAsync(ReplaceAll) as the only combined explicit resource deletion entrypoint; remove PrepareInventoryTakeoverAsync. Reject a scoped Plan before any deletion unless its authority has been released. Once an all-resource delete is attempted, preserve desired intent but invalidate the confirmed deployment even on partial failure. Rename ClearManagedSettingsAsync to ClearInventorySettingsAsync because it clears the Settings inventory graph and retained inventory intent, not device configuration. Remove the legacy IsManagedStateSynchronized flag and store; expose the independent authority, freshness and access enablement facts. Expose InventorySession.IsCompleted without implying resource removal.

### Simple, Advanced, Expert trigger parity

Use Simple, Advanced and Expert as developer-facing usage levels, not mutually exclusive reader modes. A Settings-derived or edited Plan preserves the actual standard start trigger in its wire graph. Shared lifecycle execution uses that definition rather than source-intent defaults. For automatic triggers, enable associated access before arming the ROSpec; only Null requires an explicit START. Periodic/GPI runs remain armed between executions. Plan handles retain cleanup authority after a one-shot execution ends. Do not confuse this trigger parity with full graph or hardware support.

### Simple to Advanced transition

A scoped Plan can replace a stopped, fully disabled, exclusively confirmed Settings graph by exact resource IDs. Require complete definition matching and admission before mutation, reject foreign resources and active sessions, and do not require extra resource slots. Partial replacement is uncertain rather than an atomic rollback; retain old intent if old-graph removal fails and require explicit recovery. Successful Plan deployment uses the caller-authored definition and does not retain a fictitious Settings projection. Return to Simple after Plan cleanup by explicitly supplying Settings.

### Final three-level public API review contract

Simple, Advanced and Expert share one reader. Generalize managed graph identity, observed enablement and report routing to AccessSpec ID collections; do not keep ambiguous singular aliases. Scope Plan deployment to one ROSpec and its explicitly targeted AccessSpecs, with capacity/ownership verification and acknowledgement-specific cleanup. High-level access can borrow a running confirmed exclusive Plan without resetting finite caller-authored operation counts. Expert attachment has explicit execution-control and observation-only entrypoints; the latter never writes or stops resources. Preserve scalar state projections for convenience without separate mutable state. The final source-derived API inventory is in docs/guides/v3-public-api.md and v3-public-api-reference.md; the inventory is a maintainer review candidate, not a published ABI or hardware certification.

### Ordinary API usability corrections

Name the confirmed deployment start StartPreparedInventoryAsync, not an ambiguous no-argument StartInventoryAsync. Attached memory reads are continuous (Null stop trigger, inventory report timing); temporary tag operations remain count-one. Fluent RF helpers preserve the complete transmitter tuple and merge per-antenna values; trigger helpers replace their corresponding intent. Execution-control attachment requires a Null start trigger and no confirmed/scoped SDK deployment. Automatic expert triggers are controlled explicitly via resource operations with optional observation-only attachment; do not force START or duplicate an existing claim.

### Public design freeze review baseline

Align Zebra typed inventory callbacks with Impinj without new wire paths; preserve vendor-specific options and explicit disabled selections. The reviewed public surface is the regenerated 165-type declaration index and usage/recovery guide. Subsequent public contract changes require explicit maintainer review and evidence; internal defect corrections and necessary device compatibility remain open. Do not confuse design freeze with release or physical certification.
