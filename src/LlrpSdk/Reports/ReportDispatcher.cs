using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace LlrpSdk;

/// <summary>Owns tag-report delivery outlets, routing, buffering and tag-access waiters.</summary>
internal sealed class ReportDispatcher
{
    private readonly Channel<TagReport> _tagReports;
    private readonly object _tagReportDeliveryGate;
    private readonly List<TagReportWaiter> _tagReportWaiters = [];
    private long _tagReportsDropped;
    private readonly Queue<EventDelivery> _pendingEvents = new();
    private readonly SemaphoreSlim _eventSignal = new(0, 1);
    private Task? _eventWorker;
    private bool _overflowPending;
    private bool _completed;
    private long _deliveryEpoch;

    private sealed record EventDelivery(TagReport Report, EventHandler<TagReportEventArgs> Observer);
    private EventHandler<TagReportEventArgs>? _tagsReported;
    private TagReportDeliveryOwner _tagReportDeliveryOwner;
    private bool _readerTagReportStreamActive;
    private bool _sessionTagReportReaderActive;
    private InventorySession? _sessionTagReportOwner;

    private enum TagReportDeliveryOwner
    {
        None,
        Session,
        ReaderAsync,
        Event,
    }

    private sealed record TagReportWaiter(
        Func<TagReport, bool> Predicate,
        Action<TagReport> OnMatch);


    private readonly LlrpReader _reader;
    private readonly InventoryController _inventory;
    private readonly int _capacity;
    private readonly Func<InventorySession, bool> _routeMissing;
    private readonly ILogger _logger;

    internal ReportDispatcher(LlrpReader reader, InventoryController inventory, int capacity,
        Func<InventorySession, bool> routeMissing)
    {
        _reader = reader;
        _inventory = inventory;
        _tagReportDeliveryGate = inventory.DeliveryGate;
        inventory.SessionActivated += OnSessionActivated;
        inventory.SessionEnded += OnSessionEnded;
        _capacity = capacity;
        _routeMissing = routeMissing;
        _logger = reader.Logger;
        _tagReports = Channel.CreateBounded<TagReport>(new BoundedChannelOptions(capacity)
        {
            AllowSynchronousContinuations = false,
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = false,
            SingleWriter = false,
        }, _ => Interlocked.Increment(ref _tagReportsDropped));
    }

    internal event EventHandler<TagReportOverflowEventArgs>? TagReportsDropped;

    internal long DroppedReportCount => Interlocked.Read(ref _tagReportsDropped);

    // Queued reports belong to one connection only. Existing stream enumerators and
    // subscriptions may remain, but they never inherit the old connection's backlog.
    internal void ResetConnection()
    {
        lock (_tagReportDeliveryGate)
        {
            ++_deliveryEpoch;
            DiscardConnectionBacklog();
            _tagReportWaiters.Clear();
            ReleaseInactiveConnectionOutlet();
        }
    }

    // These notifications run under InventoryController.DeliveryGate.
    // An active connection observer may drain its tail after stop, but the next
    // inventory begins with no queued reports from its predecessor.
    private void OnSessionActivated()
    {
        ++_deliveryEpoch;
        DiscardConnectionBacklog();
        ReleaseInactiveConnectionOutlet();
    }

    private void OnSessionEnded(InventorySession session)
    {
        ++_deliveryEpoch;
        ReleaseSessionTagReportOwnership(session);
        ReleaseInactiveConnectionOutlet();
    }

    private void DiscardConnectionBacklog()
    {
        _pendingEvents.Clear();
        _overflowPending = false;
        while (_tagReports.Reader.TryRead(out _)) { }
    }

    private void ReleaseInactiveConnectionOutlet()
    {
        if ((_tagReportDeliveryOwner == TagReportDeliveryOwner.Event && _tagsReported is null) ||
            (_tagReportDeliveryOwner == TagReportDeliveryOwner.ReaderAsync && !_readerTagReportStreamActive))
        {
            ++_deliveryEpoch;
            _tagReportDeliveryOwner = TagReportDeliveryOwner.None;
            DiscardConnectionBacklog();
        }
    }

