# v3 runtime regression evidence

2026-12-08; seuic_yanki; Windows; .NET SDK 10.0.401; next/v3; base 010ae529.

- SDK baseline: 125 passed, 0 failed, 0 skipped.
- CompletedInventoryEnumerator_CannotReleaseSuccessorReportOwnership: red (no expected exception), then green; SDK 126 passed.
- UnstartedReportEnumeration_DoesNotClaimReportOutlet and ReusedReportEnumerable_RejectsSecondActiveEnumerator (reader/session): all four cases red, then green; SDK 130 passed; Interop 41 passed.
- QueuedStopFromOldSession_DoesNotStopSuccessor: red (Idle instead of Inventorying), then green; SDK 131 passed, 0 failed, 0 skipped.
- Report acquisition occurs at MoveNextAsync; conflicting consumers fail there. Stop checks expected session under the operation lock.
- Hardware: 192.168.40.87 and 192.168.40.88 responded successfully to read-only LLRP 1.0.1 capabilities queries, with 4 and 8 antennas respectively. Historical identities R420 and FX9600; full firmware/identity and inventory acceptance not yet repeated. No resource/configuration writes.
- No independent review, complete solution test, stress benchmark, or hardware inventory acceptance claimed.

## Inventory plan vertical slice

- 2026-12-08: SDK 134/134, Interop 48/48, CLI 37/37 (Windows .NET 10 Release; each dotnet test exit 0).
- CompileInventoryPlanAsync produces a version-specific ROSpec and optional attached AccessSpec without device mutation or changing intent; 3 compile tests.
- StartInventoryPlanAsync deploys a snapshot that round-trips byte-for-byte through the selected codec. The first scoped lifecycle accepts an empty resource set, one disabled ROSpec with Null start trigger and zero or one disabled AccessSpec explicitly targeting that ROSpec. No implicit replacement.
- Seven new interop cases cover edited priority, custom ID across 1.0.1/1.1/2.0, report delivery, cleanup and repeat start, existing-resource refusal, invalid version/binding, release and stale handle behavior.
- Scoped Stop/Dispose removes the graph; ReleaseInventoryPlanAsync relinquishes local authority without mutating the device. Known external writes/disconnect invalidate the session; uncertain outcome requires explicit recovery. Ownership is local, not an exclusive device lock.
- Temporary restrictions, not the final public API: empty resource set, one AccessSpec, explicit start; retained/deployed plan restart, independent observation state, granular ownership, raw read-only effect classification, reconnect and CLI plan commands remain open. Cleanup after ambiguous ADD and device-side external writers still require fault-injection review. No real-device writes or new hardware acceptance in this slice.
- No commit/push/release performed.

## Resource coordinator extraction

- ResourceCoordinator now owns the scoped plan authority marker, claim/release identity checks, shared ADD/ENABLE/START sequencing and scoped removal.
- Settings-based deployment, configured restart and caller-authored plan deployment use the same wire lifecycle module. Legacy Settings state and scoped lifetime policy still differ and must be unified; no claim that ownership/state architecture is finished.
- Windows Release: SDK 134/134 and Interop 48/48 passed after extraction. No real-reader operations, no commit or push.

## Protocol effects and independent resource observation

- Two interop cases reproduced the v2 raw GET_ROSPECS bug: both Settings and caller-authored plan sessions changed from Inventorying to Idle. Both passed after the change.
- ProtocolResourceEffect uses generated version-specific wire message type constants, not CLR type names or generated file numbering. Known standard non-resource-changing messages preserve the inventory session; unknown/vendor/write messages remain conservative. Invalid frames are rejected before invalidation. Raw caller memory is copied so classification and transmission use the same bytes.
- ObserveResourcesAsync reads both standard resource lists without adopting Settings, acquiring lifecycle authority or ending the active session. Observation freshness is independent from legacy managed Settings synchronization. Partial AccessSpec capacity preflight no longer publishes mixed-age full snapshots.
- Resource snapshot claim flags currently describe active local SDK session claims, not ownership guaranteed by the device; a stopped resource falls outside this temporary definition. Two release/observe cases (ID 765 and reserved ID 14150) verify that the new observation API does not reclaim them. Legacy synchronization/adoption, durable stopped deployment authority, per-resource mutation conflicts and connection-generation handling still need replacement; this is not final V3 state architecture.
- Windows .NET 10 Release: SDK 134/134, Interop 52/52, CLI 37/37, all exit 0. No hardware writes, full solution test, independent review or commit/push.

## Confirmed inventory deployment

- Introduced InventoryDeployment and LlrpReader.AppliedInventory as confirmed local deployment identity (version, ROSpec ID, AccessSpec ID, definition source, confirmation time), not a live device snapshot.
- Both Settings and caller-authored Plan deployment confirm through ResourceCoordinator only after successful wire operations. A generation check prevents publication after an intervening invalidation. Scoped deletion/release, ambiguous external mutations, disconnect and explicit cleanup invalidate confirmation.
- Stopping a retained Settings deployment no longer erases its observation claim. The scoped Plan still removes resources on stop; these lifetime policies are not yet unified. AppliedInventory does not yet store the complete wire definition for replay.
- Removed speculative CurrentInventorySettings assignment from SetDesiredInventorySettings. A capacity rejection retains requested intent without pretending it was applied; the existing capacity test now asserts this.
- Fixed parameterless restart's ordering: PrepareForManagedTakeover must precede creation of the successor report session, otherwise it completes that session before deployment. New virtual interop test covers confirmed retained claim, external deletion, observation without re-claim, and report delivery after restart. Existing custom-plan test asserts confirmation and cleanup.
- Windows .NET 10 Release: SDK 134/134, Interop 53/53, CLI 37/37; all exit 0.
- Legacy reserved-ID takeover and synchronization still need removal, alongside explicit persisted-plan restart and granular mutation effects. The generation guard itself needs deterministic disconnect fault-injection tests. No full solution or real-device write test, independent review, commit or push.

## Retained caller-authored plan lifecycle

- InventoryResourceLifetime exposes RemoveOnStop (single-run default) and RetainOnStop. A retained Plan can stop and restart with the same confirmed deployment through StartInventoryAsync, without reverse-compiling or re-adding the graph. ClearInventoryPlanAsync explicitly removes a confirmed stopped Plan.
- ResourceCoordinator retains a private wire-snapshotted graph and transfers the report-session handle on restart. Scoped disable/removal share the same wire sequence. A delayed Stop from an old session cannot end a successor.
- Before retained restart/clear, read back the definitions and compare encoded parameters after normalizing runtime state. Require the same confirmed deployment, disabled resources and the original resource-set cardinality. Retained stop also verifies the definition. Unknown authority is rejected; explicit ReleaseInventoryPlanAsync relinquishes it without device mutation.
- Interop verifies edited priority, retained AccessSpec, stale session isolation, rejection after expert replacement of a same-ID graph, and both lifetime policies on virtual LLRP 1.0.1/1.1/2.0.
- Windows .NET 10 Release: SDK 134/134, Interop 58/58, CLI 37/37; all exit 0.
- Conservative byte comparison can reject firmware-normalized definitions. No claim of exclusive device ownership, reconnect fault-injection coverage, or physical reader acceptance. The legacy Settings ownership/takeover path still needs replacement; retained plan authority still uses a session marker internally. No commit/push.

