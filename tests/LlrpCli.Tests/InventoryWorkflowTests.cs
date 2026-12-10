using System.Collections.Concurrent;
using System.Text.Json;
using LlrpCli.Commands;
using LlrpDevice.Server;
using LlrpDevice.Virtual.Hosting;
using LlrpNet.Core.Protocol;
using LlrpSdk;
using Spectre.Console;
using V101 = LlrpNet.Protocol.Messages.V1_0_1;

namespace LlrpCli.Tests;

public sealed class InventoryWorkflowTests
{
    private static VirtualLlrpDeviceHost CreateHost() => new(new VirtualLlrpDeviceHostOptions
    {
        Server = new LlrpDeviceServerOptions { Port = 0, ProtocolVersion = LlrpProtocolVersion.Version101 },
    });

    [Fact]
    public async Task Live_PrepareStartStopRestart_DoesNotApplyDeviceConfiguration()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = CreateHost();
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(timeout.Token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(timeout.Token);
        using var output = new StringWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings { Out = new AnsiConsoleOutput(output), Ansi = AnsiSupport.No });
        var context = new LiveSessionContext { Reader = reader };
        var handler = new LiveInventoryHandler(console, context, new LiveMonitorHandler(console, context));
        received.Clear();

        await Assert.ThrowsAsync<CliUsageException>(() => handler.HandleAsync(
            ["inventory", "start", "--defaults", "--monitor", "none", "--monitor-duration", "1"], timeout.Token));
        Assert.Empty(received);
        await handler.HandleAsync(["inventory", "prepare", "--defaults"], timeout.Token);
        var prepared = reader.AppliedInventory;
        Assert.NotNull(prepared);
        Assert.Null(context.InventorySession);
        Assert.Equal(InventoryRuntimeState.Disabled, (await reader.ObserveResourcesAsync(timeout.Token)).ManagedRoSpecState);
        Assert.DoesNotContain(V101.SET_READER_CONFIG.MessageType, received);
        Assert.DoesNotContain(V101.START_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.ENABLE_ROSPEC.MessageType, received);
        received.Clear();

        await handler.HandleAsync(["inventory", "start", "--monitor", "none"], timeout.Token);
        Assert.NotNull(context.InventorySession);
        Assert.Same(prepared, reader.AppliedInventory);
        await handler.HandleAsync(["inventory", "stop"], timeout.Token);
        Assert.Null(context.InventorySession);
        await handler.HandleAsync(["inventory", "start", "--monitor", "none"], timeout.Token);
        await handler.HandleAsync(["inventory", "restart", "--monitor", "none"], timeout.Token);
        Assert.NotNull(context.InventorySession);
        await handler.HandleAsync(["inventory", "status", "--refresh"], timeout.Token);
        await handler.HandleAsync(["inventory", "stop"], timeout.Token);
        Assert.DoesNotContain(V101.ADD_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.SET_READER_CONFIG.MessageType, received);
        Assert.DoesNotContain(V101.GET_READER_CONFIG.MessageType, received);
        await Assert.ThrowsAsync<CliUsageException>(() => handler.HandleAsync(["inventory", "clear"], timeout.Token));
        await handler.HandleAsync(["inventory", "clear", "--yes"], timeout.Token);
        Assert.Empty((await reader.ObserveResourcesAsync(timeout.Token)).RoSpecs);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OneShot_ConfigurationApplyIsExplicit(bool applyConfiguration)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = CreateHost();
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(timeout.Token);
        using var output = new StringWriter();
        using var error = new StringWriter();
        var args = new List<string> { "inventory", "127.0.0.1", "--port", host.BoundPort.ToString(), "--duration", "1", "--yes", "--vendor", "none" };
        if (applyConfiguration)
        {
            args.Add("--apply-configuration");
        }
        int code = await Task.Run(() => new LlrpCliApplication().Run(args, output, error), timeout.Token);
        Assert.True(code == 0, output.ToString() + error.ToString());
        using var json = JsonDocument.Parse(output.ToString());
        Assert.True(json.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal(applyConfiguration, json.RootElement.GetProperty("data").GetProperty("readerConfigurationApplied").GetBoolean());
        Assert.Equal(applyConfiguration, received.Contains(V101.SET_READER_CONFIG.MessageType));
        Assert.Contains(V101.ADD_ROSPEC.MessageType, received);
        Assert.Contains(V101.START_ROSPEC.MessageType, received);
        Assert.Contains(V101.DELETE_ROSPEC.MessageType, received);
    }
}