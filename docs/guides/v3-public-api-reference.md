# V3 public API declaration index

Source-derived index of the five hand-authored SDK packages on the V3 mainline (master). Includes declared public types, public members, interface contracts, record primary constructors, enums, and parameter defaults. Method bodies and property implementations are omitted; inherited and compiler-synthesized record members are not repeated. Generated LlrpNet protocol types and device/server APIs are separate packages. See [V3 public API guide](v3-public-api.md) for supported workflows and limits. These are declaration excerpts, not a compilable source file.

## LlrpSdk

### LlrpSdk.Extensions.IInventoryContributor

Source: `src/LlrpSdk/Inventory/IInventoryContributor.cs`

```csharp
public interface IInventoryContributor
{
    public string Id { get; }

    public void Contribute(InventoryContributionContext context, InventoryExtensionBuilder extensions);
}
```

### LlrpSdk.Extensions.InventoryContributionContext

Source: `src/LlrpSdk/Inventory/IInventoryContributor.cs`

```csharp
public sealed record InventoryContributionContext(InventorySettings Settings, ReaderIdentity Identity, ReaderCapabilities Capabilities, LlrpProtocolVersion ProtocolVersion);
```

### LlrpSdk.Extensions.InventoryExtensionBuilder

Source: `src/LlrpSdk/Inventory/IInventoryContributor.cs`

```csharp
public sealed class InventoryExtensionBuilder
{
    public void AddRoReportSpecCustomItem(ILlrpParameter item);
    public void AddC1G2InventoryCommandCustomItem(ILlrpParameter item);
}
```

### LlrpSdk.Extensions.IInventorySettingsContributor

Source: `src/LlrpSdk/Inventory/IInventorySettingsContributor.cs`

```csharp
public interface IInventorySettingsContributor
{
    public string Id { get; }

    public void ContributeQuery(InventorySettingsContributionContext context, InventorySettingsExtensionBuilder extensions);
}
```

### LlrpSdk.Extensions.InventorySettingsContributionContext

Source: `src/LlrpSdk/Inventory/IInventorySettingsContributor.cs`

```csharp
public sealed record InventorySettingsContributionContext(ReaderIdentity Identity, ReaderCapabilities Capabilities, LlrpProtocolVersion ProtocolVersion, IReadOnlyList<ILlrpParameter> RoReportSpecCustomItems, IReadOnlyList<ILlrpParameter> C1G2InventoryCommandCustomItems);
```

### LlrpSdk.Extensions.InventorySettingsExtensionBuilder

Source: `src/LlrpSdk/Inventory/IInventorySettingsContributor.cs`

```csharp
public sealed class InventorySettingsExtensionBuilder
{
    public void Add(string key, object? value);
}
```

### LlrpSdk.InventoryDeployment

Source: `src/LlrpSdk/Inventory/InventoryDeployment.cs`

```csharp
public sealed record InventoryDeployment(LlrpProtocolVersion ProtocolVersion, uint RoSpecId, IReadOnlyList<uint> AccessSpecIds, bool IsCallerAuthored, DateTimeOffset ConfirmedAtUtc)
{
    public InventorySettings? SourceSettings { get; init; }
}
```

### LlrpSdk.InventoryPlan

Source: `src/LlrpSdk/Inventory/InventoryPlan.cs`

```csharp
public sealed record InventoryPlan(LlrpProtocolVersion ProtocolVersion, ILlrpParameter RoSpec, IReadOnlyList<ILlrpParameter> AccessSpecs);
```

### LlrpSdk.InventoryResourceLifetime

Source: `src/LlrpSdk/Inventory/InventoryResourceLifetime.cs`

```csharp
public enum InventoryResourceLifetime
{
    RemoveOnStop,
    RetainOnStop
}
```

### LlrpSdk.InventorySession

Source: `src/LlrpSdk/Inventory/InventorySession.cs`

```csharp
public sealed class InventorySession : IAsyncDisposable
{
    public InventorySettings? Settings { get; }
    public InventoryRuntimeState State { get; }
    public long DroppedReportCount { get; }
    public bool IsCompleted { get; }
    public uint RoSpecId { get; }
    public IReadOnlyList<uint> AccessSpecIds { get; }
    public InventorySessionMode Mode { get; }

    public async IAsyncEnumerable<TagReport> ReadReportsAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default);
    public Task StopAsync(CancellationToken cancellationToken = default);
    public ValueTask DisposeAsync();
}
```

### LlrpSdk.InventorySessionMode

Source: `src/LlrpSdk/Inventory/InventorySessionMode.cs`

```csharp
public enum InventorySessionMode
{
    Managed,
    AttachedControl,
    ObservationOnly,
}
```

### LlrpSdk.AttachedDataOptions

Source: `src/LlrpSdk/Inventory/InventorySettings.cs`

```csharp
public sealed record AttachedDataOptions
{
    public bool Enabled { get; init; }
    public ushort MemoryBank { get; init; }
    public ushort WordPointer { get; init; }
    public ushort WordCount { get; init; }
    public string AccessPassword { get; init; }
}
```

### LlrpSdk.InventoryStartTrigger

Source: `src/LlrpSdk/Inventory/InventorySettings.cs`

```csharp
public sealed record InventoryStartTrigger
{
    public InventoryStartTriggerType Type { get; init; }
    public uint OffsetMilliseconds { get; init; }
    public uint PeriodMilliseconds { get; init; }
    public DateTimeOffset? StartAtUtc { get; init; }
    public ushort GpiPortNumber { get; init; }
    public bool GpiState { get; init; }
    public uint TimeoutMilliseconds { get; init; }
}
```

### LlrpSdk.InventoryStartTriggerType

Source: `src/LlrpSdk/Inventory/InventorySettings.cs`

```csharp
public enum InventoryStartTriggerType
{
    None,
    Immediate,
    Periodic,
    Gpi,
}
```

### LlrpSdk.InventoryStopTrigger

Source: `src/LlrpSdk/Inventory/InventorySettings.cs`

```csharp
public sealed record InventoryStopTrigger
{
    public InventoryStopTriggerType Type { get; init; }
    public uint DurationMilliseconds { get; init; }
    public ushort GpiPortNumber { get; init; }
    public bool GpiState { get; init; }
    public uint TimeoutMilliseconds { get; init; }
}
```

### LlrpSdk.InventoryStopTriggerType

Source: `src/LlrpSdk/Inventory/InventorySettings.cs`

```csharp
public enum InventoryStopTriggerType
{
    None,
    Duration,
    GpiWithTimeout,
}
```

### LlrpSdk.InventoryStateAwareSingulation

Source: `src/LlrpSdk/Inventory/InventorySettings.cs`

```csharp
public sealed record InventoryStateAwareSingulation
{
    public InventoryTarget Target { get; init; }
    public InventorySelectedFlag SelectedFlag { get; init; }
}
```

### LlrpSdk.InventoryTarget

Source: `src/LlrpSdk/Inventory/InventorySettings.cs`

```csharp
public enum InventoryTarget
{
    StateA,
    StateB,
}
```

### LlrpSdk.InventorySelectedFlag

Source: `src/LlrpSdk/Inventory/InventorySettings.cs`

```csharp
public enum InventorySelectedFlag
{
    Set,
    Clear,
    All,
}
```

### LlrpSdk.InventorySelectFilter

Source: `src/LlrpSdk/Inventory/InventorySettings.cs`

```csharp
public sealed record InventorySelectFilter
{
    public ushort MemoryBank { get; init; }
    public ushort BitPointer { get; init; }
    public ReadOnlyMemory<byte> Mask { get; init; }
    public ushort BitLength { get; init; }
    public InventorySelectAction MatchAction { get; init; }
    public InventorySelectAction NonMatchAction { get; init; }
    public InventoryStateAwareFilterAction? StateAwareAction { get; init; }
}
```

### LlrpSdk.InventoryStateAwareFilterAction

Source: `src/LlrpSdk/Inventory/InventorySettings.cs`

```csharp
public sealed record InventoryStateAwareFilterAction
{
    public InventoryFilterTarget Target { get; init; }
    public InventoryFilterAction Action { get; init; }
}
```

### LlrpSdk.InventoryFilterTarget

Source: `src/LlrpSdk/Inventory/InventorySettings.cs`

```csharp
public enum InventoryFilterTarget
{
    SelectedFlag,
    Session0,
    Session1,
    Session2,
    Session3,
}
```

### LlrpSdk.InventoryFilterAction

Source: `src/LlrpSdk/Inventory/InventorySettings.cs`

```csharp
public enum InventoryFilterAction
{
    AssertSelectedOrStateAAndDeassertSelectedOrStateB,
    AssertSelectedOrStateAAndNoOperation,
    NoOperationAndDeassertSelectedOrStateB,
    NegateSelectedOrStateAndNoOperation,
    DeassertSelectedOrStateBAndAssertSelectedOrStateA,
    DeassertSelectedOrStateBAndNoOperation,
    NoOperationAndAssertSelectedOrStateA,
    NoOperationAndNegateSelectedOrState,
}
```

### LlrpSdk.InventorySelectAction

Source: `src/LlrpSdk/Inventory/InventorySettings.cs`

```csharp
public enum InventorySelectAction
{
    DoNothing,
    Select,
    Unselect,
}
```

### LlrpSdk.InventoryReportSettings

Source: `src/LlrpSdk/Inventory/InventorySettings.cs`

```csharp
public sealed record InventoryReportSettings
{
    public InventoryReportTrigger Trigger { get; init; }
    public bool IncludeRoSpecId { get; init; }
    public bool IncludeSpecIndex { get; init; }
    public bool IncludeInventoryParameterSpecId { get; init; }
    public bool IncludeAntennaId { get; init; }
    public bool IncludeChannelIndex { get; init; }
    public bool IncludePeakRssi { get; init; }
    public bool IncludeFirstSeenTimestamp { get; init; }
    public bool IncludeLastSeenTimestamp { get; init; }
    public bool IncludeTagSeenCount { get; init; }
    public bool IncludeAccessSpecId { get; init; }
    public bool IncludeCrc { get; init; }
    public bool IncludePcBits { get; init; }
}
```

### LlrpSdk.InventoryReportTrigger

Source: `src/LlrpSdk/Inventory/InventorySettings.cs`

```csharp
public enum InventoryReportTrigger
{
    None,
    UponNTagsOrEndOfAiSpec,
    UponNTagsOrEndOfRoSpec,
}
```

### LlrpSdk.InventoryAntennaConfiguration

Source: `src/LlrpSdk/Inventory/InventorySettings.cs`

```csharp
public sealed record InventoryAntennaConfiguration
{
    public ushort AntennaId { get; init; }
    public ushort? ReceiverSensitivityIndex { get; init; }
    public ushort? TransmitPowerIndex { get; init; }
    public ushort? HopTableId { get; init; }
    public ushort? ChannelIndex { get; init; }
}
```

### LlrpSdk.InventorySettings

Source: `src/LlrpSdk/Inventory/InventorySettings.cs`