## Default ID collision and explicit takeover

- New virtual interop regression reproduced implicit overwrite of a caller-owned default ROSpec ID (14150) before the fix. PreserveForeign StartInventoryAsync(settings) and ApplySettingsAsync now reject the collision without replacing its edited definition; explicit ReplaceAll succeeds.
- Managed preflight queries both resource lists even if capacity is unknown. Counts only confirmed local deployment IDs as replaceable; skips cleanup commands for absent or unclaimed resources. Explicit ReplaceAll checks advertised target capacity before deletion. Clear and parameterless reuse require confirmed local deployment authority.
- Test fixtures now respond to the new read-only preflight. Tests of blind cleanup of absent resources were updated to the new contract; a STOP field-error test now exercises an actually confirmed deployment. Legacy raw-delete recovery test requires explicit takeover when a conflicting resource remains.
- Windows .NET 10 Release: SDK 134/134, Interop 59/59, CLI 37/37; each exit 0. Initial obsolete fixtures failed; an overlapping test run briefly locked the SDK test DLL, resolved before the final successful run.
- Remaining work: Settings preflight claims are local identity, not byte-for-byte definition verification (unlike retained custom Plan); legacy synchronization/projection, failure cleanup, tag-access paths, connection generation races, and full Settings/Plan lifecycle unification require further review. Failed preflight can invalidate prior local state. No physical writes, independent review, full-solution test or commit/push.

## Shared confirmed definition and deployment rollback

- Settings and caller-authored Plan now use InventoryPlanGraph.Create for a wire-snapshotted definition (Settings continues to support configured autonomous start triggers). ResourceCoordinator atomically publishes a ConfirmedDeployment containing both identity and graph, replacing the separate scoped graph field.
- Default-ID replacement under PreserveForeign compares observed definitions with the confirmed graph, ignoring runtime state only. Definition drift rejects implicit replacement; the updated scripted drift test checks no mutation, preserved desired intent and explicit ReplaceAll recovery.
- Both paths use the same acknowledged-resource rollback and graph removal sequence. Rollback checks the deployment generation, reads back the acknowledged resources, compares their definitions, and skips unacknowledged or mismatched resources. Removed obsolete fixed-ID failure cleanup methods. Both custom-plan lifetime policies verify the confirmed graph before normal stop.
- New scripted fault-injection test reproduced START_ROSPEC failure deleting foreign AccessSpec 14151 despite no attached data; red then green. Checks the original exception, removal of its own ROSpec, and no foreign AccessSpec disable/delete.
- Windows .NET 10 Release: SDK 135/135, Interop 59/59, CLI 37/37, each exit 0.
- Remaining: normal Settings stop/clear/restart and legacy state adoption are not yet fully unified; reconnect generation checks are not device-side atomic locks, firmware-normalized definitions need physical validation, and lost ADD acknowledgement is not treated as proof of ownership. Independent review and full-solution test not yet performed. No physical writes, commit or push.

## Shared deployment verification and explicit removal

- ResourceCoordinator.VerifyDefinitionAsync owns the shared definition read-back and validation; Plan stop/restart/clear and Settings clear call it. Caller-authored stopped plans still require an exclusive resource set; Settings clear preserves unrelated resources.
- ClearManagedSettingsAsync now uses the common graph removal sequence instead of direct ID-based deletion.
- New scripted tests check matching-definition cleanup and out-of-band same-ID definition drift. Drift reproduced unsafe deletion before the fix; after the fix, no stop/disable/delete is emitted and the local confirmation is invalidated. Existing attached-data cleanup fixture now models the stopped graph.
- Windows .NET 10 Release: SDK 137/137 and Interop 59/59, exit 0. Normal Settings stop/restart are still separate; full controller extraction, firmware normalization and connection fault-injection remain open. No physical device writes, commit or push.

## Shared normal stop and restart

- Settings stop uses confirmed graph verification and ResourceCoordinator.DisableGraphAsync, replacing the obsolete fixed-ID StopManagedInventoryAsync. Stop preserves confirmation and invalidates observation freshness.
- Configured Settings restart verifies the disabled graph and enables confirmed IDs, not the speculative legacy IDs. Active deployment attachment also verifies the definition before creating a managed report session.
- Two new scripted tests reproduce same-ID out-of-band definition drift before stop or restart; both failed before the fix and pass afterward, with no resource mutation and desired intent retained.
- Stateful ScriptedInventoryResources fixture models acknowledged ADD/ENABLE/START/STOP/DISABLE/DELETE in affected success tests, replacing empty GET responses. Existing drift and concurrency tests remain exercised.
- Windows .NET 10 Release: SDK 139/139, Interop 59/59, CLI 37/37, each exit 0.
- Shared wire lifecycle operations are in place, but legacy high-level state projection, session and authority management, and normal command orchestration still need InventoryController extraction. Strict read-back introduces additional protocol round trips and can reject normalized firmware definitions; benchmark and physical validation are open. No full solution run, independent review, physical writes, commit or push.

## InventoryController session ownership extraction

- Introduced internal InventoryController, owning creation, activation, identity checks and atomic detachment/completion of active InventorySession. All six reader session creation paths use it; no direct _inventorySession field or construction remains in LlrpReader. Captured event sessions use expected-identity completion rather than clearing a successor.
- InventorySession uses an atomic state/terminal flag. Completion is irreversible and idempotent; late state updates cannot resurrect a completed session. New test reproduced Running after completion before the fix, then passed. Two direct controller tests cover stale completion and rejection of concurrent/ended activation.
- Windows .NET 10 Release: SDK 142/142, Interop 59/59, CLI 37/37 (the final two SDK-only tests added after the three-suite run). All exit 0.
- This is session ownership extraction, not complete inventory command orchestration. ResourceCoordinator still has scoped session-based authority marker; reader operation mode/projection, connection-generation fencing and report delivery must be reorganized. No physical writes, full solution test, independent review, commit or push.

## ReaderStateStore and coherent resource observation

