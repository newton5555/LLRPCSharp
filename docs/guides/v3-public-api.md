# LLRPCSharp V3 public API — contract and design baseline

Status: released V3.0.0 contract and frozen design baseline. The original design review was based on dafe066; current release and acceptance scope are recorded in the release notes and checklist. Freeze new public API design by default; any signature or semantic change requires explicit maintainer review. This is the V3 design baseline, not a physical-device acceptance report. The [3.0.0 release notes](../releases/v3.0.0.md) record the released baseline; the [3.0.1 release notes](../releases/v3.0.1.md) describe the maintenance patch and its scope. See the [complete source-derived declaration index](v3-public-api-reference.md) for all 165 hand-authored public type declarations across the SDK and extension source projects, including exact parameter defaults, return types, records, enums, builders and vendor-specific APIs.

## One reader, three usage levels

| Level | Customer controls | SDK controls |
| --- | --- | --- |
| Simple | Version-independent Settings, device configuration, tag access | Wire compilation, deployment, run lifecycle and report routing |
| Advanced | Editable version-specific InventoryPlan, one ROSpec and zero or more AccessSpecs | Validated deployment, trigger execution, run lifecycle and cleanup |
| Expert | Standard resource commands, typed/raw protocol, vendor parameters | Connection, correlation, codec, optional execution or observation session |

These are usage levels, not global modes. One LlrpReader owns a single connection, registry, resource coordinator and report outlet. No internal Coordinator is public. SDK high-level claims are connection-local and never a device lock. A fixed ID is not proof of ownership.

## 1. Common entry and connection

```csharp
LlrpReaderBuilder LlrpReader.CreateBuilder(string host);
LlrpReader(LlrpReaderOptions options);

Task ConnectAsync(CancellationToken cancellationToken = default);
Task DisconnectAsync(CancellationToken cancellationToken = default);
Task ReconnectAsync(CancellationToken cancellationToken = default);
ValueTask DisposeAsync();
```

LlrpReaderBuilder configures Host, Port, ConnectTimeout, FrameAssemblyTimeout, RequestTimeout, MaximumFrameLength, IncomingMessageCapacity, TagReportCapacity, ReaderEventCapacity, LoggerFactory, FrameObserver, TransportFactory, protocol registration, ProtocolVersionPolicy, AutomaticReconnect, KeepaliveTimeout and reader extensions. Every With* / Use* / ConfigureProtocol method returns the builder. BuildOptions returns LlrpReaderOptions; Build returns LlrpReader.

The ordinary application can omit all protocol options and choose a compatible negotiated version automatically. Do not read negotiated metadata as an observation of a disconnected device. Reconnect does not implicitly reclaim or restore old resources. Automatic reconnection is a connection policy, not an inventory restoration policy.

## 2. Simple — configuration and inventory

All asynchronous operation signatures below accept the optional final CancellationToken parameter shown as ct = default; access methods also accept TimeSpan? timeout = null. The exact source signatures use cancellationToken.

```csharp
Task<ReaderConfigurationSnapshot> QueryConfigurationAsync(CancellationToken ct = default);
Task ApplyConfigurationAsync(ReaderConfiguration configuration, CancellationToken ct = default);
Task SetGpoAsync(ushort portNumber, bool state, CancellationToken ct = default);
Task<ReaderSettingsDefaults> GetDefaultSettingsAsync(CancellationToken ct = default);
Task<SettingsValidationResult> ValidateSettingsAsync(ReaderSettings settings, CancellationToken ct = default);
Task<SettingsValidationResult> ValidateConfigurationAsync(ReaderConfiguration configuration, CancellationToken ct = default);
Task<SettingsValidationResult> ValidateInventoryAsync(InventorySettings settings, CancellationToken ct = default);
Task<ReaderSettingsSnapshot> QuerySettingsAsync(CancellationToken ct = default);
Task ApplySettingsAsync(ReaderSettings settings, CancellationToken ct = default);
Task ApplySettingsAsync(ReaderSettings settings, ResourceTakeoverPolicy takeoverPolicy, CancellationToken ct = default);
Task<ReaderCapabilities> RefreshCapabilitiesAsync(CancellationToken ct = default);

Task<InventorySession> StartInventoryAsync(InventorySettings settings, CancellationToken ct = default);
Task<InventorySession> StartInventoryAsync(InventorySettings settings, ResourceTakeoverPolicy takeoverPolicy, CancellationToken ct = default);
Task PrepareInventoryAsync(InventorySettings settings, CancellationToken ct = default);
Task PrepareInventoryAsync(InventorySettings settings, ResourceTakeoverPolicy takeoverPolicy, CancellationToken ct = default);
Task<InventorySession> StartPreparedInventoryAsync(CancellationToken ct = default);
Task<InventorySession> RedeployInventoryAsync(ResourceTakeoverPolicy takeoverPolicy, CancellationToken ct = default);
Task StopInventoryAsync(CancellationToken ct = default);
Task ClearInventorySettingsAsync(CancellationToken ct = default);
```

