using LlrpNet.Core.Diagnostics;
using LlrpNet.Core.Transport;
using LlrpNet.Protocol.Enumerations.V1_0_1;
using LlrpNet.Protocol.Messages.V1_0_1;
using LlrpNet.Protocol.Parameters.V1_0_1;
using LlrpNet.Protocol.Registry.V1_0_1;
using LlrpSdk.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using V101Messages = LlrpNet.Protocol.Messages.V1_0_1;

namespace LlrpSdk.Tests;

public sealed class LlrpReaderOptionsTests
{
    [Fact]
    public void AutomaticReconnect_RejectsUnrepresentableTimersAtConstruction()
    {
        var max = TimeSpan.FromMilliseconds(uint.MaxValue - 1d);
        Assert.Equal(max, new LlrpAutomaticReconnectOptions(1, max, max).MaximumDelay);
        var tooLong = TimeSpan.FromDays(60);
        Assert.Throws<ArgumentOutOfRangeException>("initialDelay", () => new LlrpAutomaticReconnectOptions(1, tooLong, tooLong));
        Assert.Throws<ArgumentOutOfRangeException>("maximumDelay", () => new LlrpAutomaticReconnectOptions(1, max, tooLong));
    }

    [Fact]
    public async Task AutomaticReconnect_SynchronousFailureDoesNotLeaveCompletedWorkerRegistered()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var transport = new ScriptedLlrpTransport();
        var reader = LlrpReader.CreateBuilder("scripted.local").WithTransportFactory(_ => transport)
            .WithAutomaticReconnect(new LlrpAutomaticReconnectOptions(1, TimeSpan.FromTicks(1))).Build();
        await reader.ConnectAsync(timeout.Token);
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.ConnectionChanged += (_, e) =>
        {
            if (e.CurrentState == ReaderConnectionState.Faulted && transport.ConnectCallCount == 2)
            {
                failed.TrySetResult();
            }
        };
        transport.ConnectGate = new TaskCompletionSource<bool>();
        transport.ConnectGate.SetException(new IOException("Synchronous reconnect failure"));
        transport.EnqueueFailure(new IOException("Disconnected"));
        await failed.Task.WaitAsync(timeout.Token);
        await Task.Run(async () => await reader.DisposeAsync(), timeout.Token).WaitAsync(timeout.Token);
        Assert.Equal(1, transport.DisposeCount);
    }

    [Fact]
    public void Build_CopiesValuesIntoImmutableOptions()
    {
        var transport = new ScriptedLlrpTransport();
        var builder = new LlrpReaderBuilder(" reader.local ")
            .WithPort(6000)
            .WithConnectTimeout(TimeSpan.FromSeconds(3))
            .WithFrameAssemblyTimeout(TimeSpan.FromSeconds(2))
            .WithRequestTimeout(TimeSpan.FromSeconds(4))
            .WithMaximumFrameLength(4096)
            .WithIncomingMessageCapacity(64)
            .WithTagReportCapacity(128)
            .WithReaderEventCapacity(32)
            .WithLoggerFactory(NullLoggerFactory.Instance)
            .WithFrameObserver(NullLlrpFrameObserver.Instance)
            .WithTransportFactory(_ => transport);

        LlrpReaderOptions options = builder.BuildOptions();
        builder.WithHost("different.local").WithPort(7000).WithTagReportCapacity(256).WithReaderEventCapacity(16);

        Assert.Equal("reader.local", options.Host);
        Assert.Equal(6000, options.Port);
        Assert.Equal(TimeSpan.FromSeconds(3), options.ConnectTimeout);
        Assert.Equal(TimeSpan.FromSeconds(2), options.FrameAssemblyTimeout);
        Assert.Equal(TimeSpan.FromSeconds(4), options.RequestTimeout);
        Assert.Equal(4096U, options.MaximumFrameLength);
        Assert.Equal(64, options.IncomingMessageCapacity);
        Assert.Equal(128, options.TagReportCapacity);
        Assert.Equal(32, options.ReaderEventCapacity);
        Assert.Same(NullLoggerFactory.Instance, options.LoggerFactory);
        Assert.Same(NullLlrpFrameObserver.Instance, options.FrameObserver);
        Assert.Same(transport, options.TransportFactory(options));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(65536)]
    public void Build_RejectsInvalidPort(int port)
    {
        var builder = new LlrpReaderBuilder("reader.local").WithPort(port);

        Assert.Throws<ArgumentOutOfRangeException>(() => builder.BuildOptions());
    }

    [Fact]
    public void Build_UsesStandardTcpDefaults()
    {
        LlrpReaderOptions options = new LlrpReaderBuilder("reader.local").BuildOptions();

        Assert.Equal(LlrpTcpTransportOptions.DefaultPort, options.Port);
        Assert.Equal(TimeSpan.FromSeconds(10), options.ConnectTimeout);
        Assert.Equal(TimeSpan.FromSeconds(10), options.FrameAssemblyTimeout);
        Assert.Equal(TimeSpan.FromSeconds(30), options.RequestTimeout);
        Assert.Equal(
            LlrpReaderOptions.DefaultIncomingMessageCapacity,
            options.IncomingMessageCapacity);
        Assert.Equal(LlrpReaderOptions.DefaultTagReportCapacity, options.TagReportCapacity);
        Assert.Equal(LlrpReaderOptions.DefaultReaderEventCapacity, options.ReaderEventCapacity);
    }

    [Fact]
    public void Build_RejectsNonPositiveIncomingMessageCapacity()
    {
        var builder = new LlrpReaderBuilder("reader.local")
            .WithIncomingMessageCapacity(0);

        Assert.Throws<ArgumentOutOfRangeException>(() => builder.BuildOptions());
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(true, -1)]
    [InlineData(false, 0)]
    [InlineData(false, -1)]
    public void Build_RejectsNonPositiveIndependentCapacity(bool tagReports, int capacity)
    {
        var builder = new LlrpReaderBuilder("reader.local");
        if (tagReports)
        {
            builder.WithTagReportCapacity(capacity);
        }
        else
        {
            builder.WithReaderEventCapacity(capacity);
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => builder.BuildOptions());
    }

    [Fact]
    public void Build_CapacitySettingsAreIndependent()
    {
        var builder = new LlrpReaderBuilder("reader.local").WithIncomingMessageCapacity(3);
        var first = builder.BuildOptions();
        Assert.Equal(1024, first.TagReportCapacity);
        Assert.Equal(1024, first.ReaderEventCapacity);
        var second = builder.WithTagReportCapacity(7).WithReaderEventCapacity(2).BuildOptions();
        Assert.Equal(3, second.IncomingMessageCapacity);
        Assert.Equal(7, second.TagReportCapacity);
        Assert.Equal(2, second.ReaderEventCapacity);
        Assert.Equal(1024, first.TagReportCapacity);
        Assert.Equal(1024, first.ReaderEventCapacity);
    }

    [Fact]
    public void Build_RejectsTimeoutBeyondRuntimeTimerRange()
    {
        var builder = new LlrpReaderBuilder("reader.local")
            .WithRequestTimeout(TimeSpan.FromDays(100));

        Assert.Throws<ArgumentOutOfRangeException>(() => builder.BuildOptions());
    }

    [Fact]
    public async Task ReaderBuilder_ConfiguresProtocolAfterStandardModuleInAddedOrder()
    {
        var transport = new ScriptedLlrpTransport();
        var calls = new List<string>();
        LlrpReader reader = LlrpReader.CreateBuilder("scripted.local")
            .WithTransportFactory(_ => transport)
            .ConfigureProtocol(registry =>
            {
                V101Messages.KEEPALIVE decoded = Assert.IsType<V101Messages.KEEPALIVE>(registry.DecodeMessage(
                    LlrpTestFrames.EmptyMessage(V101Messages.KEEPALIVE.MessageType, 1)));
                Assert.Equal(1U, decoded.MessageId);
                calls.Add("first");
            })
            .ConfigureProtocol(_ => calls.Add("second"))
            .Build();

        Assert.Equal(["first", "second"], calls);
        await reader.DisposeAsync();
    }

    [Fact]
    public void ConfigureProtocol_RejectsConflictWithStandardModuleBeforeTransportCreation()
    {
        bool transportCreated = false;
        LlrpReaderBuilder builder = LlrpReader.CreateBuilder("scripted.local")
            .WithTransportFactory(_ =>
            {
                transportCreated = true;
                return new ScriptedLlrpTransport();
            })
            .ConfigureProtocol(Llrp101StandardModule.Register);

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => builder.Build());
        Assert.Contains("already registered", exception.Message, StringComparison.Ordinal);
        Assert.False(transportCreated);
    }

    [Fact]
    public async Task Build_FreezesProtocolConfigurationCallbacks()
    {
        var transport = new ScriptedLlrpTransport();
        var calls = new List<string>();
        var builder = new LlrpReaderBuilder("scripted.local")
            .WithTransportFactory(_ => transport)
            .ConfigureProtocol(_ => calls.Add("frozen"));
        LlrpReaderOptions options = builder.BuildOptions();
        builder.ConfigureProtocol(_ => calls.Add("later"));

        var reader = new LlrpReader(options);

        Assert.Equal(["frozen"], calls);
        await reader.DisposeAsync();
    }
}
