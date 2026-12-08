namespace LlrpSdk;

/// <summary>Owns reader connection state and the ordered lifecycle/operation gates.</summary>
/// <remarks>Lifecycle code may acquire the operation gate after closing the old transport.
/// Ordinary operations never acquire the lifecycle gate.</remarks>
internal sealed class ConnectionCoordinator
{
    internal SemaphoreSlim LifecycleGate { get; } = new(1, 1);
    internal SemaphoreSlim OperationGate { get; } = new(1, 1);
    // Each transition publishes a new identity. Comparing the identity rather than
    // the enum prevents Ready -> Reconnecting -> Ready from admitting old work.
    private sealed record ConnectionEpoch(ReaderConnectionState State);
    private ConnectionEpoch epoch = new(ReaderConnectionState.Disconnected);
    private int deviceInitiatedClose;

    internal ReaderConnectionState State => Volatile.Read(ref epoch).State;

    internal bool DeviceInitiatedClose
    {
        get => Volatile.Read(ref deviceInitiatedClose) != 0;
        set => Volatile.Write(ref deviceInitiatedClose, value ? 1 : 0);
    }

    internal ReaderConnectionState TransitionTo(ReaderConnectionState next)
    {
        ConnectionEpoch previous;
        do
        {
            previous = Volatile.Read(ref epoch);
            if (previous.State == next)
            {
                return next;
            }
        }
        while (!ReferenceEquals(Interlocked.CompareExchange(ref epoch, new ConnectionEpoch(next), previous), previous));

        return previous.State;
    }

    internal async Task EnterOperationAsync(CancellationToken cancellationToken)
    {
        var expected = Volatile.Read(ref epoch);
        await OperationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        if (!ReferenceEquals(expected, Volatile.Read(ref epoch)))
        {
            OperationGate.Release();
            throw new InvalidOperationException("The reader connection changed while the operation was queued.");
        }
    }
}