- Internal ReaderStateStore now owns desired Settings, legacy current inventory projection, legacy managed synchronization flag, and an atomic ReaderResourceObservation (freshness plus snapshot). ResourceCoordinator still owns confirmed deployment authority.
- All eight complete resource-query publication sites capture an observation generation before GETs. Invalidation/reset increments generation; late publication is rejected. Explicit takeover no longer fabricates an empty observed graph from command acknowledgement. Command transitions do not mark old observations synchronized. ID-less attached-report routing reads freshness and snapshot from one record.
- New virtual interop regression reproduced a stopped snapshot being labeled synchronized after restart, then passed; verifies restart, stop and clear leave old observation stale until an explicit query. Two store tests verify stale/reset invalidation rejects late publication and a fresh generation can publish.
- Windows .NET 10 Release: SDK 144/144, Interop 60/60, CLI 37/37, all exit 0.
- Initial migration scripts stopped before writes because of a count mismatch and PowerShell R alias; corrected scripts passed. This is not a complete reader state machine: runtime mode and legacy projection/adoption remain in LlrpReader; event-driven freshness, full connection-generation fencing and deep immutability of nested protocol objects remain open. No full solution run, independent review, real-device writes, commit or push.

## ConnectionCoordinator and reconnect ownership boundary

- ConnectionCoordinator now owns connection state, device-initiated close marker and lifecycle/operation gates. Connect drains the operation gate before establishing the transport; reconnect closes the old transport first, then drains the gate, resets connection-local state again and establishes the new transport under both gates.
- Connection reset clears confirmed deployment and scoped Plan authority, completes old sessions and clears current inventory projection while preserving desired intent. Reconnect publishes resource observations only; retained device definitions are unclaimed rather than adopted by default ID.
- Two virtual interop cases (Settings and retained custom Plan) reproduced legacy reconnect adoption/lease retention and now pass. Both verify retained resources are foreign and explicit replacement works; stopping the old session cannot stop its successor.
- Initial broader regression identified two initialization admission failures caused by waiting for the operation gate; added readiness checks before and after gate acquisition for public typed/raw protocol and expert resource operations. Original initialization tests now pass.
- Windows .NET 10 Release: SDK 144/144, Interop 62/62, CLI 37/37, all exit 0.
- Remaining: deterministic in-flight and queued operation reconnect fault injection; connection-epoch admission for queued operations, fault/disconnect completion ordering and unguarded protocol paths; full lifecycle orchestration extraction. No full solution run, independent review, physical device tests/writes, commit or push.

## Queued operation connection-epoch isolation

- ConnectionCoordinator publishes a distinct immutable epoch identity on every actual state transition. EnterOperationAsync captures it before waiting and rejects mismatched identity after acquiring the gate, releasing the acquired gate before throwing. Same-state transitions do not create a new identity. All 30 ordinary operation gate acquisitions migrated; two lifecycle acquisitions remain raw gates intentionally.
- Deterministic controller tests cover Ready -> Reconnecting -> Ready while an operation waits, and cancellation without stealing another operation's gate. Initial red test failed to compile before the admission API existed; both then passed.
- Reader integration fault injection holds an old GET_ROSPECS send beyond transport disconnect, queues another GET, and reconnects. Verifies new transport is not opened before old operation exits, old in-flight query fails, queued old query is rejected without sending, reconnect observes the new connection, and no old deployment is resurrected.
- Windows .NET 10 Release: SDK 147/147, Interop 62/62, CLI 37/37, all exit 0 (final SDK-only test addition after three-suite run). No production changes after the three-suite run.
- Remaining: ungated protocol paths and report/event delivery isolation, fault/disconnect completion ordering, complete controller extraction. No full solution run, independent review, hardware operation, commit or push.

## ReportDispatcher ownership and exact channel drop accounting

- Extracted reader-level tag-report buffer, outlet arbitration, event subscription, report routing and tag-access waiters into internal ReportDispatcher. LlrpReader delegates public entrypoints; protocol-dependent missing ROSpec ID policy stays with the reader for now.
- InventorySession now enforces one enumerator even while draining a completed session. Both session and reader-level bounded channels use the actual DropOldest callback for counting instead of a racy pre-write count. Rejected writes to a completed channel do not count as evictions. Waiter predicate and match exceptions are contained.
- Two deterministic tests failed on the old implementation: concurrent drain of a completed session, and rejected write inflating overflow count. Both now pass, including retained latest EPC verification.
- Windows .NET 10 Release: SDK 149/149, Interop 62/62, CLI 37/37, each exit 0.
- First extraction script stopped before writing due to a whitespace anchor mismatch; corrected and verified. Event callbacks (including overflow) are still synchronous on the publisher path; connection-level report epoch/buffer isolation, outlet release at inventory end, and callback dispatch/backpressure remain open. No full solution run, independent review, physical writes, commit or push.

## Bounded asynchronous tag-report events

- ReportDispatcher uses a single lazy background event worker with a capacity-bounded DropOldest event queue and coalesced overflow notifications. Tag-report event handlers no longer run on the protocol pump. Subscriber exceptions are isolated per handler. Reader-level DroppedTagReportCount measures cumulative actual evictions for both stream and event outlets; connection-reset discards are not counted as overflow.
- Connection reset invalidates delivery generation, clears queued event/stream reports and old waiters, and releases inactive connection-level outlet ownership. Active reader enumerators and subscriptions survive reset; a delivery already claimed by a consumer or running callback cannot be recalled. Disposal signals worker completion without waiting for arbitrary application callbacks.
- Scripted transport test reproduced missing KEEPALIVE_ACK while a tag observer blocked (timeout before fix, pass after). Three direct dispatcher cases verify exact bounded-queue eviction/order, exception isolation, reset of pending callbacks/overflow, and stream backlog isolation.
- Windows .NET 10 Release: SDK 153/153, Interop 62/62, CLI 37/37, all exit 0.
- Scope: other reader events, extension contributors, raw message stream, already-running callbacks and full inventory-end outlet policy remain to review. No physical device tests, full solution test, independent review, commit or push.

## Observational device event dispatch

- ReaderEventDispatcher separates GPI, antenna, keepalive receipt/timeout, device buffer warning/overflow and reader exception notifications from protocol and tag-report processing. One lazy serial worker, bounded queue with nonblocking reject-new policy, per-handler exception containment; DroppedReaderEventCount exposes cumulative queue rejection. Internal keepalive timestamp and managed ROSpec state changes remain on the protocol path.
- Reset drops unclaimed device notification backlog; disposal stops accepting new notifications without waiting on arbitrary subscriber code. Already claimed callbacks may finish later. ConnectionChanged/ErrorOccurred and extension contributors retain their existing execution semantics.
- Scripted test reproduced blocked KEEPALIVE_ACK with a slow KeepaliveReceived subscriber; after the fix both ACKs arrive while the subscriber is still blocked. Two dispatcher tests verify reject-new ordering, reset, exception isolation and exact count.
- Windows .NET 10 Release: SDK 156/156, Interop 62/62, CLI 37/37, exit 0. Final two SDK-only tests added after the three-suite run, no production changes between runs.
- Remaining: inactive report outlet release at inventory end, raw message backlog, extension contributor contract, broader orchestration/API review and full solution validation. Source remains uncommitted per user direction; documentation checkpoint f4a449b exists. No physical tests or push.

