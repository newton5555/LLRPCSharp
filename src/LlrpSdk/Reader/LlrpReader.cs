using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading.Channels;
using LlrpNet.Core.Protocol;
using LlrpNet.Core.Session;
using LlrpNet.Core.Transactions;
using LlrpNet.Core.Transport;
using LlrpNet.Protocol.Messages;
using LlrpNet.Protocol.Parameters;
using LlrpNet.Protocol.Registry;
using LlrpSdk.Extensions;
using Microsoft.Extensions.Logging;
using V101Enumerations = LlrpNet.Protocol.Enumerations.V1_0_1;
using V101Parameters = LlrpNet.Protocol.Parameters.V1_0_1;
using V11Enumerations = LlrpNet.Protocol.Enumerations.V1_1;
using V11Parameters = LlrpNet.Protocol.Parameters.V1_1;
using V20Enumerations = LlrpNet.Protocol.Enumerations.V2_0;
using V20Parameters = LlrpNet.Protocol.Parameters.V2_0;

namespace LlrpSdk;

/// <summary>
/// Represents one reader connection and owns its transport, LLRP session, protocol registry, and unsolicited-message pump.
/// </summary>
public sealed class LlrpReader : IAsyncDisposable
{
    /// <summary>Gets the fixed ROSpec identifier recognized as the SDK-managed inventory resource.</summary>
    public const uint ManagedInventoryRoSpecId = 14150;

    /// <summary>Gets the fixed AccessSpec identifier reserved for SDK-managed AttachedData.</summary>
    public const uint ManagedInventoryAttachedDataAccessSpecId = 14151;
    private readonly Channel<ILlrpMessage> _messages;
    private readonly ReportDispatcher _reports;
    private readonly ReaderEventDispatcher _events;
    private readonly object _automaticReconnectGate = new();
    private readonly ConnectionCoordinator _connection = new();
    private readonly RoSpecService _roSpecService;
    private readonly AccessSpecService _accessSpecService;
    private readonly ILogger<LlrpReader> _logger;
    private readonly LlrpMessageIdGenerator _messageIds = new();
    private readonly ReaderExtensionCollection _extensions = new();
    private readonly LlrpCodecRegistry _registry;
    private readonly IReadOnlyDictionary<LlrpProtocolVersion, ILlrpProtocolAdapter> _protocolAdapters;
    private ILlrpProtocolAdapter _protocolAdapter;
    private readonly LlrpSession _session;
    private CancellationTokenSource? _pumpCancellation;
    private Task? _pumpTask;
    private CancellationTokenSource? _keepaliveMonitorCancellation;
    private Task? _keepaliveMonitorTask;
    private CancellationTokenSource? _automaticReconnectCancellation;
    private Task? _automaticReconnectTask;
    private bool _automaticReconnectRestartRequested;
    private readonly ReaderStateStore _state = new();
    private readonly ConfigurationService _configuration;
    private readonly InventoryCompiler _compiler;
    private readonly ReaderProtocolAccess _protocolAccess;
    private ReaderMetadataSnapshot? _metadata;
    private readonly InventoryController _inventory;
    // Guarded by InventoryController.DeliveryGate. No wire awaits under this gate.
    private sealed class PendingInventoryStart(uint roSpecId)
    {
        internal uint RoSpecId { get; } = roSpecId;
        internal ManagedRoSpecEventProjection? LatestEvent { get; set; }
    }

    private PendingInventoryStart? _pendingInventoryStart;
    private readonly ResourceCoordinator _resources;
    private int _nextManagedAccessSpecId = 24000;


    private int _disposed;
    private long _lastKeepaliveUtcTicks;
    private int _keepaliveTimeoutSignaled;
    /// <summary>
    /// Creates the application-facing fluent builder for one reader.
    /// </summary>
    /// <param name="host">The reader hostname or IP address.</param>
    /// <returns>A builder that creates a disconnected <see cref="LlrpReader"/>.</returns>
    public static LlrpReaderBuilder CreateBuilder(string host)
    {
        return new LlrpReaderBuilder(host);
    }

    /// <summary>
    /// Initializes a reader from validated immutable options.
    /// </summary>
    /// <param name="options">Connection, timeout, logging, observation, and transport settings.</param>
    public LlrpReader(LlrpReaderOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        Options = options;
        _messages = Channel.CreateBounded<ILlrpMessage>(new BoundedChannelOptions(
            options.IncomingMessageCapacity)
        {
            AllowSynchronousContinuations = false,
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = false,
            SingleWriter = true,
        });
        _logger = options.LoggerFactory.CreateLogger<LlrpReader>();
        _registry = new LlrpCodecRegistry();
        var protocolAdapters = new ILlrpProtocolAdapter[]
        {
            new Llrp101ProtocolAdapter(),
            new Llrp11ProtocolAdapter(),
            new Llrp20ProtocolAdapter(),
        };
        _protocolAdapters = protocolAdapters.ToDictionary(adapter => adapter.Version);
        _protocolAdapter = _protocolAdapters[LlrpProtocolVersion.Version101];
        foreach (ILlrpProtocolAdapter protocolAdapter in protocolAdapters)
        {
            protocolAdapter.RegisterStandardCodecs(_registry);
        }
        foreach (ILlrpProtocolModule protocolModule in options.ProtocolModules)
        {
            protocolModule.Register(_registry);
        }

        foreach (Action<LlrpCodecRegistry> configureProtocol in options.ProtocolConfigurations)
        {
            configureProtocol(_registry);
        }

        ILlrpTransport transport = options.TransportFactory(options) ??
            throw new InvalidOperationException("The configured LLRP transport factory returned null.");
        _session = new LlrpSession(
            transport,
            new LlrpSessionOptions
            {
                DefaultRequestTimeout = options.RequestTimeout,
                UnsolicitedFrameCapacity = Math.Max(options.IncomingMessageCapacity, 16),
                UnsolicitedFrameOverflowPolicy =
                    LlrpUnsolicitedFrameOverflowPolicy.FaultConnection,
            },
            options.LoggerFactory);
        _roSpecService = new RoSpecService(this, GetProtocolAdapter, _messageIds);
        _accessSpecService = new AccessSpecService(this, GetProtocolAdapter, _messageIds);
        RoSpecs = _roSpecService;
        AccessSpecs = _accessSpecService;
        _resources = new ResourceCoordinator(_roSpecService, _accessSpecService, GetProtocolAdapter);
        _configuration = new ConfigurationService(this, _connection, GetProtocolAdapter, _messageIds);
        _compiler = new InventoryCompiler(_connection, GetProtocolAdapter, () => Volatile.Read(ref _metadata),
            () => _extensions, () => Options.ReaderExtensions);
        _inventory = new InventoryController(this, Options.TagReportCapacity);
        _events = new ReaderEventDispatcher(this, Options.ReaderEventCapacity);
        _reports = new ReportDispatcher(this, _inventory, Options.TagReportCapacity,
            CanRouteMissingRoSpecId);
        _protocolAccess = new ReaderProtocolAccess(_session, _registry, _connection, _messageIds,
            () => NegotiatedVersion, EnsureProtocolAvailable, MarkResourceObservationStale);
        Protocol = _protocolAccess;
        Extensions = _extensions;
    }

    /// <summary>
    /// Gets the immutable options used by this reader.
    /// </summary>
    public LlrpReaderOptions Options { get; }

    /// <summary>Gets the reader logger for version-boundary components that run outside the facade.</summary>
    internal ILogger Logger => _logger;

    /// <summary>
    /// Gets the current connection state.
    /// </summary>
    public ReaderConnectionState ConnectionState => _connection.State;

    /// <summary>
    /// Gets the current managed-operation state.
    /// </summary>
    /// <remarks>The M2 session baseline remains <see cref="ReaderOperationState.Idle"/>.</remarks>
    public ReaderOperationState OperationState => RuntimeState.Operation;

    /// <summary>Gets operation and resource mode from one coherent local state publication.</summary>
    public ReaderRuntimeState RuntimeState => _state.Runtime;

    /// <summary>Gets the current managed resource observation mode; expert protocol resources are not a third mode.</summary>
    public ReaderResourceMode ResourceMode => RuntimeState.ResourceMode;

    /// <summary>Gets the freshness of the last observed standard resource snapshot.</summary>
    public ReaderObservedState ObservedState => ResourceObservation.State;

    /// <summary>Gets freshness and snapshot from the same immutable observation record.</summary>
    public ReaderResourceObservation ResourceObservation => _state.Observation;

    /// <summary>Gets the most recent standard ROSpec/AccessSpec observation, if one was captured.</summary>
    public ReaderResourceSnapshot? LastResourceSnapshot => ResourceObservation.Snapshot;


    /// <summary>
    /// Gets a value indicating whether the reader is Ready and its underlying session remains connected.
    /// </summary>
    public bool IsConnected =>
        ConnectionState == ReaderConnectionState.Ready && _session.IsConnected;

    /// <summary>
    /// Gets the protocol version selected for the current connection.
    /// </summary>
    public LlrpProtocolVersion NegotiatedVersion => GetProtocolAdapter().Version;

    /// <summary>
    /// Gets the identity from the current initialized connection, or <see langword="null"/> while disconnected or faulted.
    /// </summary>
    public ReaderIdentity? Identity => Volatile.Read(ref _metadata)?.Identity;

    /// <summary>
    /// Gets capabilities from the current initialized connection, or <see langword="null"/> while disconnected or faulted.
    /// </summary>
    public ReaderCapabilities? Capabilities => Volatile.Read(ref _metadata)?.Capabilities;


    /// <summary>Gets the last settings intent successfully or intentionally submitted to the managed API.</summary>
    public ReaderSettings? DesiredSettings => _state.Desired;

    /// <summary>Gets the confirmed local inventory deployment, including when stopped, or null when unconfirmed.</summary>
    public InventoryDeployment? AppliedInventory => IsConnected ? _resources.Applied : null;

    /// <summary>
    /// Gets the ROSpec resource service for this reader.
    /// </summary>
    /// <remarks>
    /// Operations are available only while the reader is <see cref="ReaderConnectionState.Ready"/> and are sent
    /// directly to the reader without maintaining a local resource cache.
    /// </remarks>
    public IRoSpecService RoSpecs { get; }

    /// <summary>
    /// Gets the AccessSpec resource service for this reader.
    /// </summary>
    /// <remarks>
    /// Operations are available only while the reader is <see cref="ReaderConnectionState.Ready"/> and are sent
    /// directly to the reader without maintaining a local resource cache.
    /// </remarks>
    public IAccessSpecService AccessSpecs { get; }

    /// <summary>
    /// Gets typed and exact-frame protocol access for this reader.
    /// </summary>
    public IReaderProtocolAccess Protocol { get; }

    /// <summary>Gets extensions whose match rules selected this initialized reader.</summary>
    public IReaderExtensionCollection Extensions { get; }

    /// <summary>
    /// Gets the underlying transport correlation identifier used in diagnostics.
    /// </summary>
    public string ConnectionId => _session.ConnectionId;

    /// <summary>
    /// Gets a read-only view of the codec registry configured for this reader.
    /// </summary>
    /// <remarks>
    /// Codec registration remains a configuration-time concern (<see cref="LlrpReaderBuilder.ConfigureProtocol"/>,
    /// <c>UseProtocolModule</c>); the returned view only decodes and encodes against the configured codecs.
    /// </remarks>
    public ILlrpCodecRegistryReader Registry => _registry;

    /// <summary>
    /// Occurs after a connection-state transition has been recorded.
    /// </summary>
    public event EventHandler<ReaderConnectionChangedEventArgs>? ConnectionChanged;

    /// <summary>
    /// Occurs when a connection lifecycle or background protocol-pump failure is recorded.
    /// </summary>
    public event EventHandler<ReaderErrorEventArgs>? ErrorOccurred;

    /// <summary>
    /// Occurs when an unsolicited access report produces a version-independent tag observation.
    /// </summary>
    /// <remarks>
    /// Callbacks are delivered serially on a bounded background dispatcher, not the protocol pump.
    /// Registering a handler selects the connection-level observer report outlet for the current inventory
    /// lifetime. It is mutually exclusive with <see cref="InventorySession.ReadReportsAsync"/> and
    /// <see cref="ReadTagReportsAsync(CancellationToken)"/> while an inventory is active.
    /// </remarks>
    public event EventHandler<TagReportEventArgs>? TagsReported
    {
        add => _reports.AddTagReportObserver(value);
        remove => _reports.RemoveTagReportObserver(value);
    }

    /// <summary>
    /// Occurs when a GPI pin state change is reported by the reader.
    /// </summary>
    /// <remarks>Delivered asynchronously through a bounded device-event queue. See <see cref="DroppedReaderEventCount"/>.</remarks>
    public event EventHandler<GpiChangedEventArgs>? GpiChanged;

    /// <summary>
    /// Occurs when the reader reports that an antenna was connected or disconnected.
    /// </summary>
    /// <remarks>Delivered asynchronously through a bounded device-event queue. See <see cref="DroppedReaderEventCount"/>.</remarks>
    public event EventHandler<AntennaChangedEventArgs>? AntennaChanged;

    /// <summary>
    /// Occurs when a Keepalive message is received from the reader.
    /// </summary>
    /// <remarks>Delivered asynchronously through a bounded device-event queue. See <see cref="DroppedReaderEventCount"/>.</remarks>
    public event EventHandler<EventArgs>? KeepaliveReceived;

    /// <summary>
    /// Occurs once for each uninterrupted KEEPALIVE silence period when opt-in liveness monitoring is enabled.
    /// The event is observational and does not disconnect the reader.
    /// </summary>
    /// <remarks>Delivered asynchronously through a bounded device-event queue. See <see cref="DroppedReaderEventCount"/>.</remarks>
    public event EventHandler<KeepaliveTimeoutEventArgs>? KeepaliveTimedOut;

    /// <summary>
    /// Occurs when the reader reports a tag report buffer overflow event.
    /// </summary>
    /// <remarks>Delivered asynchronously through a bounded device-event queue. See <see cref="DroppedReaderEventCount"/>.</remarks>
    public event EventHandler<EventArgs>? ReportBufferOverflow;

    /// <summary>
    /// Occurs when the reader reports that its tag-report buffer has reached a warning level.
    /// </summary>
    /// <remarks>Delivered asynchronously through a bounded device-event queue. See <see cref="DroppedReaderEventCount"/>.</remarks>
    public event EventHandler<ReportBufferWarningEventArgs>? ReportBufferWarning;

    /// <summary>
    /// Occurs when the reader reports an internal exception (ReaderExceptionEvent), for example an RF or command
    /// execution failure. The event carries the reader-supplied message and optional ROSpec/AccessSpec context.
    /// </summary>
    /// <remarks>Delivered asynchronously through a bounded device-event queue. See <see cref="DroppedReaderEventCount"/>.</remarks>
    public event EventHandler<ReaderExceptionEventArgs>? ReaderExceptionOccurred;

    /// <summary>
    /// Occurs when the SDK's connection-level tag-report stream or event outlet dropped reports because its bounded buffer was full
    /// (DropOldest policy). Distinct from <see cref="ReportBufferOverflow"/>, which is the reader's own buffer event.
    /// </summary>
    /// <remarks>Notifications are asynchronous and may be coalesced. TotalDropped is cumulative for the reader instance.</remarks>
    public event EventHandler<TagReportOverflowEventArgs>? TagReportsDropped
    {
        add => _reports.TagReportsDropped += value;
        remove => _reports.TagReportsDropped -= value;
    }

    /// <summary>Gets cumulative actual connection-level report evictions from both delivery outlets.</summary>
    public long DroppedTagReportCount => _reports.DroppedReportCount;

    /// <summary>Gets cumulative observational device-event notifications rejected due to a full callback queue.</summary>
    public long DroppedReaderEventCount => _events.DroppedCount;

    /// <summary>
    /// Connects the session and starts the sole unsolicited-frame consumer.
    /// </summary>
    /// <param name="cancellationToken">Cancels waiting for or establishing the connection.</param>
    /// <returns>A task representing the lifecycle operation.</returns>
    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        _connection.ThrowIfExtensionCallback();
        ThrowIfDisposed();
        await CancelAutomaticReconnectAsync().ConfigureAwait(false);
        var transitions = new List<StateTransition>();
        Exception? reportedError = null;

        bool operationsHeld = false;
        await _connection.LifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            if (IsConnected)
            {
                return;
            }

            InvalidateMetadata();

            if (ConnectionState == ReaderConnectionState.Ready)
            {
                var interruption = new LlrpReaderConnectionException(
                    ConnectionId,
                    $"LLRP reader session {ConnectionId} stopped before its background pump observed the interruption.");
                AddTransition(transitions, ReaderConnectionState.Faulted, interruption);
                reportedError = interruption;
            }