```csharp
public sealed record InventorySettings
{
    public IReadOnlyDictionary<string, object?> Extensions { get; init; }
    public IReadOnlyList<InventorySelectFilter> Filters { get; init; }
    public IReadOnlyList<ushort> AntennaIds { get; init; }
    public IReadOnlyList<InventoryAntennaConfiguration> AntennaConfigurations { get; init; }
    public byte Priority { get; init; }
    public ushort InventoryParameterSpecId { get; init; }
    public ushort ReportEveryNTags { get; init; }
    public InventoryReportSettings Report { get; init; }
    public byte Session { get; init; }
    public ushort TagPopulationEstimate { get; init; }
    public ushort ModeIndex { get; init; }
    public ushort Tari { get; init; }
    public AttachedDataOptions AttachedData { get; init; }
    public InventoryStartTrigger StartTrigger { get; init; }
    public InventoryStopTrigger StopTrigger { get; init; }
    public InventoryStateAwareSingulation? StateAwareSingulation { get; init; }

    public static InventorySettings Create(Action<InventorySettingsBuilder> configure);
    public InventorySettings Edit(Action<InventorySettingsBuilder> configure);
}
```

### LlrpSdk.InventorySettingsBuilder

Source: `src/LlrpSdk/Inventory/InventorySettingsBuilder.cs`

```csharp
public sealed class InventorySettingsBuilder
{
    public InventorySettingsBuilder();
    public InventorySettingsBuilder Antennas(params ushort[] antennaIds);
    public InventorySettingsBuilder Session(byte value);
    public InventorySettingsBuilder Population(ushort value);
    public InventorySettingsBuilder Mode(ushort modeIndex, ushort tari = 0);
    public InventorySettingsBuilder Priority(byte value);
    public InventorySettingsBuilder TransmitPower(ushort antennaId, ushort powerIndex, ushort hopTableId, ushort channelIndex);
    public InventorySettingsBuilder ReceiveSensitivity(ushort antennaId, ushort sensitivityIndex);
    public InventorySettingsBuilder StartExplicitly();
    public InventorySettingsBuilder StartImmediately();
    public InventorySettingsBuilder StartPeriodically(uint periodMilliseconds, uint offsetMilliseconds = 0, DateTimeOffset? startAtUtc = null);
    public InventorySettingsBuilder StartOnGpi(ushort portNumber, bool state = true, uint timeoutMilliseconds = 0);
    public InventorySettingsBuilder StopAfter(uint durationMilliseconds);
    public InventorySettingsBuilder StopManually();
    public InventorySettingsBuilder ReportEveryTag();
    public InventorySettingsBuilder ReportEvery(ushort tagCount);
    public InventorySettingsBuilder BatchAfterStop();
    public InventorySettingsBuilder WithTid(ushort words = 6, ushort wordPointer = 0, string accessPassword = "00000000");
    public InventorySettingsBuilder ReadAttachedData(TagMemoryBank memoryBank, ushort wordPointer, ushort words, string accessPassword = "00000000");
    public InventorySettingsBuilder WithoutAttachedData();
    public InventorySettingsBuilder SetExtension(string key, object? value);
    public InventorySettingsBuilder RemoveExtension(string key);
    public bool TryGetExtension<T>(string key, out T? value);
    public InventorySettings Build();
}
```

### LlrpSdk.InventorySettingsSerializer

Source: `src/LlrpSdk/Inventory/InventorySettingsSerializer.cs`

```csharp
public static class InventorySettingsSerializer
{
    public static InventorySettings DeserializeFromJson(string json);
    public static string SerializeToJson(InventorySettings settings);
    public static InventorySettings LoadFromFile(string filePath);
    public static void SaveToFile(string filePath, InventorySettings settings);
}
```

### LlrpSdk.IReaderProtocolAccess

Source: `src/LlrpSdk/Protocol/IReaderProtocolAccess.cs`

```csharp
public interface IReaderProtocolAccess : IReaderConnection
{
    public new uint NextMessageId();
    public new Task<TResponse> TransactAsync<TResponse>(ILlrpMessage request, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        where TResponse : class, ILlrpMessage;
    public Task SendAsync<TMessage>(TMessage message, CancellationToken cancellationToken = default)
        where TMessage : ILlrpMessage;
    public Task<ReadOnlyMemory<byte>> TransactRawAsync(ReadOnlyMemory<byte> requestFrame, LlrpResponseMatcher responseMatcher, TimeSpan? timeout = null, CancellationToken cancellationToken = default);
    public Task SendRawAsync(ReadOnlyMemory<byte> frame, CancellationToken cancellationToken = default);
}
```

### LlrpSdk.LlrpProtocolVersionPolicy

Source: `src/LlrpSdk/Protocol/LlrpProtocolVersionPolicy.cs`

```csharp
public enum LlrpProtocolVersionPolicy
{
    Auto = 0,
    Force101 = 1,
    Force11 = 2,
    Force20 = 3,
}
```

### LlrpSdk.LlrpAutomaticReconnectOptions

Source: `src/LlrpSdk/Reader/LlrpAutomaticReconnectOptions.cs`

```csharp
public sealed class LlrpAutomaticReconnectOptions
{
    public LlrpAutomaticReconnectOptions(int maximumAttempts = 3, TimeSpan? initialDelay = null, TimeSpan? maximumDelay = null);
    public int MaximumAttempts { get; }
    public TimeSpan InitialDelay { get; }
    public TimeSpan MaximumDelay { get; }
}
```

### LlrpSdk.LlrpReader

Source: `src/LlrpSdk/Reader/LlrpReader.cs`

```csharp
public sealed class LlrpReader : IAsyncDisposable
{
    public const uint ManagedInventoryRoSpecId = 14150;
    public const uint ManagedInventoryAttachedDataAccessSpecId = 14151;
    public static LlrpReaderBuilder CreateBuilder(string host);
    public LlrpReader(LlrpReaderOptions options);
    public LlrpReaderOptions Options { get; }
    public ReaderConnectionState ConnectionState { get; }
    public ReaderOperationState OperationState { get; }
    public ReaderRuntimeState RuntimeState { get; }
    public ReaderResourceMode ResourceMode { get; }
    public ReaderObservedState ObservedState { get; }
    public ReaderResourceObservation ResourceObservation { get; }
    public ReaderResourceSnapshot? LastResourceSnapshot { get; }
    public bool IsConnected { get; }
    public LlrpProtocolVersion NegotiatedVersion { get; }
    public ReaderIdentity? Identity { get; }
    public ReaderCapabilities? Capabilities { get; }
    public ReaderSettings? DesiredSettings { get; }
    public InventoryDeployment? AppliedInventory { get; }
    public IRoSpecService RoSpecs { get; }
    public IAccessSpecService AccessSpecs { get; }
    public IReaderProtocolAccess Protocol { get; }
    public IReaderExtensionCollection Extensions { get; }
    public string ConnectionId { get; }
    public ILlrpCodecRegistryReader Registry { get; }

    public event EventHandler<ReaderConnectionChangedEventArgs>? ConnectionChanged;
    public event EventHandler<ReaderErrorEventArgs>? ErrorOccurred;
    public event EventHandler<TagReportEventArgs>? TagsReported { add; remove; }

    public event EventHandler<GpiChangedEventArgs>? GpiChanged;
    public event EventHandler<AntennaChangedEventArgs>? AntennaChanged;
    public event EventHandler<EventArgs>? KeepaliveReceived;
    public event EventHandler<KeepaliveTimeoutEventArgs>? KeepaliveTimedOut;
    public event EventHandler<EventArgs>? ReportBufferOverflow;
    public event EventHandler<ReportBufferWarningEventArgs>? ReportBufferWarning;
    public event EventHandler<ReaderExceptionEventArgs>? ReaderExceptionOccurred;
    public event EventHandler<TagReportOverflowEventArgs>? TagReportsDropped { add; remove; }

    public long DroppedTagReportCount { get; }
    public long DroppedReaderEventCount { get; }

    public async Task ConnectAsync(CancellationToken cancellationToken = default);
    public async Task<InventorySession> StartInventoryAsync(InventorySettings settings, CancellationToken cancellationToken = default);
    public async Task<InventorySession> StartInventoryAsync(InventorySettings settings, ResourceTakeoverPolicy takeoverPolicy, CancellationToken cancellationToken = default);
    public Task PrepareInventoryAsync(InventorySettings settings, CancellationToken cancellationToken = default);
    public async Task PrepareInventoryAsync(InventorySettings settings, ResourceTakeoverPolicy takeoverPolicy, CancellationToken cancellationToken = default);
    public async Task<InventorySession> StartPreparedInventoryAsync(CancellationToken cancellationToken = default);
    public async Task<InventorySession> RedeployInventoryAsync(ResourceTakeoverPolicy takeoverPolicy, CancellationToken cancellationToken = default);
    public Task<InventorySession> StartExistingRoSpecAsync(uint roSpecId, CancellationToken cancellationToken = default);
    public Task<InventorySession> AttachInventoryAsync(uint roSpecId, CancellationToken cancellationToken = default);
    public async Task DisconnectAsync(CancellationToken cancellationToken = default);
    public Task ReconnectAsync(CancellationToken cancellationToken = default);
    public IAsyncEnumerable<ILlrpMessage> ReadMessagesAsync(CancellationToken cancellationToken = default);
    public IAsyncEnumerable<TagReport> ReadTagReportsAsync(CancellationToken cancellationToken = default);
    public Task StopInventoryAsync(CancellationToken cancellationToken = default);
    public async Task<InventoryPlan> CompileInventoryPlanAsync(InventorySettings settings, CancellationToken cancellationToken = default);
    public Task<InventorySession> StartInventoryPlanAsync(InventoryPlan plan, CancellationToken cancellationToken = default);
    public async Task<InventorySession> StartInventoryPlanAsync(InventoryPlan plan, InventoryResourceLifetime lifetime, CancellationToken cancellationToken = default);
    public async Task ReleaseInventoryPlanAsync(CancellationToken cancellationToken = default);
    public async Task ClearInventoryPlanAsync(CancellationToken cancellationToken = default);
    public async Task ClearInventorySettingsAsync(CancellationToken cancellationToken = default);
    public async Task DeleteAllResourcesAsync(ResourceTakeoverPolicy takeoverPolicy, CancellationToken cancellationToken = default);
    public async Task<ReaderResourceSnapshot> ObserveResourcesAsync(CancellationToken cancellationToken = default);
    public async Task<ReaderConfigurationSnapshot> QueryConfigurationAsync(CancellationToken cancellationToken = default);
    public async Task ApplyConfigurationAsync(ReaderConfiguration configuration, CancellationToken cancellationToken = default);
    public async Task<ReaderSettingsSnapshot> QuerySettingsAsync(CancellationToken cancellationToken = default);
    public async Task<ReaderSettingsDefaults> GetDefaultSettingsAsync(CancellationToken cancellationToken = default);
    public async Task<SettingsValidationResult> ValidateSettingsAsync(ReaderSettings settings, CancellationToken cancellationToken = default);
    public Task<SettingsValidationResult> ValidateConfigurationAsync(ReaderConfiguration configuration, CancellationToken cancellationToken = default);
    public async Task<SettingsValidationResult> ValidateInventoryAsync(InventorySettings settings, CancellationToken cancellationToken = default);
    public async Task ApplySettingsAsync(ReaderSettings settings, CancellationToken cancellationToken = default);
    public async Task ApplySettingsAsync(ReaderSettings settings, ResourceTakeoverPolicy takeoverPolicy, CancellationToken cancellationToken = default);
    public async ValueTask DisposeAsync();
    public async Task<IReadOnlyList<TagReport>> RequestTagReportsAsync(CancellationToken cancellationToken = default);
    public async Task SetGpoAsync(ushort portNumber, bool state, CancellationToken cancellationToken = default);
    public async Task<TagAccessResult> ExecuteTagAccessAsync(TagAccessRequest request, TimeSpan? timeout = null, CancellationToken cancellationToken = default);
    public Task<TagAccessSequenceResult> ExecuteTagAccessSequenceAsync(TagAccessSequenceRequest request, TimeSpan? timeout = null, CancellationToken cancellationToken = default);
    public Task<TagAccessResult> ReadTagMemoryAsync(ReadTagRequest request, TimeSpan? timeout = null, CancellationToken cancellationToken = default);
    public Task<TagAccessResult> ReadTidAsync(TagSelection selection, ushort words = 6, ushort wordPointer = 0, ushort antennaId = 0, string accessPassword = "00000000", TimeSpan? timeout = null, CancellationToken cancellationToken = default);
    public Task<TagAccessResult> WriteTagMemoryAsync(WriteTagRequest request, TimeSpan? timeout = null, CancellationToken cancellationToken = default);
    public async Task<TagAccessResult> WriteEpcAsync(TagSelection selection, string newEpc, ushort antennaId = 0, string accessPassword = "00000000", TimeSpan? timeout = null, CancellationToken cancellationToken = default);
    public Task<TagAccessResult> LockTagMemoryAsync(LockTagRequest request, TimeSpan? timeout = null, CancellationToken cancellationToken = default);
    public Task<TagAccessResult> KillTagAsync(KillTagRequest request, TimeSpan? timeout = null, CancellationToken cancellationToken = default);
    public Task<TagAccessResult> BlockEraseTagMemoryAsync(BlockEraseTagRequest request, TimeSpan? timeout = null, CancellationToken cancellationToken = default);
    public async Task<ReaderCapabilities> RefreshCapabilitiesAsync(CancellationToken cancellationToken = default);
}
```

