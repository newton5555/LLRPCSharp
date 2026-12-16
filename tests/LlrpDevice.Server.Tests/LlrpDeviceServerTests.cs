using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using LlrpDevice.Abstractions;
using LlrpDevice.Server;
using LlrpNet.Core.Diagnostics;

namespace LlrpDevice.Server.Tests;

public sealed class LlrpDeviceServerTests
{
    [Fact]
    public async Task Server_can_host_a_non_virtual_scripted_device()
    {
        await using var device = new ScriptedLlrpDevice();
        await using var server = new LlrpDeviceServer(
            new LlrpDeviceServerOptions { Port = 0 },
            device);

        await server.StartAsync();

        Assert.True(server.IsRunning);
        Assert.InRange(server.Port, 1, ushort.MaxValue);
        Assert.Equal("scripted", device.Identity.Name);

        await server.StopAsync();
        Assert.Equal(LlrpDeviceServerLifecycleState.Stopped, server.State);
    }

    [Fact]
    public async Task Server_keeps_device_configuration_and_resource_behavior_separate()
    {
        await using var device = new ScriptedLlrpDevice();
        await using var server = new LlrpDeviceServer(
            new LlrpDeviceServerOptions { Port = 0 },
            device);

        LlrpDeviceOperationResult result = await device.ApplyConfigurationAsync(new LlrpDeviceConfigurationUpdate
        {
            Gpos = [new LlrpDeviceGpoState { PortNumber = 4, State = true }],
        });

        Assert.True(result.Succeeded);
        Assert.Equal((ushort)4, Assert.Single(device.Configuration.Gpos).PortNumber);
    }

    [Fact]
    public async Task Client_disconnect_event_preserves_remote_endpoint_after_transport_disposal()
    {
        await using var device = new ScriptedLlrpDevice();
        await using var server = new LlrpDeviceServer(
            new LlrpDeviceServerOptions { Port = 0 },
            device);
        var connected = new TaskCompletionSource<LlrpDeviceClientInfo>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var disconnected = new TaskCompletionSource<LlrpDeviceClientInfo>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        server.ClientChanged += (_, args) =>
        {
            if (args.Connected)
            {
                connected.TrySetResult(args.Client);
            }
            else
            {
                disconnected.TrySetResult(args.Client);
            }
        };

        await server.StartAsync();
        using (var client = new TcpClient())
        {
            await client.ConnectAsync(IPAddress.Loopback, server.Port);
            LlrpDeviceClientInfo accepted = await connected.Task.WaitAsync(TimeSpan.FromSeconds(5));
            client.Close();

            LlrpDeviceClientInfo ended = await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.NotNull(accepted.RemoteEndPoint);
            Assert.Equal(accepted.RemoteEndPoint, ended.RemoteEndPoint);
        }
    }

