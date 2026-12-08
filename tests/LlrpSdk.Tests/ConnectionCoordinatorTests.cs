namespace LlrpSdk.Tests;

public sealed class ConnectionCoordinatorTests
{
    [Fact]
    public async Task QueuedOperation_CannotEnterSuccessorConnection()
    {
        var coordinator = new ConnectionCoordinator();
        coordinator.TransitionTo(ReaderConnectionState.Ready);
        await coordinator.OperationGate.WaitAsync();
        Task pending = coordinator.EnterOperationAsync(CancellationToken.None);
        Assert.False(pending.IsCompleted);

        coordinator.TransitionTo(ReaderConnectionState.Reconnecting);
        coordinator.TransitionTo(ReaderConnectionState.Ready);
        coordinator.OperationGate.Release();

        await Assert.ThrowsAsync<InvalidOperationException>(() => pending);
        await coordinator.EnterOperationAsync(CancellationToken.None);
        coordinator.OperationGate.Release();
    }

    [Fact]
    public async Task QueuedCancellation_DoesNotReleaseAnotherOperation()
    {
        var coordinator = new ConnectionCoordinator();
        coordinator.TransitionTo(ReaderConnectionState.Ready);
        await coordinator.OperationGate.WaitAsync();
        using var cancellation = new CancellationTokenSource();
        Task pending = coordinator.EnterOperationAsync(cancellation.Token);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(0, coordinator.OperationGate.CurrentCount);
        coordinator.OperationGate.Release();
        await coordinator.EnterOperationAsync(CancellationToken.None);
        coordinator.OperationGate.Release();
    }
}