### LlrpSdk.LlrpReaderBuilder

Source: `src/LlrpSdk/Reader/LlrpReaderBuilder.cs`

```csharp
public sealed class LlrpReaderBuilder
{
    public LlrpReaderBuilder(string host);
    public LlrpReaderBuilder WithHost(string host);
    public LlrpReaderBuilder WithPort(int port);
    public LlrpReaderBuilder WithConnectTimeout(TimeSpan timeout);
    public LlrpReaderBuilder WithFrameAssemblyTimeout(TimeSpan timeout);
    public LlrpReaderBuilder WithRequestTimeout(TimeSpan timeout);
    public LlrpReaderBuilder WithMaximumFrameLength(uint maximumFrameLength);
    public LlrpReaderBuilder WithIncomingMessageCapacity(int capacity);
    public LlrpReaderBuilder WithTagReportCapacity(int capacity);
    public LlrpReaderBuilder WithReaderEventCapacity(int capacity);
    public LlrpReaderBuilder WithLoggerFactory(ILoggerFactory loggerFactory);
    public LlrpReaderBuilder WithFrameObserver(ILlrpFrameObserver frameObserver);
    public LlrpReaderBuilder WithTransportFactory(LlrpTransportFactory transportFactory);
    public LlrpReaderBuilder ConfigureProtocol(Action<LlrpCodecRegistry> configuration);
    public LlrpReaderBuilder WithProtocolVersionPolicy(LlrpProtocolVersionPolicy policy);
    public LlrpReaderBuilder WithAutomaticReconnect(LlrpAutomaticReconnectOptions options);
    public LlrpReaderBuilder UseProtocolModule(ILlrpProtocolModule module);
    public LlrpReaderBuilder UseReaderExtension(IReaderExtension extension);
    public LlrpReaderBuilder WithKeepaliveTimeout(TimeSpan? timeout);
    public LlrpReaderOptions BuildOptions();
    public LlrpReader Build();
}
```

### LlrpSdk.LlrpUnexpectedResponseException

Source: `src/LlrpSdk/Reader/LlrpReaderExceptions.cs`

```csharp
public sealed class LlrpUnexpectedResponseException : Exception
{
    public LlrpUnexpectedResponseException(Type requestType, Type expectedResponseType, ILlrpMessage actualResponse);
    public Type RequestType { get; }
    public Type ExpectedResponseType { get; }
    public ILlrpMessage ActualResponse { get; }
}
```

### LlrpSdk.LlrpReaderConnectionException

Source: `src/LlrpSdk/Reader/LlrpReaderExceptions.cs`

```csharp
public sealed class LlrpReaderConnectionException : IOException
{
    public LlrpReaderConnectionException(string connectionId, string message, Exception? innerException = null);
    public string ConnectionId { get; }
}
```

### LlrpSdk.LlrpReaderOperationException

Source: `src/LlrpSdk/Reader/LlrpReaderExceptions.cs`

```csharp
public sealed class LlrpReaderOperationException : Exception
{
    public LlrpReaderOperationException(string operation, ushort statusCode, string errorDescription, ILlrpParameter rawStatus);
    public string Operation { get; }
    public ILlrpParameter RawStatus { get; }
    public ushort StatusCode { get; }
    public string? StatusName { get; }
    public string ErrorDescription { get; }
}
```

### LlrpSdk.LlrpResourceConflictReason

Source: `src/LlrpSdk/Reader/LlrpReaderExceptions.cs`

```csharp
public enum LlrpResourceConflictReason
{
    IdInUse,
    DefinitionChanged,
    ScopedPlanAuthority,
    ConfirmedDeploymentExists,
    ForeignResources,
    ResourceNotDisabled,
    AuthorityChanged,
    MissingResource,
    FiniteAccessSpec,
}
```

### LlrpSdk.LlrpResourceConflictException

Source: `src/LlrpSdk/Reader/LlrpReaderExceptions.cs`

```csharp
public sealed class LlrpResourceConflictException : InvalidOperationException
{
    public LlrpResourceConflictException(LlrpResourceConflictReason reason, string message, IEnumerable<uint>? roSpecIds = null, IEnumerable<uint>? accessSpecIds = null);
    public LlrpResourceConflictReason Reason { get; }
    public IReadOnlyList<uint> RoSpecIds { get; }
    public IReadOnlyList<uint> AccessSpecIds { get; }
}
```

### LlrpSdk.LlrpResourceCapacityException

Source: `src/LlrpSdk/Reader/LlrpReaderExceptions.cs`

```csharp
public sealed class LlrpResourceCapacityException : InvalidOperationException
{
    public LlrpResourceCapacityException(string resourceType, uint? limit, uint current, uint required, ResourceTakeoverPolicy takeoverPolicy, string? detail = null);
    public string ResourceType { get; }
    public uint? Limit { get; }
    public uint Current { get; }
    public uint Required { get; }
    public ResourceTakeoverPolicy TakeoverPolicy { get; }
    public string Detail { get; }
}
```

### LlrpSdk.LlrpReaderInitializationException

Source: `src/LlrpSdk/Reader/LlrpReaderExceptions.cs`

```csharp
public sealed class LlrpReaderInitializationException : Exception
{
    public LlrpReaderInitializationException(string message, Exception? innerException = null);
}
```

### LlrpSdk.LlrpReaderBackpressureException

Source: `src/LlrpSdk/Reader/LlrpReaderExceptions.cs`

```csharp
public sealed class LlrpReaderBackpressureException : Exception
{
    public LlrpReaderBackpressureException(string connectionId, int capacity);
    public string ConnectionId { get; }
    public int Capacity { get; }
}
```

### LlrpSdk.LlrpTransportFactory

Source: `src/LlrpSdk/Reader/LlrpReaderOptions.cs`

```csharp
public delegate ILlrpTransport LlrpTransportFactory(LlrpReaderOptions options);
```

### LlrpSdk.LlrpReaderOptions

Source: `src/LlrpSdk/Reader/LlrpReaderOptions.cs`

```csharp
public sealed class LlrpReaderOptions
{
    public const int DefaultIncomingMessageCapacity = 1024;
    public const int DefaultTagReportCapacity = 1024;
    public const int DefaultReaderEventCapacity = 1024;
    public string Host { get; }
    public int Port { get; }
    public TimeSpan ConnectTimeout { get; }
    public TimeSpan FrameAssemblyTimeout { get; }
    public TimeSpan RequestTimeout { get; }
    public TimeSpan? KeepaliveTimeout { get; }
    public uint MaximumFrameLength { get; }
    public int IncomingMessageCapacity { get; }
    public int TagReportCapacity { get; }
    public int ReaderEventCapacity { get; }
    public ILoggerFactory LoggerFactory { get; }
    public LlrpProtocolVersionPolicy ProtocolVersionPolicy { get; }
    public LlrpAutomaticReconnectOptions? AutomaticReconnect { get; }
}
```

### LlrpSdk.ReaderConnectionState

Source: `src/LlrpSdk/Reader/ReaderConnectionState.cs`

```csharp
public enum ReaderConnectionState
{
    Disconnected,
    Connecting,
    Negotiating,
    Initializing,
    Ready,
    Reconnecting,
    Disconnecting,
    Faulted,
}
```

### LlrpSdk.ReaderConnectionChangedEventArgs

Source: `src/LlrpSdk/Reader/ReaderEvents.cs`

```csharp
public sealed class ReaderConnectionChangedEventArgs : EventArgs
{
    public ReaderConnectionState PreviousState { get; }
    public ReaderConnectionState CurrentState { get; }
    public Exception? Error { get; }
    public bool DeviceInitiatedClose { get; }
    public DateTimeOffset Timestamp { get; }
}
```

### LlrpSdk.ReaderErrorEventArgs

Source: `src/LlrpSdk/Reader/ReaderEvents.cs`

```csharp
public sealed class ReaderErrorEventArgs : EventArgs
{
    public Exception Error { get; }
    public ReaderConnectionState ConnectionState { get; }
    public DateTimeOffset Timestamp { get; }
}
```

### LlrpSdk.GpiChangedEventArgs

Source: `src/LlrpSdk/Reader/ReaderEvents.cs`

```csharp
public sealed class GpiChangedEventArgs : EventArgs
{
    public ushort PortNumber { get; }
    public bool State { get; }
    public DateTimeOffset Timestamp { get; }
}
```

### LlrpSdk.AntennaChangedEventArgs

Source: `src/LlrpSdk/Reader/ReaderEvents.cs`

```csharp
public sealed class AntennaChangedEventArgs : EventArgs
{
    public ushort AntennaId { get; }
    public bool IsConnected { get; }
    public DateTimeOffset Timestamp { get; }
}
```

### LlrpSdk.ReaderExceptionEventArgs

Source: `src/LlrpSdk/Reader/ReaderEvents.cs`