## Inventory lifetime report outlet boundaries

- InventoryController session activation/completion and ReportDispatcher arbitration now share one internal delivery gate. No user callbacks run under it. Internal lifecycle notifications invalidate captured delivery epochs and release inactive connection-level outlets on session end; successor activation clears pending connection-level backlog while preserving active subscriptions/stream enumeration.
- A stopped session can drain its own reports. Active connection-level observers may drain tail reports until the next inventory; unclaimed old backlog is discarded at successor activation, not counted as capacity overflow. An already claimed delivery cannot be recalled. This is an SDK queue boundary, not proof that a late device frame belongs to a specific run when wire identifiers are reused.
- Three direct regression cases reproduced inactive Event/ReaderAsync outlet retention and successor stream reading the previous inventory's report; all pass after the change. Existing mutual exclusion within an active inventory remains tested.
- Windows .NET 10 Release: SDK 159/159, Interop 62/62, CLI 37/37, all exit 0.
- Remaining: raw messages, extension callbacks, command orchestration/ownership convergence, API and full-solution review; physical device tests not performed. Source and new evidence uncommitted, document checkpoint f4a449b unchanged. No push.

## Observation authority and explicit restart convergence

- All full resource observation publication sites compare the confirmed ROSpec and optional AccessSpec wire definitions (normalizing runtime state only). Missing or changed definitions invalidate that exact claim; the actual observed graph remains synchronized and is marked unclaimed. QuerySettings/SynchronizeState no longer adopt default IDs. Reverse parsing is confined to presentation of a matching Settings deployment, with only its claimed AccessSpec included. Original submitted Settings are retained rather than overwritten with a lossy reverse projection.
- Three scripted drift cases (QuerySettings, SynchronizeState, ObserveResources) and one virtual unclaimed default-ID case failed against the old behavior and pass after correction. They verify loss of AppliedInventory, preservation of DesiredSettings, raw graph visibility and explicit takeover recovery.
- Parameterless PreserveForeign StartInventoryAsync and internal configured StartAsync now share StartConfirmedSettingsCoreAsync. They require a confirmed Settings deployment and verify the actual definition/runtime before starting or joining a running confirmed resource. No implicit redeployment from DesiredSettings after expert mutation; explicitly pass Settings for preserving-foreign redeployment, or opt into ReplaceAll. Removed JSON-based settings equality/redeployment decision and unused forceTakeover parameter. Retained custom-plan path remains separate.
- Two existing virtual deletion/recovery cases were changed to require explicit redeployment; both reproduced implicit reconstruction before the fix and pass afterward. Enabled but not running ROSpec is currently rejected by confirmed Settings restart rather than implicitly redeployed. Natural trigger-end and AccessSpec runtime combinations require further review, including actual reader normalization. Reconciliation of observations is not a device-side atomic claim.
- Final Windows .NET 10 Release: SDK 161/161, Interop 63/63, CLI 37/37, exit 0. Six targeted red cases in this round, net increase of three test cases.
- Remaining: unify scoped authority with deployment lifetime independent of session, preflight-before-takeover ordering, tag-access lease and full command orchestration, review API docs/CLI/Demo, full solution and physical validation. No source commit, push or physical writes.

## Scoped resource authority independent of inventory sessions

- ResourceCoordinator now owns immutable PlanAuthority (ROSpec ID, optional AccessSpec ID, resource lifetime), not an InventorySession. Removed scoped session transfer on retained restart. Stop/clear operate on confirmed deployment IDs; stale session stop remains guarded by InventoryController identity.
- Scoped claim acquisition and deployment generation are established under one lock, using the generation captured before resource preflight. Reset clears scoped and confirmed authority under that lock. Release compares the lease identity and invalidates its generation, preventing a stale release or late claim from affecting successor authority. Uncertain outcomes still retain the local conflict marker until explicit release or connection reset.
- Reader uses the new scoped authority in start, stop, restart, release, clear and ROSpec event routing. Session and deployment lifetimes are distinct. ClearDesiredManagedState no longer implicitly invalidates deployment; its callers explicitly establish or invalidate authority.
- Two direct coordinator tests cover independent session replacement, lifetime retention, invalidation without losing the conflict marker, and stale claim/release rejection after reset. Red phase failed to compile before the new internal API was introduced; green phase and existing virtual retained-plan/reconnect tests pass.
- Windows .NET 10 Release: SDK 163/163, Interop 63/63, CLI 37/37, all exit 0.
- Remaining: unify business orchestration across Settings/Plan, preflight-before-takeover ordering, tag-access lease ownership and failure cleanup; cross-connection/event races and full solution/independent/hardware validation remain open. No source commit, push or physical writes.

## Tag access serialized lifecycle and uncertain response recovery

- Single-operation and sequence entrypoints share one operation boundary from preflight through cleanup. Compile before mutation, select a free temporary AccessSpec ID, require confirmed Settings authority for reuse, and preserve preexisting DesiredSettings. Cleanup uses independent cancellation and confirms acknowledged temporary AccessSpec definitions before removing them.
- Two cancellation tests reproduced leaked temporary ROSpecs and now pass. A subsequent queued-start test confirms temporary cleanup precedes the successor ADD_ROSPEC and does not stop/delete the successor. The latter finished with SDK 166/166.
- An unconfirmed ADD is not evidence of ownership. Query its ID: if absent, ordinary inventory recovery proceeds; if present, preserve the unclaimed AccessSpec, disable a verified inventory started for access, and invalidate authority. Two absent-resource tests reproduced leaks/lost AttachedData recovery and now pass (SDK 168/168 recovered after the development host reconnected). One present-resource test passes and verifies retained disabled AccessSpec/ROSpec without blind deletion.
- AttachedData recovery now uses observed ROSpec runtime and a fresh definition/state check before ENABLE. A cancelled unacknowledged DISABLE that never took effect previously caused a duplicate ENABLE; the red case failed with one unexpected enable. Both applied/not-applied cases now pass and retain the confirmed running inventory.
- Final Windows .NET 10 Release: SDK 171/171, Interop 63/63, CLI 37/37, each exit 0. No skipped tests. No production source commit or push.
- Remaining: uncertain cleanup when device queries fail or external writers race readback, natural inventory termination, connection/fault cleanup, preflight-before-takeover, common Settings/Plan orchestration, API/CLI/Demo review, full solution and hardware validation. Local authority is not an atomic device-side lock. No physical device operations.

## Settings deployment preflight and orchestration convergence

