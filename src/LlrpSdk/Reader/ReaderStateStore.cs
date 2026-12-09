namespace LlrpSdk;

/// <summary>Stores client intent, the legacy settings projection and coherent resource observations.</summary>
/// <remarks>Deployment authority belongs to ResourceCoordinator, not to an observation.</remarks>
internal sealed class ReaderStateStore
{
    private ReaderSettings? desired;
    private InventorySettings? currentInventory;
    private int managedSynchronized;
    private ReaderRuntimeState runtime = new(ReaderOperationState.Idle, ReaderResourceMode.Idle);

    internal ReaderRuntimeState Runtime => Volatile.Read(ref runtime);

    internal void SetRuntime(ReaderOperationState operation, ReaderResourceMode mode) =>
        Volatile.Write(ref runtime, new ReaderRuntimeState(operation, mode));

    internal void SetOperation(ReaderOperationState operation)
    {
        ReaderRuntimeState previous;
        do
        {
            previous = Runtime;
        }
        while (!ReferenceEquals(Interlocked.CompareExchange(ref runtime,
            previous with { Operation = operation }, previous), previous));
    }

    internal void SetResourceMode(ReaderResourceMode mode)
    {
        ReaderRuntimeState previous;
        do
        {
            previous = Runtime;
        }
        while (!ReferenceEquals(Interlocked.CompareExchange(ref runtime,
            previous with { ResourceMode = mode }, previous), previous));
    }
    private readonly object observationGate = new();
    private long observationGeneration;
    private ReaderResourceObservation observation = new(ReaderObservedState.Unknown, null);

    internal ReaderSettings? Desired
    {
        get => Volatile.Read(ref desired);
        set => Volatile.Write(ref desired, value);
    }

    internal InventorySettings? CurrentInventory
    {
        get => Volatile.Read(ref currentInventory);
        set => Volatile.Write(ref currentInventory, value);
    }

    internal bool ManagedSynchronized
    {
        get => Volatile.Read(ref managedSynchronized) != 0;
        set => Volatile.Write(ref managedSynchronized, value ? 1 : 0);
    }

    internal ReaderResourceObservation Observation => Volatile.Read(ref observation);

    internal long BeginObservation()
    {
        lock (observationGate)
        {
            return ++observationGeneration;
        }
    }

    internal bool TryPublishObservation(long generation, ReaderResourceSnapshot snapshot)
    {
        lock (observationGate)
        {
            if (generation != observationGeneration)
            {
                return false;
            }

            Volatile.Write(ref observation, new ReaderResourceObservation(ReaderObservedState.Synchronized, snapshot));
            return true;
        }
    }

    internal void PublishObservation(long generation, ReaderResourceSnapshot snapshot)
    {
        if (!TryPublishObservation(generation, snapshot))
        {
            throw new InvalidOperationException("Resource observation was invalidated before publication.");
        }
    }

    internal void MarkObservationStale()
    {
        lock (observationGate)
        {
            ++observationGeneration;
            Volatile.Write(ref observation, new ReaderResourceObservation(ReaderObservedState.Stale, observation.Snapshot));
        }
    }

    internal void ResetObservation()
    {
        lock (observationGate)
        {
            ++observationGeneration;
            Volatile.Write(ref observation, new ReaderResourceObservation(ReaderObservedState.Unknown, null));
        }
    }
}