- QueryConfiguration returns Configuration and Status from one GET_READER_CONFIG. ApplyConfiguration accepts only the writable projection, is not a sparse patch and does not redeploy inventory. SetGpo is a targeted single-port update. GPI state, antenna properties and vendor observations are in Status.
- ValidateConfigurationAsync and ValidateInventoryAsync validate only their respective intent using initialized capabilities, negotiated protocol and active extensions. ValidateSettingsAsync combines those diagnostics. No device query, resource reservation or write; successful validation does not guarantee free resource slots or device acceptance.
- QuerySettingsAsync returns ReaderSettingsSnapshot(Settings, Status, Resources), with the same ReaderResourceSnapshot produced by paired observation. Settings.Inventory remains a reverse projection only for a matching confirmed Settings graph; a caller-authored Plan may have Resources.HasManagedInventory true while Settings.Inventory is null. Resources.ManagedRoSpecState is the observed runtime state. No duplicate public ManagedRoSpecSnapshot or resource arrays.
- ApplySettings with Inventory deploys a stopped Settings graph together with configuration. Without Inventory, it applies configuration and retains existing inventory intent. QuerySettings is readback plus a confirmed Settings projection where available; it does not adopt foreign resources, reverse-compile arbitrary Plans or overwrite desired intent.
- PrepareInventoryAsync(settings) independently deploys disabled resources without GET/SET_READER_CONFIG, enabling, or starting. Requires idle state and no active or scoped session; the optional takeover overload defaults to preserving foreign resources. StartInventoryAsync(settings) explicitly deploys and starts. PreserveForeign is default. StartPreparedInventoryAsync() starts an already confirmed graph; it does not use DesiredSettings to rebuild. RedeployInventoryAsync requires explicit retained intent and takeover policy. ReplaceAll is destructive and deletes every standard ROSpec and AccessSpec. Ordinary Settings stop retains the confirmed graph; ClearInventorySettings removes the confirmed graph and its inventory intent, not device configuration.
- All four start trigger kinds (Null/explicit, Immediate, Periodic, GPI) share the same definition-based lifecycle. Periodic/GPI remain armed between executions. Single-shot Settings report sessions complete after execution ends; reader-level Stop may still be necessary to disarm the enabled definition.

Minimal Simple example:

```csharp
await using var reader = LlrpReader.CreateBuilder("192.168.40.87").Build();
await reader.ConnectAsync();
var settings = InventorySettings.Create(b => b.Antennas(1, 2).Session(2).ReportEveryTag());
await using var inventory = await reader.StartInventoryAsync(settings);
await foreach (var tag in inventory.ReadReportsAsync(cancellationToken))
    Console.WriteLine(tag.EpcHex);
```

To configure, use var readback = await reader.QueryConfigurationAsync(); then apply readback.Configuration with the requested changes. Device firmware may reject configuration changes during execution.

### Ordinary convenience and attached reads

Use StartInventoryAsync(settings) for a new deployment; StartPreparedInventoryAsync() only starts a previously confirmed deployment. No parameterless method silently chooses settings. The builder provides trigger/duration helpers and RF-index helpers. TransmitPower requires the whole transmitter tuple (power, hop table and channel indexes); never infer a device-specific index. ReceiveSensitivity merges into the same antenna configuration.

WithTid and ReadAttachedData compile a continuous AccessSpec with a Null stop trigger and Whenever_ROReport_Is_Generated. This differs from the one-operation temporary access compiled by ReadTagMemoryAsync. Raw read results are in TagReport.AccessOperationResults. Tid and TidHex expose a successful unambiguous zero-offset TID read when its matching AccessSpec/OpSpec definition is known. They are empty otherwise and may represent only a TID prefix. Actual tag access success, coverage and timing depend on the device and tag. The three wire versions have compiler regression coverage, not physical acceptance.

```csharp
var settings = InventorySettings.Create(b => b
    .Antennas(1)
    .WithTid(6)
    .StartOnGpi(1)
    .StopAfter(500));
await using var session = await reader.StartInventoryAsync(settings);
```

### Simple tag access

```csharp
Task<TagAccessResult> ReadTagMemoryAsync(ReadTagRequest request, TimeSpan? timeout = null, CancellationToken ct = default);
Task<TagAccessResult> ReadTidAsync(TagSelection selection, ushort words = 6, ushort wordPointer = 0, ushort antennaId = 0, string accessPassword = "00000000", TimeSpan? timeout = null, CancellationToken ct = default);
Task<TagAccessResult> WriteTagMemoryAsync(WriteTagRequest request, TimeSpan? timeout = null, CancellationToken ct = default);
Task<TagAccessResult> WriteEpcAsync(TagSelection selection, string newEpc, ushort antennaId = 0, string accessPassword = "00000000", TimeSpan? timeout = null, CancellationToken ct = default);
Task<TagAccessResult> LockTagMemoryAsync(LockTagRequest request, TimeSpan? timeout = null, CancellationToken ct = default);
Task<TagAccessResult> KillTagAsync(KillTagRequest request, TimeSpan? timeout = null, CancellationToken ct = default);
Task<TagAccessResult> BlockEraseTagMemoryAsync(BlockEraseTagRequest request, TimeSpan? timeout = null, CancellationToken ct = default);
Task<TagAccessResult> ExecuteTagAccessAsync(TagAccessRequest request, TimeSpan? timeout = null, CancellationToken ct = default);
Task<TagAccessSequenceResult> ExecuteTagAccessSequenceAsync(TagAccessSequenceRequest request, TimeSpan? timeout = null, CancellationToken ct = default);
```