- StartInventory(Settings), explicit ReplaceAll restart, internal sessionless start, ApplySettings inventory deployment and TagAccess temporary inventory now share StartManagedInventoryCoreAsync. Removed resourcesAlreadyCleared and duplicate ApplySettings deletion/deployment sequence. Full graph is materialized before mutation; capacity/authority preflight runs before takeover/session completion, and BeginSettingsDeployment validates the captured generation. A new report session is installed after old resources are removed and before enabling the new graph.
- DesiredSettings retains the requested intent on a rejected preflight (existing contract), but setting intent no longer changes legacy managed IDs. Apply-only deployment records Disabled runtime rather than Enabled. Genuine definition drift can still invalidate authority during observation; a simple collision/capacity rejection must not.
- Two deterministic regression cases (replacement Start while stopped, Apply while running) inject an unclaimed conflicting AccessSpec. Old implementation lost AppliedInventory in both cases. New implementation preserves original claim, submitted current settings, runtime/mode, active session and fresh observation, with only GET operations emitted.
- Windows .NET 10 Release: SDK 173/173, Interop 63/63, CLI 37/37, all exit 0. No skipped tests.
- Remaining: unify Plan and Settings orchestration/lifetimes and remove legacy runtime fields; event race during replacement, connection reset/fault ordering, actual foreign-resource changes between preflight and mutation, full solution/API/CLI/Demo review and physical validation. Local checks cannot provide an atomic device-side takeover. No source commit, push or hardware writes.

## Common Settings and caller-authored graph deployment

- Settings and Plan reserve their authority only after their respective preflight, then use DeployInventoryGraphCoreAsync for preparation, session activation, wire deployment, generation/active-session verification, confirmation, runtime publication and rollback. Settings replacement/configuration and Plan empty-set/lifetime rules remain distinct. The original validated wire graph is deployed without reverse compilation.
- Removed duplicate Plan confirmation and nested rollback handling. Plan now checks cancellation before authority reservation. Settings now also verifies the activated report session still belongs to the current operation before confirmation. Failed Plan deployment retains the existing uncertain authority marker until explicit release.
- Two new characterization tests exercise START_ROSPEC rejection for Settings and Plan with AttachedData, acknowledged graph cleanup, original error preservation, Plan conflict-marker release and subsequent successful Settings deployment. Both passed before and after the refactor; these are behavior-preservation tests, not newly reproduced bugs.
- Windows .NET 10 Release: SDK 175/175, Interop 63/63, CLI 37/37, all exit 0, no skipped tests.
- Remaining: common stop/restart orchestration, legacy runtime fields and natural trigger-end races, raw protocol/extension boundaries, full solution review and physical validation. No source commit, push or physical writes.

## Confirmed inventory stop and restart convergence

- Settings and scoped plans share StopConfirmedInventoryCoreAsync and RestartConfirmedInventoryCoreAsync. Both verify the confirmed graph, check authority/session identity, and use the common disable/remove/enable wire operations. Settings retains resources; Plan follows its explicit lease lifetime. Scoped restart continues to require a disabled exclusive graph, whereas Settings may join a confirmed running deployment. Foreign attached inventory remains separate.
- Stop marks resource observation stale before mutation, and completes the captured session rather than whichever session happens to be active later. Removed the duplicate managed ROSpec and AttachedData AccessSpec ID fields; commands use the confirmed deployment.
- Two added characterization tests verify stop/restart retains the identical claim and definition, does not ADD/DELETE resources, disables both specs, and ignores old-session Stop. Both passed before and after refactoring.
- Windows .NET 10 Release: SDK 177/177, Interop 63/63, CLI 37/37, all exit 0, no skipped tests.
- Remaining: natural trigger/end state transitions, redundant runtime flags, connection fault ordering and raw protocol/extension boundaries; full API, CLI/Demo, independent and physical validation. No source commit, push or hardware writes.

## Runtime state publication and ROSpec event observation freshness

- Removed two write-only legacy observed-managed-resource/runtime fields. ReaderStateStore now publishes immutable ReaderRuntimeState containing Operation and ResourceMode; reader RuntimeState exposes the coherent pair, with existing individual properties projecting from it. Joint transitions publish both together; deliberate intermediate phase changes preserve the other component via compare/exchange.
- ROSpec event projections invalidate the resource observation generation while preserving the last raw snapshot and confirmed definition authority. This also applies to notifications for foreign ROSpecs, which can affect whether ID-less reports are safe to route.
- Two deterministic tests (Settings and retained Plan) observed an unchanged Synchronized snapshot after an end event before the fix; both pass afterward, including historical snapshot retention, claim retention and session state.
- Windows .NET 10 Release: SDK 179/179, Interop 63/63, CLI 37/37, all exit 0; no skipped tests.
- Scope: coherent local state publication is not atomic with device commands, authority or session state. Natural end vs preemption semantics and event/command races remain to resolve, as do connection fault boundaries and full solution/API/hardware validation. No source commit, push or hardware writes.

## Start acknowledgement versus ROSpec event ordering

- Initial deployment and retained restart now capture matching ROSpec runtime events in a pending start context. Session activation, event capture and final acknowledgement publication share the InventoryController delivery gate; no wire awaits occur under that gate. Successful START confirmation no longer overwrites the latest captured event or mistakes a natural end for loss of authority.
- Four scripted cases inject an End_Of_ROSpec notification and process it before the START response, for Settings and Plan, initial deployment and restart. Previously Settings threw and rolled back, while Plan reported Running. All four now pass: retained definition claim survives, reported runtime is stopped, Settings completes its report session, Plan retains its cleanup handle.
- Connection resource reset clears the pending start context under the same gate. The SDK still cannot distinguish late device events carrying reused ROSpec IDs; the pre-existing projection of End/Preemption to Disabled remains unchanged. Actual enabled/inactive semantics and stop/observation/fault races remain separate review items.
- Windows .NET 10 Release: SDK 183/183, Interop 63/63, CLI 37/37, all exit 0, no skipped tests.
- No source commit, push or physical reader operations.

## ROSpec execution notifications versus resource disablement

- GS1 LLRP 2.0 (January 2021), figure 5 and section describing figure 6, distinguishes active-to-inactive execution completion/preemption from disablement: https://ref.gs1.org/standards/llrp/2.0.0/ (pp. 17-19). All three version-specific event projectors preserve Started, Ended and Preempted, including preempting ROSpec ID; end/preemption projects Enabled (inactive), not Disabled. An execution event alone is not a fresh device readback.
- Pending start context retains the full event projection. One-shot Settings execution completes its report session with Enabled state; Plan keeps its explicit cleanup handle. Periodic/GPI Settings remain armed across execution end notifications. Confirmed reader-level Stop can disable a naturally ended inactive Settings graph without sending STOP_ROSPEC unnecessarily, including disabling attached AccessSpec; subsequent restart retains the same definition. Explicit stopping phase owns final command-state publication instead of accepting an overlapping execution event as a disable acknowledgement.
- Two new scripted regression tests model inactive ROSpec with still-enabled AttachedData after natural end or preemption; old code reported Disabled. Both now pass and verify actual disablement, no redundant STOP, retained claim, and restart. Prior four early-end-before-START-ack cases and two observation-freshness cases now assert Enabled instead of the previous incorrect Disabled. Existing cross-version event projection assertion checks kind and preempting ID.
- Windows .NET 10 Release: SDK 185/185, Interop 63/63, CLI 37/37, all exit 0, no skipped tests.
- Remaining: dedicated periodic/GPI multi-run tests and observation reconciliation while armed; true protocol readback for events emitted as a side effect of DISABLE/DELETE, late reused-ID notifications, attached-start races and fault/reset ordering. Retained inactive restart currently requires explicit stop/disarm first. Public termination-reason API is not yet designed; kind is retained internally. No physical validation, source commit or push.

