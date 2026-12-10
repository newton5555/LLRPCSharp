using System.Collections.Concurrent;
using LlrpCli.Commands;
using LlrpCli.Terminal;
using LlrpDevice.Server;
using LlrpDevice.Virtual.Hosting;
using LlrpNet.Core.Diagnostics;
using LlrpNet.Core.Protocol;
using LlrpSdk;
using Spectre.Console;
using V101 = LlrpNet.Protocol.Messages.V1_0_1;
using P101 = LlrpNet.Protocol.Parameters.V1_0_1;

namespace LlrpCli.Tests;

public sealed class ExpertMonitorWorkflowTests
{
    [Theory]
    [InlineData("rospec", "add", "--id", "0", "--yes")]
    [InlineData("rospec", "add", "--id", "1", "--id", "2", "--yes")]
    [InlineData("rospec", "delete", "bad", "--yes")]
    [InlineData("rospec", "delete", "0", "--yes")]
    [InlineData("rospec", "start", "1")]
    [InlineData("accessspec", "add", "--id", "2", "--rospec", "0", "--yes")]
    [InlineData("accessspec", "add", "--id", "2", "--rospec", "1", "--count", "0", "--yes")]
    [InlineData("accessspec", "delete", "--yes")]
    [InlineData("accessspec", "list", "ignored")]
    public async Task Expert_RejectsAmbiguousOrUnconfirmedCommandsWithoutWireTraffic(params string[] args)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = Host();
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(timeout.Token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(timeout.Token);
        using var output = new StringWriter();
        var expert = new LiveExpertHandler(ConsoleFor(output), new LiveSessionContext { Reader = reader });
        received.Clear();
        await Assert.ThrowsAsync<CliUsageException>(() => expert.HandleAsync(args, timeout.Token));
        Assert.Empty(received);
    }

