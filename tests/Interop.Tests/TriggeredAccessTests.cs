using System.Collections.Concurrent;
using LlrpDevice.Virtual.Hosting;
using LlrpNet.Core.Protocol;
using LlrpSdk;
using V101Messages = LlrpNet.Protocol.Messages.V1_0_1;

namespace Interop.Tests;

public sealed class TriggeredAccessTests
{
    private const string Tid = "E20034120123456789ABCDEF";

    private static VirtualLlrpDeviceHost Host(LlrpProtocolVersion version) => new(new VirtualLlrpDeviceHostOptions
    {
        Server = new() { Port = 0, ProtocolVersion = version, Reports = new() { ReportInterval = TimeSpan.FromMilliseconds(25) } },
        Device = new() { Tags = [new() { ElectronicProductCode = Convert.FromHexString("11223344"), Tid = Convert.FromHexString(Tid) }] },
    });

    public static TheoryData<LlrpProtocolVersion, InventoryStartTriggerType> Triggers()
    {
        var cases = new TheoryData<LlrpProtocolVersion, InventoryStartTriggerType>();
        foreach (var version in new[] { LlrpProtocolVersion.Version101, LlrpProtocolVersion.Version11, LlrpProtocolVersion.Version20 })
        {
            foreach (var trigger in new[] { InventoryStartTriggerType.Immediate, InventoryStartTriggerType.Gpi, InventoryStartTriggerType.Periodic })
            {
                cases.Add(version, trigger);
            }
        }
        return cases;
    }

    [Theory]
    [MemberData(nameof(Triggers))]
    public async Task WithTid_ArmsBeforeAutomaticStartAndRestarts(LlrpProtocolVersion version, InventoryStartTriggerType trigger)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var ct = timeout.Token;
        await using var host = Host(version);
        var requests = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { requests.Enqueue(e.MessageType); } };
        await host.StartAsync(ct);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(ct);
        Assert.Equal(version, reader.NegotiatedVersion);
        var settings = InventorySettings.Create(b =>
        {
            b.WithTid(6).Antennas(1).ReportEveryTag().StopManually();
            switch (trigger)
            {
                case InventoryStartTriggerType.Immediate: b.StartImmediately(); break;
                case InventoryStartTriggerType.Gpi: b.StartOnGpi(1); break;
                case InventoryStartTriggerType.Periodic: b.StartPeriodically(250, 150); break;
            }
        });
        foreach (bool restart in new[] { false, true })
        {
            requests.Clear();
            await using var session = restart ? await reader.StartPreparedInventoryAsync(ct) : await reader.StartInventoryAsync(settings, ct);
            Assert.Equal(new[] { V101Messages.ENABLE_ACCESSSPEC.MessageType, V101Messages.ENABLE_ROSPEC.MessageType },
                requests.Where(x => x is V101Messages.ENABLE_ROSPEC.MessageType or V101Messages.ENABLE_ACCESSSPEC.MessageType or V101Messages.START_ROSPEC.MessageType));
            await using var reports = session.ReadReportsAsync(ct).GetAsyncEnumerator();
            var next = reports.MoveNextAsync().AsTask();
            if (trigger == InventoryStartTriggerType.Gpi)
            {
                Assert.NotSame(next, await Task.WhenAny(next, Task.Delay(100, ct)));
                host.VirtualDevice.SetGpiState(1, true);
            }
            do
            {
                Assert.True(await next);
                Assert.True(Assert.Single(reports.Current.AccessOperationResults).Success);
                if (reports.Current.TidHex == Tid) { break; }
                next = reports.MoveNextAsync().AsTask();
            } while (true);
            await session.StopAsync(ct);
            if (trigger == InventoryStartTriggerType.Gpi) { host.VirtualDevice.SetGpiState(1, false); }
        }
        await reader.ClearInventorySettingsAsync(ct);
        var observed = await reader.ObserveResourcesAsync(ct);
        Assert.Empty(observed.RoSpecs);
        Assert.Empty(observed.AccessSpecs);
    }

    [Theory]
    [InlineData(LlrpProtocolVersion.Version101)]
    [InlineData(LlrpProtocolVersion.Version11)]
    [InlineData(LlrpProtocolVersion.Version20)]
    public async Task EndOfAccessReport_IsIndependentOfInventoryDelivery(LlrpProtocolVersion version)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var ct = timeout.Token;
        await using var host = Host(version);
        await host.StartAsync(ct);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(ct);
        var settings = InventorySettings.Create(b => b.StartImmediately().StopManually());
        await reader.PrepareInventoryAsync(settings with
        {
            Report = settings.Report with { Trigger = InventoryReportTrigger.None },
        }, ct);
        var read = await reader.ReadTidAsync(TagSelection.ByEpc("11223344"),
            timeout: TimeSpan.FromSeconds(2), cancellationToken: ct);
        Assert.Equal(Tid, read.ReadDataHex);
        Assert.Empty((await reader.ObserveResourcesAsync(ct)).AccessSpecs);
        await reader.ClearInventorySettingsAsync(ct);
    }

    [Theory]
    [InlineData(LlrpProtocolVersion.Version101)]
    [InlineData(LlrpProtocolVersion.Version11)]
    [InlineData(LlrpProtocolVersion.Version20)]
    public async Task DeferredRead_WaitsForGpiExecution(LlrpProtocolVersion version)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var ct = timeout.Token;
        await using var host = Host(version);
        var armed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.MessageObserved += (_, e) =>
        {
            if (!e.Incoming && e.MessageType == V101Messages.ENABLE_ROSPEC_RESPONSE.MessageType) { armed.TrySetResult(); }
        };
        await host.StartAsync(ct);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(ct);
        await reader.PrepareInventoryAsync(InventorySettings.Create(b => b.StartOnGpi(1).StopManually()), ct);
        // A timed-out arm must be removed before the next trigger can execute it.
        await Assert.ThrowsAsync<TimeoutException>(() => reader.ReadTidAsync(TagSelection.ByEpc("11223344"),
            timeout: TimeSpan.FromMilliseconds(100), cancellationToken: ct));
        Assert.Empty((await reader.ObserveResourcesAsync(ct)).AccessSpecs);
        armed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var read = reader.ReadTidAsync(TagSelection.ByEpc("11223344"), cancellationToken: ct);
        await Task.WhenAny(armed.Task, read).WaitAsync(ct);
        if (read.IsFaulted) { await read; }
        Assert.True(armed.Task.IsCompletedSuccessfully);
        Assert.NotSame(read, await Task.WhenAny(read, Task.Delay(100, ct)));
        host.VirtualDevice.SetGpiState(1, true);
        Assert.Equal(Tid, (await read).ReadDataHex);
        var stopped = await reader.ObserveResourcesAsync(ct);
        Assert.Empty(stopped.AccessSpecs);
        Assert.Equal(InventoryRuntimeState.Disabled, stopped.ManagedRoSpecState);
        await reader.ClearInventorySettingsAsync(ct);
    }
}