```csharp
public sealed class ReaderExceptionEventArgs : EventArgs
{
    public string Message { get; }
    public uint? ROSpecId { get; }
    public ushort? SpecIndex { get; }
    public ushort? InventoryParameterSpecId { get; }
    public ushort? AntennaId { get; }
    public uint? AccessSpecId { get; }
    public ushort? OpSpecId { get; }
    public DateTimeOffset Timestamp { get; }
}
```

### LlrpSdk.ReportBufferWarningEventArgs

Source: `src/LlrpSdk/Reader/ReaderEvents.cs`

```csharp
public sealed class ReportBufferWarningEventArgs : EventArgs
{
    public byte PercentageFull { get; }
    public DateTimeOffset Timestamp { get; }
}
```

### LlrpSdk.KeepaliveTimeoutEventArgs

Source: `src/LlrpSdk/Reader/ReaderEvents.cs`

```csharp
public sealed class KeepaliveTimeoutEventArgs : EventArgs
{
    public TimeSpan Timeout { get; }
    public DateTimeOffset LastReceivedAt { get; }
    public DateTimeOffset Timestamp { get; }
}
```

### LlrpSdk.TagReportOverflowEventArgs

Source: `src/LlrpSdk/Reader/ReaderEvents.cs`

```csharp
public sealed class TagReportOverflowEventArgs : EventArgs
{
    public int BufferCapacity { get; }
    public long TotalDropped { get; }
    public DateTimeOffset Timestamp { get; }
}
```

### LlrpSdk.TxPowerEntry

Source: `src/LlrpSdk/Reader/ReaderMetadata.cs`

```csharp
public sealed record TxPowerEntry(ushort Index, short TransmitPowerValue)
{
    public double TransmitPowerDbm { get; }
}
```

### LlrpSdk.RxSensitivityEntry

Source: `src/LlrpSdk/Reader/ReaderMetadata.cs`

```csharp
public sealed record RxSensitivityEntry(ushort Index, short ReceiveSensitivityValue)
{
    public int ReceiveSensitivityDb { get; }
}
```

### LlrpSdk.FrequencyHopTableEntry

Source: `src/LlrpSdk/Reader/ReaderMetadata.cs`

```csharp
public sealed record FrequencyHopTableEntry(byte HopTableId, IReadOnlyList<uint> Frequencies);
```

### LlrpSdk.C1G2RfModeEntry

Source: `src/LlrpSdk/Reader/ReaderMetadata.cs`

```csharp
public sealed record C1G2RfModeEntry(uint ModeIdentifier, string DrValue, bool EpchagtcConformance, byte MValue, string ForwardLinkModulation, string SpectralMaskIndicator, uint BdrValue, uint PieValue, uint MinTariValue, uint MaxTariValue, uint StepTariValue);
```

### LlrpSdk.ReaderIdentity

Source: `src/LlrpSdk/Reader/ReaderMetadata.cs`

```csharp
public sealed class ReaderIdentity
{
    public uint ManufacturerId { get; }
    public uint ModelId { get; }
    public string FirmwareVersion { get; }
}
```

### LlrpSdk.ReaderCapabilities

Source: `src/LlrpSdk/Reader/ReaderMetadata.cs`

```csharp
public sealed class ReaderCapabilities
{
    public ushort MaxNumberOfAntennas { get; }
    public bool CanSetAntennaProperties { get; }
    public bool HasUtcClockCapability { get; }
    public IReadOnlyList<TxPowerEntry> TxPowers { get; }
    public IReadOnlyList<RxSensitivityEntry> RxSensitivities { get; }
    public IReadOnlyList<uint> TxFrequencies { get; }
    public IReadOnlyList<FrequencyHopTableEntry> HopTables { get; }
    public IReadOnlyList<C1G2RfModeEntry> RfModes { get; }
    public bool IsTagAccessAvailable { get; }
    public bool IsMultiwordBlockWriteAvailable { get; }
    public bool IsMultiwordBlockEraseAvailable { get; }
    public short? MaximumReceiveSensitivityDbm { get; }
    public ReaderResourceLimits ResourceLimits { get; }
    public bool CanDoTagInventoryStateAwareSingulation { get; }
    public bool SupportsClientRequestOpSpec { get; }
    public bool CanDoRfSurvey { get; }
    public IReadOnlyList<ILlrpParameter> GeneralDeviceParameters { get; }
    public IReadOnlyList<ILlrpParameter> AdditionalParameters { get; }
    public ILlrpMessage RawResponse { get; }
}
```

### LlrpSdk.ReaderObservedState

Source: `src/LlrpSdk/Reader/ReaderObservedState.cs`

```csharp
public enum ReaderObservedState
{
    Unknown,
    Stale,
    Synchronized,
}
```

### LlrpSdk.ReaderOperationState

Source: `src/LlrpSdk/Reader/ReaderOperationState.cs`

```csharp
public enum ReaderOperationState
{
    Idle,
    Starting,
    Inventorying,
    Stopping,
    Accessing,
}
```

### LlrpSdk.ReaderResourceLimits

Source: `src/LlrpSdk/Reader/ReaderResourceLimits.cs`

```csharp
public sealed record ReaderResourceLimits
{
    public uint? MaxNumROSpecs { get; init; }
    public uint? MaxNumSpecsPerROSpec { get; init; }
    public uint? MaxNumInventoryParameterSpecsPerAISpec { get; init; }
    public uint? MaxNumAccessSpecs { get; init; }
    public uint? MaxNumOpSpecsPerAccessSpec { get; init; }
    public uint? MaxNumPriorityLevelsSupported { get; init; }
    public uint? MaxNumSelectFiltersPerQuery { get; init; }
    public static ReaderResourceLimits Unknown { get; }
}
```

### LlrpSdk.ReaderResourceMode

Source: `src/LlrpSdk/Reader/ReaderResourceMode.cs`

```csharp
public enum ReaderResourceMode
{
    Idle,
    HighLevelConfigured,
    HighLevelRunning,
    AttachedInventory,
    StateUnknown,
}
```

### LlrpSdk.ReaderResourceObservation

Source: `src/LlrpSdk/Reader/ReaderResourceObservation.cs`

```csharp
public sealed record ReaderResourceObservation(ReaderObservedState State, ReaderResourceSnapshot? Snapshot)
{
    public bool? HasForeignResources { get; }
}
```

### LlrpSdk.ReaderResourceSnapshot

Source: `src/LlrpSdk/Reader/ReaderResourceSnapshot.cs`

```csharp
public sealed record ReaderResourceSnapshot(IReadOnlyList<ILlrpParameter> RoSpecs, IReadOnlyList<ILlrpParameter> AccessSpecs, bool HasManagedInventory, bool HasForeignResources, DateTimeOffset CapturedAtUtc)
{
    public InventoryRuntimeState? ManagedRoSpecState { get; init; }
    public IReadOnlyDictionary<uint, bool> ManagedAccessSpecStates { get; init; }
    public bool HasManagedAccessStateMismatch { get; }
    public static ReaderResourceSnapshot Empty { get; }
}
```

### LlrpSdk.ReaderRuntimeState

Source: `src/LlrpSdk/Reader/ReaderRuntimeState.cs`

```csharp
public sealed record ReaderRuntimeState(ReaderOperationState Operation, ReaderResourceMode ResourceMode);
```

### LlrpSdk.ResourceTakeoverPolicy

Source: `src/LlrpSdk/Reader/ResourceTakeoverPolicy.cs`

```csharp
public enum ResourceTakeoverPolicy
{
    PreserveForeign,
    ReplaceAll,
}
```

### LlrpSdk.Extensions.ITagReportContributor

Source: `src/LlrpSdk/Reports/ITagReportContributor.cs`

```csharp
public interface ITagReportContributor
{
    public string Id { get; }

    public void Contribute(TagReportContributionContext context, TagReportExtensionBuilder extensions);
}
```

### LlrpSdk.Extensions.TagReportContributionContext

Source: `src/LlrpSdk/Reports/ITagReportContributor.cs`

```csharp
public sealed record TagReportContributionContext(TagReport Report, IReadOnlyList<ILlrpParameter> CustomItems);
```

### LlrpSdk.Extensions.TagReportExtensionBuilder

Source: `src/LlrpSdk/Reports/ITagReportContributor.cs`

```csharp
public sealed class TagReportExtensionBuilder
{
    public void Add(string key, object? value);
}
```

### LlrpSdk.TagReport

Source: `src/LlrpSdk/Reports/TagReport.cs`

```csharp
public sealed record TagReport(ReadOnlyMemory<byte> ElectronicProductCode, uint? RoSpecId, ushort? SpecIndex, ushort? InventoryParameterSpecId, ushort? AntennaId, sbyte? PeakRssi, ushort? ChannelIndex, TagTimestamp? FirstSeen, TagTimestamp? LastSeen, ushort? SeenCount, uint? AccessSpecId, IReadOnlyList<TagAccessOperationResult>? AccessOperationResults = null, IReadOnlyDictionary<string, object?>? Extensions = null, int? EpcBitLength = null, ushort? PcBits = null)
{
    public IReadOnlyList<TagAccessOperationResult> AccessOperationResults { get; init; }
    public IReadOnlyDictionary<string, object?> Extensions { get; init; }
    public IReadOnlyList<ushort> Tid { get; internal init; }
    public string TidHex { get; }
    public string EpcHex { get; }
}
```

### LlrpSdk.TagReportEventArgs

Source: `src/LlrpSdk/Reports/TagReportEventArgs.cs`

```csharp
public sealed class TagReportEventArgs : EventArgs
{
    public TagReportEventArgs(TagReport report);
    public TagReport Report { get; }
}
```

### LlrpSdk.TagTimestamp

Source: `src/LlrpSdk/Reports/TagTimestamp.cs`

```csharp
public sealed record TagTimestamp(ulong? UtcMicroseconds, ulong? UptimeMicroseconds)
{
    public bool IsEmpty { get; }
    public DateTimeOffset? UtcTime { get; }
    public TimeSpan? Uptime { get; }
}
```

### LlrpSdk.IAccessSpecService

Source: `src/LlrpSdk/Resources/IAccessSpecService.cs`

```csharp
public interface IAccessSpecService
{
    public Task AddAsync(ILlrpParameter accessSpec, CancellationToken cancellationToken = default);
    public Task DeleteAsync(uint accessSpecId, CancellationToken cancellationToken = default);
    public Task DeleteAllAsync(ResourceTakeoverPolicy policy, CancellationToken cancellationToken = default);
    public Task EnableAsync(uint accessSpecId, CancellationToken cancellationToken = default);
    public Task DisableAsync(uint accessSpecId, CancellationToken cancellationToken = default);
    public Task<IReadOnlyList<ILlrpParameter>> GetAllAsync(CancellationToken cancellationToken = default);
}
```

### LlrpSdk.IRoSpecService

Source: `src/LlrpSdk/Resources/IRoSpecService.cs`

