using Xunit;

namespace LlrpSdk.Tests;

public sealed class ReaderStateStoreTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InvalidatedObservation_CannotPublishLateSnapshot(bool reset)
    {
        var state = new ReaderStateStore();
        var original = ReaderResourceSnapshot.Empty with { CapturedAtUtc = DateTimeOffset.UtcNow };
        state.PublishObservation(state.BeginObservation(), original);
        long pending = state.BeginObservation();
        if (reset)
        {
            state.ResetObservation();
        }
        else
        {
            state.MarkObservationStale();
        }

        Assert.Throws<InvalidOperationException>(() =>
            state.PublishObservation(pending, ReaderResourceSnapshot.Empty));
        Assert.Equal(reset ? ReaderObservedState.Unknown : ReaderObservedState.Stale, state.Observation.State);
        Assert.Same(reset ? null : original, state.Observation.Snapshot);

        state.PublishObservation(state.BeginObservation(), ReaderResourceSnapshot.Empty);
        Assert.Equal(ReaderObservedState.Synchronized, state.Observation.State);
        Assert.Same(ReaderResourceSnapshot.Empty, state.Observation.Snapshot);
    }
}
