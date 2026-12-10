using System.Collections.Concurrent;
using System.Text.Json;
using LlrpDevice.Server;
using LlrpDevice.Virtual.Hosting;
using LlrpNet.Core.Protocol;
using LlrpSdk;
using V101 = LlrpNet.Protocol.Messages.V1_0_1;

namespace LlrpCli.Tests;

public sealed class InventoryFaultTests
{
    [Fact]
    public async Task CancelAfterStart_ClearsOwnedGraphAndReturnsCancelled()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        await using var host = Host(new LlrpDeviceServerOptions { Port = 0 });
        var received = new ConcurrentQueue<ushort>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.MessageObserved += (_, e) =>
        {
            if (e.Incoming) { received.Enqueue(e.MessageType); }
            if (!e.Incoming && e.MessageType == V101.START_ROSPEC_RESPONSE.MessageType) { started.TrySetResult(); }
        };
        await host.StartAsync(timeout.Token);
        var running = Invoke(host, cancel.Token);
        await started.Task.WaitAsync(timeout.Token);
        await Task.Delay(150, timeout.Token);
        cancel.Cancel();
        var (code, json) = await running.WaitAsync(timeout.Token);
        Assert.Equal(1, code);
        Assert.Equal("cancelled", json.GetProperty("error").GetString());
        Assert.Contains(V101.DELETE_ROSPEC.MessageType, received);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(timeout.Token);
        Assert.Empty((await reader.ObserveResourcesAsync(timeout.Token)).RoSpecs);
    }

    [Fact]
    public async Task LostConnectionAfterStart_DoesNotClaimCleanup()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var host = Host(new LlrpDeviceServerOptions
        {
            Port = 0,
            CloseConnectionAfterRequestMessageTypes = new HashSet<ushort> { V101.START_ROSPEC.MessageType },
        });
        await host.StartAsync(timeout.Token);
        var (code, json) = await Invoke(host, timeout.Token).WaitAsync(timeout.Token);
        Assert.Equal(1, code);
        Assert.False(json.GetProperty("success").GetBoolean());
        Assert.Equal("cleanup_unconfirmed", json.GetProperty("error").GetString());
        Assert.False(json.GetProperty("detail").GetProperty("managedInventoryCleared").GetBoolean());
    }

    [Fact]
    public async Task LostConnectionDuringPrepare_DoesNotClaimCleanup()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var host = Host(new LlrpDeviceServerOptions
        {
            Port = 0,
            CloseConnectionAfterRequestMessageTypes = new HashSet<ushort> { V101.ADD_ROSPEC.MessageType },
        });
        await host.StartAsync(timeout.Token);
        var (code, json) = await Invoke(host, timeout.Token).WaitAsync(timeout.Token);
        Assert.Equal(1, code);
        Assert.Equal("cleanup_unconfirmed", json.GetProperty("error").GetString());
        Assert.False(json.GetProperty("detail").GetProperty("managedInventoryCleared").GetBoolean());
    }

    [Fact]
    public async Task RejectedDelete_ReturnsCleanupUnconfirmed()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var host = Host(new LlrpDeviceServerOptions
        {
            Port = 0,
            ErrorResponseForMessageTypes = new Dictionary<ushort, LlrpDeviceServerErrorResponse>
            {
                [V101.DELETE_ROSPEC.MessageType] = new(100, "injected delete rejection"),
            },
        });
        await host.StartAsync(timeout.Token);
        var (code, json) = await Invoke(host, timeout.Token, "1").WaitAsync(timeout.Token);
        Assert.Equal(1, code);
        Assert.Equal("cleanup_unconfirmed", json.GetProperty("error").GetString());
        Assert.False(json.GetProperty("detail").GetProperty("managedInventoryCleared").GetBoolean());
    }

    [Fact]
    public async Task RejectedStart_NeverReturnsSuccessfulInventory()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var host = Host(new LlrpDeviceServerOptions
        {
            Port = 0,
            ErrorResponseForMessageTypes = new Dictionary<ushort, LlrpDeviceServerErrorResponse>
            {
                [V101.START_ROSPEC.MessageType] = new(100, "injected start rejection"),
            },
        });
        await host.StartAsync(timeout.Token);
        var (code, json) = await Invoke(host, timeout.Token, "1").WaitAsync(timeout.Token);
        Assert.Equal(1, code);
        Assert.False(json.GetProperty("success").GetBoolean());
        Assert.NotEqual("cancelled", json.GetProperty("error").GetString());
    }

    private static VirtualLlrpDeviceHost Host(LlrpDeviceServerOptions options) => new(new VirtualLlrpDeviceHostOptions
    {
        Server = options,
    });

    private static Task<(int Code, JsonElement Json)> Invoke(VirtualLlrpDeviceHost host, CancellationToken token, string duration = "20") => Task.Run(() =>
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        string[] args = ["inventory", "127.0.0.1", "--port", host.BoundPort.ToString(), "--duration", duration, "--yes", "--vendor", "none"];
        int code = new LlrpCliApplication().Run(args, output, error, token);
        using var doc = JsonDocument.Parse(output.ToString());
        Assert.Equal(code, doc.RootElement.GetProperty("exitCode").GetInt32());
        Assert.Empty(error.ToString());
        return (code, doc.RootElement.Clone());
    });
}
