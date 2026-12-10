using System.Collections.Concurrent;
using LlrpDevice.Server;
using LlrpDevice.Virtual.Hosting;
using LlrpNet.Core.Protocol;
using LlrpSdk;
using V101 = LlrpNet.Protocol.Messages.V1_0_1;
using P101 = LlrpNet.Protocol.Parameters.V1_0_1;
using P11 = LlrpNet.Protocol.Parameters.V1_1;
using P20 = LlrpNet.Protocol.Parameters.V2_0;

namespace Interop.Tests;

public sealed class CrossVersionFaultTests
{
    private static LlrpReader Reader(int port) => LlrpReader.CreateBuilder("127.0.0.1")
        .WithPort(port).WithConnectTimeout(TimeSpan.FromSeconds(2))
        .WithRequestTimeout(TimeSpan.FromMilliseconds(500)).Build();

    private static InventorySettings Settings => InventorySettings.Create(b => b.WithTid().StartExplicitly().StopManually());

    [Theory]
    [InlineData(LlrpProtocolVersion.Version101, false, V101.ADD_ROSPEC.MessageType)]
    [InlineData(LlrpProtocolVersion.Version101, false, V101.ADD_ACCESSSPEC.MessageType)]
    [InlineData(LlrpProtocolVersion.Version101, false, V101.START_ROSPEC.MessageType)]
    [InlineData(LlrpProtocolVersion.Version101, true, V101.ADD_ROSPEC.MessageType)]
    [InlineData(LlrpProtocolVersion.Version101, true, V101.ADD_ACCESSSPEC.MessageType)]
    [InlineData(LlrpProtocolVersion.Version101, true, V101.START_ROSPEC.MessageType)]
    [InlineData(LlrpProtocolVersion.Version11, false, V101.ADD_ROSPEC.MessageType)]
    [InlineData(LlrpProtocolVersion.Version11, false, V101.ADD_ACCESSSPEC.MessageType)]
    [InlineData(LlrpProtocolVersion.Version11, false, V101.START_ROSPEC.MessageType)]
    [InlineData(LlrpProtocolVersion.Version11, true, V101.ADD_ROSPEC.MessageType)]
    [InlineData(LlrpProtocolVersion.Version11, true, V101.ADD_ACCESSSPEC.MessageType)]
    [InlineData(LlrpProtocolVersion.Version11, true, V101.START_ROSPEC.MessageType)]
    [InlineData(LlrpProtocolVersion.Version20, false, V101.ADD_ROSPEC.MessageType)]
    [InlineData(LlrpProtocolVersion.Version20, false, V101.ADD_ACCESSSPEC.MessageType)]
    [InlineData(LlrpProtocolVersion.Version20, false, V101.START_ROSPEC.MessageType)]
    [InlineData(LlrpProtocolVersion.Version20, true, V101.ADD_ROSPEC.MessageType)]
    [InlineData(LlrpProtocolVersion.Version20, true, V101.ADD_ACCESSSPEC.MessageType)]
    [InlineData(LlrpProtocolVersion.Version20, true, V101.START_ROSPEC.MessageType)]
    public async Task AppliedMutationWithoutResponse_PreservesUnconfirmedResources(LlrpProtocolVersion version, bool plan, ushort messageType)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions
            {
                Port = 0, ProtocolVersion = version,
                DropResponseForMessageTypes = new HashSet<ushort> { messageType },
            },
        });
        var requests = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { requests.Enqueue(e.MessageType); } };
        await host.StartAsync(timeout.Token);
        await using var reader = Reader(host.BoundPort);
        await reader.ConnectAsync(timeout.Token);
        Assert.Equal(version, reader.NegotiatedVersion);
        var compiled = await reader.CompileInventoryPlanAsync(Settings, timeout.Token);
        await Assert.ThrowsAsync<TimeoutException>(async () =>
        {
            if (plan) { await reader.StartInventoryPlanAsync(compiled, timeout.Token); }
            else { await reader.StartInventoryAsync(Settings, timeout.Token); }
        });
        Assert.Null(reader.AppliedInventory);
        Assert.Equal(ReaderResourceMode.StateUnknown, reader.ResourceMode);
        Assert.Equal(ReaderOperationState.Idle, reader.OperationState);
        Assert.True(reader.IsConnected);
        var snapshot = await reader.ObserveResourcesAsync(timeout.Token);
        Assert.False(snapshot.HasManagedInventory);
        Assert.Equal(messageType == V101.START_ROSPEC.MessageType ? 0 : 1, snapshot.RoSpecs.Count);
        Assert.Equal(messageType == V101.ADD_ACCESSSPEC.MessageType ? 1 : 0, snapshot.AccessSpecs.Count);
        Assert.Single(requests, type => type == messageType);
        if (messageType == V101.ADD_ROSPEC.MessageType)
        {
            Assert.DoesNotContain(V101.DELETE_ROSPEC.MessageType, requests);
        }
        if (messageType == V101.ADD_ACCESSSPEC.MessageType)
        {
            Assert.DoesNotContain(V101.DELETE_ACCESSSPEC.MessageType, requests);
            Assert.DoesNotContain(V101.DELETE_ROSPEC.MessageType, requests);
            Assert.True(snapshot.HasForeignResources);
        }
        if (plan) { await reader.ReleaseInventoryPlanAsync(timeout.Token); }
    }

    [Theory]
    [InlineData(LlrpProtocolVersion.Version101)]
    [InlineData(LlrpProtocolVersion.Version11)]
    [InlineData(LlrpProtocolVersion.Version20)]
    public async Task RejectedAccessAdd_RollsBackConfirmedRoSpec(LlrpProtocolVersion version)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions
            {
                Port = 0, ProtocolVersion = version,
                ErrorResponseForMessageTypes = new Dictionary<ushort, LlrpDeviceServerErrorResponse>
                {
                    [V101.ADD_ACCESSSPEC.MessageType] = new(100, "Injected access rejection"),
                },
            },
        });
        await host.StartAsync(timeout.Token);
        await using var reader = Reader(host.BoundPort);
        await reader.ConnectAsync(timeout.Token);
        Assert.Equal(version, reader.NegotiatedVersion);
        var error = await Assert.ThrowsAsync<LlrpReaderOperationException>(() => reader.StartInventoryAsync(Settings, timeout.Token));
        Assert.Equal((ushort)100, error.StatusCode);
        Assert.Equal("Injected access rejection", error.ErrorDescription);
        var snapshot = await reader.ObserveResourcesAsync(timeout.Token);
        Assert.Empty(snapshot.RoSpecs);
        Assert.Empty(snapshot.AccessSpecs);
        Assert.Null(reader.AppliedInventory);
    }

    [Theory]
    [InlineData(LlrpProtocolVersion.Version101)]
    [InlineData(LlrpProtocolVersion.Version11)]
    [InlineData(LlrpProtocolVersion.Version20)]
    public async Task DisconnectDuringStop_ReconnectDoesNotAdoptOrReplayGraph(LlrpProtocolVersion version)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions
            {
                Port = 0, ProtocolVersion = version,
                CloseConnectionAfterRequestMessageTypes = new HashSet<ushort> { V101.STOP_ROSPEC.MessageType },
            },
        });
        var requests = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { requests.Enqueue(e.MessageType); } };
        await host.StartAsync(timeout.Token);
        await using var reader = Reader(host.BoundPort);
        await reader.ConnectAsync(timeout.Token);
        Assert.Equal(version, reader.NegotiatedVersion);
        var session = await reader.StartInventoryAsync(Settings, timeout.Token);
        var faulted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.ConnectionChanged += (_, e) => { if (e.CurrentState == ReaderConnectionState.Faulted) { faulted.TrySetResult(); } };
        await Assert.ThrowsAnyAsync<Exception>(() => session.StopAsync(timeout.Token));
        await faulted.Task.WaitAsync(timeout.Token);
        Assert.True(session.IsCompleted);
        Assert.Null(reader.AppliedInventory);
        requests.Clear();
        await reader.ReconnectAsync(timeout.Token);
        Assert.Equal(version, reader.NegotiatedVersion);
        Assert.True(reader.IsConnected);
        var snapshot = await reader.ObserveResourcesAsync(timeout.Token);
        Assert.Single(snapshot.RoSpecs);
        Assert.Single(snapshot.AccessSpecs);
        Assert.True(snapshot.HasForeignResources);
        Assert.False(snapshot.HasManagedInventory);
        Assert.Null(reader.AppliedInventory);
        Assert.DoesNotContain(requests, type => type == V101.ADD_ROSPEC.MessageType || type == V101.ADD_ACCESSSPEC.MessageType ||
            type == V101.START_ROSPEC.MessageType || type == V101.DELETE_ROSPEC.MessageType || type == V101.DELETE_ACCESSSPEC.MessageType);
    }
}
