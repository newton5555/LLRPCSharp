using System.Collections.Concurrent;
using LlrpDevice.Server;
using LlrpDevice.Virtual;
using LlrpDevice.Virtual.Hosting;
using LlrpNet.Core.Protocol;
using LlrpSdk;
using V101 = LlrpNet.Protocol.Messages.V1_0_1;
using P101 = LlrpNet.Protocol.Parameters.V1_0_1;
using P11 = LlrpNet.Protocol.Parameters.V1_1;
using P20 = LlrpNet.Protocol.Parameters.V2_0;

namespace Interop.Tests;

public sealed class CrossVersionLifecycleTests
{
    private static LlrpReader Reader(int port) => LlrpReader.CreateBuilder("127.0.0.1")
        .WithPort(port).WithConnectTimeout(TimeSpan.FromSeconds(2))
        .WithRequestTimeout(TimeSpan.FromMilliseconds(750)).Build();

    [Theory]
    [InlineData(LlrpProtocolVersion.Version101, InventoryStartTriggerType.Immediate)]
    [InlineData(LlrpProtocolVersion.Version101, InventoryStartTriggerType.Periodic)]
    [InlineData(LlrpProtocolVersion.Version101, InventoryStartTriggerType.Gpi)]
    [InlineData(LlrpProtocolVersion.Version11, InventoryStartTriggerType.Immediate)]
    [InlineData(LlrpProtocolVersion.Version11, InventoryStartTriggerType.Periodic)]
    [InlineData(LlrpProtocolVersion.Version11, InventoryStartTriggerType.Gpi)]
    [InlineData(LlrpProtocolVersion.Version20, InventoryStartTriggerType.Immediate)]
    [InlineData(LlrpProtocolVersion.Version20, InventoryStartTriggerType.Periodic)]
    [InlineData(LlrpProtocolVersion.Version20, InventoryStartTriggerType.Gpi)]
    public async Task AutomaticTrigger_ProducesReportsWithoutExplicitStart(LlrpProtocolVersion version, InventoryStartTriggerType trigger)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions { Port = 0, ProtocolVersion = version,
                Reports = new LlrpDeviceReportOptions { ReportInterval = TimeSpan.FromMilliseconds(25) } },
        });
        var requests = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { requests.Enqueue(e.MessageType); } };
        await host.StartAsync(timeout.Token);
        await using var reader = Reader(host.BoundPort);
        await reader.ConnectAsync(timeout.Token);
        Assert.Equal(version, reader.NegotiatedVersion);
        var gpi = new TaskCompletionSource<GpiChangedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.GpiChanged += (_, e) => gpi.TrySetResult(e);
        if (trigger == InventoryStartTriggerType.Gpi)
        {
            await reader.ApplyConfigurationAsync(new ReaderConfiguration
            {
                Events = new EventNotificationConfiguration { GpiEventEnabled = true },
            }, timeout.Token);
        }
        var settings = InventorySettings.Create(b =>
        {
            b.ReportEveryTag().StopManually();
            switch (trigger)
            {
                case InventoryStartTriggerType.Immediate: b.StartImmediately(); break;
                case InventoryStartTriggerType.Periodic: b.StartPeriodically(250, 150); break;
                case InventoryStartTriggerType.Gpi: b.StartOnGpi(1); break;
            }
        });
        await using var session = await reader.StartInventoryAsync(settings, timeout.Token);
        await using var reports = session.ReadReportsAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
        if (trigger == InventoryStartTriggerType.Gpi)
        {
            var pending = reports.MoveNextAsync().AsTask();
            Assert.NotSame(pending, await Task.WhenAny(pending, Task.Delay(150, timeout.Token)));
            host.VirtualDevice.SetGpiState(1, true);
            Assert.True(await pending.WaitAsync(timeout.Token));
            Assert.Equal((ushort)1, (await gpi.Task.WaitAsync(timeout.Token)).PortNumber);
        }
        else
        {
            Assert.True(await reports.MoveNextAsync());
        }
        Assert.NotEmpty(reports.Current.EpcHex);
        Assert.DoesNotContain(V101.START_ROSPEC.MessageType, requests);
        await session.StopAsync(timeout.Token);
        await reader.ClearInventorySettingsAsync(timeout.Token);
        var snapshot = await reader.ObserveResourcesAsync(timeout.Token);
        Assert.Empty(snapshot.RoSpecs);
        Assert.Empty(snapshot.AccessSpecs);
    }

    [Theory]
    [InlineData(LlrpProtocolVersion.Version101)]
    [InlineData(LlrpProtocolVersion.Version11)]
    [InlineData(LlrpProtocolVersion.Version20)]
    public async Task TwoContinuousAccessSpecs_ReportsAndRetainedRestart(LlrpProtocolVersion version)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        const string tid = "E20034120123456789ABCDEF";
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions { Port = 0, ProtocolVersion = version,
                Reports = new LlrpDeviceReportOptions { ReportInterval = TimeSpan.FromMilliseconds(25) } },
            Device = new VirtualDeviceOptions
            {
                Tags = [new VirtualTagDefinition { ElectronicProductCode = Convert.FromHexString("11223344"), Tid = Convert.FromHexString(tid) }],
            },
        });
        await host.StartAsync(timeout.Token);
        await using var reader = Reader(host.BoundPort);
        await reader.ConnectAsync(timeout.Token);
        Assert.Equal(version, reader.NegotiatedVersion);
        var plan = await reader.CompileInventoryPlanAsync(InventorySettings.Create(b => b.WithTid().ReportEveryTag()), timeout.Token);
        var first = Assert.Single(plan.AccessSpecs);
        var second = first switch
        {
            P101.AccessSpec access => (LlrpNet.Protocol.Parameters.ILlrpParameter)(access with { AccessSpecID = 600 }),
            P11.AccessSpec access => access with { AccessSpecID = 600 },
            P20.AccessSpec access => access with { AccessSpecID = 600 },
            _ => throw new InvalidOperationException(),
        };
        plan = plan with { AccessSpecs = [first, second] };
        var session = await reader.StartInventoryPlanAsync(plan, InventoryResourceLifetime.RetainOnStop, timeout.Token);
        var applied = Assert.IsType<InventoryDeployment>(reader.AppliedInventory);
        Assert.Equal(2, applied.AccessSpecIds.Count);
        await CheckReports(session);
        await session.StopAsync(timeout.Token);
        var stopped = await reader.ObserveResourcesAsync(timeout.Token);
        Assert.Equal(2, stopped.AccessSpecs.Count);
        Assert.All(stopped.ManagedAccessSpecStates.Values, enabled => Assert.False(enabled));
        var restarted = await reader.StartPreparedInventoryAsync(timeout.Token);
        await CheckReports(restarted);
        await restarted.StopAsync(timeout.Token);
        await reader.ClearInventoryPlanAsync(timeout.Token);
        var cleared = await reader.ObserveResourcesAsync(timeout.Token);
        Assert.Empty(cleared.RoSpecs);
        Assert.Empty(cleared.AccessSpecs);

        async Task CheckReports(InventorySession current)
        {
            var counts = new Dictionary<uint, int>();
            await foreach (var report in current.ReadReportsAsync(timeout.Token))
            {
                if (report.AccessSpecId is not uint id || report.TidHex.Length == 0) { continue; }
                Assert.Contains(id, applied.AccessSpecIds);
                Assert.Equal(tid, report.TidHex);
                counts[id] = counts.GetValueOrDefault(id) + 1;
                if (applied.AccessSpecIds.All(key => counts.GetValueOrDefault(key) >= 2)) { break; }
            }
            Assert.All(applied.AccessSpecIds, id => Assert.True(counts.GetValueOrDefault(id) >= 2));
        }
    }

    [Theory]
    [InlineData(LlrpProtocolVersion.Version101, false, V101.DELETE_ACCESSSPEC.MessageType)]
    [InlineData(LlrpProtocolVersion.Version101, false, V101.DELETE_ROSPEC.MessageType)]
    [InlineData(LlrpProtocolVersion.Version101, true, V101.DELETE_ACCESSSPEC.MessageType)]
    [InlineData(LlrpProtocolVersion.Version101, true, V101.DELETE_ROSPEC.MessageType)]
    [InlineData(LlrpProtocolVersion.Version11, false, V101.DELETE_ACCESSSPEC.MessageType)]
    [InlineData(LlrpProtocolVersion.Version11, false, V101.DELETE_ROSPEC.MessageType)]
    [InlineData(LlrpProtocolVersion.Version11, true, V101.DELETE_ACCESSSPEC.MessageType)]
    [InlineData(LlrpProtocolVersion.Version11, true, V101.DELETE_ROSPEC.MessageType)]
    [InlineData(LlrpProtocolVersion.Version20, false, V101.DELETE_ACCESSSPEC.MessageType)]
    [InlineData(LlrpProtocolVersion.Version20, false, V101.DELETE_ROSPEC.MessageType)]
    [InlineData(LlrpProtocolVersion.Version20, true, V101.DELETE_ACCESSSPEC.MessageType)]
    [InlineData(LlrpProtocolVersion.Version20, true, V101.DELETE_ROSPEC.MessageType)]
    public async Task ClearFailure_ReconnectObservesResidualWithoutReplay(LlrpProtocolVersion version, bool disconnect, ushort messageType)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions
            {
                // This test checks inventory authority/no replay, not single-client
                // admission timing while the server is still retiring the old TCP session.
                Port = 0, ProtocolVersion = version, MaximumClientConnections = 2,
                DropResponseForMessageTypes = disconnect ? new HashSet<ushort>() : new HashSet<ushort> { messageType },
                CloseConnectionAfterRequestMessageTypes = disconnect ? new HashSet<ushort> { messageType } : new HashSet<ushort>(),
            },
        });
        var requests = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { requests.Enqueue(e.MessageType); } };
        await host.StartAsync(timeout.Token);
        await using var reader = Reader(host.BoundPort);
        await reader.ConnectAsync(timeout.Token);
        Assert.Equal(version, reader.NegotiatedVersion);
        await reader.PrepareInventoryAsync(InventorySettings.Create(b => b.WithTid()), timeout.Token);
        var faulted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.ConnectionChanged += (_, e) => { if (e.CurrentState == ReaderConnectionState.Faulted) { faulted.TrySetResult(); } };
        if (disconnect)
        {
            await Assert.ThrowsAnyAsync<Exception>(() => reader.ClearInventorySettingsAsync(timeout.Token));
            await faulted.Task.WaitAsync(timeout.Token);
        }
        else
        {
            await Assert.ThrowsAsync<TimeoutException>(() => reader.ClearInventorySettingsAsync(timeout.Token));
        }
        Assert.Null(reader.AppliedInventory);
        Assert.Single(requests, type => type == messageType);
        requests.Clear();
        await reader.ReconnectAsync(timeout.Token);
        var residual = await reader.ObserveResourcesAsync(timeout.Token);
        Assert.False(residual.HasManagedInventory);
        Assert.Null(reader.AppliedInventory);
        Assert.Equal(!disconnect && messageType == V101.DELETE_ROSPEC.MessageType ? 0 : 1, residual.RoSpecs.Count);
        Assert.Equal(disconnect && messageType == V101.DELETE_ACCESSSPEC.MessageType ? 1 : 0, residual.AccessSpecs.Count);
        Assert.DoesNotContain(requests, type => type == V101.ADD_ROSPEC.MessageType || type == V101.ADD_ACCESSSPEC.MessageType ||
            type == V101.START_ROSPEC.MessageType || type == V101.DELETE_ROSPEC.MessageType || type == V101.DELETE_ACCESSSPEC.MessageType);
    }
}