    [Fact]
    public async Task Single_client_server_waits_for_closed_peer_cleanup_before_accepting_reconnect()
    {
        var observer = new BlockingReceiveObserver();
        await using var device = new ScriptedLlrpDevice();
        await using var server = new LlrpDeviceServer(
            new LlrpDeviceServerOptions
            {
                Port = 0,
                MaximumClientConnections = 1,
                ConnectionLimitPolicy = LlrpDeviceConnectionLimitPolicy.RejectAdditional,
                FrameObserver = observer,
            },
            device);
        await server.StartAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            using (var first = new TcpClient())
            {
                await first.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
                NetworkStream stream = first.GetStream();
                Assert.Equal((ushort)63, await ReadFrameTypeAsync(stream, timeout.Token));
                await Task.Delay(50, timeout.Token);
                await stream.WriteAsync(SetReaderConfigFrame(1), timeout.Token);
                await observer.ReceiveObserved.Task.WaitAsync(timeout.Token);
            }

            using var second = new TcpClient();
            await second.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
            await Task.Delay(50, timeout.Token);
            observer.Release();
            Assert.Equal((ushort)63, await ReadFrameTypeAsync(second.GetStream(), timeout.Token));
        }
        finally
        {
            observer.Release();
        }
    }

    [Fact]
    public async Task Single_client_server_does_not_expose_slot_before_shared_cleanup_finishes()
    {
        await using var device = new ScriptedLlrpDevice();
        await using var server = new LlrpDeviceServer(
            new LlrpDeviceServerOptions
            {
                Port = 0,
                MaximumClientConnections = 1,
                ConnectionLimitPolicy = LlrpDeviceConnectionLimitPolicy.RejectAdditional,
            },
            device);
        var cleanupEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseCleanup = new ManualResetEventSlim(false);
        server.ClientChanged += (_, args) =>
        {
            if (!args.Connected)
            {
                cleanupEntered.TrySetResult();
                releaseCleanup.Wait(TimeSpan.FromSeconds(10));
            }
        };
        await server.StartAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            using (var first = new TcpClient())
            {
                await first.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
                Assert.Equal((ushort)63, await ReadFrameTypeAsync(first.GetStream(), timeout.Token));
                first.Close();
            }

            await cleanupEntered.Task.WaitAsync(timeout.Token);
            using var second = new TcpClient();
            await second.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
            using (var beforeRelease = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token))
            {
                beforeRelease.CancelAfter(TimeSpan.FromMilliseconds(100));
                Exception? early = await Record.ExceptionAsync(
                    async () => _ = await ReadFrameTypeAsync(second.GetStream(), beforeRelease.Token));
                Assert.IsAssignableFrom<OperationCanceledException>(early);
            }

            releaseCleanup.Set();
            Assert.Equal((ushort)63, await ReadFrameTypeAsync(second.GetStream(), timeout.Token));
        }
        finally
        {
            releaseCleanup.Set();
        }
    }

    [Fact]
    public async Task Single_client_server_keeps_live_client_when_second_client_connects()
    {
        await using var device = new ScriptedLlrpDevice();
        await using var server = new LlrpDeviceServer(
            new LlrpDeviceServerOptions
            {
                Port = 0,
                MaximumClientConnections = 1,
                ConnectionLimitPolicy = LlrpDeviceConnectionLimitPolicy.RejectAdditional,
            },
            device);
        await server.StartAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var first = new TcpClient();
        await first.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        NetworkStream firstStream = first.GetStream();
        Assert.Equal((ushort)63, await ReadFrameTypeAsync(firstStream, timeout.Token));
        await Task.Delay(50, timeout.Token);

        for (int attempt = 0; attempt < 3; attempt++)
        {
            await firstStream.WriteAsync(SetReaderConfigFrame((uint)(attempt + 1)), timeout.Token);

            using var second = new TcpClient();
            await second.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
            Exception? rejected = await Record.ExceptionAsync(
                () => ReadFrameTypeAsync(second.GetStream(), timeout.Token));
            Assert.NotNull(rejected);
            Assert.True(rejected is IOException or SocketException, rejected.ToString());

            Assert.Equal((ushort)13, await ReadFrameTypeAsync(firstStream, timeout.Token));
            Assert.Equal(1, server.ConnectedClients.Count(static client => client.IsConnected));
        }
    }

    [Fact]
    public async Task Single_client_server_accepts_repeated_short_reconnects()
    {
        await using var device = new ScriptedLlrpDevice();
        await using var server = new LlrpDeviceServer(
            new LlrpDeviceServerOptions
            {
                Port = 0,
                MaximumClientConnections = 1,
                ConnectionLimitPolicy = LlrpDeviceConnectionLimitPolicy.RejectAdditional,
            },
            device);
        await server.StartAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        for (int attempt = 0; attempt < 25; attempt++)
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
            Assert.Equal((ushort)63, await ReadFrameTypeAsync(client.GetStream(), timeout.Token));
        }

        await server.StopAsync(timeout.Token);
        Assert.Empty(server.ConnectedClients);
    }

    [Fact]
    public async Task Replace_policy_finishes_old_client_cleanup_before_accepting_new_client()
    {
        await using var device = new ScriptedLlrpDevice();
        await using var server = new LlrpDeviceServer(
            new LlrpDeviceServerOptions
            {
                Port = 0,
                MaximumClientConnections = 1,
                ConnectionLimitPolicy = LlrpDeviceConnectionLimitPolicy.ReplaceExisting,
            },
            device);
        var events = new ConcurrentQueue<(bool Connected, string ConnectionId)>();
        server.ClientChanged += (_, args) => events.Enqueue((args.Connected, args.Client.ConnectionId));
        await server.StartAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var first = new TcpClient();
        await first.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        Assert.Equal((ushort)63, await ReadFrameTypeAsync(first.GetStream(), timeout.Token));

        using var second = new TcpClient();
        await second.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        Assert.Equal((ushort)63, await ReadFrameTypeAsync(second.GetStream(), timeout.Token));

        (bool Connected, string ConnectionId)[] snapshot = events.ToArray();
        Assert.Equal(3, snapshot.Length);
        Assert.True(snapshot[0].Connected);
        Assert.False(snapshot[1].Connected);
        Assert.Equal(snapshot[0].ConnectionId, snapshot[1].ConnectionId);
        Assert.True(snapshot[2].Connected);
        Assert.NotEqual(snapshot[0].ConnectionId, snapshot[2].ConnectionId);
        Exception? oldClosed = await Record.ExceptionAsync(
            () => ReadFrameTypeAsync(first.GetStream(), timeout.Token));
        Assert.NotNull(oldClosed);

        await server.StopAsync(timeout.Token);
        Assert.Empty(server.ConnectedClients);
    }

    [Fact]
    public async Task Server_stop_waits_for_active_client_cleanup_before_returning()
    {
        await using var device = new ScriptedLlrpDevice();
        await using var server = new LlrpDeviceServer(
            new LlrpDeviceServerOptions { Port = 0 },
            device);
        var disconnected = new TaskCompletionSource<LlrpDeviceClientInfo>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        server.ClientChanged += (_, args) =>
        {
            if (!args.Connected)
            {
                disconnected.TrySetResult(args.Client);
            }
        };
        await server.StartAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        Assert.Equal((ushort)63, await ReadFrameTypeAsync(client.GetStream(), timeout.Token));

        await server.StopAsync(timeout.Token);

        Assert.NotNull(await disconnected.Task.WaitAsync(timeout.Token));
        Assert.Empty(server.ConnectedClients);
        Exception? closed = await Record.ExceptionAsync(
            () => ReadFrameTypeAsync(client.GetStream(), timeout.Token));
        Assert.NotNull(closed);
    }

    private static byte[] SetReaderConfigFrame(uint messageId) =>
    [
        0x04, 0x03, 0x00, 0x00, 0x00, 0x0B,
        0x00, 0x00, (byte)(messageId >> 8), (byte)messageId,
        0x00,
    ];

    private static async Task<ushort> ReadFrameTypeAsync(NetworkStream stream, CancellationToken token)
    {
        byte[] header = new byte[10];
        await stream.ReadExactlyAsync(header, token);
        ushort versionAndType = BinaryPrimitives.ReadUInt16BigEndian(header);
        int frameLength = checked((int)BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(2, 4)));
        if (frameLength > header.Length)
        {
            await stream.ReadExactlyAsync(new byte[frameLength - header.Length], token);
        }

        return (ushort)(versionAndType & 0x03FF);
    }

    private sealed class BlockingReceiveObserver : ILlrpFrameObserver
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource ReceiveObserved { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release() => _release.TrySetResult();

        public async ValueTask ObserveAsync(
            LlrpFrameObservation observation,
            CancellationToken cancellationToken = default)
        {
            if (observation.Direction != LlrpFrameDirection.Receive)
            {
                return;
            }

            ReceiveObserved.TrySetResult();
            await _release.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed class ScriptedLlrpDevice : ILlrpDevice
    {
        private LlrpDeviceConfiguration _configuration = new()
        {
            Gpos = [new LlrpDeviceGpoState { PortNumber = 1, State = false }],
        };

        public LlrpDeviceIdentity Identity { get; } = new() { Name = "scripted" };

        public LlrpDeviceCapabilities Capabilities { get; } = new();

        public LlrpDeviceConfiguration Configuration => _configuration;

        public event EventHandler<LlrpDeviceEvent>? EventRaised;

        public ValueTask<LlrpDeviceOperationResult> ApplyConfigurationAsync(
            LlrpDeviceConfigurationUpdate update,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _configuration = _configuration with { Gpos = update.Gpos };
            EventRaised?.Invoke(this, new LlrpDeviceEvent { Name = "configuration.changed" });
            return ValueTask.FromResult(LlrpDeviceOperationResult.Success());
        }

        public ValueTask<IInventoryExecution> StartInventoryAsync(
            LlrpInventoryPlan plan,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult<IInventoryExecution>(new ScriptedInventoryExecution(plan));
        }

        public ValueTask<IReadOnlyList<LlrpTagAccessResult>> ExecuteTagAccessAsync(
            LlrpTagAccessRequest request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult<IReadOnlyList<LlrpTagAccessResult>>([]);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class ScriptedInventoryExecution : IInventoryExecution
    {
        public ScriptedInventoryExecution(LlrpInventoryPlan plan) => Plan = plan;

        public LlrpInventoryPlan Plan { get; }

        public ValueTask<InventoryObservationBatch> ObserveAsync(
            LlrpInventoryRound round,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(new InventoryObservationBatch());
        }

        public ValueTask StopAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