## Connection teardown drains operations and decoded message backlog

- Baseline 1596414. Disconnect, dispose, pump failure and connection-attempt failure drain the operation gate after terminating the old transport/pump, then reset local resource authority, state and pending deliveries. Connect stops an obsolete pump before initialization; connect/reconnect no longer change protocol adapters or reset resource state before the old operations have drained. Unconsumed decoded-message backlog is discarded at reset; ReadMessagesAsync remains open across reconnect. Already delivered/claimed messages cannot be recalled.
- TagAccess report wait now observes the session termination task in addition to user cancellation/timeout, so draining the operation gate does not wait for the full tag report timeout after disconnection.
- Three deterministic red/green cases: explicit reconnect and disconnect/connect formerly delivered old KEEPALIVE 901 rather than new 903; Disconnect formerly returned while an old ObserveResources send was still held. All now pass. Two additional verification cases cover explicit disconnect and transport failure while tag access awaits a report with a one-minute timeout; both complete within the test's three-second bound and clear local authority/state.
- Windows .NET 10 Release: SDK 190/190 (rerun after adding two tests), Interop 63/63, CLI 37/37; all exit 0 and no skipped tests. Production code unchanged between the two runs.
- Remaining: transport implementations that ignore cancellation/never terminate, callback/extension reentrancy and ungated protocol entrypoints, Ready publication during reconnect initialization, periodic/GPI observation reconciliation, actual reader resource residue after fault. No claim of device-side deletion on disconnect. No hardware writes, new source commit or push.

## Ready publication and report polling operation boundary

- Reconnect now remains Initializing while querying the standard resource graph and attempting held-event/report release. It checks cancellation, disposal and connection health before publishing Ready. The existing best-effort policy for held-event release failures remains unchanged.
- All three version adapters route the internal GET_ROSPECS, GET_ACCESSSPECS and GET_READER_CONFIG transactions through TransactInternalReadAsync, which permits internal reads in Initializing or Ready. Reconnect observation uses the adapter directly while holding both lifecycle and operation gates, rather than calling the public resource service via an ambient bypass. External resource and raw protocol entry points still require Ready.
- GetTagReportsAsync now uses the epoch-aware operation gate and rechecks readiness after acquisition. It cannot issue GET_REPORT from an operation queued on a previous connection.
- Two red/green lifecycle tests held reconnect observation or an old query. Previously reconnect published Ready before observation finished, and GET_REPORT was sent concurrently with the held query. Both now pass: public query/report fetch rejects during initialization, queued fetch fails on disconnect without sending GET_REPORT.
- Windows .NET 10 Release: SDK 192/192, Interop 63/63, CLI 37/37; all exit 0 and no skipped tests. Production and tests remain uncommitted atop 1596414.
- Remaining: scoped initialization extension connection lifetime, contributor reentrancy and ambient internal resource scopes, event/observation ordering during reconnect, periodic/GPI multi-run reconciliation, full solution and hardware acceptance. Internal read helpers are not a public bypass. No physical writes or push.

## Scoped extension initialization connection

- Each IReaderExtension.InitializeConnectionAsync invocation receives its own temporary IReaderConnection, instead of one shared object checking only the Initializing enum. Both transaction admission and NextMessageId reject expired handles, including while another extension or a successor connection is initializing. The underlying extension transaction method is private.
- Scope close revokes admission, cancels its linked lifetime token and drains admitted transactions before the next initializer or capability query. Caller cancellation is linked with initialization lifetime. The existing Impinj enable-extensions command and Zebra/Seuic vendor logic are unchanged. The abstraction documents that the handle must not be retained and transactions should be awaited.
- Two red/green cases demonstrate that a retained handle previously sent ENABLE_ROSPEC during another extension callback (same connection and reconnect). Both now reject before transmission. An additional test leaves a one-minute transaction outstanding and confirms it is cancelled before the next extension starts.
- Windows .NET 10 Release: SDK 195/195, Interop 63/63, CLI 37/37; all exit 0, no skipped tests.
- Limits: cancellation cannot undo an already transmitted device mutation or guarantee that a non-cooperative transport terminates. This is an initialization capability lifetime, not a security sandbox for arbitrary extension code. Contributor callback reentrancy, ambient internal-resource scope escape and periodic/GPI observation reconciliation remain open. No physical reader writes, new source commit or push.

## Explicit internal resource wire boundary

- Removed AsyncLocal resource-operation depth and ambient bypass scopes. RoSpecService and AccessSpecService expose internal CoreAsync wire methods for the operation-gate owner; ResourceCoordinator and LlrpReader internal orchestration call those explicitly. Public expert resource queries and mutations always enter the epoch-aware operation gate; a public mutation invalidates confirmed resource authority even when invoked from a previously captured internal execution context.
- A regression test captures execution context in a transport callback during managed preflight, defers a public ROSpec deletion until deployment finishes, then checks confirmed authority/session invalidation. The old path left the claim intact and failed subsequent session cleanup because its device definition was gone. With the ambient bypass removed, the public mutation clears the claim and completes the session. The test lets the reader own cleanup so disposal does not mask its assertions.
- Windows .NET 10 Release: SDK 196/196, Interop 63/63, CLI 37/37; all exit 0, no skipped tests.
- Limits: this separates explicit internal entrypoints from external ones; internal CoreAsync callers must still own the operation gate. Synchronous callback reentrancy can still deadlock if it waits on a public operation while the gate is held. AddDefault compilation ordering, contributor callback policy, state observation races, configuration/protocol service extraction and full hardware acceptance remain open. No new source commit, push or physical reader writes.

## Extension callback reentrancy denial

