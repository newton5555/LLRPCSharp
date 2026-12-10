using System.Collections.Concurrent;
using LlrpDevice.Server;
using LlrpDevice.Virtual.Hosting;
using LlrpNet.Core.Protocol;
using LlrpSdk;
using V101 = LlrpNet.Protocol.Messages.V1_0_1;

namespace LlrpCli.Tests;

public sealed class InteractiveInventoryIntentTests
{
    [Fact]
    public async Task UnchangedIntentReusesPreparedGraph_ChangedIntentRedeploys()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions { Port = 0, ProtocolVersion = LlrpProtocolVersion.Version101 },
        });
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(token);
        var intent = new InventoryIntentSession();
        await intent.SetAsync(reader, ["--session", "1"], token);
        await intent.PrepareAsync(reader, token);
        var prepared = reader.AppliedInventory;
        Assert.NotNull(prepared);
        received.Clear();

        var first = await intent.StartAsync(reader, token);
        Assert.Same(prepared, reader.AppliedInventory);
        Assert.DoesNotContain(V101.ADD_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.DELETE_ROSPEC.MessageType, received);
        Assert.Contains(V101.START_ROSPEC.MessageType, received);

        await intent.SetAsync(reader, ["--session", "2"], token);
        Assert.True(intent.HasPendingChanges);
        Assert.Equal((byte)1, reader.AppliedInventory!.SourceSettings!.Session);
        Assert.Equal((byte)2, (await intent.GetAsync(reader, token)).Session);
        await first.StopAsync(token);
        received.Clear();

        var second = await intent.StartAsync(reader, token);
        Assert.False(intent.HasPendingChanges);
        Assert.Equal((byte)2, reader.AppliedInventory!.SourceSettings!.Session);
        Assert.Contains(V101.ADD_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.SET_READER_CONFIG.MessageType, received);
        await second.StopAsync(token);
    }

    [Fact]
    public async Task ResetAndClearKeepLocalIntentSeparateFromDeviceResources()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions { Port = 0, ProtocolVersion = LlrpProtocolVersion.Version101 },
        });
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(token);
        var intent = new InventoryIntentSession();
        var defaults = await intent.GetAsync(reader, token);
        byte changedSession = (byte)((defaults.Session + 1) % 4);
        await intent.SetAsync(reader, ["--session", changedSession.ToString()], token);
        await intent.PrepareAsync(reader, token);
        var prepared = reader.AppliedInventory;
        received.Clear();

        await intent.ResetToDefaultsAsync(reader, token);
        Assert.True(intent.HasPendingChanges);
        Assert.Equal(defaults.Session, (await intent.GetAsync(reader, token)).Session);
        Assert.Same(prepared, reader.AppliedInventory);
        Assert.DoesNotContain(V101.ADD_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.DELETE_ROSPEC.MessageType, received);

        await intent.ClearAsync(reader, token);
        Assert.Null(reader.AppliedInventory);
        Assert.Null(reader.DesiredSettings?.Inventory);
        Assert.Empty((await reader.ObserveResourcesAsync(token)).RoSpecs);
        Assert.True(intent.HasPendingChanges);
        Assert.Equal(defaults.Session, (await intent.GetAsync(reader, token)).Session);
        Assert.Contains(V101.DELETE_ROSPEC.MessageType, received);

        var session = await intent.StartAsync(reader, token);
        Assert.Equal(defaults.Session, reader.AppliedInventory!.SourceSettings!.Session);
        Assert.False(intent.HasPendingChanges);
        await session.StopAsync(token);
    }
    [Fact]
    public async Task SaveAndLoadUseInventoryOnlySettings_RejectInvalidWithoutChangingIntent()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions { Port = 0, ProtocolVersion = LlrpProtocolVersion.Version101 },
        });
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(token);
        var intent = new InventoryIntentSession();
        await intent.SetAsync(reader, ["--session", "1"], token);
        await intent.PrepareAsync(reader, token);
        var prepared = reader.AppliedInventory;
        var path = Path.GetTempFileName();
        try
        {
            received.Clear();
            await intent.SaveAsync(reader, path, token);
            var saved = ReaderSettingsSerializer.LoadFromFile(path);
            Assert.Equal((byte)1, saved.Inventory!.Session);
            Assert.False(intent.HasPendingChanges);
            Assert.Empty(received);

            ReaderSettingsSerializer.SaveToFile(path, saved with
            {
                Configuration = new ReaderConfiguration { HoldEventsAndReportsUponReconnect = true },
                Inventory = saved.Inventory with { Session = 2 },
            });
            await intent.LoadAsync(reader, path, token);
            Assert.True(intent.HasPendingChanges);
            Assert.Equal((byte)2, (await intent.GetAsync(reader, token)).Session);
            Assert.Same(prepared, reader.AppliedInventory);

            ReaderSettingsSerializer.SaveToFile(path, new ReaderSettings());
            await Assert.ThrowsAsync<LlrpCli.Commands.CliUsageException>(() => intent.LoadAsync(reader, path, token));
            Assert.Equal((byte)2, (await intent.GetAsync(reader, token)).Session);
            Assert.Same(prepared, reader.AppliedInventory);
            Assert.DoesNotContain(V101.SET_READER_CONFIG.MessageType, received);
            Assert.DoesNotContain(V101.ADD_ROSPEC.MessageType, received);
            Assert.DoesNotContain(V101.DELETE_ROSPEC.MessageType, received);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task RestartAndStatusPreserveOrdinaryOwnershipAndReuse()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions { Port = 0, ProtocolVersion = LlrpProtocolVersion.Version101 },
        });
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(token);
        var intent = new InventoryIntentSession();
        await Assert.ThrowsAsync<InvalidOperationException>(() => intent.ValidateRestartAsync(reader, null, token));
        await intent.SetAsync(reader, ["--session", "1"], token);
        var first = await intent.StartAsync(reader, token);
        var prepared = reader.AppliedInventory;
        received.Clear();
        var cached = await intent.GetStatusAsync(reader, first, false, token);
        Assert.Empty(received);
        Assert.Equal("Inventorying", cached.Status.OperationState);
        Assert.Equal((byte)1, cached.Applied!.Session);
        Assert.False(cached.IsCallerAuthored);
        Assert.False(cached.SessionCompleted);
        await Assert.ThrowsAsync<InvalidOperationException>(() => intent.ValidateRestartAsync(reader, null, token));
        await intent.ValidateRestartAsync(reader, first, token);
        await first.StopAsync(token);
        var second = await intent.StartAsync(reader, token);
        Assert.True(first.IsCompleted);
        Assert.Same(prepared, reader.AppliedInventory);
        Assert.DoesNotContain(V101.ADD_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.DELETE_ROSPEC.MessageType, received);
        Assert.Contains(V101.STOP_ROSPEC.MessageType, received);
        Assert.Contains(V101.START_ROSPEC.MessageType, received);
        await second.StopAsync(token);
    }

    [Fact]
    public async Task OrdinaryCommandsDoNotReplaceOrClearRetainedCallerAuthoredPlan()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions { Port = 0, ProtocolVersion = LlrpProtocolVersion.Version101 },
        });
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(token);
        var intent = new InventoryIntentSession();
        var defaults = await intent.GetAsync(reader, token);
        await intent.PrepareAsync(reader, token);
        var plan = await reader.CompileInventoryPlanAsync(defaults, token);
        var session = await reader.StartInventoryPlanAsync(plan, InventoryResourceLifetime.RetainOnStop, token);
        await session.StopAsync(token);
        var applied = reader.AppliedInventory;
        Assert.True(applied!.IsCallerAuthored);
        received.Clear();
        await Assert.ThrowsAsync<InvalidOperationException>(() => intent.PrepareAsync(reader, token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => intent.StartAsync(reader, token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => intent.ValidateRestartAsync(reader, null, token));
        await Assert.ThrowsAsync<LlrpResourceConflictException>(() => intent.ClearAsync(reader, token));
        Assert.Same(applied, reader.AppliedInventory);
        Assert.DoesNotContain(V101.ADD_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.DELETE_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.START_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.STOP_ROSPEC.MessageType, received);
        var state = await intent.GetStatusAsync(reader, null, true, token);
        Assert.True(state.IsCallerAuthored);
        Assert.Null(state.Applied);
        await reader.ClearInventoryPlanAsync(token);
    }
}