    internal void Complete(Exception? failure)
    {
        lock (_tagReportDeliveryGate)
        {
            ResetConnection();
            _completed = true;
            _inventory.SessionActivated -= OnSessionActivated;
            _inventory.SessionEnded -= OnSessionEnded;
            _tagReports.Writer.TryComplete(failure);
            SignalEventWorker();
        }
    }

    // Called under the delivery gate; one wake is sufficient for any amount of queued work.
    private void SignalEventWorker()
    {
        _eventWorker ??= Task.Run(DispatchEventsAsync);
        if (_eventSignal.CurrentCount == 0)
        {
            _eventSignal.Release();
        }
    }

    private async Task DispatchEventsAsync()
    {
        while (true)
        {
            await _eventSignal.WaitAsync().ConfigureAwait(false);
            while (true)
            {
                EventDelivery? delivery;
                EventHandler<TagReportOverflowEventArgs>? overflow;
                long dropped;
                lock (_tagReportDeliveryGate)
                {
                    if (_completed)
                    {
                        return;
                    }
                    // Claim one delivery at a time, so a reset can discard everything
                    // that has not yet been claimed by the worker.
                    overflow = _overflowPending ? TagReportsDropped : null;
                    _overflowPending = false;
                    dropped = DroppedReportCount;
                    delivery = overflow is null && _pendingEvents.Count != 0 ? _pendingEvents.Dequeue() : null;
                    if (delivery is null && overflow is null)
                    {
                        break;
                    }
                }

                // No user code under the delivery gate or on the protocol pump.
                // A callback already claimed here may finish after a connection reset.
                if (delivery is not null)
                {
                    InvokeSubscribers(delivery.Observer, new TagReportEventArgs(delivery.Report));
                }
                if (overflow is not null)
                {
                    InvokeSubscribers(overflow, new TagReportOverflowEventArgs(_capacity, dropped));
                }
            }
        }
    }