            AddTransition(transitions, ReaderConnectionState.Connecting);
            try
            {
                await StopPumpAsync().ConfigureAwait(false);
                await _connection.OperationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                operationsHeld = true;
                ResetConnectionResourceState();
                _connection.DeviceInitiatedClose = false;
                SelectProtocolAdapter(LlrpProtocolVersion.Version101);
                await _session.ConnectAsync(cancellationToken).ConfigureAwait(false);
                ThrowIfDisposed();
                if (!_session.IsConnected)
                {
                    throw new LlrpReaderConnectionException(
                        ConnectionId,
                        $"LLRP reader session {ConnectionId} did not remain connected after ConnectAsync completed.");
                }

                StartPump();
                AddTransition(transitions, ReaderConnectionState.Negotiating);
                await LlrpVersionNegotiator.NegotiateAsync(this, cancellationToken).ConfigureAwait(false);
                AddTransition(transitions, ReaderConnectionState.Initializing);
                await InitializeReaderAsync(cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                ThrowIfDisposed();
                if (!_session.IsConnected)
                {
                    throw new LlrpReaderConnectionException(ConnectionId,
                        "The reader disconnected during connection initialization.");
                }
                AddTransition(transitions, ReaderConnectionState.Ready);
                StartKeepaliveMonitor();
            }
            catch (Exception exception)
            {
                InvalidateMetadata();
                await StopPumpAsync().ConfigureAwait(false);
                await TryDisconnectAfterFailureAsync().ConfigureAwait(false);
                if (operationsHeld)
                {
                    ResetConnectionResourceState();
                }
                else
                {
                    await DrainOperationsAndResetAsync().ConfigureAwait(false);
                }

                bool expectedCancellation =
                    exception is OperationCanceledException && cancellationToken.IsCancellationRequested ||
                    Volatile.Read(ref _disposed) != 0;
                AddTransition(
                    transitions,
                    expectedCancellation
                        ? ReaderConnectionState.Disconnected
                        : ReaderConnectionState.Faulted,
                    expectedCancellation ? null : exception);
                if (!expectedCancellation)
                {
                    reportedError = exception;
                }

                throw;
            }
        }
        finally
        {
            if (operationsHeld)
            {
                _connection.OperationGate.Release();
            }
            _connection.LifecycleGate.Release();
            PublishTransitions(transitions);
            if (reportedError is not null)
            {
                PublishError(reportedError);
            }
        }
    }

    /// <summary>Deploys and starts SDK-managed inventory while preserving foreign resources.</summary>
    public async Task<InventorySession> StartInventoryAsync(InventorySettings settings, CancellationToken cancellationToken = default)
        => await StartInventoryAsync(settings, ResourceTakeoverPolicy.PreserveForeign, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Deploys and starts SDK-managed inventory with an explicit resource takeover policy.
    /// </summary>
    /// <remarks>
    /// <see cref="ResourceTakeoverPolicy.PreserveForeign"/> replaces only resources with a confirmed local deployment claim and is intended
    /// for a reader that also contains expert or foreign ROSpecs. <see cref="ResourceTakeoverPolicy.ReplaceAll"/>
    /// uses LLRP id zero and deletes every standard ROSpec and AccessSpec.
    /// </remarks>
    public async Task<InventorySession> StartInventoryAsync(
        InventorySettings settings,
        ResourceTakeoverPolicy takeoverPolicy,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ValidateTakeoverPolicy(takeoverPolicy);
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_inventory.Active is not null)
            {
                throw new InvalidOperationException("A managed inventory session already exists for this reader.");
            }
            ValidateInventoryCore(settings).ThrowIfInvalid();
            SetDesiredInventorySettings(settings);
            return (await StartManagedInventoryCoreAsync(settings, cancellationToken,
                createSession: true, takeoverPolicy: takeoverPolicy).ConfigureAwait(false))!;
        }
        finally { _connection.OperationGate.Release(); }
    }

    /// <summary>Deploys a disabled inventory graph without applying device configuration or starting inventory.</summary>
    public Task PrepareInventoryAsync(InventorySettings settings, CancellationToken cancellationToken = default) =>
        PrepareInventoryAsync(settings, ResourceTakeoverPolicy.PreserveForeign, cancellationToken);

    /// <summary>Prepares a disabled inventory graph using the specified resource takeover policy.</summary>
    /// <remarks>Stop the active inventory first. The default policy preserves unclaimed resources.
    /// ReplaceAll intentionally deletes every standard ROSpec and AccessSpec. A scoped Plan must be cleared or released first.
    /// StartPreparedInventoryAsync starts the confirmed graph without rebuilding it.</remarks>
    public async Task PrepareInventoryAsync(
        InventorySettings settings,
        ResourceTakeoverPolicy takeoverPolicy,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ValidateTakeoverPolicy(takeoverPolicy);
        EnsureProtocolAvailable();
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureProtocolAvailable();
            EnsureNoPlanLifecycle();
            if (_inventory.Active is not null || OperationState != ReaderOperationState.Idle)
            {
                throw new InvalidOperationException("Stop the active inventory before preparing a new graph.");
            }
            ValidateInventoryCore(settings).ThrowIfInvalid();
            cancellationToken.ThrowIfCancellationRequested();
            SetDesiredInventorySettings(settings);
            await StartManagedInventoryCoreAsync(settings, cancellationToken,
                startAfterDeployment: false, takeoverPolicy: takeoverPolicy).ConfigureAwait(false);
        }
        finally
        {
            _connection.OperationGate.Release();
        }
    }

    /// <summary>Starts a confirmed retained inventory deployment without rebuilding its definition.</summary>
    /// <remarks>Unconfirmed resources are never rebuilt from DesiredSettings by this overload.
    /// Use RedeployInventoryAsync or explicitly supply inventory settings to rebuild.</remarks>
    public async Task<InventorySession> StartPreparedInventoryAsync(CancellationToken cancellationToken = default)
    {
        EnsureProtocolAvailable();
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureProtocolAvailable();
            if (_resources.ScopedAuthority is not null)
            {
                return await RestartRetainedPlanCoreAsync(cancellationToken).ConfigureAwait(false);
            }
            if (_inventory.Active is not null)
            {
                throw new InvalidOperationException("A managed inventory session already exists for this reader.");
            }
            return (await StartConfirmedSettingsCoreAsync(createSession: true, cancellationToken).ConfigureAwait(false))!;
        }
        finally { _connection.OperationGate.Release(); }
    }

    /// <summary>Rebuilds and starts inventory from the retained Settings intent.</summary>
    /// <remarks>Requires an explicit takeover policy. PreserveForeign never deletes unclaimed definitions;
    /// ReplaceAll deletes every standard ROSpec and AccessSpec. A retained caller-authored plan is not rebuilt.
    /// Stop an active session before redeploying.</remarks>
    public async Task<InventorySession> RedeployInventoryAsync(
        ResourceTakeoverPolicy takeoverPolicy,
        CancellationToken cancellationToken = default)
    {
        ValidateTakeoverPolicy(takeoverPolicy);
        EnsureProtocolAvailable();
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureProtocolAvailable();
            EnsureNoPlanLifecycle();
            if (_inventory.Active is not null)
            {
                throw new InvalidOperationException("A managed inventory session already exists for this reader.");
            }
            var settings = _state.Desired?.Inventory
                ?? throw new InvalidOperationException("No retained Settings inventory intent is available to redeploy.");
            ValidateInventoryCore(settings).ThrowIfInvalid();
            return (await StartManagedInventoryCoreAsync(settings, cancellationToken,
                createSession: true, takeoverPolicy: takeoverPolicy).ConfigureAwait(false))!;
        }
        finally { _connection.OperationGate.Release(); }
    }

    /// <summary>
    /// Starts an existing ROSpec and exposes its reports through the managed inventory session API.
    /// </summary>
    /// <remarks>
    /// This is the bridge for an ROSpec created by <see cref="RoSpecs"/> or <see cref="Protocol"/>. The SDK does not
    /// compile, delete, or replace the definition. Requires a Null start trigger and no confirmed SDK deployment. Stopping the returned session stops the ROSpec but leaves it on
    /// the reader for further expert or raw inspection.
    /// </remarks>
    public Task<InventorySession> StartExistingRoSpecAsync(
        uint roSpecId,
        CancellationToken cancellationToken = default) =>
        AttachExistingRoSpecCoreAsync(roSpecId, observationOnly: false, cancellationToken);

    /// <summary>Observes reports from an already running, externally managed ROSpec without controlling its execution.</summary>
    /// <remarks>Requires no active local session or confirmed deployment. Performs read-only admission.
    /// Stop/Dispose only detaches the local session; the device continues executing. The handle ends when
    /// the execution ends, the definition changes, or a device mutation invalidates the observation.</remarks>
    public Task<InventorySession> AttachInventoryAsync(
        uint roSpecId,
        CancellationToken cancellationToken = default) =>
        AttachExistingRoSpecCoreAsync(roSpecId, observationOnly: true, cancellationToken);

    private async Task<InventorySession> AttachExistingRoSpecCoreAsync(
        uint roSpecId, bool observationOnly, CancellationToken cancellationToken)
    {
        if (roSpecId == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(roSpecId), "An existing ROSpec identifier must be non-zero.");
        }

        EnsureProtocolAvailable();
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureProtocolAvailable();
            EnsureNoPlanLifecycle();
            if (_inventory.Active is not null)
            {
                throw new InvalidOperationException("An inventory session already exists for this reader.");
            }

            if (AppliedInventory is { } existingClaim)
            {
                throw new LlrpResourceConflictException(LlrpResourceConflictReason.ConfirmedDeploymentExists,
                    "A confirmed deployment already exists. Use its managed session or explicitly clear or release its authority before attaching.",
                    [existingClaim.RoSpecId], existingClaim.AccessSpecIds);
            }
            var observation = await ObserveResourcesCoreAsync(reconcileRuntime: false, cancellationToken).ConfigureAwait(false);
            var adapter = GetProtocolAdapter();
            ILlrpParameter roSpec = observation.RoSpecs.SingleOrDefault(item => adapter.GetRoSpecId(item) == roSpecId)
                ?? throw new InvalidOperationException($"ROSpec {roSpecId} was not found on the reader.");
            InventoryRuntimeState currentState = adapter.GetRoSpecRuntimeState(roSpec);
            if (observationOnly && currentState != InventoryRuntimeState.Running)
            {
                throw new InvalidOperationException("An observation-only session requires an already running ROSpec.");
            }
            if (!observationOnly && InventoryPlanGraph.GetStartTrigger(roSpec) != InventoryStartTriggerType.None)
            {
                throw new InvalidOperationException("Execution-control attachment requires an explicit (Null) start trigger. Enable automatic-trigger resources through RoSpecs and attach for observation of a running execution.");
            }
            var accessIds = observation.AccessSpecs
                .Where(item => InventoryPlanGraph.AccessMetadata(item).Target is 0 || InventoryPlanGraph.AccessMetadata(item).Target == roSpecId)
                .Select(adapter.GetAccessSpecId).ToArray();
            var session = _inventory.Create(
                settings: null,
                roSpecId,
                accessIds,
                currentState,
                mode: observationOnly ? InventorySessionMode.ObservationOnly : InventorySessionMode.AttachedControl,
                attachedRoDefinition: InventoryPlanGraph.EncodeDefinition(roSpec, NegotiatedVersion, _registry));
            lock (_inventory.DeliveryGate)
            {
                cancellationToken.ThrowIfCancellationRequested();
                EnsureProtocolAvailable();
                if (ResourceObservation is not { State: ReaderObservedState.Synchronized } current ||
                    !ReferenceEquals(current.Snapshot, observation))
                {
                    throw new InvalidOperationException("Resource observation changed before attaching. Retry the operation.");
                }
                _inventory.Activate(session);
                _state.SetRuntime(observationOnly ? ReaderOperationState.Inventorying : ReaderOperationState.Starting,
                    ReaderResourceMode.AttachedInventory);
                if (!observationOnly)
                {
                    _state.MarkObservationStale();
                }
            }
            if (observationOnly)
            {
                return session;
            }

            try
            {
                if (currentState == InventoryRuntimeState.Disabled)
                {
                    await _roSpecService.EnableCoreAsync(roSpecId, cancellationToken).ConfigureAwait(false);
                    await _roSpecService.StartCoreAsync(roSpecId, cancellationToken).ConfigureAwait(false);
                }
                else if (currentState == InventoryRuntimeState.Enabled)
                {
                    await _roSpecService.StartCoreAsync(roSpecId, cancellationToken).ConfigureAwait(false);
                }

                // Refresh after START_ROSPEC so an attached session can safely decide whether a report that
                // omits ROSpecID is unambiguous. The pre-start snapshot may not reflect the running state yet.
                await ObserveResourcesCoreAsync(reconcileRuntime: false, cancellationToken, attachedStart: session).ConfigureAwait(false);
                return session;
            }
            catch
            {
                CompleteActiveInventorySession();
                MarkResourceObservationStale();
                throw;
            }
        }
        finally
        {
            _connection.OperationGate.Release();
        }
    }

    internal Task StopInventorySessionAsync(InventorySession session, CancellationToken cancellationToken) =>
        StopInventoryCoreAsync(session, cancellationToken);

    // Called only while holding _connection.OperationGate.
    private async Task StopAttachedInventoryCoreAsync(InventorySession session, CancellationToken cancellationToken)
    {
        if (session.Mode == InventorySessionMode.ObservationOnly)
        {
            lock (_inventory.DeliveryGate)
            {
                if (_inventory.Complete(session, session.State))
                {
                    _state.SetRuntime(ReaderOperationState.Idle, ReaderResourceMode.Idle);
                }
            }
            return;
        }
        try
        {
            var ros = await _roSpecService.GetAllCoreAsync(cancellationToken).ConfigureAwait(false);
            EnsureProtocolAvailable();
            lock (_inventory.DeliveryGate)
            {
                if (!_inventory.IsCurrent(session))
                {
                    return;
                }
                var ro = ros.SingleOrDefault(item => GetProtocolAdapter().GetRoSpecId(item) == session.RoSpecId);
                bool changed = ro is not null && !MatchesAttachedDefinition(session, ro);
                ReconcileAttachedRun(session, ro);
                if (changed)
                {
                    throw new LlrpResourceConflictException(LlrpResourceConflictReason.DefinitionChanged,
                        "The attached ROSpec definition has changed; refusing to stop its replacement.", [session.RoSpecId]);
                }
                if (!_inventory.IsCurrent(session))
                {
                    return;
                }
                _state.SetOperation(ReaderOperationState.Stopping);
                _state.MarkObservationStale();
            }
            await _roSpecService.StopCoreAsync(session.RoSpecId, cancellationToken).ConfigureAwait(false);
            lock (_inventory.DeliveryGate)
            {
                _inventory.Complete(session);
                _state.SetRuntime(ReaderOperationState.Idle, ReaderResourceMode.Idle);
            }
        }
        catch
        {
            lock (_inventory.DeliveryGate)
            {
                if (_inventory.Complete(session))
                {
                    _state.SetRuntime(ReaderOperationState.Idle, ReaderResourceMode.StateUnknown);
                }
                _state.MarkObservationStale();
            }
            throw;
        }
    }

    private bool MatchesAttachedDefinition(InventorySession session, ILlrpParameter ro) =>
        session.AttachedRoDefinition is { } expected &&
        expected.AsSpan().SequenceEqual(InventoryPlanGraph.EncodeDefinition(ro, NegotiatedVersion, _registry));

    // Caller holds DeliveryGate. An attached session never acquires definition ownership.
    private void ReconcileAttachedRun(InventorySession session, ILlrpParameter? ro)
    {
        if (!_inventory.IsCurrent(session))
        {
            return;
        }
        bool changed = ro is not null && !MatchesAttachedDefinition(session, ro);
        var state = ro is null || changed ? InventoryRuntimeState.Disabled : GetProtocolAdapter().GetRoSpecRuntimeState(ro);
        if (state == InventoryRuntimeState.Running)
        {
            session.SetState(state);
            _state.SetRuntime(ReaderOperationState.Inventorying, ReaderResourceMode.AttachedInventory);
        }
        else
        {
            _inventory.Complete(session, state);
            _state.SetRuntime(ReaderOperationState.Idle, changed ? ReaderResourceMode.StateUnknown : ReaderResourceMode.Idle);
        }
    }

    /// <summary>
    /// Stops the message pump and disconnects the owned session. Repeated calls while disconnected are safe.
    /// </summary>
    /// <param name="cancellationToken">Cancels waiting to begin the lifecycle operation.</param>
    /// <returns>A task representing the lifecycle operation.</returns>
    public async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        _connection.ThrowIfExtensionCallback();
        ThrowIfDisposed();
        await CancelAutomaticReconnectAsync().ConfigureAwait(false);
        var transitions = new List<StateTransition>();
        Exception? reportedError = null;

        await _connection.LifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            InvalidateMetadata();

            if (ConnectionState == ReaderConnectionState.Disconnected)
            {
                return;
            }

            AddTransition(transitions, ReaderConnectionState.Disconnecting);
            try
            {
                await StopPumpAsync().ConfigureAwait(false);
                await _session.DisconnectAsync().ConfigureAwait(false);
                await DrainOperationsAndResetAsync().ConfigureAwait(false);
                AddTransition(transitions, ReaderConnectionState.Disconnected);
            }
            catch (Exception exception)
            {
                await DrainOperationsAndResetAsync().ConfigureAwait(false);
                AddTransition(transitions, ReaderConnectionState.Faulted, exception);
                reportedError = exception;
                throw;
            }
        }
        finally
        {
            _connection.LifecycleGate.Release();
            PublishTransitions(transitions);
            if (reportedError is not null)
            {
                PublishError(reportedError);
            }
        }
    }

    /// <summary>
    /// Explicitly disconnects and reconnects this reader.
    /// </summary>
    /// <param name="cancellationToken">Cancels either lifecycle operation.</param>
    /// <returns>A task representing both lifecycle operations.</returns>
    public Task ReconnectAsync(CancellationToken cancellationToken = default)
    {
        return ReconnectAsync(cancellationToken, cancelAutomaticReconnect: true);
    }

    private async Task ReconnectAsync(
        CancellationToken cancellationToken,
        bool cancelAutomaticReconnect)
    {
        _connection.ThrowIfExtensionCallback();
        ThrowIfDisposed();
        if (cancelAutomaticReconnect)
        {
            await CancelAutomaticReconnectAsync().ConfigureAwait(false);
        }
        var transitions = new List<StateTransition>();
        Exception? reportedError = null;

        bool operationsHeld = false;
        await _connection.LifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            InvalidateMetadata();
            AddTransition(transitions, ReaderConnectionState.Reconnecting);
            try
            {
                await StopPumpAsync().ConfigureAwait(false);
                await _session.DisconnectAsync(cancellationToken).ConfigureAwait(false);
                await _connection.OperationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                operationsHeld = true;
                // Old operation failure handlers have finished. Discard their final local state.
                ResetConnectionResourceState();
                await OpenReconnectSessionAsync(transitions, cancelAutomaticReconnect, cancellationToken)
                    .ConfigureAwait(false);
                AddTransition(transitions, ReaderConnectionState.Initializing);
                await InitializeReaderAsync(cancellationToken).ConfigureAwait(false);
                await ObserveResourcesOnReconnectAsync(cancellationToken).ConfigureAwait(false);
                await EnsureEventsAndReportsEnabledOnReconnectAsync(cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                ThrowIfDisposed();
                if (!_session.IsConnected)
                {
                    throw new LlrpReaderConnectionException(ConnectionId,
                        "The reader disconnected during reconnect initialization.");
                }
                AddTransition(transitions, ReaderConnectionState.Ready);
                StartKeepaliveMonitor();
            }
            catch (Exception exception)
            {
                InvalidateMetadata();
                await StopPumpAsync().ConfigureAwait(false);
                await TryDisconnectAfterFailureAsync().ConfigureAwait(false);
                if (operationsHeld)
                {
                    ResetConnectionResourceState();
                }
                else
                {
                    await DrainOperationsAndResetAsync().ConfigureAwait(false);
                }

                bool expectedCancellation =
                    exception is OperationCanceledException && cancellationToken.IsCancellationRequested ||
                    Volatile.Read(ref _disposed) != 0;
                AddTransition(
                    transitions,
                    expectedCancellation
                        ? ReaderConnectionState.Disconnected
                        : ReaderConnectionState.Faulted,
                    expectedCancellation ? null : exception);
                if (!expectedCancellation)
                {
                    reportedError = exception;
                }

                throw;
            }
        }
        finally
        {
            if (operationsHeld)
            {
                _connection.OperationGate.Release();
            }
            _connection.LifecycleGate.Release();
            PublishTransitions(transitions);
            if (reportedError is not null)
            {
                PublishError(reportedError);
            }
        }
    }

    private async Task OpenReconnectSessionAsync(
        ICollection<StateTransition> transitions,
        bool allowNegotiationRetry,
        CancellationToken cancellationToken)
    {
        // An immediate reconnect can arrive before a single-client reader releases the old slot.
        // Retry only a dropped connection during negotiation, before any extension or resource operation.
        for (int attempt = 0; ; attempt++)
        {
            _connection.DeviceInitiatedClose = false;
            SelectProtocolAdapter(LlrpProtocolVersion.Version101);
            await _session.ConnectAsync(cancellationToken).ConfigureAwait(false);
            ThrowIfDisposed();
            StartPump();
            AddTransition(transitions, ReaderConnectionState.Negotiating);
            try
            {
                if (!_session.IsConnected)
                {
                    var termination = await _session.ConnectionCompletion.WaitAsync(cancellationToken).ConfigureAwait(false);
                    throw termination.Error ?? new LlrpReaderConnectionException(
                        ConnectionId, $"LLRP reader session {ConnectionId} did not remain connected after reconnecting.");
                }
                await LlrpVersionNegotiator.NegotiateAsync(this, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (LlrpSessionDisconnectedException exception) when (
                allowNegotiationRetry && attempt == 0 &&
                !cancellationToken.IsCancellationRequested && !_connection.DeviceInitiatedClose &&
                exception.InnerException is IOException or System.Net.Sockets.SocketException)
            {
                _logger.LogDebug(exception,
                    "Reader {ConnectionId} disconnected during explicit reconnect negotiation; trying one fresh connection.",
                    ConnectionId);
                await StopPumpAsync().ConfigureAwait(false);
                await _session.DisconnectAsync(cancellationToken).ConfigureAwait(false);
                // Negotiation can already have published unsolicited traffic to Reader queues.
                // Both gates are held and the failed pump is now quiescent.
                ResetConnectionResourceState();
                await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken).ConfigureAwait(false);
                ThrowIfDisposed();
            }
        }
    }

    /// <summary>
    /// Asynchronously reads decoded messages that were not matched to pending transactions.
    /// </summary>
    /// <param name="cancellationToken">Cancels this enumeration without disconnecting the reader.</param>
    /// <returns>A channel-backed asynchronous sequence that remains open across explicit reconnects.</returns>
    /// <remarks>
    /// Multiple simultaneous enumerators compete for messages; callers needing fan-out should distribute the
    /// sequence in their application. KEEPALIVE messages are included after their automatic ACK is sent.
    /// Unconsumed decoded messages from the old connection are discarded on connection reset.
    /// </remarks>
    public IAsyncEnumerable<ILlrpMessage> ReadMessagesAsync(
        CancellationToken cancellationToken = default)
    {
        return _messages.Reader.ReadAllAsync(cancellationToken);
    }

    /// <summary>
    /// Asynchronously reads version-independent tag observations projected from reader access reports.
    /// </summary>
    /// <param name="cancellationToken">Cancels this enumeration without disconnecting the reader.</param>
    /// <returns>A channel-backed asynchronous sequence that remains open across explicit reconnects.</returns>
    /// <remarks>
    /// The first MoveNextAsync claims the connection-level observer outlet. Creating or disposing an unstarted enumeration does not claim it.
    /// It is mutually exclusive with
    /// <see cref="InventorySession.ReadReportsAsync"/> and <see cref="TagsReported"/> while an inventory is active.
    /// Multiple simultaneous enumerators are rejected; callers needing fan-out should distribute the sequence in
    /// their application. Raw LLRP messages remain independently available through
    /// <see cref="ReadMessagesAsync(CancellationToken)"/>.
    /// </remarks>
    public IAsyncEnumerable<TagReport> ReadTagReportsAsync(CancellationToken cancellationToken = default) =>
        _reports.ReadTagReportsAsync(cancellationToken);

    internal IAsyncEnumerable<TagReport> ReadInventorySessionReports(InventorySession session, CancellationToken cancellationToken) =>
        _reports.ReadInventorySessionReports(session, cancellationToken);

    internal void ReleaseSessionTagReportOwnership(InventorySession? session) =>
        _reports.ReleaseSessionTagReportOwnership(session);

    // Caller holds both lifecycle and operation gates. No ownership is reconstructed
    // from a default ROSpec ID after losing the previous connection.
    private async Task ObserveResourcesOnReconnectAsync(CancellationToken cancellationToken)
    {
        await ObserveResourcesCoreAsync(reconcileRuntime: false, cancellationToken, initializing: true).ConfigureAwait(false);
    }

    private async Task EnsureEventsAndReportsEnabledOnReconnectAsync(CancellationToken cancellationToken)
    {
        try
        {
            var readback = await _configuration.QueryCoreAsync(cancellationToken).ConfigureAwait(false);
            if (!readback.Configuration.HoldEventsAndReportsUponReconnect)
            {
                return;
            }

            // The reader is holding events and reports after this reconnect (the application configured
            // HoldEventsAndReportsUponReconnect=true); release them now that managed state is synchronized.
            ILlrpMessage enableMessage = LlrpProtocolMessageFactory.CreateEnableEventsAndReports(
                NegotiatedVersion,
                _messageIds.Next());
            await _protocolAccess.SendSessionAsync(enableMessage, cancellationToken).ConfigureAwait(false);
            _logger.LogInformation(
                "Released held events and reports after reconnect on connection {ConnectionId}",
                ConnectionId);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(
                exception,
                "Failed to release held events and reports after reconnect on connection {ConnectionId}",
                ConnectionId);
        }
    }

    /// <summary>
    /// Compiles and starts one SDK-managed inventory operation without an isolated report session.
    /// </summary>
    /// <param name="settings">The version-independent inventory intent to apply.</param>
    /// <param name="cancellationToken">Cancels the resource operations before inventory becomes active.</param>
    /// <returns>A task that completes after the reader accepts the managed ROSpec.</returns>
    /// <remarks>
    /// Internal: public inventory entry points are the <c>StartInventoryAsync</c> overloads, which return an
    /// isolated <see cref="InventorySession"/>. This session-less variant is used by tag access and internal
    /// flows where the connection-level report stream is sufficient.
    /// </remarks>
    internal async Task StartAsync(
        InventorySettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        EnsureProtocolAvailable();
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ValidateInventoryCore(settings).ThrowIfInvalid();
            if (OperationState != ReaderOperationState.Idle || _inventory.Active is not null)
            {
                throw new InvalidOperationException("An inventory operation is already active.");
            }
            SetDesiredInventorySettings(settings);
            await StartManagedInventoryCoreAsync(settings, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _connection.OperationGate.Release();
        }
    }

    /// <summary>
    /// Stops the current inventory according to its execution authority and resource lifetime.
    /// Observation-only attachments detach locally; unclaimed device resources are not stopped.
    /// </summary>
    /// <param name="cancellationToken">Cancels the resource operations.</param>
    /// <returns>A task that completes after the managed ROSpec is stopped and disabled.</returns>
    public Task StopInventoryAsync(CancellationToken cancellationToken = default) =>
        StopInventoryCoreAsync(expectedSession: null, cancellationToken);

    private async Task StopInventoryCoreAsync(InventorySession? expectedSession, CancellationToken cancellationToken)
    {
        // A stale handle is harmless, including after the reader has disconnected.
        if (expectedSession is not null && !_inventory.IsCurrent(expectedSession))
        {
            return;
        }

        if (expectedSession is null)
        {
            EnsureProtocolAvailable();
        }

        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Identity must be checked after acquiring the lock, before any wire operation.
            if (expectedSession is not null && !_inventory.IsCurrent(expectedSession))
            {
                return;
            }

            EnsureProtocolAvailable();
            if (_resources.ScopedAuthority is { } authority)
            {
                if (_inventory.Active is null &&
                    AppliedInventory is { IsCallerAuthored: true } retained &&
                    authority.Lifetime == InventoryResourceLifetime.RetainOnStop)
                {
                    // Reader-level Stop explicitly disarms a retained graph even
                    // when an external run has no local session handle.
                    await StopConfirmedInventoryCoreAsync(retained, session: null, authority, cancellationToken).ConfigureAwait(false);
                    return;
                }
                if (_inventory.Active is not { OwnsResource: true } planSession ||
                    planSession.RoSpecId != authority.RoSpecId ||
                    !planSession.AccessSpecIds.SequenceEqual(authority.AccessSpecIds))
                {
                    throw new InvalidOperationException("Plan authority is uncertain; inspect resources and explicitly release it.");
                }

                var confirmedPlan = AppliedInventory ?? throw new InvalidOperationException("Plan authority is uncertain.");
                await StopConfirmedInventoryCoreAsync(confirmedPlan, planSession, authority, cancellationToken).ConfigureAwait(false);
                return;
            }
            if (_inventory.Active is { OwnsResource: false } attachedSession)
            {
                await StopAttachedInventoryCoreAsync(attachedSession, cancellationToken).ConfigureAwait(false);
                return;
            }

            // A naturally ended Settings run may still be enabled on the device.
            // Reader-level Stop must disarm that confirmed graph even without a session.
            if (OperationState == ReaderOperationState.Idle && AppliedInventory is null)
            {
                return;
            }

            if (OperationState is not (ReaderOperationState.Inventorying or ReaderOperationState.Idle) ||
                AppliedInventory is not { IsCallerAuthored: false } applied)
            {
                throw new InvalidOperationException(
                    $"Cannot stop managed inventory while the reader operation state is {OperationState}.");
            }

            await StopConfirmedInventoryCoreAsync(applied, _inventory.Active, authority: null, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _connection.OperationGate.Release();
        }
    }

    /// <summary>
    /// Compiles inventory intent using the ready reader's negotiated version, capabilities and extensions.
    /// Does not send messages, reserve resources, or change desired/applied inventory.
    /// </summary>
    public async Task<InventoryPlan> CompileInventoryPlanAsync(
        InventorySettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureProtocolAvailable();
            var diagnostics = ReaderSettingsValidator.ValidateInventoryOnly(
                settings, Capabilities, NegotiatedVersion);
            InventoryPlan? plan = null;
            if (!diagnostics.Any(static d => d.Severity == SettingsDiagnosticSeverity.Error))
            {
                TryCompileSettingsPart(() => plan = _compiler.CompilePlan(settings),
                    "SET-INV-031", "inventory", diagnostics);
            }
            new SettingsValidationResult { Diagnostics = diagnostics.AsReadOnly() }.ThrowIfInvalid();
            return plan!;
        }
        finally
        {
            _connection.OperationGate.Release();
        }
    }

    /// <summary>Deploys a caller-authored graph for one run; stopping removes its resources.</summary>
    public Task<InventorySession> StartInventoryPlanAsync(InventoryPlan plan, CancellationToken cancellationToken = default) =>
        StartInventoryPlanAsync(plan, InventoryResourceLifetime.RemoveOnStop, cancellationToken);

    /// <summary>Deploys the exact caller-authored graph with an explicit resource lifetime.</summary>
    /// <remarks>
    /// Requires an empty standard resource set or an exclusively confirmed, fully disabled Settings graph.
    /// A stopped Settings graph is replaced by its exact resource IDs, never by an all-resource deletion.
    /// The new graph must contain one disabled ROSpec with a supported standard start trigger
    /// and zero or more disabled AccessSpecs targeting it (subject to reader capacity). Stop/Dispose follows the selected lifetime.
    /// It does not reverse-compile Settings or automatically restore the plan after an uncertain outcome.
    /// </remarks>
    public async Task<InventorySession> StartInventoryPlanAsync(
        InventoryPlan plan, InventoryResourceLifetime lifetime, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (lifetime is not InventoryResourceLifetime.RemoveOnStop and not InventoryResourceLifetime.RetainOnStop)
        {
            throw new ArgumentOutOfRangeException(nameof(lifetime));
        }
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureProtocolAvailable();
            EnsureNoPlanLifecycle();
            if (_inventory.Active is not null || OperationState != ReaderOperationState.Idle)
            {
                throw new InvalidOperationException("An inventory operation is already active.");
            }

            var adapter = GetProtocolAdapter();
            var graph = InventoryPlanGraph.Create(plan, adapter, _registry);
            long preflightGeneration = _resources.CurrentGeneration;
            var previous = _resources.Confirmed;
            var observation = await ObserveResourcesCoreAsync(reconcileRuntime: true, cancellationToken).ConfigureAwait(false);
            var existingRos = observation.RoSpecs;
            var existingAccess = observation.AccessSpecs;
            bool replaceSettings = existingRos.Count != 0 || existingAccess.Count != 0;
            if (replaceSettings &&
                (previous is not { Identity.IsCallerAuthored: false } ||
                 !ReferenceEquals(_resources.Confirmed, previous) ||
                 !observation.HasManagedInventory || observation.HasForeignResources ||
                 observation.ManagedRoSpecState != InventoryRuntimeState.Disabled ||
                 observation.ManagedAccessSpecStates.Values.Any(enabled => enabled)))
            {
                var reason = previous is not null && !ReferenceEquals(_resources.Confirmed, previous)
                    ? LlrpResourceConflictReason.AuthorityChanged
                    : observation.HasForeignResources || !observation.HasManagedInventory
                        ? LlrpResourceConflictReason.ForeignResources
                        : LlrpResourceConflictReason.ResourceNotDisabled;
                throw new LlrpResourceConflictException(reason,
                    "A scoped Plan requires an empty resource set or an exclusively confirmed and fully disabled Settings graph. Stop the Settings inventory or resolve foreign resources first.",
                    existingRos.Select(adapter.GetRoSpecId), existingAccess.Select(adapter.GetAccessSpecId));
            }

            var limits = Capabilities?.ResourceLimits ?? ReaderResourceLimits.Unknown;
            EnsureCapacity("ROSpec", limits.MaxNumROSpecs, 0, 1, ResourceTakeoverPolicy.PreserveForeign,
                "The plan requires one ROSpec.");
            EnsureCapacity("AccessSpec", limits.MaxNumAccessSpecs, 0, (uint)graph.AccessSpecs.Count,
                ResourceTakeoverPolicy.PreserveForeign, "The plan requires its configured AccessSpecs.");

            cancellationToken.ThrowIfCancellationRequested();
            EnsureProtocolAvailable();
            var (_, generation) = _resources.BeginScopedDeployment(preflightGeneration,
                graph.RoSpecId, graph.AccessSpecIds, lifetime);
            return (await DeployInventoryGraphCoreAsync(plan, graph, generation, settings: null,
                startAfterDeployment: true, createSession: true, hasOtherRoSpecs: false, prepare: async () =>
                {
                    if (replaceSettings)
                    {
                        // The complete old graph was verified disabled and exclusively claimed
                        // before reserving Plan authority. Never stop, disable or delete ID zero.
                        await _resources.RemoveDisabledGraphAsync(previous!.Graph, previous.Identity.AccessSpecIds,
                            true, generation, _registry, cancellationToken).ConfigureAwait(false);
                    }
                    ClearDesiredManagedState();
                }, cancellationToken).ConfigureAwait(false))!;
        }
        finally { _connection.OperationGate.Release(); }
    }

    /// <summary>Explicitly relinquishes local plan authority without sending any device mutations.</summary>
    /// <remarks>After a disconnect or uncertain response, inspect the device and resolve residual resources explicitly.</remarks>
    public async Task ReleaseInventoryPlanAsync(CancellationToken cancellationToken = default)
    {
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_resources.ScopedAuthority is not { } owner)
            {
                return;
            }
            if (_resources.ReleaseScoped(owner))
            {
                MarkResourceObservationStale();
            }
        }
        finally { _connection.OperationGate.Release(); }
    }

    private void EnsureNoPlanLifecycle() => _resources.EnsureUnclaimed();

    private async Task StopConfirmedInventoryCoreAsync(InventoryDeployment applied, InventorySession? session,
        ResourceCoordinator.PlanAuthority? authority, CancellationToken cancellationToken)
    {
        _state.SetOperation(ReaderOperationState.Stopping);
        try
        {
            bool retain = authority?.Lifetime != InventoryResourceLifetime.RemoveOnStop;
            await VerifyConfirmedDeploymentAsync(applied, requireDisabled: false, cancellationToken).ConfigureAwait(false);
            _state.MarkObservationStale();
            if (retain)
            {
                await _resources.DisableGraphAsync(applied, _registry, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await _resources.RemoveGraphAsync(applied, _registry, cancellationToken).ConfigureAwait(false);
            }
            if (!ReferenceEquals(AppliedInventory, applied) ||
                !ReferenceEquals(_resources.ScopedAuthority, authority) ||
                (_inventory.Active is { } active && !ReferenceEquals(active, session)))
            {
                throw new InvalidOperationException("Resource authority changed during stop.");
            }
            if (session is not null)
            {
                _inventory.Complete(session);
            }
            if (!retain && !_resources.ReleaseScoped(authority!))
            {
                throw new InvalidOperationException("Plan authority changed during cleanup.");
            }
            _state.SetRuntime(ReaderOperationState.Idle, (retain ? ReaderResourceMode.HighLevelConfigured : ReaderResourceMode.Idle));
            _state.MarkObservationStale();
        }
        catch
        {
            MarkResourceObservationStale();
            throw;
        }
    }

    private InventoryDeployment RequireRetainedPlan()
    {
        if (_resources.ScopedAuthority is not { Lifetime: InventoryResourceLifetime.RetainOnStop } ||
            AppliedInventory is not { IsCallerAuthored: true } applied ||
            _resources.Confirmed is null)
        {
            throw new InvalidOperationException("No confirmed retained plan is available. Inspect resources and explicitly release uncertain authority.");
        }
        if (_inventory.Active is not null || OperationState == ReaderOperationState.Inventorying)
        {
            throw new LlrpResourceConflictException(LlrpResourceConflictReason.ResourceNotDisabled,
                "Stop the current run before restarting or clearing its retained plan.", [applied.RoSpecId], applied.AccessSpecIds);
        }
        if (OperationState != ReaderOperationState.Idle)
        {
            throw new InvalidOperationException("Stop the current run before restarting or clearing its retained plan.");
        }
        return applied;
    }

    private async Task<(InventoryRuntimeState State, bool HasOtherRoSpecs)> VerifyConfirmedDeploymentAsync(InventoryDeployment expected, bool requireDisabled,
        CancellationToken cancellationToken)
    {
        try
        {
            return await _resources.VerifyDefinitionAsync(expected, _registry, requireDisabled,
                requireExclusive: expected.IsCallerAuthored && requireDisabled, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            MarkResourceObservationStale();
            throw;
        }
    }

    private async Task RequireStoppedRetainedGraphAsync(InventoryDeployment applied, CancellationToken cancellationToken)
    {
        var snapshot = await ObserveResourcesCoreAsync(reconcileRuntime: true, cancellationToken).ConfigureAwait(false);
        if (!snapshot.HasManagedInventory || !ReferenceEquals(AppliedInventory, applied))
        {
            throw new LlrpResourceConflictException(LlrpResourceConflictReason.DefinitionChanged,
                "The retained plan definition changed. Inspect resources and explicitly release uncertain authority.", [applied.RoSpecId], applied.AccessSpecIds);
        }
        if (snapshot.ManagedRoSpecState != InventoryRuntimeState.Disabled ||
            snapshot.ManagedAccessSpecStates.Values.Any(enabled => enabled))
        {
            throw new LlrpResourceConflictException(LlrpResourceConflictReason.ResourceNotDisabled,
                "The retained plan is not disabled. Explicitly stop it before restarting or clearing it.", [applied.RoSpecId], applied.AccessSpecIds);
        }
        if (snapshot.HasForeignResources)
        {
            throw new LlrpResourceConflictException(LlrpResourceConflictReason.ForeignResources,
                "The retained plan requires an exclusive resource set.",
                snapshot.RoSpecs.Select(GetProtocolAdapter().GetRoSpecId).Where(id => id != applied.RoSpecId),
                snapshot.AccessSpecs.Select(GetProtocolAdapter().GetAccessSpecId).Where(id => !applied.AccessSpecIds.Contains(id)));
        }
    }

    private async Task<InventorySession> RestartRetainedPlanCoreAsync(CancellationToken cancellationToken) =>
        (await RestartConfirmedInventoryCoreAsync(RequireRetainedPlan(), settings: null,
            createSession: true, cancellationToken).ConfigureAwait(false))!;

    /// <summary>Deletes a confirmed stopped retained plan. Does not delete unclaimed resources.</summary>
    public async Task ClearInventoryPlanAsync(CancellationToken cancellationToken = default)
    {
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureProtocolAvailable();
            if (_resources.ScopedAuthority is null)
            {
                return;
            }
            var applied = RequireRetainedPlan();
            var owner = _resources.ScopedAuthority!;
            await RequireStoppedRetainedGraphAsync(applied, cancellationToken).ConfigureAwait(false);
            try
            {
                _state.MarkObservationStale();
                await _resources.RemoveGraphAsync(applied, _registry, cancellationToken).ConfigureAwait(false);
                if (!_resources.ReleaseScoped(owner))
                {
                    throw new InvalidOperationException("Plan authority changed during removal.");
                }
                _state.SetResourceMode(ReaderResourceMode.Idle);
                _state.MarkObservationStale();
            }
            catch
            {
                MarkResourceObservationStale();
                throw;
            }
        }
        finally { _connection.OperationGate.Release(); }
    }

    /// <summary>
    /// Deletes the SDK-managed inventory ROSpec and AttachedData AccessSpec, releasing the high-level resource domain.
    /// </summary>
    public async Task ClearInventorySettingsAsync(CancellationToken cancellationToken = default)
    {
        EnsureProtocolAvailable();
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureNoPlanLifecycle();
            ReaderSettings? desiredSettings = _state.Desired;
            if (AppliedInventory is null &&
                desiredSettings?.Inventory is null)
            {
                return;
            }
            if (AppliedInventory is not { IsCallerAuthored: false } applied)
            {
                throw new InvalidOperationException("No confirmed Settings deployment is available to clear.");
            }
            try
            {
                await VerifyConfirmedDeploymentAsync(applied, requireDisabled: false, cancellationToken).ConfigureAwait(false);
                _state.MarkObservationStale();
                await _resources.RemoveGraphAsync(applied, _registry, cancellationToken).ConfigureAwait(false);
                _inventory.CompleteCurrent();
                _resources.InvalidateDeployment();
                ClearDesiredManagedState();
                _state.SetResourceMode(ReaderResourceMode.Idle);
            }
            catch
            {
                MarkResourceObservationStale();
                throw;
            }
        }
        finally { _connection.OperationGate.Release(); }
    }

    /// <summary>Explicitly deletes all standard ROSpec and AccessSpec resources.</summary>
    /// <remarks>
    /// Requires ReplaceAll, and no active or uncertain scoped Plan authority. Stop and clear a Plan, or explicitly
    /// release its authority, before using this destructive operation. Does not read resources before deletion.
    /// Retains desired Settings intent. Once deletion is attempted, even partial failure revokes the local claim.
    /// </remarks>
    public async Task DeleteAllResourcesAsync(
        ResourceTakeoverPolicy takeoverPolicy,
        CancellationToken cancellationToken = default)
    {
        if (takeoverPolicy != ResourceTakeoverPolicy.ReplaceAll)
        {
            throw new ArgumentException(
                "Deleting all resources requires ResourceTakeoverPolicy.ReplaceAll.",
                nameof(takeoverPolicy));
        }

        EnsureProtocolAvailable();
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureProtocolAvailable();
            EnsureNoPlanLifecycle();
            cancellationToken.ThrowIfCancellationRequested();
            PrepareForManagedTakeover();
            _resources.InvalidateDeployment();
            try
            {
                await DeleteAllStandardResourcesAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                MarkResourceObservationStale();
            }
        }
        finally
        {
            _connection.OperationGate.Release();
        }
    }

    /// <summary>Queries the standard resource graph without adopting unclaimed resources.</summary>
    /// <remarks>Active session and confirmed Settings runtime are reconciled with the observation; definition drift revokes authority.
    /// The observation is a point-in-time pair of protocol responses, not a device lock.</remarks>
    public async Task<ReaderResourceSnapshot> ObserveResourcesAsync(CancellationToken cancellationToken = default)
    {
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureProtocolAvailable();
            return await ObserveResourcesCoreAsync(reconcileRuntime: true, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _connection.OperationGate.Release();
        }
    }

    /// <summary>Reads device configuration without querying or reconciling inventory resources.</summary>
    /// <remarks>Returns separate configuration and peripheral status from a single readback, not desired intent.</remarks>
    public async Task<ReaderConfigurationSnapshot> QueryConfigurationAsync(CancellationToken cancellationToken = default)
    {
        EnsureProtocolAvailable();
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureProtocolAvailable();
            return await _configuration.QueryCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _connection.OperationGate.Release();
        }
    }

    /// <summary>Applies device configuration independently of any inventory definition.</summary>
    /// <remarks>This is a full high-level configuration write, not a sparse patch. Standard read-only status
    /// fields are not sent. Inventory resources are not redeployed. A reader may reject configuration
    /// changes while inventory is running. Use SetGpoAsync for a single-port update.</remarks>
    public async Task ApplyConfigurationAsync(ReaderConfiguration configuration, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        EnsureProtocolAvailable();
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureProtocolAvailable();
            var settings = new ReaderSettings { Configuration = configuration };
            ValidateSettingsCore(settings).ThrowIfInvalid();
            await ApplyConfigurationIntentCoreAsync(configuration, _state.Desired?.Extensions ?? settings.Extensions,
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _connection.OperationGate.Release();
        }
    }

    /// <summary>Reads the high-level configuration and, when currently managed, the SDK inventory snapshot.</summary>
    public async Task<ReaderSettingsSnapshot> QuerySettingsAsync(CancellationToken cancellationToken = default)
    {
        EnsureProtocolAvailable();
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var configuration = await _configuration.QueryCoreAsync(cancellationToken).ConfigureAwait(false);
            var observation = await ObserveResourcesCoreAsync(reconcileRuntime: true, cancellationToken).ConfigureAwait(false);
            var roSpecs = observation.RoSpecs;
            var accessSpecs = observation.AccessSpecs;
            ManagedRoSpecSnapshot? snapshot = ProjectConfirmedSettingsObservation(roSpecs, accessSpecs);
            InventorySettings? inventory = snapshot?.Inventory;
            return new ReaderSettingsSnapshot(
                new ReaderSettings { Configuration = configuration.Configuration, Inventory = inventory },
                configuration.Status, observation);
        }
        finally
        {
            _connection.OperationGate.Release();
        }
    }

    /// <summary>
    /// Generates an editable SDK-recommended settings baseline for the initialized connected reader.
    /// </summary>
    /// <remarks>
    /// Unlike <see cref="QuerySettingsAsync(CancellationToken)"/>, this method does not read current reader
    /// configuration or resources. It resolves portable defaults and, when available, a single active vendor/model
    /// profile from the negotiated identity and capabilities.
    /// </remarks>
    public async Task<ReaderSettingsDefaults> GetDefaultSettingsAsync(CancellationToken cancellationToken = default)
    {
        EnsureProtocolAvailable();
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ReaderMetadataSnapshot metadata = Volatile.Read(ref _metadata) ?? throw new InvalidOperationException(
                "SDK defaults require initialized reader metadata. Connect the reader first.");
            var context = new ReaderSettingsDefaultContext(
                metadata.Identity,
                metadata.Capabilities,
                NegotiatedVersion);
            ReaderSettingsDefaults? result = null;
            var contributorIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (IReaderSettingsDefaultsContributor contributor in Extensions.OfType<IReaderSettingsDefaultsContributor>())
            {
                using var callbackScope = _connection.EnterExtensionCallback();
                if (string.IsNullOrWhiteSpace(contributor.Id))
                {
                    throw new InvalidOperationException("A settings-default contributor must declare a non-empty Id.");
                }
                if (!contributorIds.Add(contributor.Id))
                {
                    throw new InvalidOperationException($"More than one active settings-default contributor uses Id '{contributor.Id}'.");
                }

                ReaderSettingsDefaults? candidate = contributor.GetDefaultSettings(context);
                if (candidate is not null && result is not null)
                {
                    throw new InvalidOperationException("More than one active reader profile supplied settings defaults.");
                }
                result ??= candidate;
            }

            ReaderSettingsDefaults resolved = result ?? ReaderSettingsDefaults.CreateForReader(context);
            if (metadata.Capabilities.ResourceLimits.MaxNumROSpecs == 0 && resolved.Settings.Inventory is not null)
            {
                resolved = resolved with
                {
                    Settings = resolved.Settings with { Inventory = null },
                    Notes = resolved.Notes
                        .Append("The reader explicitly advertises MaxNumROSpecs=0; Inventory was omitted from defaults.")
                        .ToArray(),
                };
            }

            return resolved;
        }
        finally
        {
            _connection.OperationGate.Release();
        }
    }

    /// <summary>Validates high-level settings against the negotiated protocol, reader capabilities, and active extensions.</summary>
    /// <remarks>This method compiles the intent without sending messages or changing reader resources.</remarks>
    public async Task<SettingsValidationResult> ValidateSettingsAsync(
        ReaderSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        EnsureProtocolAvailable();
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return ValidateSettingsCore(settings);
        }
        finally
        {
            _connection.OperationGate.Release();
        }
    }

    /// <summary>Validates device configuration without querying or writing device resources.</summary>
    public Task<SettingsValidationResult> ValidateConfigurationAsync(
        ReaderConfiguration configuration, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return ValidateSettingsAsync(new ReaderSettings { Configuration = configuration }, cancellationToken);
    }

    /// <summary>Validates inventory intent against initialized capabilities, protocol and active extensions.</summary>
    /// <remarks>Does not validate unrelated device configuration, send messages or reserve resources.
    /// Success does not guarantee current resource availability or firmware acceptance.</remarks>
    public async Task<SettingsValidationResult> ValidateInventoryAsync(
        InventorySettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        EnsureProtocolAvailable();
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureProtocolAvailable();
            return ValidateInventoryCore(settings);
        }
        finally
        {
            _connection.OperationGate.Release();
        }
    }

    /// <summary>Starts the previously applied SDK-managed inventory configuration without an isolated report session.</summary>
    /// <remarks>Internal: public entry points are the <c>StartInventoryAsync</c> overloads.</remarks>
    internal async Task StartAsync(CancellationToken cancellationToken = default)
    {
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureProtocolAvailable();
            EnsureNoPlanLifecycle();
            await StartConfirmedSettingsCoreAsync(createSession: false, cancellationToken).ConfigureAwait(false);
        }
        finally { _connection.OperationGate.Release(); }
    }

    /// <summary>Applies high-level configuration and optionally deploys managed inventory without starting it.</summary>
    /// <remarks>
    /// The default policy replaces only SDK-reserved resources. Use the overload with
    /// <see cref="ResourceTakeoverPolicy.ReplaceAll"/> when deleting all standard resources is intentional.
    /// </remarks>
    public async Task ApplySettingsAsync(ReaderSettings settings, CancellationToken cancellationToken = default)
        => await ApplySettingsAsync(settings, ResourceTakeoverPolicy.PreserveForeign, cancellationToken).ConfigureAwait(false);

    /// <summary>Applies high-level settings with an explicit resource takeover policy.</summary>
    public async Task ApplySettingsAsync(
        ReaderSettings settings,
        ResourceTakeoverPolicy takeoverPolicy,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ValidateTakeoverPolicy(takeoverPolicy);
        EnsureProtocolAvailable();
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (settings.Inventory is not null)
            {
                EnsureNoPlanLifecycle();
            }

            ValidateSettingsCore(settings).ThrowIfInvalid();
            if (settings.Inventory is null)
            {
                await ApplyConfigurationIntentCoreAsync(settings.Configuration, settings.Extensions, cancellationToken).ConfigureAwait(false);
                return;
            }

            _state.Desired = settings;
            await StartManagedInventoryCoreAsync(settings.Inventory, cancellationToken,
                startAfterDeployment: false, takeoverPolicy: takeoverPolicy,
                configuration: settings.Configuration).ConfigureAwait(false);
        }
        finally
        {
            _connection.OperationGate.Release();
        }
    }

    // Both configuration entrypoints share the same validated write and intent publication.
    // The caller holds OperationGate.
    private async Task ApplyConfigurationIntentCoreAsync(ReaderConfiguration configuration,
        IReadOnlyDictionary<string, object?> extensions, CancellationToken cancellationToken)
    {
        EnsureProtocolAvailable();
        cancellationToken.ThrowIfCancellationRequested();
        await _configuration.ApplyCoreAsync(configuration, cancellationToken).ConfigureAwait(false);
        EnsureProtocolAvailable();
        _state.Desired = new ReaderSettings
        {
            Configuration = configuration,
            Inventory = _state.Desired?.Inventory,
            Extensions = extensions,
        };
    }

    private SettingsValidationResult ValidateSettingsCore(ReaderSettings settings)
    {
        var diagnostics = ReaderSettingsValidator.Validate(settings with { Inventory = null }, Capabilities, NegotiatedVersion);
        if (settings.Configuration is not null)
        {
            TryCompileSettingsPart(
                () => _ = _configuration.BuildApplyParameters(settings.Configuration),
                "SET-EXT-001",
                "configuration.extensions",
                diagnostics);
        }
        if (settings.Inventory is { } inventory)
        {
            diagnostics.AddRange(ValidateInventoryCore(inventory).Diagnostics);
        }
        return new SettingsValidationResult { Diagnostics = diagnostics.AsReadOnly() };
    }

    private SettingsValidationResult ValidateInventoryCore(InventorySettings settings)
    {
        var diagnostics = ReaderSettingsValidator.ValidateInventoryOnly(settings, Capabilities, NegotiatedVersion);
        if (!diagnostics.Any(static item => item.Severity == SettingsDiagnosticSeverity.Error))
        {
            TryCompileSettingsPart(() => _ = _compiler.CompileRoSpec(settings),
                "SET-INV-031", "inventory", diagnostics);
            if (settings.AttachedData?.Enabled == true)
            {
                TryCompileSettingsPart(() => _ = _compiler.CompileAttachedData(
                    ManagedInventoryAttachedDataAccessSpecId, ManagedInventoryRoSpecId, settings.AttachedData),
                    "SET-INV-032", "inventory.attachedData", diagnostics);
            }
        }
        return new SettingsValidationResult { Diagnostics = diagnostics.AsReadOnly() };
    }

    private static void TryCompileSettingsPart(
        Action compile,
        string code,
        string path,
        List<SettingsDiagnostic> diagnostics)
    {
        try
        {
            compile();
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or NotSupportedException or FormatException or OverflowException)
        {
            diagnostics.Add(new SettingsDiagnostic(code, SettingsDiagnosticSeverity.Error, path, exception.Message));
        }
    }

    /// <summary>
    /// Reads the current standard resource set and checks the final managed graph before any deployment mutation.
    /// The check is intentionally skipped when the reader did not advertise the corresponding resource limits;
    /// the device remains authoritative in that case.
    /// </summary>
    private async Task<(bool Ro, bool Access, bool HasOtherRoSpecs)> PreflightManagedDeploymentAsync(
        InventorySettings settings,
        ResourceTakeoverPolicy takeoverPolicy,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ReaderResourceLimits limits = Capabilities?.ResourceLimits ?? ReaderResourceLimits.Unknown;
        if (takeoverPolicy == ResourceTakeoverPolicy.ReplaceAll)
        {
            EnsureCapacity("ROSpec", limits.MaxNumROSpecs, 0, 1, takeoverPolicy, "One ROSpec is required.");
            EnsureCapacity("AccessSpec", limits.MaxNumAccessSpecs, 0, settings.AttachedData.Enabled ? 1u : 0u,
                takeoverPolicy, "AttachedData requires one AccessSpec.");
            return default;
        }

        // Even devices that do not advertise capacity must be checked for ID conflicts.
        InventoryDeployment? claim = AppliedInventory;
        var observation = await ObserveResourcesCoreAsync(reconcileRuntime: false, cancellationToken).ConfigureAwait(false);
        var roSpecs = observation.RoSpecs;
        var accessSpecs = observation.AccessSpecs;
        var ro = roSpecs.SingleOrDefault(item => IsManagedRoSpecId(item, ManagedInventoryRoSpecId));
        var access = accessSpecs.SingleOrDefault(item => IsManagedAccessSpecId(item, ManagedInventoryAttachedDataAccessSpecId));
        if (!ReferenceEquals(claim, AppliedInventory))
        {
            throw new LlrpResourceConflictException(LlrpResourceConflictReason.AuthorityChanged,
                "Resource authority changed during deployment preflight.",
                claim is null ? [] : [claim.RoSpecId], claim?.AccessSpecIds);
        }

        var confirmed = _resources.Confirmed;
        bool ownsRo = ro is not null && claim?.RoSpecId == ManagedInventoryRoSpecId &&
            ReferenceEquals(confirmed?.Identity, claim) &&
            confirmed!.Graph.MatchesRoDefinition(ro, NegotiatedVersion, _registry);
        bool ownsAccess = access is not null && claim?.AccessSpecIds.Contains(ManagedInventoryAttachedDataAccessSpecId) == true &&
            ReferenceEquals(confirmed?.Identity, claim) &&
            confirmed!.Graph.MatchesAccessDefinition(access, NegotiatedVersion, _registry);
        if ((ro is not null && claim?.RoSpecId == ManagedInventoryRoSpecId && !ownsRo) ||
            (access is not null && claim?.AccessSpecIds.Contains(ManagedInventoryAttachedDataAccessSpecId) == true && !ownsAccess))
        {
            throw new LlrpResourceConflictException(LlrpResourceConflictReason.DefinitionChanged,
                "A confirmed inventory ID now contains a different definition. Explicit takeover is required.",
                ro is not null && claim?.RoSpecId == ManagedInventoryRoSpecId && !ownsRo ? [ManagedInventoryRoSpecId] : [],
                access is not null && claim?.AccessSpecIds.Contains(ManagedInventoryAttachedDataAccessSpecId) == true && !ownsAccess
                    ? [ManagedInventoryAttachedDataAccessSpecId] : []);
        }
        if ((ro is not null && !ownsRo) || (settings.AttachedData.Enabled && access is not null && !ownsAccess))
        {
            throw new LlrpResourceConflictException(LlrpResourceConflictReason.IdInUse,
                "The default inventory resource ID is already in use by an unclaimed resource. Use explicit takeover or a custom plan.",
                ro is not null && !ownsRo ? [ManagedInventoryRoSpecId] : [],
                settings.AttachedData.Enabled && access is not null && !ownsAccess ? [ManagedInventoryAttachedDataAccessSpecId] : []);
        }

        uint requiredRoSpecs = checked((uint)roSpecs.Count - (ownsRo ? 1u : 0u) + 1u);
        uint requiredAccessSpecs = checked((uint)accessSpecs.Count - (ownsAccess ? 1u : 0u) +
            (settings.AttachedData.Enabled ? 1u : 0u));
        EnsureCapacity("ROSpec", limits.MaxNumROSpecs, (uint)roSpecs.Count, requiredRoSpecs, takeoverPolicy,
            "The managed graph requires one ROSpec. Existing foreign resources are preserved.");
        EnsureCapacity("AccessSpec", limits.MaxNumAccessSpecs, (uint)accessSpecs.Count, requiredAccessSpecs, takeoverPolicy,
            "AttachedData requires one AccessSpec; disabled resources still consume capacity.");
        return (ownsRo, ownsAccess, requiredRoSpecs > 1);
    }


    private bool IsManagedRoSpecId(ILlrpParameter item, uint managedId)
    {
        try { return GetProtocolAdapter().GetRoSpecId(item) == managedId; }
        catch (ArgumentException) { return false; }
    }

    private bool IsManagedAccessSpecId(ILlrpParameter item, uint managedId)
    {
        try { return GetProtocolAdapter().GetAccessSpecId(item) == managedId; }
        catch (ArgumentException) { return false; }
    }

    private static void EnsureCapacity(
        string resourceType,
        uint? limit,
        uint current,
        uint required,
        ResourceTakeoverPolicy takeoverPolicy,
        string detail)
    {
        if (limit.HasValue && required > limit.Value)
        {
            throw new LlrpResourceCapacityException(resourceType, limit, current, required, takeoverPolicy, detail);
        }
    }

    // All Settings deployment entrypoints share one preflight and mutation boundary.
    // Rejected requests may update DesiredSettings, but must not terminate a
    // still-confirmed deployment or its report session.
    private async Task<InventorySession?> StartManagedInventoryCoreAsync(
        InventorySettings settings,
        CancellationToken cancellationToken,
        bool startAfterDeployment = true,
        ResourceTakeoverPolicy takeoverPolicy = ResourceTakeoverPolicy.PreserveForeign,
        bool createSession = false,
        ReaderConfiguration? configuration = null)
    {
        EnsureProtocolAvailable();
        EnsureNoPlanLifecycle();
        ValidateTakeoverPolicy(takeoverPolicy);
        InventoryPlan plan = _compiler.CompilePlan(settings);
        var graph = InventoryPlanGraph.Create(plan, GetProtocolAdapter(), _registry);
        long preflightGeneration = _resources.CurrentGeneration;
        var previous = _resources.Confirmed;
        var replacement = await PreflightManagedDeploymentAsync(settings, takeoverPolicy, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        EnsureProtocolAvailable();
        long generation = _resources.BeginSettingsDeployment(preflightGeneration);
        return await DeployInventoryGraphCoreAsync(plan, graph, generation, settings,
            startAfterDeployment, createSession, replacement.HasOtherRoSpecs, async () =>
            {
                PrepareForManagedTakeover();
                if (takeoverPolicy == ResourceTakeoverPolicy.ReplaceAll)
                {
                    await DeleteAllStandardResourcesAsync(cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    if (replacement.Ro || replacement.Access)
                    {
                        if (previous is null)
                        {
                            throw new InvalidOperationException("No confirmed Settings graph is available for replacement.");
                        }
                        await _resources.RemoveGraphAsync(previous.Graph,
                            replacement.Access ? previous.Identity.AccessSpecIds : [],
                            replacement.Ro, generation, _registry, cancellationToken).ConfigureAwait(false);
                    }
                }
                if (configuration is not null)
                {
                    await _configuration.ApplyCoreAsync(configuration, cancellationToken).ConfigureAwait(false);
                }
            }, cancellationToken).ConfigureAwait(false);
    }

    // Both definition sources enter here after preflight and authority reservation.
    // The materialized graph is the wire authority; Settings are optional source intent.
    private async Task<InventorySession?> DeployInventoryGraphCoreAsync(
        InventoryPlan plan, InventoryPlanGraph graph, long generation, InventorySettings? settings,
        bool startAfterDeployment, bool createSession, bool hasOtherRoSpecs, Func<Task> prepare, CancellationToken cancellationToken)
    {
        var deployment = new ResourceCoordinator.Deployment(graph);
        bool callerAuthored = settings is null;
        InventorySession? session = null;
        PendingInventoryStart? pending = null;
        try
        {
            _state.MarkObservationStale();
            await prepare().ConfigureAwait(false);
            bool explicitStart = graph.StartTrigger == InventoryStartTriggerType.None;
            lock (_inventory.DeliveryGate)
            {
                if (!_resources.IsCurrentGeneration(generation))
                {
                    throw new InvalidOperationException("Inventory authority changed before deployment.");
                }
                _state.SetOperation(ReaderOperationState.Starting);
                if (startAfterDeployment)
                {
                    pending = new PendingInventoryStart(graph.RoSpecId);
                    _pendingInventoryStart = pending;
                }
                if (createSession)
                {
                    // Install the outlet before any first reports can arrive.
                    session = _inventory.Create(settings, graph.RoSpecId, graph.AccessSpecIds,
                        InventoryRuntimeState.Enabled);
                    session.HasOtherRoSpecs = hasOtherRoSpecs;
                    _inventory.Activate(session);
                }
            }

            await _resources.DeployAsync(deployment, startAfterDeployment, explicitStart,
                beforeStart: callerAuthored
                    ? () => _state.SetResourceMode(ReaderResourceMode.HighLevelRunning)
                    : null, cancellationToken).ConfigureAwait(false);

            lock (_inventory.DeliveryGate)
            {
                if ((pending is not null && !ReferenceEquals(_pendingInventoryStart, pending)) ||
                    (session is not null && !_inventory.IsCurrent(session)))
                {
                    throw new InvalidOperationException("The inventory session changed during deployment.");
                }
                _resources.ConfirmDeployment(generation, new InventoryDeployment(plan.ProtocolVersion,
                    graph.RoSpecId, graph.AccessSpecIds, callerAuthored, DateTimeOffset.UtcNow)
                {
                    SourceSettings = settings,
                }, graph);
                var fallback = !startAfterDeployment ? InventoryRuntimeState.Disabled
                    : explicitStart ? InventoryRuntimeState.Running : InventoryRuntimeState.Enabled;
                PublishStartedInventory(session, callerAuthored, pending?.LatestEvent?.State ?? fallback,
                    pending?.LatestEvent?.ExecutionEnded == true, graph.StartTrigger);
                _state.MarkObservationStale();
                _pendingInventoryStart = null;
                return session;
            }
        }
        catch
        {
            await RollbackDeploymentAsync(deployment, generation).ConfigureAwait(false);
            MarkResourceObservationStale();
            throw;
        }
        finally
        {
            ClearPendingStart(pending);
        }
    }

    private async Task<InventorySession?> StartConfirmedSettingsCoreAsync(bool createSession, CancellationToken cancellationToken)
    {
        if (AppliedInventory is not { IsCallerAuthored: false, SourceSettings: { } settings } applied)
        {
            throw new InvalidOperationException("No stopped SDK-managed inventory configuration is available to start.");
        }
        return await RestartConfirmedInventoryCoreAsync(applied, settings, createSession, cancellationToken).ConfigureAwait(false);
    }

    private async Task<InventorySession?> RestartConfirmedInventoryCoreAsync(InventoryDeployment applied,
        InventorySettings? settings, bool createSession, CancellationToken cancellationToken)
    {
        var authority = _resources.ScopedAuthority;
        var confirmed = _resources.Confirmed;
        if (!ReferenceEquals(confirmed?.Identity, applied))
        {
            throw new InvalidOperationException("No matching confirmed inventory definition.");
        }
        var startTrigger = confirmed!.Graph.StartTrigger;
        InventoryRuntimeState observed;
        bool hasOtherRoSpecs = false;
        if (applied.IsCallerAuthored)
        {
            await RequireStoppedRetainedGraphAsync(applied, cancellationToken).ConfigureAwait(false);
            observed = InventoryRuntimeState.Disabled;
        }
        else
        {
            (observed, hasOtherRoSpecs) = await VerifyConfirmedDeploymentAsync(applied, requireDisabled: false,
                cancellationToken).ConfigureAwait(false);
        }
        if (observed is not InventoryRuntimeState.Disabled and not InventoryRuntimeState.Running)
        {
            throw new InvalidOperationException("The confirmed inventory is enabled but not running. Stop or explicitly redeploy it before starting.");
        }

        InventorySession? session = null;
        PendingInventoryStart? pending = null;
        try
        {
            lock (_inventory.DeliveryGate)
            {
                if (!ReferenceEquals(AppliedInventory, applied) || !ReferenceEquals(_resources.ScopedAuthority, authority))
                {
                    throw new InvalidOperationException("Resource authority changed before restart.");
                }
                pending = new PendingInventoryStart(applied.RoSpecId);
                _pendingInventoryStart = pending;
                if (createSession)
                {
                    session = _inventory.Create(settings, applied.RoSpecId, applied.AccessSpecIds,
                        observed == InventoryRuntimeState.Running ? observed : InventoryRuntimeState.Enabled);
                    session.HasOtherRoSpecs = hasOtherRoSpecs;
                    _inventory.Activate(session);
                }
                if (observed == InventoryRuntimeState.Disabled)
                {
                    _state.SetOperation(ReaderOperationState.Starting);
                    _state.MarkObservationStale();
                    if (!applied.IsCallerAuthored)
                    {
                        _state.SetResourceMode(ReaderResourceMode.HighLevelRunning);
                    }
                }
            }
            if (observed == InventoryRuntimeState.Disabled)
            {
                bool explicitStart = startTrigger == InventoryStartTriggerType.None;
                await _resources.EnableAsync(applied.RoSpecId, applied.AccessSpecIds, explicitStart,
                    beforeStart: applied.IsCallerAuthored
                        ? () => _state.SetResourceMode(ReaderResourceMode.HighLevelRunning)
                        : null, deployment: null, cancellationToken).ConfigureAwait(false);
                observed = explicitStart ? InventoryRuntimeState.Running : InventoryRuntimeState.Enabled;
            }
            lock (_inventory.DeliveryGate)
            {
                if (!ReferenceEquals(AppliedInventory, applied) ||
                    !ReferenceEquals(_resources.ScopedAuthority, authority) ||
                    !ReferenceEquals(_pendingInventoryStart, pending) ||
                    (session is not null && !_inventory.IsCurrent(session)))
                {
                    throw new InvalidOperationException("Resource authority changed during restart.");
                }
                PublishStartedInventory(session, applied.IsCallerAuthored, pending.LatestEvent?.State ?? observed,
                    pending.LatestEvent?.ExecutionEnded == true, startTrigger);
                _pendingInventoryStart = null;
                return session;
            }
        }
        catch
        {
            MarkResourceObservationStale();
            throw;
        }
        finally
        {
            ClearPendingStart(pending);
        }
    }

    // Caller holds DeliveryGate. One-shot Settings executions complete their
    // report session; periodic/GPI inventory remains armed until explicit Stop.
    // A scoped Plan retains its cleanup handle even when execution ends.
    private void PublishStartedInventory(InventorySession? session, bool callerAuthored, InventoryRuntimeState state,
        bool executionEnded, InventoryStartTriggerType startTrigger)
    {
        session?.SetState(state);
        bool awaitingTrigger = startTrigger is InventoryStartTriggerType.Periodic or InventoryStartTriggerType.Gpi;
        bool idle = state == InventoryRuntimeState.Disabled || (executionEnded && !awaitingTrigger);
        if (idle && !callerAuthored && session is not null)
        {
            _inventory.Complete(session, state);
        }
        _state.SetRuntime(idle ? ReaderOperationState.Idle : ReaderOperationState.Inventorying,
            idle ? ReaderResourceMode.HighLevelConfigured : ReaderResourceMode.HighLevelRunning);
    }

    private void ClearPendingStart(PendingInventoryStart? pending)
    {
        lock (_inventory.DeliveryGate)
        {
            if (ReferenceEquals(_pendingInventoryStart, pending))
            {
                _pendingInventoryStart = null;
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        _connection.ThrowIfExtensionCallback();
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await CancelAutomaticReconnectAsync().ConfigureAwait(false);
        var transitions = new List<StateTransition>();
        Exception? failure = null;
        await _connection.LifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            InvalidateMetadata();
            if (ConnectionState != ReaderConnectionState.Disconnected)
            {
                AddTransition(transitions, ReaderConnectionState.Disconnecting);
            }

            await StopPumpAsync().ConfigureAwait(false);
            try
            {
                await _session.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                failure = exception;
            }

            await _connection.OperationGate.WaitAsync().ConfigureAwait(false);
            try
            {
                ClearDesiredManagedState();
                ResetConnectionResourceState();
            }
            finally
            {
                _connection.OperationGate.Release();
            }
            AddTransition(transitions, ReaderConnectionState.Disconnected, failure);
            _messages.Writer.TryComplete(failure);
            _reports.Complete(failure);
            _events.Complete();
        }
        finally
        {
            _connection.LifecycleGate.Release();
            PublishTransitions(transitions);
            if (failure is not null)
            {
                PublishError(failure);
            }
        }

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    /// <summary>
    /// Actively requests tag reports from the physical reader's buffer via GET_REPORT.
    /// </summary>
    public async Task<IReadOnlyList<TagReport>> RequestTagReportsAsync(
        CancellationToken cancellationToken = default)
    {
        EnsureProtocolAvailable();
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureProtocolAvailable();
            ILlrpProtocolAdapter adapter = GetProtocolAdapter();
            uint messageId = _messageIds.Next();
            IReadOnlyList<TranslatedTagReport> translated = await adapter
                .FetchReportsAsync(this, messageId, cancellationToken)
                .ConfigureAwait(false);

            var reports = new List<TagReport>();
            foreach (TranslatedTagReport report in translated)
            {
                reports.Add(ApplyTagReportContributors(report));
            }

            return reports;
        }
        finally
        {
            _connection.OperationGate.Release();
        }
    }

    /// <summary>Sets one GPO port without replaying unrelated reader configuration.</summary>
    /// <remarks>Only the specified GPOWriteData parameter is sent. No inventory resource is redeployed.</remarks>
    public async Task SetGpoAsync(
        ushort portNumber,
        bool state,
        CancellationToken cancellationToken = default)
    {
        EnsureProtocolAvailable();
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureProtocolAvailable();
            await _configuration.SetGpoCoreAsync(portNumber, state, cancellationToken).ConfigureAwait(false);
            // Update existing intent only; a single port write is not a complete configuration snapshot.
            if (_state.Desired is { } desired)
            {
                var gpos = desired.Configuration.Gpos.Where(gpo => gpo.GpoPortNumber != portNumber)
                    .Append(new GpoConfiguration { GpoPortNumber = portNumber, GpoData = state })
                    .OrderBy(static gpo => gpo.GpoPortNumber).ToArray();
                _state.Desired = desired with { Configuration = desired.Configuration with { Gpos = gpos } };
            }
        }
        finally
        {
            _connection.OperationGate.Release();
        }
    }

    /// <summary>
    /// Executes one standard C1G2 tag access operation (Read, Write, Lock, Kill, BlockErase).
    /// </summary>
    /// <remarks>Can borrow a running, exclusively confirmed Plan; only enabled continuous Plan AccessSpecs
    /// are temporarily suspended and restored. Enabled finite Plan AccessSpecs and foreign attachments are rejected.
    /// A temporary AccessSpec slot is required.</remarks>
    public async Task<TagAccessResult> ExecuteTagAccessAsync(
        TagAccessRequest request,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var result = await ExecuteTagAccessCoreAsync([request], sequence: false, timeout, cancellationToken).ConfigureAwait(false);
        return new TagAccessResult(result.Tag, result.Operations.Single(static operation => operation.OpSpecID == 1));
    }

    /// <summary>Executes multiple standard C1G2 operations in one AccessSpec against a shared tag selection.</summary>
    public Task<TagAccessSequenceResult> ExecuteTagAccessSequenceAsync(
        TagAccessSequenceRequest request,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Operations);
        if (request.Operations.Count == 0)
        {
            throw new ArgumentException("A tag access sequence requires at least one operation.", nameof(request));
        }
        return ExecuteTagAccessCoreAsync(request.Operations.ToArray(), sequence: true, timeout, cancellationToken);
    }

    private static void ValidateTagAccessTimeout(TimeSpan? timeout)
    {
        if (timeout is { } value && (value <= TimeSpan.Zero || value > LlrpReaderBuilder.MaximumTimerTimeout))
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout,
                $"Tag access timeout must be positive and no greater than {LlrpReaderBuilder.MaximumTimerTimeout}.");
        }
    }

    // One operation gate covers preflight, acquisition, access and cleanup.
    // No unrelated inventory operation can enter between these phases.
    private async Task<TagAccessSequenceResult> ExecuteTagAccessCoreAsync(
        TagAccessRequest[] operations, bool sequence, TimeSpan? timeout, CancellationToken cancellationToken)
    {
        EnsureProtocolAvailable();
        ValidateTagAccessTimeout(timeout);

        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await ExecuteTagAccessGateHeldAsync(operations, sequence, timeout, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _connection.OperationGate.Release();
        }
    }

    // The caller owns the operation gate, including across a compound EPC read/write.
    private async Task<TagAccessSequenceResult> ExecuteTagAccessGateHeldAsync(
        TagAccessRequest[] operations, bool sequence, TimeSpan? timeout, CancellationToken cancellationToken)
    {
        EnsureProtocolAvailable();
        if (_inventory.Active is { OwnsResource: false } || ResourceMode == ReaderResourceMode.AttachedInventory)
        {
            throw new InvalidOperationException("Tag access requires a confirmed deployment, not an attached foreign resource.");
        }
        if (_resources.ScopedAuthority is not null && AppliedInventory is not { IsCallerAuthored: true })
        {
            throw new InvalidOperationException("Plan authority is uncertain; inspect and release it before tag access.");
        }
        EnsureTagAccessSequenceCapacity(operations.Length);
        var protocol = GetProtocolAdapter();
        var accesses = await PreflightTagAccessCapacityAsync(cancellationToken).ConfigureAwait(false);
        var initial = AppliedInventory;
        uint roSpecId = initial?.RoSpecId ?? ManagedInventoryRoSpecId;
        uint accessSpecId;
        do
        {
            accessSpecId = NextManagedAccessSpecId();
        }
        while (accesses.Any(item => protocol.GetAccessSpecId(item) == accessSpecId));
        bool useBlockWrite = operations.Any(static operation => operation is WriteTagRequest { WriteData.Count: > 1 }) &&
            Capabilities?.IsMultiwordBlockWriteAvailable == true;
        // Compile before suspending AttachedData or creating a temporary ROSpec.
        ILlrpParameter accessSpec = sequence
            ? protocol.CompileTagAccessSequence(accessSpecId, roSpecId, operations, useBlockWrite)
            : protocol.CompileTagAccess(accessSpecId, roSpecId, operations[0], useBlockWrite);
        var matcher = new TagAccessResultMatcher(accessSpec);

        InventoryDeployment? lease = null;
        ReaderSettings? previousDesired = _state.Desired;
        bool removeInventory = false;
        bool stopInventory = false;
        bool deferredStart = false;
        bool added = false;
        bool addAttempted = false;
        var suspendedIds = new List<uint>();
        Exception? primaryFailure = null;
        try
        {
            if (initial is not null)
            {
                InventoryRuntimeState runtime;
                if (initial.IsCallerAuthored)
                {
                    var observed = await ObserveResourcesCoreAsync(reconcileRuntime: true, cancellationToken).ConfigureAwait(false);
                    if (!ReferenceEquals(AppliedInventory, initial) || !observed.HasManagedInventory ||
                        observed.HasForeignResources || observed.ManagedRoSpecState != InventoryRuntimeState.Running ||
                        _inventory.Active is not { OwnsResource: true, IsCompleted: false })
                    {
                        throw new InvalidOperationException("Plan tag access requires a running, exclusively confirmed Plan session.");
                    }
                    runtime = InventoryRuntimeState.Running;
                }
                else
                {
                    (runtime, _) = await VerifyConfirmedDeploymentAsync(initial, requireDisabled: false, cancellationToken).ConfigureAwait(false);
                }
                if (runtime == InventoryRuntimeState.Disabled)
                {
                    stopInventory = true;
                    deferredStart = true;
                }
                else if (runtime != InventoryRuntimeState.Running)
                {
                    throw new InvalidOperationException("The confirmed inventory is not running.");
                }
                lease = initial;
            }
            else
            {
                if (OperationState != ReaderOperationState.Idle)
                {
                    throw new InvalidOperationException("No confirmed idle inventory is available for tag access.");
                }
                var temporarySettings = new InventorySettings();
                await StartManagedInventoryCoreAsync(temporarySettings, cancellationToken,
                    startAfterDeployment: false).ConfigureAwait(false);
                lease = AppliedInventory ?? throw new InvalidOperationException("Temporary inventory deployment was not confirmed.");
                removeInventory = true;
                deferredStart = true;
            }

            if (!ReferenceEquals(AppliedInventory, lease))
            {
                throw new InvalidOperationException("Inventory authority changed before tag access.");
            }
            // Recheck capacity and ID after acquiring inventory.
            accesses = await PreflightTagAccessCapacityAsync(cancellationToken).ConfigureAwait(false);
            if (accesses.Any(item => protocol.GetAccessSpecId(item) == accessSpecId))
            {
                throw new LlrpResourceConflictException(LlrpResourceConflictReason.IdInUse,
                    "The temporary AccessSpec ID is already in use.", accessSpecIds: [accessSpecId]);
            }
            if (lease.IsCallerAuthored && accesses.Count != lease.AccessSpecIds.Count)
            {
                throw new LlrpResourceConflictException(LlrpResourceConflictReason.ForeignResources,
                    "Foreign AccessSpecs appeared before Plan tag access.",
                    accessSpecIds: accesses.Select(protocol.GetAccessSpecId).Where(id => !lease.AccessSpecIds.Contains(id)));
            }
            var toSuspend = new List<uint>();
            var confirmed = _resources.Confirmed;
            foreach (uint attachedId in lease.AccessSpecIds)
            {
                var attached = accesses.SingleOrDefault(item => protocol.GetAccessSpecId(item) == attachedId)
                    ?? throw new LlrpResourceConflictException(LlrpResourceConflictReason.MissingResource,
                        "A confirmed AccessSpec is missing.", accessSpecIds: [attachedId]);
                if (confirmed is null || !ReferenceEquals(confirmed.Identity, lease))
                {
                    throw new LlrpResourceConflictException(LlrpResourceConflictReason.AuthorityChanged,
                        "AccessSpec authority changed before tag access.", accessSpecIds: [attachedId]);
                }
                if (!confirmed.Graph.MatchesAccessDefinition(attached, protocol.Version, _registry))
                {
                    throw new LlrpResourceConflictException(LlrpResourceConflictReason.DefinitionChanged,
                        "A confirmed AccessSpec definition changed before tag access.", accessSpecIds: [attachedId]);
                }
                if (InventoryPlanGraph.AccessMetadata(attached).State != 0)
                {
                    // Re-enabling a caller-authored finite AccessSpec could reset its
                    // operation count. Reject instead of altering the caller's policy.
                    if (lease.IsCallerAuthored && !InventoryPlanGraph.IsContinuousAccess(attached))
                    {
                        throw new LlrpResourceConflictException(LlrpResourceConflictReason.FiniteAccessSpec,
                            "Plan tag access cannot suspend an enabled finite AccessSpec. Use an explicit AccessSpec sequence or stop the Plan first.",
                            [lease.RoSpecId], [attachedId]);
                    }
                    toSuspend.Add(attachedId);
                }
            }
            foreach (uint attachedId in toSuspend)
            {
                suspendedIds.Add(attachedId); // track even a lost DISABLE acknowledgement
                _state.MarkObservationStale();
                await _accessSpecService.DisableCoreAsync(attachedId, cancellationToken).ConfigureAwait(false);
            }

            var completion = new TaskCompletionSource<TagAccessSequenceResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable waiter = _reports.RegisterTagReportWaiter(report => report.AccessSpecId == accessSpecId, (report, types) =>
            {
                // Some readers omit ROSpecID. An explicit conflicting nonzero ID,
                // however, cannot identify the access execution we are waiting for.
                if (report.RoSpecId is uint reportedRoSpecId && reportedRoSpecId != 0 && reportedRoSpecId != roSpecId)
                {
                    return;
                }
                if (matcher.Match(report, types) is { } match)
                {
                    completion.TrySetResult(match with { Tag = TagTidProjector.Project(match.Tag, accessSpec) });
                }
            });

            async Task EnableDeferredTagAccessInventoryAsync()
            {
                InventoryDeployment currentLease = lease!;
                ResourceCoordinator.ConfirmedDeployment? confirmed = _resources.Confirmed;
                if (!ReferenceEquals(confirmed?.Identity, currentLease))
                {
                    throw new InvalidOperationException("No matching confirmed inventory definition.");
                }
                InventoryStartTriggerType startTrigger = confirmed!.Graph.StartTrigger;
                bool explicitStart = startTrigger == InventoryStartTriggerType.None;
                PendingInventoryStart? pending = null;
                try
                {
                    lock (_inventory.DeliveryGate)
                    {
                        if (!ReferenceEquals(AppliedInventory, currentLease))
                        {
                            throw new InvalidOperationException("Inventory authority changed before starting tag access inventory.");
                        }
                        pending = new PendingInventoryStart(currentLease.RoSpecId);
                        _pendingInventoryStart = pending;
                        _state.SetOperation(ReaderOperationState.Starting);
                        _state.MarkObservationStale();
                        if (!currentLease.IsCallerAuthored)
                        {
                            _state.SetResourceMode(ReaderResourceMode.HighLevelRunning);
                        }
                    }
                    try
                    {
                        await _resources.EnableAsync(currentLease.RoSpecId, currentLease.AccessSpecIds, explicitStart,
                            beforeStart: currentLease.IsCallerAuthored
                                ? () => _state.SetResourceMode(ReaderResourceMode.HighLevelRunning)
                                : null,
                            deployment: null, cancellationToken,
                            beforeStartAsync: async token =>
                            {
                                addAttempted = true;
                                await _accessSpecService.AddCoreAsync(accessSpec, token).ConfigureAwait(false);
                                added = true;
                                await _accessSpecService.EnableCoreAsync(accessSpecId, token).ConfigureAwait(false);
                            }).ConfigureAwait(false);
                    }
                    catch (Exception exception) when (
                        exception is not OperationCanceledException &&
                        exception is not LlrpSessionDisconnectedException &&
                        (!IsConnected || ConnectionState != ReaderConnectionState.Ready || _session.ConnectionCompletion.IsCompleted))
                    {
                        LlrpSessionTermination termination = await _session.ConnectionCompletion.ConfigureAwait(false);
                        throw termination.Error ?? new LlrpSessionDisconnectedException(ConnectionId,
                            "The reader disconnected during temporary tag access.");
                    }
                    bool published = false;
                    lock (_inventory.DeliveryGate)
                    {
                        if (ReferenceEquals(AppliedInventory, currentLease) &&
                            ReferenceEquals(_pendingInventoryStart, pending))
                        {
                            PublishStartedInventory(null, currentLease.IsCallerAuthored,
                                explicitStart ? InventoryRuntimeState.Running : InventoryRuntimeState.Enabled,
                                executionEnded: false, startTrigger);
                            _pendingInventoryStart = null;
                            published = true;
                        }
                    }
                    if (!published)
                    {
                        if (!IsConnected || ConnectionState != ReaderConnectionState.Ready ||
                            _session.ConnectionCompletion.IsCompleted)
                        {
                            LlrpSessionTermination termination = await _session.ConnectionCompletion.ConfigureAwait(false);
                            throw termination.Error ?? new LlrpSessionDisconnectedException(ConnectionId,
                                "The reader disconnected during temporary tag access.");
                        }
                        throw new InvalidOperationException("Resource authority changed during tag access start.");
                    }
                }
                finally
                {
                    ClearPendingStart(pending);
                }
            }

            _state.MarkObservationStale();
            if (deferredStart)
            {
                // Some readers, such as Zebra FX9600, only execute AccessSpecs that were
                // enabled before START_ROSPEC. Install the temporary AccessSpec between the
                // graph's enable steps and the ROSpec start.
                await EnableDeferredTagAccessInventoryAsync().ConfigureAwait(false);
            }
            else
            {
                addAttempted = true;
                await _accessSpecService.AddCoreAsync(accessSpec, cancellationToken).ConfigureAwait(false);
                added = true;
                await _accessSpecService.EnableCoreAsync(accessSpecId, cancellationToken).ConfigureAwait(false);
            }
            var connectionCompletion = _session.ConnectionCompletion;
            var completed = await Task.WhenAny(completion.Task, connectionCompletion)
                .WaitAsync(timeout ?? Options.RequestTimeout, cancellationToken).ConfigureAwait(false);
            if (ReferenceEquals(completed, connectionCompletion))
            {
                var termination = await connectionCompletion.ConfigureAwait(false);
                throw termination.Error ?? new LlrpSessionDisconnectedException(ConnectionId,
                    "The reader disconnected while waiting for a tag access report.");
            }
            return await completion.Task.ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            primaryFailure = exception;
            throw;
        }
        finally
        {
            if (lease is not null && IsConnected && ReferenceEquals(AppliedInventory, lease))
            {
                try
                {
                    // Cleanup must not inherit cancellation of the customer's operation.
                    // The operation gate prevents new-connection operations until this finishes.
                    if (added)
                    {
                        await _resources.RemoveTemporaryAccessAsync(lease, accessSpec, _registry, CancellationToken.None).ConfigureAwait(false);
                    }
                    if (addAttempted && !added)
                    {
                        // Absence permits ordinary inventory recovery. Presence does
                        // not establish ownership, even if the definition matches.
                        var remaining = await _accessSpecService.GetAllCoreAsync(CancellationToken.None).ConfigureAwait(false);
                        if (!ReferenceEquals(AppliedInventory, lease))
                        {
                            throw new InvalidOperationException("Inventory authority changed during tag access recovery.");
                        }
                        if (remaining.Any(item => protocol.GetAccessSpecId(item) == accessSpecId))
                        {
                            if (removeInventory || stopInventory)
                            {
                                await VerifyConfirmedDeploymentAsync(lease, requireDisabled: false, CancellationToken.None).ConfigureAwait(false);
                                // Stop the inventory we started, but retain definitions
                                // while the unacknowledged AccessSpec remains unresolved.
                                await _resources.DisableGraphAsync(lease, _registry, CancellationToken.None).ConfigureAwait(false);
                            }
                            throw new InvalidOperationException("Temporary AccessSpec ADD was not confirmed; inspect resources.");
                        }
                    }
                    InventoryRuntimeState? recoveryRuntime = null;
                    if (removeInventory || stopInventory || suspendedIds.Count != 0)
                    {
                        (recoveryRuntime, _) = await VerifyConfirmedDeploymentAsync(lease, requireDisabled: false, CancellationToken.None).ConfigureAwait(false);
                    }
                    if (removeInventory)
                    {
                        await _resources.RemoveGraphAsync(lease, _registry, CancellationToken.None).ConfigureAwait(false);
                        _resources.InvalidateDeployment();
                        ClearDesiredManagedState();
                        _state.Desired = previousDesired;
                        _state.SetRuntime(ReaderOperationState.Idle, ReaderResourceMode.Idle);
                    }
                    else if (stopInventory)
                    {
                        await _resources.DisableGraphAsync(lease, _registry, CancellationToken.None).ConfigureAwait(false);
                        _state.SetRuntime(ReaderOperationState.Idle, ReaderResourceMode.HighLevelConfigured);
                    }
                    else if (suspendedIds.Count != 0 &&
                        (recoveryRuntime == InventoryRuntimeState.Running ||
                         lease.IsCallerAuthored && recoveryRuntime == InventoryRuntimeState.Enabled))
                    {
                        foreach (uint id in suspendedIds)
                        {
                            await _resources.RestoreSuspendedAccessAsync(lease, id, _registry, CancellationToken.None).ConfigureAwait(false);
                        }
                    }
                    if (addAttempted || removeInventory || stopInventory || suspendedIds.Count != 0)
                    {
                        _state.MarkObservationStale();
                    }
                }
                catch (Exception cleanupFailure)
                {
                    MarkResourceObservationStale();
                    _logger.LogWarning(cleanupFailure, "Tag access resource cleanup was not confirmed.");
                    if (primaryFailure is null)
                    {
                        throw;
                    }
                }
            }
        }
    }

    private async Task<IReadOnlyList<ILlrpParameter>> PreflightTagAccessCapacityAsync(CancellationToken cancellationToken)
    {
        var accesses = await _accessSpecService.GetAllCoreAsync(cancellationToken).ConfigureAwait(false);
        EnsureCapacity("AccessSpec", Capabilities?.ResourceLimits.MaxNumAccessSpecs,
            (uint)accesses.Count, checked((uint)accesses.Count + 1u), ResourceTakeoverPolicy.PreserveForeign,
            "A temporary Tag Access AccessSpec is required; foreign and disabled resources still consume capacity.");
        return accesses;
    }
    private void EnsureTagAccessSequenceCapacity(int operationCount)
    {
        uint? limit = Capabilities?.ResourceLimits.MaxNumOpSpecsPerAccessSpec;
        if (limit.HasValue && (uint)operationCount > limit.Value)
        {
            throw new LlrpResourceCapacityException(
                "OpSpec",
                limit,
                0,
                checked((uint)operationCount),
                ResourceTakeoverPolicy.PreserveForeign,
                "The requested Tag Access sequence exceeds MaxNumOpSpecsPerAccessSpec.");
        }
    }

    /// <summary>Reads memory from matching Gen2 RFID tags.</summary>
    public Task<TagAccessResult> ReadTagMemoryAsync(
        ReadTagRequest request,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default) =>
        ExecuteTagAccessAsync(request, timeout, cancellationToken);

    /// <summary>Reads TID memory once from a matching Gen2 tag.</summary>
    /// <remarks>Uses the same temporary AccessSpec lifecycle and result contract as ReadTagMemoryAsync.
    /// The selection identifies eligible tags; a non-unique selection does not guarantee a particular tag.</remarks>
    public Task<TagAccessResult> ReadTidAsync(
        TagSelection selection,
        ushort words = 6,
        ushort wordPointer = 0,
        ushort antennaId = 0,
        string accessPassword = "00000000",
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default) =>
        ReadTagMemoryAsync(new ReadTagRequest
        {
            Selection = selection,
            MemoryBank = TagMemoryBank.Tid,
            WordCount = words,
            WordPointer = wordPointer,
            AntennaId = antennaId,
            AccessPassword = accessPassword,
        }, timeout, cancellationToken);

    /// <summary>Writes memory to matching Gen2 RFID tags.</summary>
    public Task<TagAccessResult> WriteTagMemoryAsync(
        WriteTagRequest request,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default) =>
        ExecuteTagAccessAsync(request, timeout, cancellationToken);

    /// <summary>Writes EPC payload words and adjusts the stored PC length when needed.</summary>
    /// <remarks>Requires a caller-selected unique tag. Reads PC before writing; preserves non-length bits,
    /// and leaves PC untouched for same-length writes. Supports 1-29 complete words conservatively for XPC
    /// compatibility. Read and write use separate access operations under one SDK gate, not an atomic RF
    /// transaction. A partial write or lost acknowledgement can leave the tag changed; inspect before retrying.
    /// Timeout applies to each access phase. No readback verification or automatic rollback is implied.</remarks>
    public async Task<TagAccessResult> WriteEpcAsync(
        TagSelection selection,
        string newEpc,
        ushort antennaId = 0,
        string accessPassword = "00000000",
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentException.ThrowIfNullOrWhiteSpace(newEpc);
        if (newEpc.Length % 4 != 0 || newEpc.Length > 29 * 4)
        {
            throw new ArgumentException("EPC must contain 1 to 29 complete hexadecimal words.", nameof(newEpc));
        }
        byte[] bytes = Convert.FromHexString(newEpc);
        var words = new ushort[bytes.Length / 2];
        for (int i = 0; i < words.Length; i++)
        {
            words[i] = System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(i * 2, 2));
        }

        // Freeze the selector across both operations; reject an unrestricted or negative selector.
        var target = selection with { Mask = selection.Mask.ToArray(), Data = selection.Data.ToArray() };
        int bits = target.BitLength == 0 ? target.Mask.Length * 8 : target.BitLength;
        if (!target.Match || bits <= 0 || bits > target.Mask.Length * 8 || bits > target.Data.Length * 8 ||
            !Enumerable.Range(0, bits).Any(i => (target.Mask.Span[i / 8] & (0x80 >> (i % 8))) != 0))
        {
            throw new ArgumentException("EPC writing requires an explicit positive tag selection with meaningful mask bits.", nameof(selection));
        }
        ValidateTagAccessTimeout(timeout);

        EnsureProtocolAvailable();
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var read = await ExecuteTagAccessGateHeldAsync([new ReadTagRequest
            {
                Selection = target, AntennaId = antennaId, AccessPassword = accessPassword,
                MemoryBank = TagMemoryBank.ElectronicProductCode, WordPointer = 1, WordCount = 1,
            }], sequence: false, timeout, cancellationToken).ConfigureAwait(false);
            var pcResult = read.Operations.Single(static op => op.OpSpecID == 1);
            if (!pcResult.Success || pcResult.ReadData.Count != 1)
            {
                return new TagAccessResult(read.Tag, pcResult with
                {
                    Success = false,
                    Error = "PC read failed; EPC write was not attempted. " + pcResult.Error,
                });
            }

            ushort pc = pcResult.ReadData[0];
            int oldLength = pc >> 11;
            ushort pointer = 2;
            IReadOnlyList<ushort> payload = words;
            if (oldLength != words.Length)
            {
                pointer = 1;
                payload = [(ushort)((pc & 0x07ff) | (words.Length << 11)), .. words];
            }
            cancellationToken.ThrowIfCancellationRequested();
            var written = await ExecuteTagAccessGateHeldAsync([new WriteTagRequest
            {
                Selection = target, AntennaId = antennaId, AccessPassword = accessPassword,
                MemoryBank = TagMemoryBank.ElectronicProductCode, WordPointer = pointer, WriteData = payload,
            }], sequence: false, timeout, cancellationToken).ConfigureAwait(false);
            var result = written.Operations.Single(static op => op.OpSpecID == 1);
            if (result.Success && result.WordsWritten != payload.Count)
            {
                result = result with { Success = false, Error = "EPC write reported an incomplete word count; inspect the tag before retrying." };
            }
            return new TagAccessResult(written.Tag, result);
        }
        finally
        {
            _connection.OperationGate.Release();
        }
    }

    /// <summary>Locks memory or passwords on matching Gen2 RFID tags.</summary>
    public Task<TagAccessResult> LockTagMemoryAsync(
        LockTagRequest request,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default) =>
        ExecuteTagAccessAsync(request, timeout, cancellationToken);

    /// <summary>Kills matching Gen2 RFID tags.</summary>
    public Task<TagAccessResult> KillTagAsync(
        KillTagRequest request,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default) =>
        ExecuteTagAccessAsync(request, timeout, cancellationToken);

    /// <summary>Erases memory blocks on matching Gen2 RFID tags.</summary>
    public Task<TagAccessResult> BlockEraseTagMemoryAsync(
        BlockEraseTagRequest request,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default) =>
        ExecuteTagAccessAsync(request, timeout, cancellationToken);

    private uint NextManagedAccessSpecId()
    {
        int value = Interlocked.Increment(ref _nextManagedAccessSpecId);
        return value > 0 ? (uint)value : (uint)Interlocked.Exchange(ref _nextManagedAccessSpecId, 24001);
    }

    internal async Task<TResponse> TransactAsync<TResponse>(
        ILlrpMessage request,
        TimeSpan? timeout,
        CancellationToken cancellationToken)
        where TResponse : class, ILlrpMessage
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureProtocolAvailable();

        return await TransactSessionAsync<TResponse>(request, timeout, cancellationToken)
            .ConfigureAwait(false);
    }

    internal Task<TResponse> TransactSessionAsync<TResponse>(
        ILlrpMessage request,
        TimeSpan? timeout,
        CancellationToken cancellationToken,
        LlrpResponseMatcher? responseMatcher = null,
        LlrpProtocolVersion? protocolVersion = null)
        where TResponse : class, ILlrpMessage =>
        _protocolAccess.TransactSessionAsync<TResponse>(request, timeout, cancellationToken, responseMatcher, protocolVersion);

    internal Task<TResponse> TransactDuringInitializationAsync<TResponse>(
        ILlrpMessage request,
        CancellationToken cancellationToken,
        LlrpResponseMatcher? responseMatcher = null)
        where TResponse : class, ILlrpMessage
    {
        return TransactSessionAsync<TResponse>(
            request,
            Options.RequestTimeout,
            cancellationToken,
            responseMatcher);
    }

    private async Task<TResponse> TransactDuringExtensionInitializationAsync<TResponse>(
        ILlrpMessage request,
        TimeSpan? timeout,
        CancellationToken cancellationToken)
        where TResponse : class, ILlrpMessage
    {
        ArgumentNullException.ThrowIfNull(request);
        ThrowIfDisposed();
        if (ConnectionState != ReaderConnectionState.Initializing)
        {
            throw new InvalidOperationException("Extension initialization can only occur during reader connection initialization.");
        }
        if (!_session.IsConnected)
        {
            throw new InvalidOperationException("The LLRP session is disconnected.");
        }

        return await TransactSessionAsync<TResponse>(request, timeout, cancellationToken).ConfigureAwait(false);
    }

    internal async Task SendAsync<TMessage>(
        TMessage message,
        CancellationToken cancellationToken)
        where TMessage : ILlrpMessage
    {
        ArgumentNullException.ThrowIfNull(message);
        EnsureProtocolAvailable();

        await _protocolAccess.SendSessionAsync(message, cancellationToken).ConfigureAwait(false);
    }

    private void StartPump()
    {
        if (_pumpTask is not null)
        {
            throw new InvalidOperationException("The LLRP unsolicited-message pump is already running.");
        }

        var cancellation = new CancellationTokenSource();
        _pumpCancellation = cancellation;
        _pumpTask = PumpAsync(cancellation, _session.ConnectionCompletion);
    }

    private async Task StopPumpAsync()
    {
        await StopKeepaliveMonitorAsync().ConfigureAwait(false);
        CancellationTokenSource? cancellation = _pumpCancellation;
        Task? pumpTask = _pumpTask;
        _pumpCancellation = null;
        _pumpTask = null;

        if (cancellation is null)
        {
            return;
        }

        cancellation.Cancel();
        if (pumpTask is not null)
        {
            await pumpTask.ConfigureAwait(false);
        }

        cancellation.Dispose();
    }

    internal async Task DeleteAllRoSpecsAsync(
        ResourceTakeoverPolicy takeoverPolicy,
        CancellationToken cancellationToken)
    {
        if (takeoverPolicy != ResourceTakeoverPolicy.ReplaceAll)
        {
            throw new ArgumentException(
                "Deleting all ROSpecs requires ResourceTakeoverPolicy.ReplaceAll.",
                nameof(takeoverPolicy));
        }

        EnsureProtocolAvailable();
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await DeleteAllRoSpecsCoreAsync(cancellationToken).ConfigureAwait(false);
            MarkResourceObservationStale();
        }
        finally
        {
            _connection.OperationGate.Release();
        }
    }

    internal async Task DeleteAllAccessSpecsAsync(
        ResourceTakeoverPolicy takeoverPolicy,
        CancellationToken cancellationToken)
    {
        if (takeoverPolicy != ResourceTakeoverPolicy.ReplaceAll)
        {
            throw new ArgumentException(
                "Deleting all AccessSpecs requires ResourceTakeoverPolicy.ReplaceAll.",
                nameof(takeoverPolicy));
        }

        EnsureProtocolAvailable();
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await DeleteAllAccessSpecsCoreAsync(cancellationToken).ConfigureAwait(false);
            MarkResourceObservationStale();
        }
        finally
        {
            _connection.OperationGate.Release();
        }
    }

    private async Task DeleteAllStandardResourcesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await DeleteAllAccessSpecsCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (LlrpReaderOperationException exception) when (IsNoResourceError(exception))
        {
        }

        try
        {
            await DeleteAllRoSpecsCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (LlrpReaderOperationException exception) when (IsNoResourceError(exception))
        {
        }
    }

    private async Task DeleteAllRoSpecsCoreAsync(CancellationToken cancellationToken)
    {
        try
        {
            await GetProtocolAdapter().DeleteRoSpecAsync(this, _messageIds.Next(), 0, cancellationToken).ConfigureAwait(false);
        }
        catch (LlrpReaderOperationException exception) when (IsNoResourceError(exception))
        {
        }
    }

    private async Task DeleteAllAccessSpecsCoreAsync(CancellationToken cancellationToken)
    {
        try
        {
            await GetProtocolAdapter().DeleteAccessSpecAsync(this, _messageIds.Next(), 0, cancellationToken).ConfigureAwait(false);
        }
        catch (LlrpReaderOperationException exception) when (IsNoResourceError(exception))
        {
        }
    }

    private static bool IsNoResourceError(LlrpReaderOperationException exception)
    {
        bool descriptionIndicatesMissingResource =
            exception.ErrorDescription.Contains("does not exist", StringComparison.OrdinalIgnoreCase) ||
            exception.ErrorDescription.Contains("not found", StringComparison.OrdinalIgnoreCase) ||
            exception.ErrorDescription.Contains("not exist", StringComparison.OrdinalIgnoreCase);

        // LLRP 1.0.1 devices commonly use M_ParameterError (100) for a missing
        // resource. Zebra returns P_UnknownParameter (207) with "*ID Not Found"
        // for the same idempotent delete operation.
        return descriptionIndicatesMissingResource && (exception.StatusCode == 100 || exception.StatusCode == 207);
    }

    private void StartKeepaliveMonitor()
    {
        if (Options.KeepaliveTimeout is not { } timeout)
        {
            return;
        }

        if (_keepaliveMonitorTask is not null)
        {
            throw new InvalidOperationException("The LLRP keepalive monitor is already running.");
        }

        Volatile.Write(ref _lastKeepaliveUtcTicks, DateTimeOffset.UtcNow.UtcTicks);
        Volatile.Write(ref _keepaliveTimeoutSignaled, 0);
        var cancellation = new CancellationTokenSource();
        _keepaliveMonitorCancellation = cancellation;
        _keepaliveMonitorTask = MonitorKeepaliveAsync(cancellation, timeout);
    }

    private async Task StopKeepaliveMonitorAsync()
    {
        CancellationTokenSource? cancellation = _keepaliveMonitorCancellation;
        Task? monitorTask = _keepaliveMonitorTask;
        _keepaliveMonitorCancellation = null;
        _keepaliveMonitorTask = null;
        if (cancellation is null)
        {
            return;
        }

        cancellation.Cancel();
        if (monitorTask is not null)
        {
            try
            {
                await monitorTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                // Expected during explicit lifecycle shutdown.
            }
        }
        cancellation.Dispose();
    }

    private async Task MonitorKeepaliveAsync(CancellationTokenSource cancellation, TimeSpan timeout)
    {
        TimeSpan interval = TimeSpan.FromMilliseconds(Math.Clamp(timeout.TotalMilliseconds / 4d, 50d, 1000d));
        using var timer = new PeriodicTimer(interval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellation.Token).ConfigureAwait(false))
            {
                long ticks = Volatile.Read(ref _lastKeepaliveUtcTicks);
                var lastReceivedAt = new DateTimeOffset(ticks, TimeSpan.Zero);
                if (DateTimeOffset.UtcNow - lastReceivedAt < timeout ||
                    Interlocked.CompareExchange(ref _keepaliveTimeoutSignaled, 1, 0) != 0)
                {
                    continue;
                }

                PublishKeepaliveTimedOut(timeout, lastReceivedAt);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // Explicit lifecycle shutdown.
        }
    }

    private async Task PumpAsync(
        CancellationTokenSource cancellation,
        Task<LlrpSessionTermination> connectionCompletion)
    {
        CancellationToken cancellationToken = cancellation.Token;
        Exception? failure = null;
        try
        {
            Task<bool> pendingAvailability = _session.UnsolicitedFrames
                .WaitToReadAsync(cancellationToken)
                .AsTask();

            while (true)
            {
                Task completed = await Task
                    .WhenAny(connectionCompletion, pendingAvailability)
                    .ConfigureAwait(false);
                if (ReferenceEquals(completed, connectionCompletion))
                {
                    LlrpSessionTermination termination = await connectionCompletion.ConfigureAwait(false);
                    if (cancellationToken.IsCancellationRequested || termination.WasRequested)
                    {
                        return;
                    }

                    throw termination.Error ?? new LlrpReaderConnectionException(
                        ConnectionId,
                        $"LLRP reader session {ConnectionId} stopped without reporting a cause.");
                }

                if (!await pendingAvailability.ConfigureAwait(false))
                {
                    throw new LlrpReaderConnectionException(
                        ConnectionId,
                        $"LLRP reader session {ConnectionId} ended its unsolicited-frame stream unexpectedly.");
                }

                while (_session.UnsolicitedFrames.TryRead(out ReadOnlyMemory<byte> frame))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ILlrpMessage message = _registry.DecodeMessage(frame.Span);
                    if (LlrpProtocolMessageFactory.IsKeepalive(message))
                    {
                        PublishKeepaliveReceived();
                        ILlrpMessage acknowledgementMessage = LlrpProtocolMessageFactory.CreateKeepaliveAck(
                            NegotiatedVersion,
                            message.MessageId);
                        byte[] acknowledgement = _registry.EncodeMessage(
                            NegotiatedVersion,
                            acknowledgementMessage);
                        await _session
                            .SendFrameAsync(acknowledgement, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    else if (LlrpProtocolMessageFactory.IsCloseConnection(message))
                    {
                        _connection.DeviceInitiatedClose = true;
                        await SendCloseConnectionAcknowledgmentAsync(message.MessageId, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    foreach (ReaderEventProjection projection in ReaderEventProjector.Project(message))
                    {
                        HandleEventProjection(projection);
                    }

                    foreach (TranslatedTagReport translatedReport in GetProtocolAdapter().TranslateTagReports(message))
                    {
                        TagReport tagReport = ApplyTagReportContributors(translatedReport);
                        _reports.Publish(tagReport, translatedReport.AccessResultTypes);
                    }

                    _messages.Writer.TryWrite(message);
                }

                pendingAvailability = _session.UnsolicitedFrames
                    .WaitToReadAsync(cancellationToken)
                    .AsTask();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Explicit disconnect or disposal owns the lifecycle transition.
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            // A concurrent disconnect can close the session while an ACK or health check is in progress.
        }
        catch (Exception exception)
        {
            failure = exception;
            _logger.LogError(
                exception,
                "LLRP reader message pump failed for connection {ConnectionId}",
                ConnectionId);
        }

        if (failure is not null)
        {
            await HandlePumpFailureAsync(cancellation, failure).ConfigureAwait(false);
        }
    }

    private async Task HandlePumpFailureAsync(
        CancellationTokenSource cancellation,
        Exception failure)
    {
        var transitions = new List<StateTransition>();
        bool scheduleAutomaticReconnect = false;
        try
        {
            await _connection.LifecycleGate.WaitAsync(cancellation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            return;
        }

        try
        {
            if (!ReferenceEquals(_pumpCancellation, cancellation) ||
                ConnectionState is ReaderConnectionState.Disconnecting or ReaderConnectionState.Disconnected)
            {
                return;
            }

            _pumpCancellation = null;
            _pumpTask = null;
            await StopKeepaliveMonitorAsync().ConfigureAwait(false);
            InvalidateMetadata();
            AddTransition(
                transitions,
                ReaderConnectionState.Faulted,
                failure,
                _connection.DeviceInitiatedClose);
            scheduleAutomaticReconnect = Options.AutomaticReconnect is not null;
            try
            {
                await _session.DisconnectAsync().ConfigureAwait(false);
            }
            catch (Exception disconnectFailure)
            {
                _logger.LogWarning(
                    disconnectFailure,
                    "Failed to close LLRP session {ConnectionId} after its reader message pump stopped",
                    ConnectionId);
            }
            await DrainOperationsAndResetAsync().ConfigureAwait(false);
        }
        finally
        {
            _connection.LifecycleGate.Release();
            cancellation.Dispose();
            PublishTransitions(transitions);
            if (transitions.Count != 0)
            {
                PublishError(failure);
            }
        }

        if (scheduleAutomaticReconnect)
        {
            StartAutomaticReconnect();
        }
    }

    private async Task SendCloseConnectionAcknowledgmentAsync(
        uint messageId,
        CancellationToken cancellationToken)
    {
        ILlrpMessage responseMessage = LlrpProtocolMessageFactory.CreateCloseConnectionResponse(
            NegotiatedVersion,
            messageId);
        try
        {
            await _protocolAccess.SendSessionAsync(responseMessage, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Best-effort acknowledgment: the reader may close the TCP connection immediately after sending
            // CLOSE_CONNECTION, so a failed reply must not surface as an additional pump failure.
            _logger.LogDebug(
                exception,
                "Failed to acknowledge a reader-initiated CLOSE_CONNECTION for connection {ConnectionId}",
                ConnectionId);
        }
    }

    private void StartAutomaticReconnect()
    {
        LlrpAutomaticReconnectOptions? options = Options.AutomaticReconnect;
        if (options is null)
        {
            return;
        }

        lock (_automaticReconnectGate)
        {
            if (Volatile.Read(ref _disposed) != 0 || ConnectionState != ReaderConnectionState.Faulted)
            {
                return;
            }

            if (_automaticReconnectTask is not null)
            {
                _automaticReconnectRestartRequested = true;
                return;
            }

            _automaticReconnectRestartRequested = false;
            var cancellation = new CancellationTokenSource();
            _automaticReconnectCancellation = cancellation;
            // Sub-millisecond delays and failed connects can complete synchronously.
            // Run cleanup on a separate turn so it must acquire this gate after registration.
            _automaticReconnectTask = Task.Run(() => RunAutomaticReconnectAsync(cancellation, options));
        }
    }

    private async Task RunAutomaticReconnectAsync(
        CancellationTokenSource cancellation,
        LlrpAutomaticReconnectOptions options)
    {
        try
        {
            try
            {
                for (int attempt = 1; attempt <= options.MaximumAttempts; attempt++)
                {
                    await Task.Delay(options.GetDelay(attempt), cancellation.Token).ConfigureAwait(false);
                    if (ConnectionState != ReaderConnectionState.Faulted)
                    {
                        return;
                    }

                    try
                    {
                        await ReconnectAsync(cancellation.Token, cancelAutomaticReconnect: false).ConfigureAwait(false);
                        _logger.LogInformation(
                            "LLRP reader session {ConnectionId} reconnected automatically on attempt {Attempt}",
                            ConnectionId,
                            attempt);
                        return;
                    }
                    catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                    {
                        return;
                    }
                    catch (Exception exception)
                    {
                        _logger.LogWarning(
                            exception,
                            "Automatic reconnect attempt {Attempt} of {MaximumAttempts} failed for LLRP reader {ConnectionId}",
                            attempt,
                            options.MaximumAttempts,
                            ConnectionId);
                    }
                }

                _logger.LogError(
                    "Automatic reconnect exhausted {MaximumAttempts} attempts for LLRP reader {ConnectionId}",
                    options.MaximumAttempts,
                    ConnectionId);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
            }
        }
        finally
        {
            bool restart;
            lock (_automaticReconnectGate)
            {
                bool ownsRegistration = ReferenceEquals(_automaticReconnectCancellation, cancellation);
                if (ownsRegistration)
                {
                    _automaticReconnectCancellation = null;
                    _automaticReconnectTask = null;
                }

                restart = ownsRegistration &&
                    _automaticReconnectRestartRequested &&
                    Volatile.Read(ref _disposed) == 0 &&
                    ConnectionState == ReaderConnectionState.Faulted &&
                    Options.AutomaticReconnect is not null;
                if (ownsRegistration)
                {
                    _automaticReconnectRestartRequested = false;
                }
            }

            cancellation.Dispose();
            if (restart)
            {
                StartAutomaticReconnect();
            }
        }
    }

    private async Task CancelAutomaticReconnectAsync()
    {
        while (true)
        {
            Task? task;
            lock (_automaticReconnectGate)
            {
                _automaticReconnectRestartRequested = false;
                _automaticReconnectCancellation?.Cancel();
                task = _automaticReconnectTask;
            }

            if (task is null)
            {
                return;
            }

            try
            {
                await task.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    exception,
                    "Automatic reconnect stopped with an error for LLRP reader {ConnectionId}",
                    ConnectionId);
            }
        }
    }

    private async Task TryDisconnectAfterFailureAsync()
    {
        try
        {
            await _session.DisconnectAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                exception,
                "Failed to clean up LLRP session {ConnectionId} after a connection attempt failed",
                ConnectionId);
        }
    }

    private ILlrpProtocolAdapter GetProtocolAdapter() => Volatile.Read(ref _protocolAdapter);

    internal void SelectProtocolAdapter(LlrpProtocolVersion version)
    {
        if (!_protocolAdapters.TryGetValue(version, out ILlrpProtocolAdapter? adapter))
        {
            throw new NotSupportedException($"No SDK protocol adapter is available for LLRP {version}.");
        }

        Volatile.Write(ref _protocolAdapter, adapter);
    }

    internal uint NextMessageId() => _messageIds.Next();

    private async Task InitializeReaderAsync(CancellationToken cancellationToken)
    {
        try
        {
            ILlrpProtocolAdapter adapter = GetProtocolAdapter();

            // Phase 1: Fetch lightweight identity
            ReaderIdentity identity = await adapter
                .FetchIdentityAsync(this, _messageIds.Next(), cancellationToken)
                .ConfigureAwait(false);

            // Match and activate extensions based on the identity
            ActivateReaderExtensions(identity);

            // Phase 2: Execute active extension initializers
            foreach (IReaderExtension extension in Extensions)
            {
                var extensionConnection = new ExtensionConnection(this, cancellationToken);
                try
                {
                    using var callbackScope = _connection.EnterExtensionCallback();
                    await extension.InitializeConnectionAsync(extensionConnection, cancellationToken)
                        .ConfigureAwait(false);
                }
                finally
                {
                    await extensionConnection.CloseAsync().ConfigureAwait(false);
                }
            }

            // Phase 3: Fetch all capabilities (which will now contain custom extension parameters if enabled)
            ReaderCapabilities capabilities = await adapter
                .FetchCapabilitiesAsync(this, _messageIds.Next(), cancellationToken)
                .ConfigureAwait(false);

            Volatile.Write(ref _metadata, new ReaderMetadataSnapshot(identity, capabilities));
        }
        catch (LlrpProtocolException exception)
        {
            throw new LlrpReaderInitializationException(
                "The GET_READER_CAPABILITIES response could not be decoded into a valid " +
                $"LLRP {NegotiatedVersion} capability model.",
                exception);
        }
    }

    private void InvalidateMetadata()
    {
        Volatile.Write(ref _metadata, null);
        _extensions.Replace([]);
    }

    private void ActivateReaderExtensions(ReaderIdentity identity)
    {
        using var callbackScope = _connection.EnterExtensionCallback();
        ArgumentNullException.ThrowIfNull(identity);
        var context = new ReaderExtensionMatchContext(
            identity.ManufacturerId,
            identity.ModelId,
            identity.FirmwareVersion,
            NegotiatedVersion);
        IReaderExtension[] activated = Options.ReaderExtensions
            .Where(extension => extension.Matches(context))
            .ToArray();

        foreach (IGrouping<string, IReaderExtension> group in activated
            .Where(static extension => !string.IsNullOrWhiteSpace(extension.MutualExclusionGroup))
            .GroupBy(static extension => extension.MutualExclusionGroup!, StringComparer.Ordinal))
        {
            if (group.Count() > 1)
            {
                throw new InvalidOperationException(
                    $"Reader extensions '{string.Join("', '", group.Select(static extension => extension.Id))}' " +
                    $"all match mutual-exclusion group '{group.Key}'.");
            }
        }

        _extensions.Replace(activated);
    }

    internal async Task<TResponse> TransactInternalReadAsync<TResponse>(
        ILlrpMessage request, TimeSpan? timeout, CancellationToken cancellationToken)
        where TResponse : class, ILlrpMessage
    {
        EnsureInternalReadAvailable();
        return await TransactSessionAsync<TResponse>(request, timeout, cancellationToken).ConfigureAwait(false);
    }

    private void EnsureInternalReadAvailable()
    {
        ThrowIfDisposed();
        if (!_session.IsConnected ||
            ConnectionState is not (ReaderConnectionState.Initializing or ReaderConnectionState.Ready))
        {
            throw new InvalidOperationException("The reader is not available for an internal initialization read.");
        }
    }

    private void EnsureProtocolAvailable()
    {
        _connection.ThrowIfExtensionCallback();
        ThrowIfDisposed();
        if (!IsConnected)
        {
            throw new InvalidOperationException(
                $"The LLRP reader is not ready for protocol operations; current state is {ConnectionState}.");
        }
    }

    // The lifecycle owner holds OperationGate for the entire initialization.
    // This narrower scope expires at the end of each individual extension callback.
    private sealed class ExtensionConnection(LlrpReader reader, CancellationToken initializationToken) : IReaderConnection
    {
        private readonly object gate = new();
        private readonly CancellationTokenSource lifetime =
            CancellationTokenSource.CreateLinkedTokenSource(initializationToken);
        private readonly TaskCompletionSource drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool closed;
        private int activeTransactions;

        public async Task<TResponse> TransactAsync<TResponse>(
            ILlrpMessage request,
            TimeSpan? timeout = null,
            CancellationToken cancellationToken = default)
            where TResponse : class, ILlrpMessage
        {
            lock (gate)
            {
                EnsureOpen();
                activeTransactions++;
            }
            try
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, cancellationToken);
                linked.Token.ThrowIfCancellationRequested();
                return await reader.TransactDuringExtensionInitializationAsync<TResponse>(request, timeout, linked.Token)
                    .ConfigureAwait(false);
            }
            finally
            {
                lock (gate)
                {
                    activeTransactions--;
                    if (closed && activeTransactions == 0)
                    {
                        drained.TrySetResult();
                    }
                }
            }
        }

        public uint NextMessageId()
        {
            lock (gate)
            {
                EnsureOpen();
                return reader.NextMessageId();
            }
        }

        private void EnsureOpen()
        {
            if (closed)
            {
                throw new InvalidOperationException("This extension initialization connection has expired.");
            }
            lifetime.Token.ThrowIfCancellationRequested();
        }

        internal async Task CloseAsync()
        {
            lock (gate)
            {
                closed = true;
                if (activeTransactions == 0)
                {
                    drained.TrySetResult();
                }
            }
            // No new requests may enter; do not allow abandoned transactions to
            // overlap the next initializer or capability query.
            try
            {
                await lifetime.CancelAsync().ConfigureAwait(false);
            }
            finally
            {
                await drained.Task.ConfigureAwait(false);
                lifetime.Dispose();
            }
        }
    }

    private static void ValidateTakeoverPolicy(ResourceTakeoverPolicy takeoverPolicy)
    {
        if (takeoverPolicy is not ResourceTakeoverPolicy.PreserveForeign and not ResourceTakeoverPolicy.ReplaceAll)
        {
            throw new ArgumentOutOfRangeException(nameof(takeoverPolicy), takeoverPolicy, "Unknown resource takeover policy.");
        }
    }

    private void MarkResourceObservationStale()
    {
        _resources.InvalidateDeployment();
        CompleteActiveInventorySession();
        _state.SetRuntime(ReaderOperationState.Idle, ReaderResourceMode.StateUnknown);
        _state.MarkObservationStale();

    }

    /// <summary>Re-queries all reader capabilities and replaces the initialized capability snapshot.</summary>
    public async Task<ReaderCapabilities> RefreshCapabilitiesAsync(CancellationToken cancellationToken = default)
    {
        EnsureProtocolAvailable();
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ReaderCapabilities capabilities = await GetProtocolAdapter()
                .FetchCapabilitiesAsync(this, _messageIds.Next(), cancellationToken)
                .ConfigureAwait(false);
            ReaderMetadataSnapshot metadata = Volatile.Read(ref _metadata) ?? throw new InvalidOperationException(
                "Reader metadata is unavailable. Connect the reader first.");
            Volatile.Write(ref _metadata, new ReaderMetadataSnapshot(metadata.Identity, capabilities));
            return capabilities;
        }
        finally
        {
            _connection.OperationGate.Release();
        }
    }

    private void PrepareForManagedTakeover()
    {
        EnsureNoPlanLifecycle();
        CompleteActiveInventorySession();
        _state.SetRuntime(ReaderOperationState.Idle, ReaderResourceMode.StateUnknown);
        _state.MarkObservationStale();

    }

    // Compilation and transmission share the same connection admission.
    // A compile failure never starts a resource mutation.
    internal async Task AddDefaultRoSpecAsync(uint roSpecId, InventorySettings settings, CancellationToken cancellationToken)
    {
        EnsureProtocolAvailable();
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureProtocolAvailable();
            cancellationToken.ThrowIfCancellationRequested();
            var roSpec = _compiler.CompileRoSpec(settings, roSpecId);
            EnsureProtocolAvailable();
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await _roSpecService.AddCoreAsync(roSpec, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                MarkResourceObservationStale();
            }
        }
        finally
        {
            _connection.OperationGate.Release();
        }
    }

    internal async Task ExecuteExpertResourceOperationAsync(Func<Task> operation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);

        EnsureProtocolAvailable();
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureProtocolAvailable();
            try
            {
                await operation().ConfigureAwait(false);
            }
            finally
            {
                // A request may have reached the device even when its response is lost.
                // Public expert writes never inherit internal resource authority.
                MarkResourceObservationStale();
            }
        }
        finally
        {
            _connection.OperationGate.Release();
        }
    }

    internal async Task<IReadOnlyList<ILlrpParameter>> ExecuteExpertResourceQueryAsync(
        Func<Task<IReadOnlyList<ILlrpParameter>>> operation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);

        EnsureProtocolAvailable();
        await _connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureProtocolAvailable();
            return await operation().ConfigureAwait(false);
        }
        finally
        {
            _connection.OperationGate.Release();
        }
    }

    private void CompleteActiveInventorySession() => _inventory.CompleteCurrent();

    private void SetDesiredInventorySettings(InventorySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        EnsureNoPlanLifecycle();

        ReaderSettings? desired = _state.Desired;
        _state.Desired = new ReaderSettings
        {
            Configuration = desired?.Configuration ?? new ReaderConfiguration(),
            Inventory = settings,
            Extensions = desired?.Extensions ?? new Dictionary<string, object?>(),
        };
    }

    private void ClearDesiredManagedState()
    {
        ReaderSettings? desired = _state.Desired;
        _state.Desired = desired is null ? null : desired with { Inventory = null };
        _state.SetOperation(ReaderOperationState.Idle);
    }

    // Lifecycle gate is held; the old transport/pump must already be stopped.
    private async Task DrainOperationsAndResetAsync()
    {
        await _connection.OperationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            ResetConnectionResourceState();
        }
        finally
        {
            _connection.OperationGate.Release();
        }
    }

    private void ResetConnectionResourceState()
    {
        while (_messages.Reader.TryRead(out _)) { }
        lock (_inventory.DeliveryGate)
        {
            _pendingInventoryStart = null;
            _resources.ResetConnectionAuthority();
            _reports.ResetConnection();
            _events.ResetConnection();
            CompleteActiveInventorySession();
            _state.ResetObservation();
            _state.SetRuntime(ReaderOperationState.Idle, ReaderResourceMode.Idle);
        }
    }

    // Caller owns OperationGate. Only an invalidated read pair is retried;
    // protocol failures, cancellation and connection loss propagate immediately.
    private async Task<ReaderResourceSnapshot> ObserveResourcesCoreAsync(
        bool reconcileRuntime, CancellationToken cancellationToken, bool initializing = false, InventorySession? attachedStart = null)
    {
        const int maxAttempts = 3;
        for (int attempt = 0; attempt < maxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (initializing)
            {
                EnsureInternalReadAvailable();
            }
            else
            {
                EnsureProtocolAvailable();
            }
            long generation = _state.BeginObservation();
            var roSpecs = await _roSpecService.GetAllCoreAsync(cancellationToken).ConfigureAwait(false);
            var accessSpecs = await _accessSpecService.GetAllCoreAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (initializing)
            {
                EnsureInternalReadAvailable();
            }
            else
            {
                EnsureProtocolAvailable();
            }
            var snapshot = TryStoreResourceSnapshot(roSpecs, accessSpecs, generation, reconcileRuntime, attachedStart);
            if (snapshot is not null)
            {
                return snapshot;
            }
        }

        throw new InvalidOperationException("Resource observation was invalidated on all three attempts.");
    }

    private ReaderResourceSnapshot? TryStoreResourceSnapshot(
        IReadOnlyList<ILlrpParameter> roSpecs,
        IReadOnlyList<ILlrpParameter> accessSpecs,
        long observationGeneration,
        bool reconcileRuntime,
        InventorySession? attachedStart)
    {
        // Event processing uses the same gate. A newer event cannot be overwritten
        // between observation publication and its runtime reconciliation.
        lock (_inventory.DeliveryGate)
        {
            var claim = _resources.Confirmed;
            var adapter = GetProtocolAdapter();
            bool matches = claim is not null &&
                _resources.MatchesObservedDefinition(claim, roSpecs, accessSpecs, _registry);

            bool hasForeign = !matches
                ? roSpecs.Count != 0 || accessSpecs.Count != 0
                : roSpecs.Any(item => adapter.GetRoSpecId(item) != claim!.Identity.RoSpecId) ||
                    accessSpecs.Any(item => !claim!.Identity.AccessSpecIds.Contains(adapter.GetAccessSpecId(item)));
            InventoryRuntimeState? managedRoState = null;
            var managedAccessStates = new Dictionary<uint, bool>();
            if (matches)
            {
                var ro = roSpecs.Single(item => adapter.GetRoSpecId(item) == claim!.Identity.RoSpecId);
                managedRoState = adapter.GetRoSpecRuntimeState(ro);
                foreach (uint accessId in claim!.Identity.AccessSpecIds)
                {
                    var access = accessSpecs.Single(item => adapter.GetAccessSpecId(item) == accessId);
                    managedAccessStates.Add(accessId, InventoryPlanGraph.AccessMetadata(access).State != 0);
                }
            }
            var snapshot = new ReaderResourceSnapshot(
                Array.AsReadOnly(roSpecs.ToArray()),
                Array.AsReadOnly(accessSpecs.ToArray()),
                matches,
                hasForeign,
                DateTimeOffset.UtcNow)
            {
                ManagedRoSpecState = managedRoState,
                ManagedAccessSpecStates = new System.Collections.ObjectModel.ReadOnlyDictionary<uint, bool>(managedAccessStates),
            };
            if (!_state.TryPublishObservation(observationGeneration, snapshot))
            {
                return null;
            }
            if (matches && _inventory.Active is { OwnsResource: true } managed)
            {
                managed.HasOtherRoSpecs = roSpecs.Count > 1;
            }

            // Loss of authority is not loss of the observation: the returned wire
            // graph is still useful evidence of a foreign or missing definition.
            if (claim is not null && !matches && _resources.TryInvalidateConfirmed(claim))
            {
                if (_inventory.Active is not { OwnsResource: false })
                {
                    CompleteActiveInventorySession();
                    _state.SetRuntime(ReaderOperationState.Idle, ReaderResourceMode.StateUnknown);
                }
            }

            if (attachedStart is not null)
            {
                // A START acknowledgement or a later readback must not resurrect
                // a handle already ended by an execution notification.
                if (_inventory.IsCurrent(attachedStart))
                {
                    var ro = roSpecs.SingleOrDefault(item => adapter.GetRoSpecId(item) == attachedStart.RoSpecId);
                    ReconcileAttachedRun(attachedStart, ro);
                }
            }
            else if (reconcileRuntime)
            {
                if (_inventory.Active is { OwnsResource: false } attached)
                {
                    // An attached session controls a run, not the foreign definition.
                    // Missing or inactive resources no longer have a running session.
                    var ro = roSpecs.SingleOrDefault(item => adapter.GetRoSpecId(item) == attached.RoSpecId);
                    ReconcileAttachedRun(attached, ro);
                }
                else if (matches && claim is not null && ReferenceEquals(_resources.Confirmed, claim) &&
                    ResourceMode != ReaderResourceMode.AttachedInventory)
                {
                    var ro = roSpecs.Single(item => adapter.GetRoSpecId(item) == claim.Identity.RoSpecId);
                    var state = adapter.GetRoSpecRuntimeState(ro);
                    var session = _inventory.Active;
                    bool callerAuthored = claim.Identity.IsCallerAuthored;
                    if (session is null || session.RoSpecId == claim.Identity.RoSpecId)
                    {
                        // A Plan retains its cleanup handle even when its execution ends
                        // or the reader disables it. Triggered Settings remain armed.
                        PublishStartedInventory(session, callerAuthored, state,
                            executionEnded: state == InventoryRuntimeState.Enabled, claim.Graph.StartTrigger);

                    }
                }
            }
            return snapshot;
        }
    }

    // Reverse parsing is a presentation projection of a confirmed Settings
    // deployment, never a means of claiming a reader resource.
    private ManagedRoSpecSnapshot? ProjectConfirmedSettingsObservation(
        IReadOnlyList<ILlrpParameter> roSpecs,
        IReadOnlyList<ILlrpParameter> accessSpecs)
    {
        if (AppliedInventory is not { IsCallerAuthored: false } claim)
        {
            return null;
        }

        var adapter = GetProtocolAdapter();
        var ro = roSpecs.Single(item => adapter.GetRoSpecId(item) == claim.RoSpecId);
        var ownedAccess = accessSpecs.Where(item => claim.AccessSpecIds.Contains(adapter.GetAccessSpecId(item))).ToArray();
        var actual = adapter.ParseManagedRoSpec(this, ro, ownedAccess);
        if (!ReferenceEquals(AppliedInventory, claim))
        {
            return null;
        }
        // Presentation only: the observation publisher reconciles runtime, and
        // the submitted Settings remain the current intent.
        return actual;
    }
    // Both definition sources use the same acknowledged-resource rollback.
    // A failed ADD with an unknown outcome is intentionally not treated as a successful ADD.
    private async Task RollbackDeploymentAsync(ResourceCoordinator.Deployment deployment, long generation)
    {
        if (!IsConnected || !_resources.IsCurrentGeneration(generation) ||
            (!deployment.RoAdded && deployment.AddedAccessIds.Count == 0))
        {
            return;
        }
        try
        {
            var graph = deployment.Graph;
            var adapter = GetProtocolAdapter();
            bool removeRo = false;
            var removeAccessIds = new List<uint>();
            if (deployment.RoAdded)
            {
                var ro = (await _roSpecService.GetAllCoreAsync(CancellationToken.None).ConfigureAwait(false))
                    .SingleOrDefault(item => adapter.GetRoSpecId(item) == graph.RoSpecId);
                removeRo = ro is not null && graph.MatchesRoDefinition(ro, adapter.Version, _registry);
            }
            foreach (uint accessId in deployment.AddedAccessIds)
            {
                var access = (await _accessSpecService.GetAllCoreAsync(CancellationToken.None).ConfigureAwait(false))
                    .SingleOrDefault(item => adapter.GetAccessSpecId(item) == accessId);
                if (access is not null && graph.MatchesAccessDefinition(access, adapter.Version, _registry))
                {
                    removeAccessIds.Add(accessId);
                }
            }
            if (IsConnected && _resources.IsCurrentGeneration(generation))
            {
                await _resources.RemoveGraphAsync(graph, removeAccessIds,
                    removeRo, generation, _registry, CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception cleanupFailure)
        {
            _logger.LogWarning(cleanupFailure, "Inventory deployment rollback failed; inspect remaining resources.");
        }
    }

    private void AddTransition(
        ICollection<StateTransition> transitions,
        ReaderConnectionState newState,
        Exception? error = null,
        bool deviceInitiatedClose = false)
    {
        ReaderConnectionState previousState = _connection.TransitionTo(newState);
        if (previousState == newState)
        {
            return;
        }

        transitions.Add(new StateTransition(previousState, newState, error, deviceInitiatedClose));
    }

    private void PublishTransitions(IEnumerable<StateTransition> transitions)
    {
        foreach (StateTransition transition in transitions)
        {
            PublishLifecycleEvent(ConnectionChanged, new ReaderConnectionChangedEventArgs(
                transition.PreviousState, transition.CurrentState, transition.Error, transition.DeviceInitiatedClose));
        }
    }

    private void PublishError(Exception error) =>
        PublishLifecycleEvent(ErrorOccurred, new ReaderErrorEventArgs(error, ConnectionState));

    private void PublishLifecycleEvent<T>(EventHandler<T>? handlers, T args)
    {
        if (handlers is null) { return; }
        foreach (EventHandler<T> handler in handlers.GetInvocationList())
        {
            try
            {
                handler(this, args);
            }
            catch (Exception exception)
            {
                _logger.LogError(exception,
                    "A reader lifecycle event subscriber failed for connection {ConnectionId}", ConnectionId);
            }
        }
    }

    private bool CanRouteMissingRoSpecId(InventorySession session)
    {
        if (session.OwnsResource)
        {
            if (ResourceMode != ReaderResourceMode.HighLevelRunning) { return false; }
            if (!session.HasOtherRoSpecs) { return true; }
        }
        var observation = ResourceObservation;
        if (observation.State != ReaderObservedState.Synchronized || observation.Snapshot is not { } snapshot)
        {
            return false;
        }

        bool targetIsRunning = false;
        var adapter = GetProtocolAdapter();
        foreach (ILlrpParameter roSpec in snapshot.RoSpecs)
        {
            try
            {
                if (adapter.GetRoSpecId(roSpec) == session.RoSpecId)
                {
                    if (targetIsRunning || adapter.GetRoSpecRuntimeState(roSpec) != InventoryRuntimeState.Running)
                    {
                        return false;
                    }

                    targetIsRunning = true;
                    continue;
                }
            }
            catch (ArgumentException)
            {
                // An unknown ROSpec cannot be proven inactive; fail closed for an ID-less report.
                return false;
            }

            // An enabled (wire Inactive) ROSpec can start on a trigger without a
            // notification. Only an explicitly Disabled foreign ROSpec cannot
            // execute autonomously; unknown wire states are not Disabled.
            bool disabled = roSpec switch
            {
                V101Parameters.ROSpec ro => ro.CurrentState == V101Enumerations.ROSpecState.Disabled,
                V11Parameters.ROSpec ro => ro.CurrentState == V11Enumerations.ROSpecState.Disabled,
                V20Parameters.ROSpec ro => ro.CurrentState == V20Enumerations.ROSpecState.Disabled,
                _ => false,
            };
            if (!disabled)
            {
                return false;
            }
        }

        return targetIsRunning;
    }

    private void ProcessManagedRoSpecEvent(ManagedRoSpecEventProjection notification)
    {
        if (notification.State is not { } nextState)
        {
            return;
        }

        lock (_inventory.DeliveryGate)
        {
            _state.MarkObservationStale();
            if (_inventory.Active is { OwnsResource: true } managed && notification.RoSpecId != managed.RoSpecId)
            {
                managed.HasOtherRoSpecs = true;
            }
            if (_pendingInventoryStart is { } pending && pending.RoSpecId == notification.RoSpecId)
            {
                // A successful START response acknowledges a command, not the current runtime.
                pending.LatestEvent = notification;
                return;
            }

            // STOP/DISABLE may emit an end event; their acknowledged command
            // outcome owns the final state, not the execution notification.
            if (OperationState == ReaderOperationState.Stopping)
            {
                return;
            }
            InventorySession? session = _inventory.Active;
            uint? roSpecId = notification.RoSpecId;
            if (_resources.ScopedAuthority is { } authority)
            {
                if (authority.RoSpecId == roSpecId && _resources.Confirmed is { Identity.IsCallerAuthored: true } planClaim &&
                    (session is { OwnsResource: true } && session.RoSpecId == roSpecId ||
                     session is null && authority.Lifetime == InventoryResourceLifetime.RetainOnStop))
                {
                    PublishStartedInventory(session, callerAuthored: true, nextState, notification.ExecutionEnded, planClaim.Graph.StartTrigger);
                }
                return;
            }
            if (session is { OwnsResource: false } attached)
            {
                if (attached.RoSpecId != roSpecId)
                {
                    return;
                }
                attached.SetState(nextState);
                if (notification.ExecutionEnded)
                {
                    _inventory.Complete(attached, nextState);
                    _state.SetRuntime(ReaderOperationState.Idle, ReaderResourceMode.Idle);
                }
                else
                {
                    _state.SetRuntime(ReaderOperationState.Inventorying, ReaderResourceMode.AttachedInventory);
                }
                return;
            }

            if (_resources.Confirmed is not { Identity.IsCallerAuthored: false } claim || claim.Identity.RoSpecId != roSpecId ||
                (session is not null && session.RoSpecId != roSpecId))
            {
                return;
            }

            PublishStartedInventory(session, callerAuthored: false, nextState, notification.ExecutionEnded, claim.Graph.StartTrigger);
        }
    }

    private void HandleEventProjection(ReaderEventProjection projection)
    {
        switch (projection)
        {
            case ManagedRoSpecEventProjection roSpecEvent:
                ProcessManagedRoSpecEvent(roSpecEvent);
                break;
            case GpiChangedEventProjection gpi:
                PublishGpiChanged(gpi.PortNumber, gpi.State);
                break;
            case AntennaChangedEventProjection antenna:
                PublishAntennaChanged(antenna.AntennaId, antenna.IsConnected);
                break;
            case ReportBufferOverflowEventProjection:
                PublishReportBufferOverflow();
                break;
            case ReportBufferWarningEventProjection warning:
                PublishReportBufferWarning(warning.PercentageFull);
                break;
            case ReaderExceptionEventProjection readerException:
                PublishReaderException(readerException);
                break;
            default:
                throw new InvalidOperationException($"Unsupported reader event projection '{projection.GetType().Name}'.");
        }
    }

    private void PublishGpiChanged(ushort portNumber, bool state) =>
        _events.Publish(GpiChanged, new GpiChangedEventArgs(portNumber, state));

    private void PublishReaderException(ReaderExceptionEventProjection exception) =>
        _events.Publish(ReaderExceptionOccurred, new ReaderExceptionEventArgs(
            exception.Message, exception.RoSpecId, exception.SpecIndex,
            exception.InventoryParameterSpecId, exception.AntennaId,
            exception.AccessSpecId, exception.OpSpecId));

    private void PublishKeepaliveReceived()
    {
        Volatile.Write(ref _lastKeepaliveUtcTicks, DateTimeOffset.UtcNow.UtcTicks);
        Volatile.Write(ref _keepaliveTimeoutSignaled, 0);
        _events.Publish(KeepaliveReceived, EventArgs.Empty);
    }

    private void PublishReportBufferOverflow() =>
        _events.Publish(ReportBufferOverflow, EventArgs.Empty);

    private void PublishAntennaChanged(ushort antennaId, bool isConnected) =>
        _events.Publish(AntennaChanged, new AntennaChangedEventArgs(antennaId, isConnected));

    private void PublishKeepaliveTimedOut(TimeSpan timeout, DateTimeOffset lastReceivedAt) =>
        _events.Publish(KeepaliveTimedOut, new KeepaliveTimeoutEventArgs(timeout, lastReceivedAt));

    private void PublishReportBufferWarning(byte percentageFull) =>
        _events.Publish(ReportBufferWarning, new ReportBufferWarningEventArgs(percentageFull));

    private TagReport ApplyTagReportContributors(TranslatedTagReport translated)
    {
        using var callbackScope = _connection.EnterExtensionCallback();
        var values = new TagReportExtensionBuilder();
        var context = new TagReportContributionContext(translated.Report, translated.CustomItems);
        foreach (ITagReportContributor contributor in Extensions.OfType<ITagReportContributor>())
        {
            // Commit only complete contributions. A vendor callback must not tear down
            // the standard report pump or leak its partially projected values.
            try
            {
                var staged = new TagReportExtensionBuilder();
                contributor.Contribute(context, staged);
                values.Merge(staged);
            }
            catch (Exception exception)
            {
                _logger.LogError(exception,
                    "A tag-report extension contributor failed for connection {ConnectionId}", ConnectionId);
            }
        }

        var report = translated.Report with { Extensions = values.Build() };
        var confirmed = _resources.Confirmed;
        if (confirmed is not null && report.AccessSpecId is uint id &&
            confirmed.Graph.AccessSpecs.TryGetValue(id, out var definition))
        {
            var projected = TagTidProjector.Project(report, definition);
            if (ReferenceEquals(confirmed, _resources.Confirmed))
            {
                return projected;
            }
        }
        return report;
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
    }

    private readonly record struct StateTransition(
        ReaderConnectionState PreviousState,
        ReaderConnectionState CurrentState,
        Exception? Error,
        bool DeviceInitiatedClose);

}