ReadTidAsync is a one-shot convenience wrapper over ReadTagMemoryAsync with the TID bank selected automatically. WithTid configures continuous attached reads instead. Select the intended tag explicitly; a non-unique selection may read any matching tag. The default length is six 16-bit words, not guaranteed to be the entire TID. TagSelection describes the matching bank, bit pointer, mask and data. TagAccessResult carries Tag and Operation; sequence results carry Tag and Operations. Sequences require a shared selection and antenna and respect the device's advertised OpSpec limit. Check Operation.Success or each result rather than equating successful command transmission with successful tag operation. A temporary AccessSpec slot is needed. With no confirmed Settings deployment, the SDK may create a temporary inventory; a running or disabled confirmed Settings deployment can be reused according to its lifecycle. On a running exclusively confirmed Plan, the same APIs temporarily suspend previously enabled continuous AccessSpecs and restore only the suspended IDs after cleanup. An enabled finite caller-authored AccessSpec is rejected before mutation; its operation count must not be silently reset. A stopped/armed-only Plan or foreign attachment is not implicitly started for tag access.

### Tag selection and convenient results

TagSelection.ByEpc(hex) matches supplied bytes beginning at EPC bit 32. ByTid(hex) matches supplied bytes beginning at TID bit zero. Neither proves uniqueness or full bank length; MatchAll deliberately permits an arbitrary eligible tag. Bit-level manual selection remains available.

```csharp
var selection = TagSelection.ByEpc("E28011910000000000000001");
var result = await reader.ReadTidAsync(selection);
if (result.Success)
    Console.WriteLine(result.ReadDataHex);
```

TagAccessResult.Success, ReadData, ReadDataHex and Error project the existing Operation, without additional state. Hex uses four digits per word in memory order.