    private void InvokeSubscribers<T>(EventHandler<T> handlers, T args)
    {
        foreach (EventHandler<T> handler in handlers.GetInvocationList())
        {
            try
            {
                handler(_reader, args);
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "A tag-report event subscriber failed for connection {ConnectionId}", _reader.ConnectionId);
            }
        }
    }

    internal async IAsyncEnumerable<TagReport> ReadTagReportsAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        AcquireReaderTagReportStream();
        try
        {
            await foreach (TagReport report in _tagReports.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return report;
            }
        }
        finally
        {
            ReleaseReaderTagReportStream();
        }
    }

    internal async IAsyncEnumerable<TagReport> ReadInventorySessionReports(
        InventorySession session,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        cancellationToken.ThrowIfCancellationRequested();
        AcquireSessionTagReportStream(session);
        try
        {
            await foreach (TagReport report in session.ReadReportsCore(cancellationToken).ConfigureAwait(false))
            {
                yield return report;
            }
        }
        finally
        {
            ReleaseSessionTagReportOwnership(session);
        }
    }

    internal void AddTagReportObserver(EventHandler<TagReportEventArgs>? handler)
    {
        if (handler is null)
        {
            return;
        }
        lock (_tagReportDeliveryGate)
        {
            if (_tagReportDeliveryOwner is TagReportDeliveryOwner.Session or TagReportDeliveryOwner.ReaderAsync)
            {
                throw CreateTagReportDeliveryConflictException(_tagReportDeliveryOwner, "TagsReported");
            }

            if (_tagReportDeliveryOwner == TagReportDeliveryOwner.None)
            {
                ++_deliveryEpoch;
                _tagReportDeliveryOwner = TagReportDeliveryOwner.Event;
                _inventory.Active?.DiscardPendingReports();
            }

            _tagsReported += handler;
        }
    }

    internal void RemoveTagReportObserver(EventHandler<TagReportEventArgs>? handler)
    {
        if (handler is null)
        {
            return;
        }

        lock (_tagReportDeliveryGate)
        {
            _tagsReported -= handler;
            if (_tagsReported is null && _tagReportDeliveryOwner == TagReportDeliveryOwner.Event)
            {
                ++_deliveryEpoch;
                _pendingEvents.Clear();
                _overflowPending = false;
                if (_inventory.Active is null)
                {
                    ReleaseInactiveConnectionOutlet();
                }
            }
        }
    }

    private void AcquireReaderTagReportStream()
    {
        lock (_tagReportDeliveryGate)
        {
            if (_tagReportDeliveryOwner is TagReportDeliveryOwner.Session or TagReportDeliveryOwner.Event)
            {
                throw CreateTagReportDeliveryConflictException(_tagReportDeliveryOwner, "ReadTagReportsAsync");
            }

            if (_readerTagReportStreamActive)
            {
                throw new InvalidOperationException(
                    "ReadTagReportsAsync already has an active consumer for this reader connection.");
            }

            if (_tagReportDeliveryOwner != TagReportDeliveryOwner.ReaderAsync)
            {
                ++_deliveryEpoch;
            }
            _tagReportDeliveryOwner = TagReportDeliveryOwner.ReaderAsync;
            _readerTagReportStreamActive = true;
            _inventory.Active?.DiscardPendingReports();
        }
    }

    private void ReleaseReaderTagReportStream()
    {
        lock (_tagReportDeliveryGate)
        {
            _readerTagReportStreamActive = false;
            if (_inventory.Active is null)
            {
                ReleaseInactiveConnectionOutlet();
            }
        }
    }

    private void AcquireSessionTagReportStream(InventorySession session)
    {
        lock (_tagReportDeliveryGate)
        {
            if (!_inventory.IsCurrent(session))
            {
                if (session.IsCompleted)
                {
                    return;
                }

                throw new InvalidOperationException(
                    "The inventory session is no longer the active session for this reader.");
            }

            if (_tagReportDeliveryOwner is TagReportDeliveryOwner.Event or TagReportDeliveryOwner.ReaderAsync)
            {
                throw CreateTagReportDeliveryConflictException(_tagReportDeliveryOwner, "InventorySession.ReadReportsAsync");
            }

            if (_sessionTagReportReaderActive)
            {
                throw new InvalidOperationException(
                    "InventorySession.ReadReportsAsync already has an active consumer for this session.");
            }

            if (_tagReportDeliveryOwner != TagReportDeliveryOwner.Session)
            {
                ++_deliveryEpoch;
            }
            _tagReportDeliveryOwner = TagReportDeliveryOwner.Session;
            _sessionTagReportOwner = session;
            _sessionTagReportReaderActive = true;
        }
    }

    internal void ReleaseSessionTagReportOwnership(InventorySession? session)
    {
        if (session is null)
        {
            return;
        }

        lock (_tagReportDeliveryGate)
        {
            // Completion and iterator disposal may arrive after a successor has
            // acquired the outlet. Only the session that claimed it can release it.
            if (_tagReportDeliveryOwner == TagReportDeliveryOwner.Session &&
                ReferenceEquals(_sessionTagReportOwner, session))
            {
                _sessionTagReportReaderActive = false;
                if (session.IsCompleted || _inventory.Active is null)
                {
                    ++_deliveryEpoch;
                    _sessionTagReportOwner = null;
                    _tagReportDeliveryOwner = TagReportDeliveryOwner.None;
                }
            }
        }
    }

    private static InvalidOperationException CreateTagReportDeliveryConflictException(
        TagReportDeliveryOwner owner,
        string requestedOutlet) =>
        new(
            $"Tag reports are already owned by {DescribeTagReportDeliveryOwner(owner)}. " +
            $"The requested {requestedOutlet} outlet is mutually exclusive; " +
            "stop the current inventory before selecting another report consumer.");

    private static string DescribeTagReportDeliveryOwner(TagReportDeliveryOwner owner) => owner switch
    {
        TagReportDeliveryOwner.Session => "InventorySession.ReadReportsAsync",
        TagReportDeliveryOwner.ReaderAsync => "ReadTagReportsAsync",
        TagReportDeliveryOwner.Event => "TagsReported",
        _ => "another report consumer",
    };

    internal IDisposable RegisterTagReportWaiter(Func<TagReport, bool> predicate, Action<TagReport> onMatch)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        ArgumentNullException.ThrowIfNull(onMatch);
        var waiter = new TagReportWaiter(predicate, onMatch);
        lock (_tagReportDeliveryGate)
        {
            _tagReportWaiters.Add(waiter);
        }

        return new TagReportWaiterLease(this, waiter);
    }

    private void RemoveTagReportWaiter(TagReportWaiter waiter)
    {
        lock (_tagReportDeliveryGate)
        {
            _tagReportWaiters.Remove(waiter);
        }
    }

    private sealed class TagReportWaiterLease : IDisposable
    {
        private readonly ReportDispatcher dispatcher;
        private readonly TagReportWaiter waiter;
        private int disposed;

        public TagReportWaiterLease(ReportDispatcher dispatcher, TagReportWaiter waiter)
        {
            this.dispatcher = dispatcher;
            this.waiter = waiter;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) == 0)
            {
                dispatcher.RemoveTagReportWaiter(waiter);
            }
        }
    }

    internal void Publish(TagReport report)
    {
        TagReportWaiter[] waiters;
        TagReportDeliveryOwner owner;
        EventHandler<TagReportEventArgs>? observer;
        InventorySession? session;
        long epoch;
        lock (_tagReportDeliveryGate)
        {
            if (_completed)
            {
                return;
            }
            epoch = _deliveryEpoch;
            waiters = _tagReportWaiters.ToArray();
            owner = _tagReportDeliveryOwner;
            observer = _tagsReported;
            session = _inventory.Active;
        }

        foreach (TagReportWaiter waiter in waiters)
        {
            try
            {
                if (waiter.Predicate(report))
                {
                    waiter.OnMatch(report);
                }
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "A tag-report waiter failed for connection {ConnectionId}", _reader.ConnectionId);
            }
        }

        lock (_tagReportDeliveryGate)
        {
            if (_completed || epoch != _deliveryEpoch)
            {
                return;
            }

            if (owner == TagReportDeliveryOwner.Event)
            {
                if (observer is not null)
                {
                    if (_pendingEvents.Count == _capacity)
                    {
                        _pendingEvents.Dequeue();
                        Interlocked.Increment(ref _tagReportsDropped);
                        _overflowPending = true;
                    }
                    _pendingEvents.Enqueue(new EventDelivery(report, observer));
                    SignalEventWorker();
                }
                return;
            }

            if (owner == TagReportDeliveryOwner.ReaderAsync)
            {
                long before = DroppedReportCount;
                _tagReports.Writer.TryWrite(report);
                if (DroppedReportCount != before)
                {
                    _overflowPending = true;
                    SignalEventWorker();
                }
                return;
            }
        }

        // ROSpecID is optional in an RO_ACCESS_REPORT. A reader may legitimately omit it when
        // ROReportSpec.EnableROSpecID is false. An attached expert session cannot claim such a
        // report while another ROSpec may be running, so it is allowed only when the last complete
        // snapshot proves that the attached ROSpec is the sole running ROSpec. Managed sessions retain
        // the historical SDK-owned routing rule; an explicit ROSpecID is always matched strictly.
        bool matchesManagedRoSpec = report.RoSpecId == session?.RoSpecId ||
            (report.RoSpecId is null &&
                session is not null && _routeMissing(session));
        if (session is not null &&
            (owner == TagReportDeliveryOwner.Session || owner == TagReportDeliveryOwner.None) &&
            matchesManagedRoSpec &&
            (report.AccessSpecId is null or 0 || session.AccessSpecIds.Contains(report.AccessSpecId.Value) ||
             (!session.OwnsResource && report.RoSpecId == session.RoSpecId)))
        {
            lock (_tagReportDeliveryGate)
            {
                if (!_completed && epoch == _deliveryEpoch && _inventory.IsCurrent(session))
                {
                    session.Publish(report);
                }
            }
        }
    }
}
