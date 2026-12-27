using LlrpNet.Core.Session;
using LlrpSdk.Tests.Support;

namespace LlrpSdk.Tests;

public sealed class ReceiveFailureTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReceiveFailure_CancelsBlockedSendBeforeLifecycleDrain(bool dispose)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var escape = new CancellationTokenSource();
        var transport = new ScriptedLlrpTransport();
        await using var reader = LlrpReaderLifecycleTests.CreateReader(transport);
        await reader.ConnectAsync(timeout.Token);
        var entered = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        transport.OnSendAsync = async (_, token) =>
        {
            entered.TrySetResult(token);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, escape.Token);
            await Task.Delay(Timeout.Infinite, linked.Token);
        };
        var query = reader.QueryConfigurationAsync();
        var sendToken = await entered.Task.WaitAsync(timeout.Token);
        transport.EnqueueFailure(new IOException("Receive failed during send"));
        try
        {
            var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var registration = sendToken.Register(() => cancelled.TrySetResult());
            await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(2));
            var close = dispose ? reader.DisposeAsync().AsTask() : reader.DisconnectAsync(timeout.Token);
            await Assert.ThrowsAsync<LlrpSessionDisconnectedException>(() => query.WaitAsync(TimeSpan.FromSeconds(2)));
            Assert.True(sendToken.IsCancellationRequested);
            await close.WaitAsync(timeout.Token);
            Assert.False(reader.IsConnected);
        }
        finally
        {
            escape.Cancel();
        }
    }
}
