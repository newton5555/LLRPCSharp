using System.Threading.Channels;

namespace LlrpSdk;

/// <summary>Owns one SDK-managed inventory lifetime and its isolated tag-report stream.</summary>
/// <remarks>
/// The first MoveNextAsync claims the inventory report outlet; creating an unused enumeration does not.
/// Once this session is read, the reader-level
/// <c>TagsReported</c> and <c>ReadTagReportsAsync</c> outlets are mutually exclusive until the inventory stops.
/// The bounded stream can drop reports when the consumer is slower than the reader; inspect
/// <see cref="DroppedReportCount"/> when loss matters.
/// </remarks>
public sealed class InventorySession : IAsyncDisposable
{
    private readonly LlrpReader reader;
    private readonly Channel<TagReport> reports;
    private int reportEnumeratorActive;
    private long droppedReportCount;
    private const int CompletedMask = 1 << 30;
    private int runtimeState;

    internal InventorySession(
        LlrpReader reader,
        InventorySettings? settings,
        uint roSpecId,
        uint? attachedDataAccessSpecId,
        InventoryRuntimeState initialState,
        int reportCapacity,
        bool ownsResource = true)
    {
        this.reader = reader;
        reports = Channel.CreateBounded<TagReport>(new BoundedChannelOptions(reportCapacity)
        {
            AllowSynchronousContinuations = false,
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = false,
            SingleWriter = false,
        }, _ => Interlocked.Increment(ref droppedReportCount));
        Settings = settings;
        RoSpecId = roSpecId;
        AttachedDataAccessSpecId = attachedDataAccessSpecId;
        OwnsResource = ownsResource;
        runtimeState = (int)initialState;
    }

    /// <summary>Source intent, or null when the session uses a caller-authored protocol plan.</summary>
    public InventorySettings? Settings { get; }
    public InventoryRuntimeState State => (InventoryRuntimeState)(Volatile.Read(ref runtimeState) & ~CompletedMask);
    public long DroppedReportCount => Interlocked.Read(ref droppedReportCount);
    internal bool IsCompleted => (Volatile.Read(ref runtimeState) & CompletedMask) != 0;
    internal uint RoSpecId { get; }
    internal uint? AttachedDataAccessSpecId { get; }
    internal bool OwnsResource { get; }
    // Frozen wire definition, excluding the runtime state field, for attached runs only.
    internal byte[]? AttachedRoDefinition { get; init; }

    public async IAsyncEnumerable<TagReport> ReadReportsAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Interlocked.CompareExchange(ref reportEnumeratorActive, 1, 0) != 0)
        {
            throw new InvalidOperationException("InventorySession.ReadReportsAsync already has an active consumer for this session.");
        }

        try
        {
            await foreach (var report in reader.ReadInventorySessionReports(this, cancellationToken).ConfigureAwait(false))
            {
                yield return report;
            }
        }
        finally
        {
            Volatile.Write(ref reportEnumeratorActive, 0);
        }
    }

    internal IAsyncEnumerable<TagReport> ReadReportsCore(CancellationToken cancellationToken) =>
        reports.Reader.ReadAllAsync(cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken = default) => reader.StopInventorySessionAsync(this, cancellationToken);

    public ValueTask DisposeAsync() => new(StopAsync(CancellationToken.None));

    internal void Publish(TagReport report)
    {
        reports.Writer.TryWrite(report);
    }

    internal void DiscardPendingReports()
    {
        while (reports.Reader.TryRead(out _)) { }
    }

    internal void SetState(InventoryRuntimeState state)
    {
        int previous;
        do
        {
            previous = Volatile.Read(ref runtimeState);
            if ((previous & CompletedMask) != 0)
            {
                return;
            }
        }
        while (Interlocked.CompareExchange(ref runtimeState, (int)state, previous) != previous);
    }

    internal void Complete(InventoryRuntimeState state)
    {
        int previous;
        do
        {
            previous = Volatile.Read(ref runtimeState);
            if ((previous & CompletedMask) != 0)
            {
                return;
            }
        }
        while (Interlocked.CompareExchange(ref runtimeState, (int)state | CompletedMask, previous) != previous);

        reader.ReleaseSessionTagReportOwnership(this);
        reports.Writer.TryComplete();
    }
}