```csharp
public interface IRoSpecService
{
    public Task AddDefaultAsync(uint roSpecId, InventorySettings settings, CancellationToken cancellationToken = default);
    public Task AddAsync(ILlrpParameter roSpec, CancellationToken cancellationToken = default);
    public Task DeleteAsync(uint roSpecId, CancellationToken cancellationToken = default);
    public Task DeleteAllAsync(ResourceTakeoverPolicy policy, CancellationToken cancellationToken = default);
    public Task EnableAsync(uint roSpecId, CancellationToken cancellationToken = default);
    public Task DisableAsync(uint roSpecId, CancellationToken cancellationToken = default);
    public Task StartAsync(uint roSpecId, CancellationToken cancellationToken = default);
    public Task StopAsync(uint roSpecId, CancellationToken cancellationToken = default);
    public Task<IReadOnlyList<ILlrpParameter>> GetAllAsync(CancellationToken cancellationToken = default);
}
```

### LlrpSdk.Extensions.IReaderSettingsContributor

Source: `src/LlrpSdk/Settings/IReaderSettingsContributor.cs`

```csharp
public interface IReaderSettingsContributor
{
    public string Id { get; }

    public IReadOnlyList<ILlrpParameter> BuildQueryParameters();
    public void ContributeQuery(ReaderSettingsContributionContext context, ReaderConfigurationReadbackBuilder extensions);
    public IReadOnlyList<ILlrpParameter> BuildApplyParameters(ReaderConfiguration configuration);
}
```

### LlrpSdk.Extensions.ReaderSettingsContributionContext

Source: `src/LlrpSdk/Settings/IReaderSettingsContributor.cs`

```csharp
public sealed record ReaderSettingsContributionContext(ReaderConfiguration Configuration, IReadOnlyList<ILlrpParameter> CustomItems);
```

### LlrpSdk.Extensions.ReaderConfigurationReadbackBuilder

Source: `src/LlrpSdk/Settings/IReaderSettingsContributor.cs`

```csharp
public sealed class ReaderConfigurationReadbackBuilder
{
    public void AddConfiguration(string key, object? value);
    public void AddStatus(string key, object? value);
}
```

### LlrpSdk.IReaderSettingsSerializationContributor

Source: `src/LlrpSdk/Settings/IReaderSettingsSerializationContributor.cs`

```csharp
public interface IReaderSettingsSerializationContributor
{
    public bool CanHandle(ReaderSettingsExtensionScope scope, string key, object? value);
    public JsonNode Serialize(ReaderSettingsExtensionScope scope, string key, object? value);
    public object? Deserialize(ReaderSettingsExtensionScope scope, string key, JsonNode value);
}
```

### LlrpSdk.ReaderSettingsExtensionScope

Source: `src/LlrpSdk/Settings/IReaderSettingsSerializationContributor.cs`

```csharp
public enum ReaderSettingsExtensionScope
{
    Reader,
    Configuration,
    Inventory,
}
```

### LlrpSdk.ReaderConfiguration

Source: `src/LlrpSdk/Settings/ReaderConfiguration.cs`

```csharp
public sealed record ReaderConfiguration
{
    public bool HoldEventsAndReportsUponReconnect { get; init; }
    public IReadOnlyDictionary<string, object?> Extensions { get; init; }
    public KeepaliveConfiguration Keepalive { get; init; }
    public IReadOnlyList<AntennaConfigurationSettings> Antennas { get; init; }
    public IReadOnlyList<GpoConfiguration> Gpos { get; init; }
    public EventNotificationConfiguration Events { get; init; }
}
```

### LlrpSdk.KeepaliveConfiguration

Source: `src/LlrpSdk/Settings/ReaderConfiguration.cs`

```csharp
public sealed record KeepaliveConfiguration
{
    public KeepaliveTriggerType TriggerType { get; init; }
    public uint IntervalMs { get; init; }
}
```

### LlrpSdk.KeepaliveTriggerType

Source: `src/LlrpSdk/Settings/ReaderConfiguration.cs`

```csharp
public enum KeepaliveTriggerType
{
    None = 0,
    Periodic = 1
}
```

### LlrpSdk.AntennaConfigurationSettings

Source: `src/LlrpSdk/Settings/ReaderConfiguration.cs`

```csharp
public sealed record AntennaConfigurationSettings
{
    public ushort AntennaId { get; init; }
    public ushort? TransmitPowerIndex { get; init; }
    public ushort? HopTableId { get; init; }
    public ushort? ReceiverSensitivityIndex { get; init; }
    public ushort? ChannelIndex { get; init; }
}
```

### LlrpSdk.GpoConfiguration

Source: `src/LlrpSdk/Settings/ReaderConfiguration.cs`

```csharp
public sealed record GpoConfiguration
{
    public ushort GpoPortNumber { get; init; }
    public bool GpoData { get; init; }
}
```

### LlrpSdk.EventNotificationConfiguration

Source: `src/LlrpSdk/Settings/ReaderConfiguration.cs`

```csharp
public sealed record EventNotificationConfiguration
{
    public bool HoppingEventEnabled { get; init; }
    public bool GpiEventEnabled { get; init; }
    public bool RoSpecEventEnabled { get; init; }
    public bool ReportBufferWarningEnabled { get; init; }
    public bool ReaderExceptionEventEnabled { get; init; }
    public bool RfSurveyEventEnabled { get; init; }
    public bool AiSpecEventEnabled { get; init; }
    public bool AntennaEventEnabled { get; init; }
    public bool ConnectionAttemptEventEnabled { get; init; }
    public bool ConnectionCloseEventEnabled { get; init; }
}
```

### LlrpSdk.ReaderConfigurationSnapshot

Source: `src/LlrpSdk/Settings/ReaderConfigurationSnapshot.cs`

```csharp
public sealed record ReaderConfigurationSnapshot(ReaderConfiguration Configuration, ReaderPeripheralStatus Status);
```

### LlrpSdk.ReaderPeripheralStatus

Source: `src/LlrpSdk/Settings/ReaderConfigurationSnapshot.cs`

```csharp
public sealed record ReaderPeripheralStatus(IReadOnlyList<AntennaStatus> Antennas, IReadOnlyList<GpiStatus> Gpis, DateTimeOffset CapturedAtUtc)
{
    public IReadOnlyDictionary<string, object?> Extensions { get; init; }
}
```

### LlrpSdk.AntennaStatus

Source: `src/LlrpSdk/Settings/ReaderConfigurationSnapshot.cs`

```csharp
public sealed record AntennaStatus(ushort AntennaId, bool IsConnected, short Gain);
```

### LlrpSdk.GpiStatus

Source: `src/LlrpSdk/Settings/ReaderConfigurationSnapshot.cs`

```csharp
public sealed record GpiStatus
{
    public ushort GpiPortNumber { get; init; }
    public bool Configured { get; init; }
    public GpiState State { get; init; }
}
```

### LlrpSdk.GpiState

Source: `src/LlrpSdk/Settings/ReaderConfigurationSnapshot.cs`

```csharp
public enum GpiState
{
    Low = 0,
    High = 1,
    Unknown = 2
}
```

### LlrpSdk.ReaderSettings

Source: `src/LlrpSdk/Settings/ReaderSettings.cs`

```csharp
public sealed record ReaderSettings
{
    public ReaderConfiguration Configuration { get; init; }
    public InventorySettings? Inventory { get; init; }
    public IReadOnlyDictionary<string, object?> Extensions { get; init; }

    public static ReaderSettings Create(Action<ReaderSettingsBuilder> configure);
    public ReaderSettings Edit(Action<ReaderSettingsBuilder> configure);
}
```

### LlrpSdk.ReaderSettingsSnapshot

Source: `src/LlrpSdk/Settings/ReaderSettings.cs`

```csharp
public sealed record ReaderSettingsSnapshot(ReaderSettings Settings, ReaderPeripheralStatus Status, ReaderResourceSnapshot Resources);
```

### LlrpSdk.InventoryRuntimeState

Source: `src/LlrpSdk/Settings/ReaderSettings.cs`

```csharp
public enum InventoryRuntimeState
{
    Disabled,
    Enabled,
    Running,
}
```

### LlrpSdk.ReaderSettingsBuilder

Source: `src/LlrpSdk/Settings/ReaderSettingsBuilder.cs`

```csharp
public sealed class ReaderSettingsBuilder
{
    public ReaderSettingsBuilder();
    public ReaderSettingsBuilder Configuration(ReaderConfiguration value);
    public ReaderSettingsBuilder Inventory(Action<InventorySettingsBuilder> configure);
    public ReaderSettingsBuilder Inventory(InventorySettings value);
    public ReaderSettingsBuilder WithoutInventory();
    public ReaderSettings Build();
}
```

### LlrpSdk.ReaderSettingsDefaultSource

Source: `src/LlrpSdk/Settings/ReaderSettingsDefaults.cs`

```csharp
public enum ReaderSettingsDefaultSource
{
    Generic,
    ReaderProfile,
}
```

### LlrpSdk.ReaderSettingsDefaults

Source: `src/LlrpSdk/Settings/ReaderSettingsDefaults.cs`

```csharp
public sealed record ReaderSettingsDefaults
{
    public ReaderSettings Settings { get; init; }
    public string ProfileId { get; init; }
    public ReaderSettingsDefaultSource Source { get; init; }
    public IReadOnlyList<string> Notes { get; init; }

    public static ReaderSettingsDefaults CreateGeneric();
    public static ReaderSettingsDefaults CreateForReader(ReaderSettingsDefaultContext context);
}
```

### LlrpSdk.ReaderSettingsDefaultContext

Source: `src/LlrpSdk/Settings/ReaderSettingsDefaults.cs`

```csharp
public sealed record ReaderSettingsDefaultContext(ReaderIdentity Identity, ReaderCapabilities Capabilities, LlrpProtocolVersion ProtocolVersion);
```

### LlrpSdk.IReaderSettingsDefaultsContributor

Source: `src/LlrpSdk/Settings/ReaderSettingsDefaults.cs`

```csharp
public interface IReaderSettingsDefaultsContributor
{
    public string Id { get; }

    public ReaderSettingsDefaults? GetDefaultSettings(ReaderSettingsDefaultContext context);
}
```

### LlrpSdk.ReaderSettingsSerializer

Source: `src/LlrpSdk/Settings/ReaderSettingsSerializer.cs`

```csharp
public static class ReaderSettingsSerializer
{
    public static ReaderSettings DeserializeFromJson(string json, IEnumerable<IReaderSettingsSerializationContributor>? contributors = null);
    public static string SerializeToJson(ReaderSettings settings, IEnumerable<IReaderSettingsSerializationContributor>? contributors = null);
    public static string SerializeDefaultsToJson(ReaderSettingsDefaults defaults, IEnumerable<IReaderSettingsSerializationContributor>? contributors = null);
    public static ReaderSettingsDefaults DeserializeDefaultsFromJson(string json, IEnumerable<IReaderSettingsSerializationContributor>? contributors = null);
    public static ReaderSettings LoadFromFile(string path, IEnumerable<IReaderSettingsSerializationContributor>? contributors = null);
    public static void SaveToFile(string path, ReaderSettings settings, IEnumerable<IReaderSettingsSerializationContributor>? contributors = null);
    public static ReaderSettingsDefaults LoadDefaultsFromFile(string path, IEnumerable<IReaderSettingsSerializationContributor>? contributors = null);
    public static void SaveDefaultsToFile(string path, ReaderSettingsDefaults defaults, IEnumerable<IReaderSettingsSerializationContributor>? contributors = null);
}
```

