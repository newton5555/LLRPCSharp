using LlrpSdk.Tests.Support;

namespace LlrpSdk.Tests;

public sealed class ReaderEventDispatcherTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FullQueue_DropsNewNotification_AndResetDiscardsBacklog(bool reset)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var reader = LlrpReaderLifecycleTests.CreateReader(new ScriptedLlrpTransport());
        var dispatcher = new ReaderEventDispatcher(reader, 2);
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var seen = new System.Collections.Concurrent.ConcurrentQueue<int>();
        EventHandler<int> handler = (_, _) => throw new InvalidOperationException("Test subscriber");
        handler += (_, value) =>
        {
            seen.Enqueue(value);
            if (value == 1)
            {
                entered.TrySetResult();
                release.Wait(timeout.Token);
            }
            if (value == (reset ? 5 : 3))
            {
                finished.TrySetResult();
            }
        };

        try
        {
            dispatcher.Publish(handler, 1);
            await entered.Task.WaitAsync(timeout.Token);
            dispatcher.Publish(handler, 2);
            dispatcher.Publish(handler, 3);
            dispatcher.Publish(handler, 4);
            Assert.Equal(1, dispatcher.DroppedCount);
            if (reset)
            {
                dispatcher.ResetConnection();
                dispatcher.Publish(handler, 5);
            }
            release.Set();
            await finished.Task.WaitAsync(timeout.Token);
            Assert.Equal(reset ? new[] { 1, 5 } : new[] { 1, 2, 3 }, seen.ToArray());
            Assert.Equal(1, dispatcher.DroppedCount);
        }
        finally
        {
            release.Set();
            dispatcher.Complete();
        }
    }
}