- ConnectionCoordinator tracks active extension callbacks through a denial-only execution-context scope. It never grants wire access or bypasses OperationGate. Active scopes reject reentrant operation admission and lifecycle entry (including Dispose before its side effects); closed scopes no longer block deferred work. Nested scope ancestry preserves outer denial.
- Wrapped extension matching, individual initialization callbacks, default settings, inventory, settings query/apply and tag-report contributors (including parameter enumeration). Initialization may still use its explicitly scoped IReaderConnection; no changes to vendor commands.
- Two regression cases exercise synchronous inventory contributor reentry through public GET_ROSPECS or Disconnect. The initial unbounded Disconnect repro deadlocked and its test process tree was terminated; the bounded test then reproduced timeout/cancellation for both cases. After the fix, both reject immediately with InvalidOperationException, keep the reader connected, and allow ordinary resource queries after callback return.
- Windows .NET 10 Release: SDK 198/198, Interop 63/63, CLI 37/37; all exit 0, no skipped tests.
- Scope: this protects same-reader calls that flow the execution context; it is not a sandbox against arbitrary code, deliberately suppressed context, unrelated threads, or a contributor that blocks the message pump without reentering an API. No claim of general callback isolation or stream-wait deadlock prevention. AddDefault compilation ordering, atomic configuration/GPO writes, protocol service extraction, periodic/GPI reconciliation and independent/hardware validation remain open. No new source commit, push or physical writes.

## Configuration service and targeted GPO write

- Extracted ConfigurationService for configuration query/apply translation and settings extension contributions, with the existing denial-only callback scope. Reader retains operation admission and desired-settings orchestration.
- GS1 LLRP 1.0.1 section 12.1.3 and 1.1/2.0 section 13.1.3 define SET_READER_CONFIG in terms of specified parameters. Version 2.0 page 70: https://ref.gs1.org/standards/llrp/2.0.0/. All three adapters now support a single-port SET_READER_CONFIG with only GPOWriteData and no factory reset, unrelated standard fields or vendor custom items. SetGpoAsync uses one epoch-checked operation instead of querying and replaying all settings/resources. Existing desired intent is patched only after successful acknowledgement; no complete intent is fabricated from a standalone port write.
- Strengthened the existing scripted GPO test: old code sent an unrelated event notification specification; the new test checks exact parameter isolation, no GET_CONFIG/GET_ROSPECS/GET_ACCESSSPECS, no resource deletion and no fabricated desired settings. Two additional active-inventory cases verify successful/failed writes preserve the existing deployment and session, and update intent only on success.
- Windows .NET 10 Release: SDK 200/200 (rerun after two new cases), Interop 63/63, CLI 37/37; all exit 0, no skipped tests. Production code unchanged between runs.
- Limits: dedicated GPO wire assertions currently cover 1.0.1, while 1.1/2.0 adapters compile and pass existing interop regressions. No physical GPO writes or independent hardware verification. Lost acknowledgements do not prove the device state is unchanged. Full configuration apply is still a distinct broad write; configuration freshness and remaining compiler/protocol extraction remain open. No new source commit or push.

## Reader protocol access extraction

- ReaderProtocolAccess now owns the four public typed/raw transaction and send entrypoints, operation-gate admission, exact-frame validation and resource-effect invalidation, plus the shared session transaction encoder, response matcher, decoder, timeout diagnostics and response error conversion. The facade retains internal initialization/lifecycle admission checks and delegates transaction execution. Reconnect event release and close acknowledgements reuse the shared session sender. Public interface signatures and existing conservative resource-effect policy are unchanged.
- Added a bounded red/green raw-response-matcher reentry test: a synchronous public resource query inside the matcher previously waited on the operation gate until cancellation. The matcher now runs in the denial-only callback scope; reentry fails immediately with InvalidOperationException, and the original raw response completes normally.
- Windows .NET 10 Release: SDK 201/201, Interop 63/63, CLI 37/37; all exit 0, no skipped tests.
- Limits: the user-supplied matcher still must be quick and non-throwing; the callback guard does not isolate arbitrarily blocking code. Reader retains unsolicited-frame processing, keepalive handling and the shared registry for resource compilation. InventoryCompiler extraction, expert AddDefault compilation ordering, configuration observation and periodic/GPI reconciliation remain open. No new source commit, push or physical reader writes.

## Inventory compiler and expert default compilation admission

- Extracted InventoryCompiler: antenna normalization, ROSpec and AttachedData compilation, inventory contribution context and duplicate-contributor checks. Compilation captures initialized metadata and the negotiated adapter; both parts of a compiled plan use the same adapter. Reader retains validation, operation admission, deployment and authority orchestration. Existing version-specific wire compilers remain unchanged.
- Expert AddDefaultAsync now enters the epoch-aware operation gate before compilation, checks readiness and cancellation before compilation and again before ADD, and invalidates authority only after entering the wire mutation path. A compilation failure does not itself invalidate a confirmed deployment.
- New red/green test holds a resource query and cancels a queued AddDefaultAsync. Previously the vendor inventory contributor ran before operation admission; now neither compilation nor ADD occurs. Two existing compiler-context/antenna tests now exercise the public CompileInventoryPlanAsync path instead of reflection or a facade internal compilation method.
- Windows .NET 10 Release: SDK 202/202, Interop 63/63, CLI 37/37; all exit 0, no skipped tests. Reader facade is 3,726 lines, down from 3,799 at the preceding protocol extraction.
- All nine planned first-pass module boundaries are now represented in code; this is not final architectural or release acceptance. Remaining work includes periodic/GPI multi-execution and stale observation reconciliation, attached-start event races, complete solution/regression and independent API review, CLI/Demo migration and physical reader validation. No new commit, push or physical writes.

## Triggered Settings runtime reconciliation

- Second-stage baseline bfcbe80 contains 20 changed files and the 302-test result. Third-stage changes remain uncommitted.
- QuerySettingsAsync, SynchronizeStateAsync and ObserveResourcesAsync now reconcile only confirmed Settings runtime from the actual wire ROSpec state. Enabled/Inactive periodic or GPI inventory remains armed; actual Disabled completes the Settings session while preserving a matching definition claim. A non-triggered inactive execution is treated as ended. Snapshot publication and runtime reconciliation share DeliveryGate with event processing, so an event cannot interleave between these two publications. Generation-invalidated observations still reject. Internal deployment preflight does not request runtime reconciliation. Reverse parsing is now presentation-only.
- Six red/green cases cover periodic and GPI start triggers across all three public observation paths, two simulated execution cycles, then an external disable without an event. The fixture initially needed an explicit configuration response and generic event handler type; after those test fixes, all six reproduced the runtime defect. The first full run exposed a regression in ExpertDeleteOfManagedRoSpec_RequiresExplicitRedeployment: an old CurrentInventorySettings projection survived after authority loss. Fixed by clearing the projection during explicit observation when no confirmed Settings deployment exists; existing test expectations unchanged.
- Final Windows .NET 10 Release: SDK 208/208, Interop 63/63, CLI 37/37; all exit 0, no skips.
- Limits: dedicated tests use scripted 1.0.1 trigger events and state transitions, not actual RF timing or physical GPI signals. Caller-authored Plan and attached-session runtime reconciliation, observation invalidation/retry policy during continuous events, late events and external AccessSpec runtime changes remain open. No physical writes, push or third-stage source commit.