### LlrpSdk.SettingsDiagnosticSeverity

Source: `src/LlrpSdk/Settings/ReaderSettingsValidation.cs`

```csharp
public enum SettingsDiagnosticSeverity
{
    Warning,
    Error,
}
```

### LlrpSdk.SettingsDiagnostic

Source: `src/LlrpSdk/Settings/ReaderSettingsValidation.cs`

```csharp
public sealed record SettingsDiagnostic(string Code, SettingsDiagnosticSeverity Severity, string Path, string Message);
```

### LlrpSdk.SettingsValidationResult

Source: `src/LlrpSdk/Settings/ReaderSettingsValidation.cs`

```csharp
public sealed record SettingsValidationResult
{
    public IReadOnlyList<SettingsDiagnostic> Diagnostics { get; init; }
    public bool IsValid { get; }

    public void ThrowIfInvalid();
}
```

### LlrpSdk.SettingsValidationException

Source: `src/LlrpSdk/Settings/ReaderSettingsValidation.cs`

```csharp
public sealed class SettingsValidationException : InvalidOperationException
{
    public SettingsValidationException(IReadOnlyList<SettingsDiagnostic> diagnostics);
    public IReadOnlyList<SettingsDiagnostic> Diagnostics { get; }
}
```

### LlrpSdk.TagMemoryBank

Source: `src/LlrpSdk/TagAccess/TagAccess.cs`

```csharp
public enum TagMemoryBank : byte
{
    Reserved = 0,
    ElectronicProductCode = 1,
    Tid = 2,
    User = 3,
}
```

### LlrpSdk.TagSelection

Source: `src/LlrpSdk/TagAccess/TagAccess.cs`

```csharp
public sealed record TagSelection
{
    public TagMemoryBank MemoryBank { get; init; }
    public ushort BitPointer { get; init; }
    public ushort BitLength { get; init; }
    public ReadOnlyMemory<byte> Mask { get; init; }
    public ReadOnlyMemory<byte> Data { get; init; }
    public bool Match { get; init; }

    public static TagSelection ByEpc(string epc);
    public static TagSelection ByTid(string tid);
    public static TagSelection MatchAll();
}
```

### LlrpSdk.TagAccessRequest

Source: `src/LlrpSdk/TagAccess/TagAccess.cs`

```csharp
public abstract record TagAccessRequest
{
    public required TagSelection Selection { get; init; }
    public ushort AntennaId { get; init; }
    public string AccessPassword { get; init; }
}
```

### LlrpSdk.ReadTagRequest

Source: `src/LlrpSdk/TagAccess/TagAccess.cs`

```csharp
public sealed record ReadTagRequest : TagAccessRequest
{
    public TagMemoryBank MemoryBank { get; init; }
    public ushort WordPointer { get; init; }
    public ushort WordCount { get; init; }
}
```

### LlrpSdk.WriteTagRequest

Source: `src/LlrpSdk/TagAccess/TagAccess.cs`

```csharp
public sealed record WriteTagRequest : TagAccessRequest
{
    public TagMemoryBank MemoryBank { get; init; }
    public ushort WordPointer { get; init; }
    public required IReadOnlyList<ushort> WriteData { get; init; }
}
```

### LlrpSdk.TagLockMode

Source: `src/LlrpSdk/TagAccess/TagAccess.cs`

```csharp
public enum TagLockMode : byte
{
    Accessible = 0,
    AlwaysAccessible = 1,
    SecuredWrite = 2,
    AlwaysNotWritable = 3,
    NoChange = 4,
}
```

### LlrpSdk.LockTagRequest

Source: `src/LlrpSdk/TagAccess/TagAccess.cs`

```csharp
public sealed record LockTagRequest : TagAccessRequest
{
    public TagLockMode KillPasswordLockMode { get; init; }
    public TagLockMode AccessPasswordLockMode { get; init; }
    public TagLockMode EpcMemoryLockMode { get; init; }
    public TagLockMode TidMemoryLockMode { get; init; }
    public TagLockMode UserMemoryLockMode { get; init; }
}
```

### LlrpSdk.KillTagRequest

Source: `src/LlrpSdk/TagAccess/TagAccess.cs`

```csharp
public sealed record KillTagRequest : TagAccessRequest
{
    public required string KillPassword { get; init; }
}
```

### LlrpSdk.BlockEraseTagRequest

Source: `src/LlrpSdk/TagAccess/TagAccess.cs`

```csharp
public sealed record BlockEraseTagRequest : TagAccessRequest
{
    public TagMemoryBank MemoryBank { get; init; }
    public ushort WordPointer { get; init; }
    public ushort WordCount { get; init; }
}
```

### LlrpSdk.TagAccessSequenceRequest

Source: `src/LlrpSdk/TagAccess/TagAccess.cs`

```csharp
public sealed record TagAccessSequenceRequest
{
    public required IReadOnlyList<TagAccessRequest> Operations { get; init; }
}
```

### LlrpSdk.TagAccessOperationResult

Source: `src/LlrpSdk/TagAccess/TagAccess.cs`

```csharp
public sealed record TagAccessOperationResult(ushort OpSpecID, bool Success, IReadOnlyList<ushort> ReadData, ushort? WordsWritten, string? Error);
```

### LlrpSdk.TagAccessResult

Source: `src/LlrpSdk/TagAccess/TagAccess.cs`

```csharp
public sealed record TagAccessResult(TagReport Tag, TagAccessOperationResult Operation)
{
    public bool Success { get; }
    public IReadOnlyList<ushort> ReadData { get; }
    public string ReadDataHex { get; }
    public string? Error { get; }
}
```

### LlrpSdk.TagAccessSequenceResult

Source: `src/LlrpSdk/TagAccess/TagAccess.cs`

```csharp
public sealed record TagAccessSequenceResult(TagReport Tag, IReadOnlyList<TagAccessOperationResult> Operations);
```

## LlrpSdk.Extensions.Abstractions

### LlrpSdk.Extensions.ILlrpProtocolModule

Source: `src/LlrpSdk.Extensions.Abstractions/ILlrpProtocolModule.cs`

```csharp
public interface ILlrpProtocolModule
{
    public string Id { get; }

    public void Register(LlrpCodecRegistry registry);
}
```

### LlrpSdk.Extensions.IReaderConnection

Source: `src/LlrpSdk.Extensions.Abstractions/IReaderConnection.cs`

```csharp
public interface IReaderConnection
{
    public Task<TResponse> TransactAsync<TResponse>(ILlrpMessage request, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        where TResponse : class, ILlrpMessage;
    public uint NextMessageId();
}
```

### LlrpSdk.Extensions.IReaderExtension

Source: `src/LlrpSdk.Extensions.Abstractions/IReaderExtension.cs`

```csharp
public interface IReaderExtension
{
    public string Id { get; }
    public string? MutualExclusionGroup { get; }

    public bool Matches(ReaderExtensionMatchContext context);
    public System.Threading.Tasks.Task InitializeConnectionAsync(IReaderConnection connection, System.Threading.CancellationToken cancellationToken);
}
```

### LlrpSdk.Extensions.ReaderExtensionMatchContext

Source: `src/LlrpSdk.Extensions.Abstractions/IReaderExtension.cs`

```csharp
public sealed record ReaderExtensionMatchContext(uint ManufacturerId, uint ModelId, string FirmwareVersion, LlrpProtocolVersion ProtocolVersion);
```

### LlrpSdk.Extensions.IReaderExtensionCollection

Source: `src/LlrpSdk.Extensions.Abstractions/IReaderExtensionCollection.cs`

```csharp
public interface IReaderExtensionCollection : IReadOnlyCollection<IReaderExtension>
{
    public TExtension? Get<TExtension>()
        where TExtension : class, IReaderExtension;
}
```

## LlrpSdk.Extensions.Impinj

### LlrpSdk.Extensions.Impinj.ImpinjInventoryCapabilities

Source: `src/LlrpSdk.Extensions.Impinj/Inventory/ImpinjInventoryCapabilities.cs`

```csharp
public sealed record ImpinjInventoryCapabilities(bool SupportsTagReportContentSelector, bool SupportsSerializedTid, bool SupportsRfPhaseAngle, bool SupportsPeakRssi, bool SupportsTagPopulationEstimation, bool SupportsGpsCoordinates, bool SupportsOptimizedRead, bool SupportsRfDopplerFrequency, bool SupportsTxPower, bool SupportsXpcWords, bool SupportsCrHandle, bool SupportsId, bool SupportsEnhancedIntegra, bool SupportsEndpointIcVerification, bool SupportsTagFilterVerification, bool SupportsTruncatedReply, bool SupportsGen2X, bool SupportsRampUpPowerBoost, string Reason);
```

### LlrpSdk.Extensions.Impinj.ImpinjInventoryCapabilityCatalog

Source: `src/LlrpSdk.Extensions.Impinj/Inventory/ImpinjInventoryCapabilities.cs`

```csharp
public static class ImpinjInventoryCapabilityCatalog
{
    public static ImpinjInventoryCapabilities Get(ReaderExtensionMatchContext context);
}
```

### LlrpSdk.Extensions.Impinj.ImpinjInventoryControlOptions

Source: `src/LlrpSdk.Extensions.Impinj/Inventory/ImpinjInventoryControlOptions.cs`

```csharp
public sealed record ImpinjInventoryControlOptions
{
    public const string ExtensionKey = "impinj.inventoryControl";
    public ImpinjFixedFrequencySettings? FixedFrequency { get; init; }
    public ImpinjReducedPowerFrequencySettings? ReducedPowerFrequency { get; init; }
    public ImpinjLowDutyCycleSettings? LowDutyCycle { get; init; }
    public ImpinjInventorySearchType? InventorySearchMode { get; init; }
    public bool? EnableTagPopulationEstimation { get; init; }
    public ImpinjTagFilterVerificationMode? TagFilterVerificationMode { get; init; }
    public ImpinjTruncatedReplyOptions? TruncatedReply { get; init; }
    public ImpinjGen2XInventoryOptions? Gen2XInventory { get; init; }
    public ImpinjGen2XTagSelectionOptions? Gen2XTagSelection { get; init; }
    public ImpinjEndpointICVerificationMode? EndpointIcVerificationMode { get; init; }
    public ImpinjRampUpPowerBoostMode? RampUpPowerBoostMode { get; init; }
    public bool AllowUnverifiedFeatures { get; init; }
}
```

### LlrpSdk.Extensions.Impinj.ImpinjTruncatedReplyOptions

Source: `src/LlrpSdk.Extensions.Impinj/Inventory/ImpinjInventoryControlOptions.cs`

```csharp
public sealed record ImpinjTruncatedReplyOptions(bool Gen2v2TagsOnly, byte EpcLengthWords, ushort BitPointer, string TagMaskHex = "");
```