    [Theory]
    [InlineData(LlrpProtocolVersion.Version101, LlrpProtocolVersionPolicy.Force101)]
    [InlineData(LlrpProtocolVersion.Version11, LlrpProtocolVersionPolicy.Force11)]
    [InlineData(LlrpProtocolVersion.Version20, LlrpProtocolVersionPolicy.Force20)]
    public async Task Expert_AddListAndDeleteReadOnlyAccessSpec(LlrpProtocolVersion version, LlrpProtocolVersionPolicy policy)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = Host(version);
        await host.StartAsync(timeout.Token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).WithProtocolVersionPolicy(policy).Build();
        await reader.ConnectAsync(timeout.Token);
        using var output = new StringWriter();
        var expert = new LiveExpertHandler(ConsoleFor(output), new LiveSessionContext { Reader = reader });
        await expert.HandleAsync(["rospec", "add", "--id", "100", "--yes"], timeout.Token);
        await expert.HandleAsync(["accessspec", "add", "--id", "101", "--rospec", "100", "--bank", "tid", "--word", "1", "--count", "3", "--yes"], timeout.Token);
        var resources = await reader.ObserveResourcesAsync(timeout.Token);
        Assert.Equal(version, reader.NegotiatedVersion);
        var ids = Assert.Single(resources.AccessSpecs) switch
        {
            P101.AccessSpec access => (access.AccessSpecID, access.ROSpecID),
            LlrpNet.Protocol.Parameters.V1_1.AccessSpec access => (access.AccessSpecID, access.ROSpecID),
            LlrpNet.Protocol.Parameters.V2_0.AccessSpec access => (access.AccessSpecID, access.ROSpecID),
            _ => throw new InvalidOperationException("Unexpected AccessSpec type."),
        };
        Assert.Equal((101u, 100u), ids);
        await expert.HandleAsync(["accessspec", "list"], timeout.Token);
        Assert.Contains("101", output.ToString());
        await expert.HandleAsync(["accessspec", "delete", "101", "--yes"], timeout.Token);
        await expert.HandleAsync(["rospec", "delete", "100", "--yes"], timeout.Token);
        var after = await reader.ObserveResourcesAsync(timeout.Token);
        Assert.Empty(after.RoSpecs);
        Assert.Empty(after.AccessSpecs);
    }

    [Theory]
    [InlineData("live", "frames")]
    [InlineData("frames", "1", "2")]
    [InlineData("frames", "--type", "RO_ACCESS_REPORT", "--type", "KEEPALIVE")]
    [InlineData("live", "--type", "RO_ACCESS_REPORT")]
    [InlineData("none", "1")]
    [InlineData("frames", "--type")]
    public void Monitor_RejectsIgnoredOrConflictingArguments(params string[] args) =>
        Assert.Throws<CliUsageException>(() => LiveMonitorHandler.ParseMonitorArguments(args, 0));

    [Fact]
    public void Monitor_UsesReportedSeenCountAndDoesNotInventMissingRssi()
    {
        var stats = new ConcurrentDictionary<string, LiveMonitorHandler.TagStat>();
        var report = new TagReport(new byte[] { 0x12, 0x34 }, null, null, null, null, null, null, null, null, 7, null);
        LiveMonitorHandler.ObserveTagReport(stats, report);
        LiveMonitorHandler.ObserveTagReport(stats, report with { SeenCount = 3 });
        var item = Assert.Single(stats).Value;
        Assert.Equal(10, item.ReadCount);
        Assert.Null(item.AntennaId);
        Assert.Null(item.PeakRssi);
    }

    [Fact]
    public void Monitor_DefersBoundedFrameHistory()
    {
        var session = new LiveSessionContext();
        session.BeginMonitor(LiveMonitorMode.Live, "KEEPALIVE");
        var frame = new CapturedFrame(LlrpFrameDirection.Receive, DateTimeOffset.UtcNow, []);
        for (int i = 0; i < LiveSessionContext.MaxDeferredFrames + 5; i++) { Assert.True(session.TryDeferFrameDuringLiveMonitor(frame)); }
        Assert.Equal(5, session.DeferredFramesDropped);
        Assert.Equal(LiveSessionContext.MaxDeferredFrames, session.EndMonitor().Count);
        Assert.Null(session.ActiveMonitorMode);
        Assert.Null(session.MonitorFilterType);
        Assert.False(session.TryDeferFrameDuringLiveMonitor(frame));
    }

    [Fact]
    public async Task Monitor_CancelledScopeDoesNotStopInventory_AndCanReenter()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = Host();
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(timeout.Token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(timeout.Token);
        using var output = new StringWriter();
        var console = ConsoleFor(output);
        var context = new LiveSessionContext { Reader = reader };
        var monitor = new LiveMonitorHandler(console, context);
        var inventory = new LiveInventoryHandler(console, context, monitor);
        await inventory.HandleAsync(["inventory", "start", "--defaults", "--monitor", "none"], timeout.Token);
        var active = context.InventorySession;
        received.Clear();
        for (int i = 0; i < 2; i++)
        {
            using var scope = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
            scope.CancelAfter(150);
            await monitor.MonitorAsync(LiveMonitorMode.Live, null, null, scope.Token).WaitAsync(timeout.Token);
            Assert.Null(context.ActiveMonitorMode);
            Assert.Same(active, context.InventorySession);
            Assert.False(active!.IsCompleted);
        }
        Assert.DoesNotContain(V101.STOP_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.DISABLE_ROSPEC.MessageType, received);
        await inventory.HandleAsync(["inventory", "stop"], timeout.Token);
        await inventory.HandleAsync(["inventory", "clear", "--yes"], timeout.Token);
    }

    [Fact]
    public async Task Monitor_FramesEndsWhenConnectionCloses()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = Host();
        await host.StartAsync(timeout.Token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(timeout.Token);
        using var output = new StringWriter();
        var context = new LiveSessionContext { Reader = reader };
        var monitor = new LiveMonitorHandler(ConsoleFor(output), context);
        Task running = monitor.MonitorAsync(LiveMonitorMode.Frames, null, null, timeout.Token);
        Assert.Equal(LiveMonitorMode.Frames, context.ActiveMonitorMode);
        await reader.DisconnectAsync(timeout.Token);
        await running.WaitAsync(TimeSpan.FromSeconds(3), timeout.Token);
        Assert.Null(context.ActiveMonitorMode);
        Assert.Contains("reader disconnected", output.ToString());
    }

    private static VirtualLlrpDeviceHost Host(LlrpProtocolVersion version = LlrpProtocolVersion.Version101) => new(new VirtualLlrpDeviceHostOptions
    {
        Server = new LlrpDeviceServerOptions { Port = 0, ProtocolVersion = version },
    });

    private static IAnsiConsole ConsoleFor(TextWriter output) => AnsiConsole.Create(new AnsiConsoleSettings
    {
        Out = new AnsiConsoleOutput(output), Ansi = AnsiSupport.No,
    });
}