## Plan and attached-session runtime reconciliation

- Extended explicit public resource observation reconciliation to active caller-authored Plan and attached sessions. Matching Plan definitions retain confirmed authority and the cleanup handle when the observed ROSpec becomes Inactive or Disabled. Existing RemoveOnStop and RetainOnStop policies remain effective. An attached run ends on observed Inactive, Disabled or missing ROSpec, without claiming or deleting foreign resources; a completed handle performs no further STOP.
- Five deterministic red/green cases: two Plan lifetimes formerly reported Running after external execution end; three attached-session cases formerly remained active after external end, disable or deletion. All now pass. Final Windows .NET 10 Release: SDK 213/213, Interop 63/63, CLI 37/37; all exit 0, no skips.
- Scope: active Plan reconciliation only; a stopped retained Plan externally restarted without an active handle remains an open policy question. Attached sessions are matched by ROSpec ID, not an exact frozen definition; same-ID replacement, start/acknowledgement races, observation retry under continuous events and AccessSpec state drift remain open. Missing attached resource completes its local handle as Disabled, not a claim that the missing definition is present. No physical writes, new commit or push.

## Attached run identity and start readback

- Attached runs capture the normalized encoded ROSpec definition at admission (only runtime state excluded). Explicit observations and STOP preflight compare that definition. A same-ID different-definition observation ends the old handle and reports StateUnknown; direct Stop rejects the replacement before transmitting STOP. Missing/inactive targets complete locally without a redundant STOP. STOP success retains the prior attached-session completion API semantics.
- Attached start activates with the observed state and publishes Starting; after START, stable readback reconciles the actual run only if the same session remains current. An execution-end event that already completed the handle cannot be overwritten by unconditional Inventorying publication. No definition ownership is acquired.
- Four deterministic red/green cases: fast natural end with and without an execution notification, and same-ID replacement with observation first or direct Stop. All passed. Final Windows .NET 10 Release: SDK 217/217, Interop 63/63, CLI 37/37; all exit 0, no skips.
- Limits: normalized definition comparison cannot distinguish identical-definition replacement or eliminate the wire TOCTOU window between GET_ROSPECS and STOP. A notification during an observation can still invalidate it; retry policy and late notifications remain open. Attached run does not claim AccessSpecs. No physical writes, source commit or push.

## Bounded resource observation retry

- Unified explicit ObserveResourcesAsync, SynchronizeStateAsync, QuerySettingsAsync and reconnect resource readback through ObserveResourcesCoreAsync. While holding OperationGate, each attempt reads the complete ROSpec/AccessSpec pair, checks cancellation and connection readiness, and publishes only the matching observation generation under DeliveryGate. A rejected generation is retried up to three total attempts. TryPublishObservation distinguishes invalidation from other exceptions; transport/protocol failures, cancellation and connection loss are not retried. QuerySettingsAsync reads configuration only once.
- Six red/green tests cover the three public observation APIs with a single invalidating event or continuous invalidations. A transient event now causes a second complete read pair and publication of the updated running state. Continuous invalidations stop after three pairs, preserve the previous Stale snapshot and active session/confirmed definition, and throw InvalidOperationException. All six failed before the change. Windows .NET 10 Release: SDK 223/223, Interop 63/63, CLI 37/37; all exit 0, no skips.
- Scope: reconnect uses the same bounded path and passed existing regression coverage, but has no dedicated continuous-event retry test yet. Three attempts are an internal policy, not a wall-clock deadline; cancellation and per-transaction timeout still apply. Deployment preflight and attached-start direct observation sites remain single-attempt and fail closed. No atomic device snapshot is implied. Remaining: those direct sites, AccessSpec runtime drift and stopped retained Plan runtime policy, full solution/API and hardware acceptance. No new commit, push or physical writes.

## Observed AccessSpec enablement mismatch

- ReaderResourceSnapshot now exposes nullable ManagedRoSpecState and ManagedAccessSpecEnabled for the matching confirmed graph, plus HasManagedAccessStateMismatch (comparison of enablement, including Inactive ROSpec as enabled). A matching definition can remain owned despite runtime drift; the observation itself is fresh even when the Settings projection is not synchronized. No observation sends repair commands. The mismatch is informational for caller-authored plans, whose finite AccessSpecs may legitimately differ.
- Two red/green Settings cases exercise external AccessSpec disable during inventory and external AccessSpec enable after Stop. Previously both reported IsManagedStateSynchronized=true. Now they preserve the claim and intent, preserve the ROSpec execution/session state, expose actual AccessSpec enablement and clear the legacy synchronization flag. A subsequent consistent read restores the flag without mutation.
- Windows .NET 10 Release: SDK 225/225, Interop 63/63, CLI 37/37; all exit 0, no skipped tests.
- Limits: this is readback detection, not asynchronous AccessSpec monitoring, automatic recovery, or proof of tag access success. Dedicated Plan mismatch and tag-access borrowing of pre-disabled resources remain untested in this slice. Stopped retained Plan external restart policy and single-attempt direct observation sites remain open. No new source commit, push or physical reader writes.

## Retained plan external execution and unified observation entrypoints

- A confirmed retained Plan with no active local handle now reflects external execution notifications and observed ROSpec runtime, without creating a session. Restart and Clear require a fresh matching exclusive graph with both resources disabled; an enabled/running or nonexclusive graph is rejected without discarding matching definition authority. Reader-level Stop explicitly verifies and disarms the retained graph even when there is no active session. An old completed handle remains a no-op. Definition mismatch still revokes confirmed authority.
- All paired resource snapshot publication entrypoints now use the bounded observation helper, including Settings/Plan preflight, attached admission and post-START readback. Preflight does not perform public runtime reconciliation. Attached readback reconciles only the original still-current handle under DeliveryGate, never a replacement or a previously completed session. Only reads are retried; no ADD/ENABLE/START is replayed.
- Eight deterministic red/green cases: retained Plan external restart, observed or first discovered by Restart/Clear (four); single invalidation during Settings, Plan, attached preflight or attached post-start readback (four). All failed before their corresponding fix and passed afterward. Windows .NET 10 Release: SDK 233/233, Interop 63/63, CLI 37/37; all exit 0, no skipped tests.
- This closes the planned first-pass runtime reconciliation slice, not a claim of perfect distributed atomicity. Identical-definition replacement and device-side GET/write races remain inherently unobservable; late events, finite AccessSpec disappearance, tag-access recovery, and continuous invalidation beyond the bounded retry policy remain review topics. New targeted tests are scripted 1.0.1; cross-version existing interop passed but dedicated hardware and complete solution/API review are still pending. No new commit, push or physical reader writes.
