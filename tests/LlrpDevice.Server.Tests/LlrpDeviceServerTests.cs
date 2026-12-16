using System.Buffers.Binary;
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
    public async Task Single_client_server_releases_slot_when_closed_peer_is_not_yet_observed()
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
                await ReadNotificationAsync(stream, timeout.Token);
                await Task.Delay(50, timeout.Token);
                byte[] setReaderConfig =
                [
                    0x04, 0x03, 0x00, 0x00, 0x00, 0x0B, 0x00, 0x00, 0x00, 0x01, 0x00,
                ];
                await stream.WriteAsync(setReaderConfig, timeout.Token);
                await observer.ReceiveObserved.Task.WaitAsync(timeout.Token);
                first.Close();
            }

            using var second = new TcpClient();
            await second.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
            await ReadNotificationAsync(second.GetStream(), timeout.Token);
        }
        finally
        {
            observer.Release();
        }

        static async Task ReadNotificationAsync(NetworkStream stream, CancellationToken token)
        {
            byte[] header = new byte[10];
            await stream.ReadExactlyAsync(header, token);
            int frameLength = checked((int)BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(2, 4)));
            if (frameLength > header.Length)
            {
                await stream.ReadExactlyAsync(new byte[frameLength - header.Length], token);
            }
        }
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