### LlrpSdk.Extensions.Impinj.ImpinjGen2XInventoryOptions

Source: `src/LlrpSdk.Extensions.Impinj/Inventory/ImpinjInventoryControlOptions.cs`

```csharp
public sealed record ImpinjGen2XInventoryOptions(ImpinjGen2XCR Cr, ImpinjGen2XID Id, ImpinjGen2XProtection Protection);
```

### LlrpSdk.Extensions.Impinj.ImpinjGen2XTagSelectionOptions

Source: `src/LlrpSdk.Extensions.Impinj/Inventory/ImpinjInventoryControlOptions.cs`

```csharp
public sealed record ImpinjGen2XTagSelectionOptions(string ApplicationIdHex, ushort? EpcLengthInBits = null, bool TBit = false);
```

### LlrpSdk.Extensions.Impinj.ImpinjInventoryControlConfigurator

Source: `src/LlrpSdk.Extensions.Impinj/Inventory/ImpinjInventoryControlOptions.cs`

```csharp
public static class ImpinjInventoryControlConfigurator
{
    public static IReadOnlyList<ILlrpParameter> BuildCustomItems(ReaderExtensionMatchContext reader, ImpinjInventoryControlOptions options, int standardFilterCount = 0);
}
```

### LlrpSdk.Extensions.Impinj.ImpinjInventoryReportOptions

Source: `src/LlrpSdk.Extensions.Impinj/Inventory/ImpinjInventoryReportOptions.cs`

```csharp
public sealed record ImpinjInventoryReportOptions
{
    public const string ExtensionKey = "impinj.inventoryReport";
    public bool IncludeSerializedTid { get; init; }
    public bool IncludeRfPhaseAngle { get; init; }
    public bool IncludePeakRssi { get; init; }
    public bool IncludeGpsCoordinates { get; init; }
    public bool IncludeOptimizedRead { get; init; }
    public bool IncludeRfDopplerFrequency { get; init; }
    public bool IncludeTxPower { get; init; }
    public bool IncludeXpcWords { get; init; }
    public bool IncludeCrHandle { get; init; }
    public bool IncludeId { get; init; }
    public bool IncludeEnhancedIntegra { get; init; }
    public bool IncludeEndpointIcVerification { get; init; }
    public bool AllowUnverifiedFields { get; init; }
    public IReadOnlyList<ImpinjOptimizedReadOperation> OptimizedReads { get; init; }
}
```

### LlrpSdk.Extensions.Impinj.ImpinjOptimizedReadOperation

Source: `src/LlrpSdk.Extensions.Impinj/Inventory/ImpinjInventoryReportOptions.cs`

```csharp
public sealed record ImpinjOptimizedReadOperation(ushort OpSpecId, TagMemoryBank MemoryBank, ushort WordPointer, ushort WordCount, uint AccessPassword = 0);
```

### LlrpSdk.Extensions.Impinj.ImpinjInventoryReportConfigurator

Source: `src/LlrpSdk.Extensions.Impinj/Inventory/ImpinjInventoryReportOptions.cs`

```csharp
public static class ImpinjInventoryReportConfigurator
{
    public static IReadOnlyList<ILlrpParameter> BuildCustomItems(ReaderExtensionMatchContext reader, ImpinjInventoryReportOptions options);
}
```

### LlrpSdk.Extensions.Impinj.ImpinjInventorySettingsBuilder

Source: `src/LlrpSdk.Extensions.Impinj/Inventory/ImpinjInventorySettingsBuilder.cs`

```csharp
public sealed class ImpinjInventorySettingsBuilder
{
    public ImpinjInventorySettingsBuilder IncludeSerializedTid(bool enabled = true);
    public ImpinjInventorySettingsBuilder IncludeRfPhaseAngle(bool enabled = true);
    public ImpinjInventorySettingsBuilder IncludePeakRssi(bool enabled = true);
    public ImpinjInventorySettingsBuilder IncludeGpsCoordinates(bool enabled = true);
    public ImpinjInventorySettingsBuilder IncludeRfDopplerFrequency(bool enabled = true);
    public ImpinjInventorySettingsBuilder IncludeTxPower(bool enabled = true);
    public ImpinjInventorySettingsBuilder IncludeXpcWords(bool enabled = true);
    public ImpinjInventorySettingsBuilder IncludeCrHandle(bool enabled = true);
    public ImpinjInventorySettingsBuilder IncludeId(bool enabled = true);
    public ImpinjInventorySettingsBuilder IncludeEnhancedIntegra(bool enabled = true);
    public ImpinjInventorySettingsBuilder IncludeEndpointIcVerification(bool enabled = true);
    public ImpinjInventorySettingsBuilder OptimizedRead(ushort opSpecId, TagMemoryBank memoryBank, ushort wordPointer, ushort wordCount, uint accessPassword = 0);
    public ImpinjInventorySettingsBuilder FixedFrequency(ImpinjFixedFrequencyMode mode, IReadOnlyList<ushort> channelList);
    public ImpinjInventorySettingsBuilder ReducedPowerFrequency(ImpinjReducedPowerMode mode, IReadOnlyList<ushort> channelList);
    public ImpinjInventorySettingsBuilder LowDutyCycle(ImpinjLowDutyCycleMode mode, ushort emptyFieldTimeoutMilliseconds, ushort fieldPingIntervalMilliseconds);
    public ImpinjInventorySettingsBuilder SearchMode(ImpinjInventorySearchType mode);
    public ImpinjInventorySettingsBuilder EnableTagPopulationEstimation(bool enabled = true);
    public ImpinjInventorySettingsBuilder DisableTagPopulationEstimation();
    public ImpinjInventorySettingsBuilder AllowUnverifiedReportFields(bool enabled = true);
    public ImpinjInventorySettingsBuilder AllowUnverifiedFeatures(bool enabled = true);
    public ImpinjInventorySettingsBuilder AllowUnverified(bool enabled = true);
}
```

### LlrpSdk.Extensions.Impinj.ImpinjInventorySettingsBuilderExtensions

Source: `src/LlrpSdk.Extensions.Impinj/Inventory/ImpinjInventorySettingsBuilder.cs`

```csharp
public static class ImpinjInventorySettingsBuilderExtensions
{
    public static InventorySettingsBuilder Impinj(this InventorySettingsBuilder builder, Action<ImpinjInventorySettingsBuilder> configure);
}
```

### LlrpSdk.Extensions.Impinj.ImpinjProtocolModule

Source: `src/LlrpSdk.Extensions.Impinj/Registration/ImpinjLlrpExtension.cs`

```csharp
public sealed class ImpinjProtocolModule : ILlrpProtocolModule
{
    public static ImpinjProtocolModule Instance { get; }
    public string Id { get; }

    public void Register(LlrpCodecRegistry registry);
}
```

### LlrpSdk.Extensions.Impinj.ImpinjReaderExtension

Source: `src/LlrpSdk.Extensions.Impinj/Registration/ImpinjLlrpExtension.cs`

```csharp
public sealed class ImpinjReaderExtension : IReaderExtension, IReaderSettingsContributor, IReaderSettingsDefaultsContributor, IInventoryContributor, IInventorySettingsContributor, IReaderSettingsSerializationContributor, ITagReportContributor
{
    public const uint ManufacturerId = 25882;
    public static ImpinjReaderExtension Instance { get; }
    public string Id { get; }
    public string? MutualExclusionGroup { get; }

    public bool Matches(ReaderExtensionMatchContext context);
    public ReaderSettingsDefaults? GetDefaultSettings(ReaderSettingsDefaultContext context);
    public async System.Threading.Tasks.Task InitializeConnectionAsync(IReaderConnection connection, System.Threading.CancellationToken cancellationToken);
    public bool CanHandle(ReaderSettingsExtensionScope scope, string key, object? value);
    public JsonNode Serialize(ReaderSettingsExtensionScope scope, string key, object? value);
    public object? Deserialize(ReaderSettingsExtensionScope scope, string key, JsonNode value);
    public IReadOnlyList<global::LlrpNet.Protocol.Parameters.ILlrpParameter> BuildQueryParameters();
    public void ContributeQuery(ReaderSettingsContributionContext context, ReaderConfigurationReadbackBuilder extensions);
    public IReadOnlyList<global::LlrpNet.Protocol.Parameters.ILlrpParameter> BuildApplyParameters(ReaderConfiguration configuration);
    public void Contribute(InventoryContributionContext context, InventoryExtensionBuilder extensions);
    public void ContributeQuery(InventorySettingsContributionContext context, InventorySettingsExtensionBuilder extensions);
    public void Contribute(TagReportContributionContext context, TagReportExtensionBuilder extensions);
}
```

### LlrpSdk.Extensions.Impinj.ImpinjLlrpReaderBuilderExtensions

Source: `src/LlrpSdk.Extensions.Impinj/Registration/ImpinjLlrpExtension.cs`

```csharp
public static class ImpinjLlrpReaderBuilderExtensions
{
    public static LlrpReaderBuilder UseImpinj(this LlrpReaderBuilder builder);
}
```

### LlrpSdk.Extensions.Impinj.ImpinjGpsCoordinates

Source: `src/LlrpSdk.Extensions.Impinj/Reports/ImpinjTagReportExtensions.cs`

```csharp
public sealed record ImpinjGpsCoordinates(int LatitudeMicrodegrees, int LongitudeMicrodegrees)
{
    public double LatitudeDegrees { get; }
    public double LongitudeDegrees { get; }
}
```

### LlrpSdk.Extensions.Impinj.ImpinjRfDopplerFrequency

Source: `src/LlrpSdk.Extensions.Impinj/Reports/ImpinjTagReportExtensions.cs`

```csharp
public sealed record ImpinjRfDopplerFrequency(short RawValue)
{
    public double Hertz { get; }
}
```

### LlrpSdk.Extensions.Impinj.ImpinjBitVector

Source: `src/LlrpSdk.Extensions.Impinj/Reports/ImpinjTagReportExtensions.cs`

```csharp
public sealed record ImpinjBitVector(IReadOnlyList<bool> Bits)
{
    public string Hex { get; }
}
```

### LlrpSdk.Extensions.Impinj.ImpinjEnhancedIntegraResult

Source: `src/LlrpSdk.Extensions.Impinj/Reports/ImpinjTagReportExtensions.cs`

```csharp
public sealed record ImpinjEnhancedIntegraResult(ImpinjEnhancedIntegraResultType Result, ushort OpSpecId);
```

### LlrpSdk.Extensions.Impinj.ImpinjEndpointIcVerification

Source: `src/LlrpSdk.Extensions.Impinj/Reports/ImpinjTagReportExtensions.cs`

```csharp
public sealed record ImpinjEndpointIcVerification(byte VerificationOn, byte Identifier);
```

### LlrpSdk.Extensions.Impinj.ImpinjTagReportExtensions

Source: `src/LlrpSdk.Extensions.Impinj/Reports/ImpinjTagReportExtensions.cs`

```csharp
public static class ImpinjTagReportExtensions
{
    public const string SerializedTidExtensionKey = "impinj.serializedTid";
    public static string? GetSerializedTidHex(this TagReport report);
}
```