WriteEpcAsync requires a caller-selected unique tag and rejects unrestricted or negative selections. It validates the new EPC (1-29 complete words), freezes the selection, reads stored PC at EPC word 1, then writes EPC at word 2 for unchanged length, or the updated PC length plus payload starting at word 1 when length differs. Non-length PC bits are preserved; CRC is not explicitly written. The 29-word cap is conservative for tags with XPC support (GS1 Gen2 2.1 section 6.3.2.1.2.2, https://ref.gs1.org/standards/gen2/2.1.0/). Use explicit expert memory operations when a different policy is required. The two access phases share the SDK operation gate but cannot guarantee a unique physical target, atomic RF writes, or readback verification. Timeout applies per phase; partial failure or a lost acknowledgement requires inspection before retry. A failed PC read returns failure without attempting the write; an incomplete successful word count is reported as failure.

### Tag report convenience

TagReport.AccessOperationResults and Extensions are non-null properties, including when the constructor receives null or a with-expression assigns null. Their empty collections mean no result/extension was projected. Tid is a read-only word list; TidHex uses four hex digits per word, empty when unavailable. Projection requires a matching nonzero AccessSpec ID, no conflicting ROSpec ID, a single unambiguous standard TID read at word zero and one successful matching result of the requested length. A zero-count read may return a variable length. Partial TID reads at nonzero offsets remain in the raw results. Confirmed Settings/Plan reports (stream/event/GET_REPORT) share the projector; one-shot access results use their temporary compiled definition. Early reports before deployment confirmation, unknown/unclaimed expert definitions, missing IDs, and failed/ambiguous reads do not infer TID. Impinj serialized TID remains a separate vendor extension. As with other confirmed graph projections, this is local definition evidence, not proof against external ID reuse or stale reader-side buffered reports.

TagTimestamp.UtcTime and Uptime expose nullable DateTimeOffset and TimeSpan values from the original microseconds, preserving submillisecond precision. Missing or out-of-range values return null; the raw values are retained, and no host time is substituted.

## 3. Advanced — editable protocol plan

```csharp
public sealed record InventoryPlan(
    LlrpProtocolVersion ProtocolVersion,
    ILlrpParameter RoSpec,
    IReadOnlyList<ILlrpParameter> AccessSpecs);

Task<InventoryPlan> CompileInventoryPlanAsync(InventorySettings settings, CancellationToken ct = default);
Task<InventorySession> StartInventoryPlanAsync(InventoryPlan plan, CancellationToken ct = default);
Task<InventorySession> StartInventoryPlanAsync(InventoryPlan plan, InventoryResourceLifetime lifetime, CancellationToken ct = default);
Task ClearInventoryPlanAsync(CancellationToken ct = default);
Task ReleaseInventoryPlanAsync(CancellationToken ct = default);
```

Compilation does not write device resources. A plan can be authored from scratch or edited using the negotiated version's protocol records. The SDK snapshots definitions at admission; the plan and its nested collections are not a deeply immutable public model. The graph has one disabled ROSpec and zero or more disabled AccessSpecs with distinct nonzero IDs targeting that ROSpec. All four standard start triggers are supported. Check device capacity; multiple AccessSpecs do not imply parallel execution or a particular RF scheduling order. Automatic triggers enable associated access before enabling the ROSpec, without an extra START.

```csharp
var plan = await reader.CompileInventoryPlanAsync(settings);
// For a connection negotiated as LLRP 1.0.1:
var ro = (LlrpNet.Protocol.Parameters.V1_0_1.ROSpec)plan.RoSpec;
plan = plan with { RoSpec = ro with { Priority = 3 } };
await using var session =
    await reader.StartInventoryPlanAsync(plan, InventoryResourceLifetime.RetainOnStop);
await session.StopAsync();
await reader.ClearInventoryPlanAsync();
```

Plan admission requires an empty standard resource set or an exclusively confirmed, fully disabled Settings graph. The latter is replaced by exact IDs; no additional ROSpec slot or ID-zero delete is needed. Foreign resources, running or changed definitions and another scoped Plan reject. RemoveOnStop (default) deletes the plan; RetainOnStop disables the graph and allows StartPreparedInventoryAsync() to restart it. ClearInventoryPlan deletes a stopped confirmed retained graph. ReleaseInventoryPlan relinquishes authority without sending resource writes and does not clean up the device. Do not use Release as Stop.

The SDK tracks all acknowledged resource IDs; rollback never deletes an unacknowledged AccessSpec. A finite AccessSpec that disappears may invalidate the confirmed graph; inspect and explicitly recover rather than assume that absence proves a successful operation. A Plan with arbitrary caller-authored access is not guaranteed to support the temporary high-level tag-access workflow. These are deliberate conservative limits, not silent changes to wire definitions.

## 4. Expert — resources, attachment, protocol

```csharp
IRoSpecService RoSpecs { get; }
IAccessSpecService AccessSpecs { get; }
IReaderProtocolAccess Protocol { get; }
ILlrpCodecRegistryReader Registry { get; }
IReaderExtensionCollection Extensions { get; }

Task<InventorySession> StartExistingRoSpecAsync(uint roSpecId, CancellationToken ct = default);
Task<InventorySession> AttachInventoryAsync(uint roSpecId, CancellationToken ct = default);
Task DeleteAllResourcesAsync(ResourceTakeoverPolicy takeoverPolicy, CancellationToken ct = default);
IAsyncEnumerable<ILlrpMessage> ReadMessagesAsync(CancellationToken ct = default);
```

RoSpecs exposes AddDefaultAsync(uint, InventorySettings, ct), AddAsync(ILlrpParameter, ct), DeleteAsync(uint, ct), DeleteAllAsync(policy, ct), EnableAsync(uint, ct), DisableAsync(uint, ct), StartAsync(uint, ct), StopAsync(uint, ct), and GetAllAsync(ct). AccessSpecs exposes the same Add/Delete/DeleteAll/Enable/Disable/GetAll operations, excluding AddDefault/Start/Stop. Each mutation is an immediate device operation, not a cache edit. AddDefault only adds the compiled disabled ROSpec. DeleteAll requires ReplaceAll. Paired DeleteAllResources rejects scoped Plan authority until release/clear; partial failure invalidates the old claim.

```csharp
uint NextMessageId();
Task<TResponse> TransactAsync<TResponse>(ILlrpMessage request, TimeSpan? timeout = null, CancellationToken ct = default)
    where TResponse : class, ILlrpMessage;
Task SendAsync<TMessage>(TMessage message, CancellationToken ct = default) where TMessage : ILlrpMessage;
Task<ReadOnlyMemory<byte>> TransactRawAsync(ReadOnlyMemory<byte> requestFrame, LlrpResponseMatcher responseMatcher,
    TimeSpan? timeout = null, CancellationToken ct = default);
Task SendRawAsync(ReadOnlyMemory<byte> frame, CancellationToken ct = default);
```

Typed/raw operations share message correlation and the operation gate. The exact-frame matcher must be nonblocking/nonthrowing and cannot reenter reader operations. Known read-only requests preserve active authority; unrecognized/vendor mutations conservatively invalidate it. Direct resource writes likewise invalidate local claims and may end the session. Registry exposes read/codec functions, not arbitrary live mutation; configure registration through the builder.

Expert execution without lifecycle transfer:

```csharp
await reader.RoSpecs.AddDefaultAsync(600, settings);
await reader.RoSpecs.EnableAsync(600);
await reader.RoSpecs.StartAsync(600);
await using (var observer = await reader.AttachInventoryAsync(600))
{
    // Consume observer.ReadReportsAsync(cancellationToken).
    // Dispose detaches locally; it does not send STOP or DELETE.
}
await reader.RoSpecs.StopAsync(600);
await reader.RoSpecs.DisableAsync(600);
await reader.RoSpecs.DeleteAsync(600);
```

StartExistingRoSpecAsync is execution control, not ownership of a foreign definition. It requires a Null start trigger and no confirmed deployment. For automatic triggers use the expert resource service to enable the definition and AttachInventoryAsync to observe an active execution. AttachInventoryAsync requires an already running ROSpec, no local active session and no confirmed/scoped deployment. It reads the resource pair, never starts or stops the device, and observes one execution. Natural end, observed replacement or expert mutation ends its local handle. Stop/Dispose only detaches; the session's last observed State may still be Running. Associated AccessSpec IDs are captured at admission. Explicit ROSpecID routes strictly; missing IDs require an unambiguous fresh observation. Device events or changes can make that observation stale. No lossless reverse projection or simultaneous per-ROSpec session promise.

## 5. Shared session, reporting and state

```csharp
// InventorySession
InventorySettings? Settings { get; }
InventoryRuntimeState State { get; }
InventorySessionMode Mode { get; }  // Managed, AttachedControl, ObservationOnly
uint RoSpecId { get; }
IReadOnlyList<uint> AccessSpecIds { get; }
bool IsCompleted { get; }
long DroppedReportCount { get; }
IAsyncEnumerable<TagReport> ReadReportsAsync(CancellationToken ct = default);
Task StopAsync(CancellationToken ct = default);
ValueTask DisposeAsync();

// LlrpReader
IAsyncEnumerable<TagReport> ReadTagReportsAsync(CancellationToken ct = default);
Task<IReadOnlyList<TagReport>> RequestTagReportsAsync(CancellationToken ct = default);
Task<ReaderResourceSnapshot> ObserveResourcesAsync(CancellationToken ct = default);
```

Mode distinguishes the three execution-authority contracts. Settings is null for a caller-authored Plan or attached resource; IsCompleted is local handle completion, not device removal. Use one of the session stream, connection stream or TagsReported event, not multiple competing report consumers. Streams are bounded; slow consumers can lose reports. A temporary tag-access result is correlated independently. RequestTagReportsAsync actively requests GET_REPORT; it is not another passive stream.

| State property | Contract |
| --- | --- |
| ConnectionState, IsConnected | Connection lifecycle and readiness |
| Identity, Capabilities, NegotiatedVersion | Initialized device identity, capability snapshot and negotiated version |
| DesiredSettings | Retained requested intent, not evidence of a deployed graph |
| AppliedInventory | Acknowledged local claim, RoSpecId, AccessSpecIds, SourceSettings (only Settings), protocol version, confirmation time |
| ResourceObservation | Last paired observation and freshness; HasForeignResources is nullable |
| RuntimeState | Coherent local Operation and ResourceMode |
| OperationState, ResourceMode, ObservedState, LastResourceSnapshot | Convenience projections, not independent stores; read grouped records for coherent pairs |
| Options, ConnectionId, Registry, Extensions | Connection configuration, diagnostics and extension access |
| DroppedTagReportCount, DroppedReaderEventCount | SDK overflow counters |

ReaderResourceSnapshot exposes RoSpecs, AccessSpecs, HasManagedInventory, HasForeignResources, CapturedAtUtc, ManagedRoSpecState, ManagedAccessSpecStates (ID to enabled), HasManagedAccessStateMismatch. ResourceObservation freshness is separate from mismatch. A fresh observation is not a global atomic device snapshot; an observation invalidated by an event retries the read pair up to three attempts, not mutations. DesiredSettings, AppliedInventory, ResourceObservation and RuntimeState are distinct publications. Constants ManagedInventoryRoSpecId = 14150 and ManagedInventoryAttachedDataAccessSpecId = 14151 are default IDs, not ownership evidence.

### Events

ConnectionChanged (ReaderConnectionChangedEventArgs), ErrorOccurred (ReaderErrorEventArgs), TagsReported (TagReportEventArgs), GpiChanged (GpiChangedEventArgs), AntennaChanged (AntennaChangedEventArgs), KeepaliveReceived (EventArgs), KeepaliveTimedOut (KeepaliveTimeoutEventArgs), ReportBufferOverflow (EventArgs), ReportBufferWarning (ReportBufferWarningEventArgs), ReaderExceptionOccurred (ReaderExceptionEventArgs), TagReportsDropped (TagReportOverflowEventArgs). All use EventHandler<T>. Subscriber exceptions are isolated where the dispatcher delivers events; do not perform long blocking operations in callbacks. Drop counters are observable and do not imply hardware-side report completeness.

## 6. Extension developer and supporting APIs

UseImpinj(), UseZebra() and UseSeuic() register vendor support on LlrpReaderBuilder. UseProtocolModule(), ConfigureProtocol() and UseReaderExtension() allow additional protocol and reader extensions. Reader.Extensions.Get<TExtension>() retrieves an activated extension. Protocol module registration and extension matching/initialization are separate. Initialization uses the callback-scoped IReaderConnection; do not retain it or reenter reader operations during extension callbacks.

IInventoryContributor, IInventorySettingsContributor, IReaderSettingsContributor, IReaderSettingsDefaultsContributor, IReaderSettingsSerializationContributor and ITagReportContributor expose typed contexts/builders. ReaderConfigurationReadbackBuilder.AddConfiguration/AddStatus keep writable fields separate from observations. ImpinjReaderFacts is read from Status.Extensions, not Configuration.Extensions; legacy settings containing impinj.facts are rejected. Zebra keeps its supported configuration projection. Seuic supplies defaults. Vendor support depends on the registered module, negotiated version, firmware and capabilities. Registered settings extensions that declare serialization key ownership but are inactive for the connected reader/version are rejected during configuration/inventory compilation; unknown in-memory extension keys retain the existing contributor contract. Report contributors are isolated per tag: failed contributions are discarded and logged, and successful independent contributions and standard report fields remain available. This is not isolation from a contributor that never returns or from malformed binary protocol frames.

InventorySettings and ReaderSettings support Create/Edit fluent builders and record with-expressions. InventorySettingsBuilder includes Antennas, Session, Population, Mode, Priority, TransmitPower (complete transmitter tuple), ReceiveSensitivity, StartExplicitly, StartImmediately, StartPeriodically, StartOnGpi, StopAfter, StopManually, ReportEveryTag, ReportEvery, BatchAfterStop, WithTid, ReadAttachedData, WithoutAttachedData, SetExtension, RemoveExtension, TryGetExtension and Build. ReaderSettingsBuilder includes Configuration, Inventory (builder action or value), WithoutInventory and Build. InventorySettingsSerializer and ReaderSettingsSerializer provide JSON and file load/save; the latter supports extension contributors and defaults provenance. Full signatures, DTOs, enums, error classes, options, and all vendor helpers are in the [declaration index](v3-public-api-reference.md).

### Consistent vendor inventory entry points

Register vendor modules using UseImpinj, UseZebra and UseSeuic. The matching extension is activated according to the connected reader identity/version; registering several candidates does not make all vendor options applicable to a single reader. Seuic supplies standard compatibility defaults rather than an extra private codec module. Impinj and Zebra expose typed inventory builder callbacks; retain generic SetExtension for expert use.

```csharp
// Use the Zebra package and matching reader:
var settings = InventorySettings.Create(b => b.Antennas(1)
    .Zebra(z => z.IncludePhase().IncludeZoneId().IncludeGps()));
var edited = settings.Edit(b => b.Zebra(z => z.IncludeGps(false)));
```

ZebraInventorySettingsBuilder supports IncludeZoneId, IncludeZoneName, IncludeAntennaPhysicalPortConfig, IncludePhase, IncludeGps and IncludeMltReport; each takes an optional bool enabled = true. Edits preserve unspecified fields, an all-false selector is explicit, and a throwing callback does not publish a partial vendor edit. The existing ZebraInventoryReportOptions key, JSON contributor and wire selector are reused. These are requested fields, not promises of firmware support. Vendor report accessors keep raw units and distinct vendor TID semantics.

## 7. Explicit transitions

| From / to | Supported transition |
| --- | --- |
| Simple to Advanced | Stop Settings; compile/edit Plan; start Plan; exact owned graph replacement, no global delete |
| Advanced to Simple | Stop RemoveOnStop Plan, or stop and clear RetainOnStop Plan; explicitly supply Settings |
| Advanced to Expert | Explicitly release Plan authority if leaving its graph on the reader; inspect and control with resource services |
| Expert to Advanced | Explicitly resolve unclaimed resources; start a Plan only on admissible resource set, not by ID recognition |
| Expert to report session | StartExistingRoSpecAsync for control; AttachInventoryAsync for observation of an existing run |
| All levels | Same reader, connection, tag projection, configuration, read-only queries and negotiated protocol |

After a known read-only expert request, the original claim/session stays intact. After an admitted expert resource mutation or unknown-effect protocol command, even a failed acknowledgement may mean the reader changed: the SDK clears the confirmed deployment, completes the local session, marks resource observation stale and runtime StateUnknown, and retains desired Settings. This is a local authority change, not a STOP or a DELETE on the device. A scoped Plan still requires explicit release for ordinary takeover. ObserveResourcesAsync reads actual definitions but cannot re-adopt them. Expert callers can retain and manage their own graph or deliberately clean it before restarting Settings; PreserveForeign must never delete an unclaimed same-ID definition.

No automatic recovery can turn an unclaimed graph into an owned graph. Device-side changes between GET and mutation, identical-definition replacement, lost acknowledgements, finite-resource disappearance and late notifications remain distributed-system limits. Stop/cleanup is not transactional. Expert-level freedom is preserved rather than silently constraining arbitrary protocol graphs to Settings.

## Concurrency, buffers and report delivery contract

The builder is mutable and intended for configuration before construction, not concurrent mutation. BuildOptions captures immutable option values. The reader serializes device operations through its operation gate; this does not make multiple public calls a single transaction. Competing callers must coordinate multi-step business workflows themselves. Device-side changes by another controller can still race the SDK. Do not synchronously block UI threads waiting for asynchronous operations.

Use WithIncomingMessageCapacity, WithTagReportCapacity and WithReaderEventCapacity to configure independent positive capacities. The defaults are each 1024. IncomingMessageCapacity counts decoded unsolicited messages; the underlying session frame queue uses max(IncomingMessageCapacity, 16) and faults the connection on overflow. Decoded application messages drop the oldest on overflow. TagReportCapacity counts individual projected reports, separately for reader-level and inventory-session outlets; tag event delivery uses the same capacity. Slow tag consumers lose old buffered reports. ReaderEventCapacity counts queued observational device-event notifications; new notifications are rejected when full. An in-flight callback is not counted in its queue capacity. Earlier drafts reused IncomingMessageCapacity for all these queues; explicitly set each value to reproduce custom old capacities.

DroppedTagReportCount and TagReportsDropped describe the reader-level report outlet, including event delivery; session.DroppedReportCount describes that session's own queue. DroppedReaderEventCount counts rejected observational event notifications. These counters do not account for all reader-side losses, decoded-message evictions, reports not routed to a chosen outlet, or intentional backlog discards on lifecycle transitions. Overflow notifications may be coalesced. No exactly-once or lossless report delivery is promised.

Use one ordinary report consumption path: TagsReported, ReadTagReportsAsync or session.ReadReportsAsync. Ownership is acquired by event subscription or first MoveNextAsync, not by creating an enumerable. Concurrent competing consumers are rejected; the session's report ownership persists until its lifecycle ends. RequestTagReportsAsync is an explicit correlated GET_REPORT query, not draining a local buffer. Tag-access waiters are independent of ordinary report outlet consumption. Cancellation of a report enumeration ends that enumeration, not the physical inventory; call StopInventoryAsync or dispose the appropriate inventory session. Completed sessions can drain remaining reports, subject to their single-consumer contract.

Tag-report and observational-device event dispatchers use separate workers; their callbacks do not run under the delivery gate and are not marshalled to a UI SynchronizationContext. Other notifications, including connection and error events, need not share these worker threads. Do not assume a global event order or UI-thread affinity. Use BeginInvoke/InvokeAsync in WinForms or Dispatcher in WPF as appropriate. Keep callbacks short; isolate application exceptions, especially asynchronous event handlers. A callback already claimed by a worker may finish after disconnect, session replacement or disposal. Connection teardown does not wait for blocked observational callbacks.

AutomaticReconnect is opt-in connection recovery only; it does not restore an inventory graph or replay failed commands. Reconnect resets local resource authority and connection backlog. Existing reader-level observers may remain subscribed but do not inherit the previous connection's queued reports; old inventory sessions complete. Inspect a newly ready connection and explicitly prepare/redeploy when needed. Request cancellation and timeout cannot undo completed device-side commands, and cleanup can continue after caller cancellation. See the error handling contract below.

## Error handling and recovery contract

The SDK distinguishes three channels. A completed tag operation can return a failed TagAccessResult (or failed individual sequence results); inspect Success and Error. An awaited SDK operation can throw an exception rather than produce a tag result. ErrorOccurred, ReaderExceptionOccurred, KeepaliveTimedOut and overflow notifications report asynchronous conditions; they are not a replacement for awaiting the originating Task, and do not provide an exactly-once ledger of all errors. Do not assume a failure event corresponds to a specific awaited command.

| Condition | Contract | Recovery |
| --- | --- | --- |
| Invalid arguments or call order | ArgumentException family, InvalidOperationException | Correct input or lifecycle before retrying. |
| Settings validation | SettingsValidationResult.Diagnostics, or SettingsValidationException on application | Correct the reported paths. Validation alone neither reserves slots nor proves acceptance. |
| Resource conflict | LlrpResourceConflictException | Inspect Reason and implicated IDs; observe current resources and resolve authority explicitly. |
| Resource capacity | LlrpResourceCapacityException | Inspect Limit, Current, Required and TakeoverPolicy; free slots only with explicit permission. |
| Device rejects a command | LlrpReaderOperationException | Inspect Operation, StatusCode, nullable StatusName, ErrorDescription and RawStatus. Firmware rejection remains a protocol exception, not an inferred conflict. |
| Unexpected correlated response | LlrpUnexpectedResponseException | Inspect expected/actual types and connection/protocol configuration. |
| Timeout, cancellation, disconnection or transport failure | TimeoutException, OperationCanceledException, connection/session/IO exceptions as applicable | A write may have reached the reader or tag. Reobserve before any retry; do not assume rollback. |
| Initialization/backpressure | LlrpReaderInitializationException, LlrpReaderBackpressureException, or underlying protocol/session failure | Inspect logs and capabilities; repair configuration, transport or consumer throughput. |

LlrpResourceConflictException derives from InvalidOperationException. Reason is a stable enum; RoSpecIds and AccessSpecIds are sorted, deduplicated, read-only ID lists (possibly empty). They identify involved resources, not necessarily all foreign resources, and never confer ownership. IdInUse indicates a requested ID is occupied. DefinitionChanged indicates the verified graph no longer matches its confirmed definition (including missing graph members); MissingResource identifies a missing individual resource. ScopedPlanAuthority means a scoped Plan still holds or has uncertain authority. ConfirmedDeploymentExists blocks attaching to a reader with an existing confirmed deployment. ForeignResources indicates exclusive admission or recovery is blocked. ResourceNotDisabled requires an explicit stop before restart/clear. AuthorityChanged indicates the local claim changed during verification or admission. FiniteAccessSpec means a running finite AccessSpec cannot safely be suspended and resumed. Some lifecycle misuse and internal races still use InvalidOperationException; not all exceptions of that base type are resource conflicts.

Conflict detection does not establish that no previous mutation succeeded. SDK verification uses device observations and acknowledged commands, not device-wide transactions. If an expert write, disconnection, timeout or cleanup failure invalidates the local claim, do not automatically adopt an identical ID or execute ReplaceAll. Inspect AppliedInventory, ResourceObservation and RuntimeState; use ObserveResourcesAsync on a ready connection, stop only verified resources, clear/release Plan authority explicitly, and rebuild only with the desired takeover policy. Releasing authority is not stopping the physical reader. For tag writes and kills, verify the actual target and outcome before retrying. A cancellation request cannot undo an already executed command. Tag-access cleanup may continue without the caller's cancellation token; when cleanup fails, preserve the primary failure if there was one and log the cleanup error, with local resource observation marked stale. Cleanup failure may itself be thrown when no primary failure occurred.

StatusName is supplied by the negotiated adapter when available; use StatusCode for the numeric protocol value and RawStatus for exact versioned details. The public constructor without a resolved name leaves StatusName null. No blanket Try* method family or new common exception base is introduced.

## 8. V2 migration

| Former API / shape | V3 |
| --- | --- |
| InventorySettingsBuilder.ReadTid | WithTid for attached inventory reads; reader.ReadTidAsync for one-shot TID access |
| LlrpReader.StopAsync | StopInventoryAsync (session and RoSpecs StopAsync unchanged) |
| GetTagReportsAsync | RequestTagReportsAsync (active GET_REPORT) |
| StartInventoryAsync() (V2 / earlier V3 draft) | StartPreparedInventoryAsync() |
| StartInventoryAsync(policy) | RedeployInventoryAsync(policy) for retained Settings; StartPreparedInventoryAsync() for confirmed start |
| PrepareInventoryTakeoverAsync | DeleteAllResourcesAsync(ReplaceAll) |
| SynchronizeStateAsync | ObserveResourcesAsync |
| ClearManagedSettingsAsync | ClearInventorySettingsAsync |
| CurrentInventorySettings | AppliedInventory?.SourceSettings |
| IsManagedStateSynchronized | Inspect authority, freshness and observed mismatch separately |
| LlrpReader.HasForeignResources | ResourceObservation.HasForeignResources (nullable) |
| InventoryDeployment.AccessSpecId | AccessSpecIds (collection; Settings has zero or one) |
| ReaderResourceSnapshot.ManagedAccessSpecEnabled | ManagedAccessSpecStates (by ID) |
| ReaderSettingsSnapshot.ManagedRoSpec / RoSpecs / AccessSpecs | Settings.Inventory and Resources.ManagedRoSpecState / Resources.RoSpecs / Resources.AccessSpecs |
| Configuration.Gpis / antenna IsConnected/Gain | QueryConfigurationAsync().Status, or QuerySettingsAsync().Status |
| ReaderConfigurationExtensionBuilder | ReaderConfigurationReadbackBuilder with AddConfiguration/AddStatus |
| impinj.facts in writable settings JSON | Remove it; use Status.Extensions for readback |
| Legacy session-only defaults for expert runs | Settings is null; inspect Mode, RoSpecId and AccessSpecIds |

No V2 compatibility wrappers are added. The v2 release line remains separate.

## 9. Final public API design freeze review and release gates

Historical design-review conclusion: the application-facing design served as the V3 freeze baseline. V3.0.0 has since been released. Freeze applies to the five hand-authored SDK packages, not an already published ABI or certification of every generated protocol or device/server API. New convenience methods, signature changes and semantic changes require explicit maintainer review and regression evidence. Defect corrections and necessary device-compatibility fixes remain in scope. Do not introduce v2 aliases or expose internal coordinators merely to work around a failing CLI or hardware test.

| Review area | Conclusion |
| --- | --- |
| Simple workflow | Connection, independent validation/configuration, prepare/start/stop, continuous and one-shot TID, EPC write and result convenience reviewed. |
| Advanced workflow | Editable version-specific Plan, multiple AccessSpecs, lifecycle, conditional temporary tag access and explicit transfer reviewed. |
| Expert workflow | Typed/raw protocol, resource services, control/observation attachment, conservative authority invalidation reviewed. |
| Shared contracts | State/observation, report routing, errors, independent queues, cancellation and reconnect documented. |
| Vendor extension | Registration and typed Impinj/Zebra inventory callbacks; Seuic defaults; vendor settings/report separation reviewed. |
| Source index | Regenerated using Roslyn from source; 165 public type declarations in 2332 lines. Diff against previous index contains only two new Zebra types and whitespace. |
| Consumer compilation | Temporary external .NET 10 project compiled ordinary, advanced, expert and vendor examples using public project references only; zero warnings/errors. Compile-only, not a runtime device test or NuGet package verification. |
| Automated baseline | Complete Release solution build passed zero warnings/errors; all 16 non-hardware projects passed 735 tests, zero failures/skips (SDK 298, Interop 63, CLI 37, Impinj 34, Zebra 8, remaining 295). |

Historical pre-release gates (not a current release checklist): independent code/contract review, CLI and Demo workflow acceptance, targeted cross-version 1.1/2.0 trigger/multi-access/attachment regression, physical reader and tag access validation including EPC writes, firmware-specific vendor report checks, packaging and final release approval. Existing distributed-system constraints remain: no device-wide transaction, no ownership by ID alone, no lossless report guarantee, no automatic inventory recovery on reconnect, and no atomic RF write. The hardware test project was compiled but not executed. No source commit, push or physical reader mutation was performed. These historical design-review results do not supersede the released V3.0.0 contract or the [stable release checklist](../releases/v3.0.0-checklist.md).