### LlrpSdk.Extensions.Impinj.ImpinjReaderConfiguration

Source: `src/LlrpSdk.Extensions.Impinj/Settings/ImpinjReaderSettings.cs`

```csharp
public sealed record ImpinjReaderConfiguration
{
    public const string ExtensionKey = "impinj.configuration";
    public IReadOnlyList<ImpinjGpiDebounceSetting> GpiDebounce { get; init; }
    public ImpinjLinkMonitorSettings? LinkMonitor { get; init; }
    public ImpinjReportBufferMode? ReportBufferMode { get; init; }
    public ImpinjAccessSpecSettings? AccessSpec { get; init; }
    public IReadOnlyList<ImpinjAdvancedGpoSetting> AdvancedGpos { get; init; }
}
```

### LlrpSdk.Extensions.Impinj.ImpinjFixedFrequencySettings

Source: `src/LlrpSdk.Extensions.Impinj/Settings/ImpinjReaderSettings.cs`

```csharp
public sealed record ImpinjFixedFrequencySettings(ImpinjFixedFrequencyMode Mode, IReadOnlyList<ushort> ChannelList);
```

### LlrpSdk.Extensions.Impinj.ImpinjReducedPowerFrequencySettings

Source: `src/LlrpSdk.Extensions.Impinj/Settings/ImpinjReaderSettings.cs`

```csharp
public sealed record ImpinjReducedPowerFrequencySettings(ImpinjReducedPowerMode Mode, IReadOnlyList<ushort> ChannelList);
```

### LlrpSdk.Extensions.Impinj.ImpinjLowDutyCycleSettings

Source: `src/LlrpSdk.Extensions.Impinj/Settings/ImpinjReaderSettings.cs`

```csharp
public sealed record ImpinjLowDutyCycleSettings(ImpinjLowDutyCycleMode Mode, ushort EmptyFieldTimeoutMilliseconds, ushort FieldPingIntervalMilliseconds);
```

### LlrpSdk.Extensions.Impinj.ImpinjAdvancedGpoSetting

Source: `src/LlrpSdk.Extensions.Impinj/Settings/ImpinjReaderSettings.cs`

```csharp
public sealed record ImpinjAdvancedGpoSetting(ushort GpoPortNumber, ImpinjAdvancedGPOMode Mode, uint PulseDurationMilliseconds);
```

### LlrpSdk.Extensions.Impinj.ImpinjReaderFacts

Source: `src/LlrpSdk.Extensions.Impinj/Settings/ImpinjReaderSettings.cs`

```csharp
public sealed record ImpinjReaderFacts
{
    public const string ExtensionKey = "impinj.facts";
    public ImpinjRegulatoryRegion? RegulatoryRegion { get; init; }
    public short? TemperatureCelsius { get; init; }
}
```

### LlrpSdk.Extensions.Impinj.ImpinjGpiDebounceSetting

Source: `src/LlrpSdk.Extensions.Impinj/Settings/ImpinjReaderSettings.cs`

```csharp
public sealed record ImpinjGpiDebounceSetting(ushort GpiPortNumber, uint DebounceMilliseconds);
```

### LlrpSdk.Extensions.Impinj.ImpinjLinkMonitorSettings

Source: `src/LlrpSdk.Extensions.Impinj/Settings/ImpinjReaderSettings.cs`

```csharp
public sealed record ImpinjLinkMonitorSettings(bool Enabled, ushort LinkDownThreshold);
```

### LlrpSdk.Extensions.Impinj.ImpinjAccessSpecSettings

Source: `src/LlrpSdk.Extensions.Impinj/Settings/ImpinjReaderSettings.cs`

```csharp
public sealed record ImpinjAccessSpecSettings(ushort? BlockWriteWordCount, ushort? OpSpecRetryCount, ImpinjAccessSpecOrderingMode? OrderingMode);
```

## LlrpSdk.Extensions.Zebra

### LlrpSdk.Extensions.Zebra.ZebraInventoryReportOptions

Source: `src/LlrpSdk.Extensions.Zebra/Inventory/ZebraInventoryOptions.cs`

```csharp
public sealed record ZebraInventoryReportOptions
{
    public const string ExtensionKey = "zebra.inventoryReport";
    public bool IncludeZoneId { get; init; }
    public bool IncludeZoneName { get; init; }
    public bool IncludeAntennaPhysicalPortConfig { get; init; }
    public bool IncludePhase { get; init; }
    public bool IncludeGps { get; init; }
    public bool IncludeMltReport { get; init; }
}
```

### LlrpSdk.Extensions.Zebra.ZebraInventorySettingsBuilder

Source: `src/LlrpSdk.Extensions.Zebra/Inventory/ZebraInventorySettingsBuilder.cs`

```csharp
public sealed class ZebraInventorySettingsBuilder
{
    public ZebraInventorySettingsBuilder IncludeZoneId(bool enabled = true);
    public ZebraInventorySettingsBuilder IncludeZoneName(bool enabled = true);
    public ZebraInventorySettingsBuilder IncludeAntennaPhysicalPortConfig(bool enabled = true);
    public ZebraInventorySettingsBuilder IncludePhase(bool enabled = true);
    public ZebraInventorySettingsBuilder IncludeGps(bool enabled = true);
    public ZebraInventorySettingsBuilder IncludeMltReport(bool enabled = true);
}
```

### LlrpSdk.Extensions.Zebra.ZebraInventorySettingsBuilderExtensions

Source: `src/LlrpSdk.Extensions.Zebra/Inventory/ZebraInventorySettingsBuilder.cs`

```csharp
public static class ZebraInventorySettingsBuilderExtensions
{
    public static InventorySettingsBuilder Zebra(this InventorySettingsBuilder builder, Action<ZebraInventorySettingsBuilder> configure);
}
```

### LlrpSdk.Extensions.Zebra.ZebraProtocolModule

Source: `src/LlrpSdk.Extensions.Zebra/Registration/ZebraLlrpExtension.cs`

```csharp
public sealed class ZebraProtocolModule : ILlrpProtocolModule
{
    public static ZebraProtocolModule Instance { get; }
    public string Id { get; }

    public void Register(LlrpCodecRegistry registry);
}
```

### LlrpSdk.Extensions.Zebra.ZebraReaderExtension

Source: `src/LlrpSdk.Extensions.Zebra/Registration/ZebraLlrpExtension.cs`

```csharp
public sealed class ZebraReaderExtension : IReaderExtension, IReaderSettingsContributor, IReaderSettingsDefaultsContributor, IInventoryContributor, IInventorySettingsContributor, IReaderSettingsSerializationContributor, ITagReportContributor
{
    public const uint ManufacturerId = 161;
    public static ZebraReaderExtension Instance { get; }
    public string Id { get; }
    public string? MutualExclusionGroup { get; }

    public bool Matches(ReaderExtensionMatchContext context);
    public ReaderSettingsDefaults? GetDefaultSettings(ReaderSettingsDefaultContext context);
    public IReadOnlyList<ILlrpParameter> BuildQueryParameters();
    public IReadOnlyList<ILlrpParameter> BuildApplyParameters(ReaderConfiguration configuration);
    public void ContributeQuery(ReaderSettingsContributionContext context, ReaderConfigurationReadbackBuilder extensions);
    public void Contribute(InventoryContributionContext context, InventoryExtensionBuilder extensions);
    public void ContributeQuery(InventorySettingsContributionContext context, InventorySettingsExtensionBuilder extensions);
    public void Contribute(TagReportContributionContext context, TagReportExtensionBuilder extensions);
    public bool CanHandle(ReaderSettingsExtensionScope scope, string key, object? value);
    public JsonNode Serialize(ReaderSettingsExtensionScope scope, string key, object? value);
    public object? Deserialize(ReaderSettingsExtensionScope scope, string key, JsonNode value);
}
```

### LlrpSdk.Extensions.Zebra.ZebraLlrpReaderBuilderExtensions

Source: `src/LlrpSdk.Extensions.Zebra/Registration/ZebraLlrpExtension.cs`

```csharp
public static class ZebraLlrpReaderBuilderExtensions
{
    public static LlrpReaderBuilder UseZebra(this LlrpReaderBuilder builder);
}
```

### LlrpSdk.Extensions.Zebra.ZebraGpsCoordinates

Source: `src/LlrpSdk.Extensions.Zebra/Reports/ZebraTagReportExtensions.cs`

```csharp
public sealed record ZebraGpsCoordinates(uint Longitude, uint Latitude, uint Altitude);
```

### LlrpSdk.Extensions.Zebra.ZebraExtendedPc

Source: `src/LlrpSdk.Extensions.Zebra/Reports/ZebraTagReportExtensions.cs`

```csharp
public sealed record ZebraExtendedPc(ushort XPC1, ushort XPC2);
```

### LlrpSdk.Extensions.Zebra.ZebraTagReportExtensions

Source: `src/LlrpSdk.Extensions.Zebra/Reports/ZebraTagReportExtensions.cs`

```csharp
public static class ZebraTagReportExtensions
{
    public const string PhaseExtensionKey = "zebra.phase";
    public const string GpsExtensionKey = "zebra.gps";
    public const string ExtendedPcExtensionKey = "zebra.xpc";
    public static short? GetPhase(this TagReport report);
    public static ZebraGpsCoordinates? GetGps(this TagReport report);
    public static ZebraExtendedPc? GetExtendedPc(this TagReport report);
}
```

### LlrpSdk.Extensions.Zebra.ZebraReaderConfiguration

Source: `src/LlrpSdk.Extensions.Zebra/Settings/ZebraReaderSettings.cs`

```csharp
public sealed record ZebraReaderConfiguration
{
    public const string ExtensionKey = "zebra.configuration";
    public bool? RadioPowerState { get; init; }
    public byte? RadioTransmitDelay { get; init; }
    public bool? AutonomousModeState { get; init; }
    public bool? SaveConfiguration { get; init; }
    public bool? SaveTagData { get; init; }
    public bool? SaveTagEventData { get; init; }
    public bool? EnableNxpSetAndResetQuietCommands { get; init; }
}
```

## LlrpSdk.Extensions.Seuic

### LlrpSdk.Extensions.Seuic.SeuicReaderExtension

Source: `src/LlrpSdk.Extensions.Seuic/SeuicReaderExtension.cs`

```csharp
public sealed class SeuicReaderExtension : IReaderExtension, IReaderSettingsDefaultsContributor
{
    public const uint ManufacturerId = 57690;
    public const uint Uf40ModelId = 40;
    public static SeuicReaderExtension Instance { get; }
    public string Id { get; }
    public string? MutualExclusionGroup { get; }

    public bool Matches(ReaderExtensionMatchContext context);
    public ReaderSettingsDefaults? GetDefaultSettings(ReaderSettingsDefaultContext context);
}
```

### LlrpSdk.Extensions.Seuic.SeuicLlrpReaderBuilderExtensions

Source: `src/LlrpSdk.Extensions.Seuic/SeuicReaderExtension.cs`

```csharp
public static class SeuicLlrpReaderBuilderExtensions
{
    public static LlrpReaderBuilder UseSeuic(this LlrpReaderBuilder builder);
}
```
