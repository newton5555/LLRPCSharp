using System.Collections.Concurrent;
using LlrpCli.Commands;
using LlrpDevice.Server;
using LlrpDevice.Virtual.Hosting;
using LlrpNet.Core.Protocol;
using LlrpSdk;
using Spectre.Console;
using V101 = LlrpNet.Protocol.Messages.V1_0_1;

namespace LlrpCli.Tests;

public sealed class V3CommandWorkflowTests
{
    [Fact]
    public void SettingsEditorScope_SeparatesInventoryAndConfiguration()
    {
        var configuration = new ReaderConfiguration { HoldEventsAndReportsUponReconnect = true };
        var inventory = new InventorySettings { TagPopulationEstimate = 123 };
        var source = new ReaderSettings { Configuration = configuration, Inventory = inventory };
        var configOnly = SettingsEditor.ProjectScope(source, SettingsEditorScope.Configuration);
        Assert.Same(configuration, configOnly.Configuration);
        Assert.Null(configOnly.Inventory);
        var inventoryOnly = SettingsEditor.ProjectScope(source, SettingsEditorScope.Inventory);
        Assert.Same(inventory, inventoryOnly.Inventory);
        Assert.False(inventoryOnly.Configuration.HoldEventsAndReportsUponReconnect);
        Assert.Same(source, SettingsEditor.ProjectScope(source, SettingsEditorScope.Full));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Plan_CompileIsLocalAndStopHonorsResourceLifetime(bool retain)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions { Port = 0, ProtocolVersion = LlrpProtocolVersion.Version101 },
        });
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(timeout.Token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(timeout.Token);
        using var output = new StringWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings { Out = new AnsiConsoleOutput(output), Ansi = AnsiSupport.No });
        var context = new LiveSessionContext { Reader = reader };
        var plan = new LivePlanHandler(console, context);
        string file = Path.GetTempFileName();
        try
        {
            ManagedSettingsWorkflow.Save(reader, file, (await reader.GetDefaultSettingsAsync(timeout.Token)).Settings);
            received.Clear();
            await plan.HandleAsync(["plan", "compile", file], timeout.Token);
            Assert.NotNull(context.CompiledPlan);
            Assert.Empty(received);
            await plan.HandleAsync(["plan", "show"], timeout.Token);
            Assert.Empty(received);
            await plan.HandleAsync(retain ? ["plan", "start", "--retain"] : ["plan", "start"], timeout.Token);
            Assert.True(reader.AppliedInventory?.IsCallerAuthored);
            Assert.NotNull(context.InventorySession);
            await Assert.ThrowsAsync<CliUsageException>(() => plan.HandleAsync(["plan", "release", "--yes"], timeout.Token));
            await plan.HandleAsync(["plan", "stop"], timeout.Token);
            Assert.Null(context.InventorySession);
            var resources = await reader.ObserveResourcesAsync(timeout.Token);
            Assert.Equal(retain ? 1 : 0, resources.RoSpecs.Count);
            await plan.HandleAsync(["plan", "clear", "--yes"], timeout.Token);
            Assert.Null(context.CompiledPlan);
            Assert.Empty((await reader.ObserveResourcesAsync(timeout.Token)).RoSpecs);
            Assert.DoesNotContain(V101.SET_READER_CONFIG.MessageType, received);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task ConfigurationAndGpio_DoNotMutateInventoryResources()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions { Port = 0, ProtocolVersion = LlrpProtocolVersion.Version101 },
        });
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(timeout.Token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(timeout.Token);
        using var output = new StringWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings { Out = new AnsiConsoleOutput(output), Ansi = AnsiSupport.No });
        var context = new LiveSessionContext { Reader = reader };
        var configuration = new LiveConfigurationHandler(console, context);
        var gpio = new LiveGpioHandler(console, context);
        string file = Path.GetTempFileName();
        try
        {
            await reader.PrepareInventoryAsync((await reader.GetDefaultSettingsAsync(timeout.Token)).Settings.Inventory!, timeout.Token);
            var prepared = reader.AppliedInventory;
            received.Clear();
            await configuration.HandleAsync(["configuration", "save", file], timeout.Token);
            Assert.Null(ManagedSettingsWorkflow.Load(reader, file).Inventory);
            received.Clear();
            await configuration.HandleAsync(["configuration", "validate", file], timeout.Token);
            Assert.Empty(received);
            await Assert.ThrowsAsync<CliUsageException>(() => configuration.HandleAsync(["configuration", "apply", file], timeout.Token));
            await Assert.ThrowsAsync<CliUsageException>(() => gpio.HandleAsync(["gpo", "set", "1", "on"], timeout.Token));
            Assert.Empty(received);
            var tagHandler = new LiveTagAccessHandler(console, context);
            await Assert.ThrowsAsync<CliUsageException>(() => tagHandler.HandleAsync(["tag", "write-epc", "1234", "5678"], timeout.Token));
            await Assert.ThrowsAsync<CliUsageException>(() => tagHandler.HandleAsync(["tag", "kill", "tid:1234", "--dry-run", "--yes"], timeout.Token));
            Assert.Empty(received);
            await configuration.HandleAsync(["configuration", "apply", file, "--yes"], timeout.Token);
            Assert.Contains(V101.SET_READER_CONFIG.MessageType, received);
            await gpio.HandleAsync(["gpi", "status"], timeout.Token);
            await gpio.HandleAsync(["gpo", "list"], timeout.Token);
            Assert.Same(prepared, reader.AppliedInventory);
            Assert.DoesNotContain(V101.ADD_ROSPEC.MessageType, received);
            Assert.DoesNotContain(V101.DELETE_ROSPEC.MessageType, received);
            Assert.DoesNotContain(V101.START_ROSPEC.MessageType, received);
            await reader.ClearInventorySettingsAsync(timeout.Token);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task Reconnect_RemembersEndpointButDoesNotResumeInventory()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions { Port = 0, ProtocolVersion = LlrpProtocolVersion.Version101 },
        });
        await host.StartAsync(timeout.Token);
        using var output = new StringWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings { Out = new AnsiConsoleOutput(output), Ansi = AnsiSupport.No });
        var context = new LiveSessionContext();
        var inventory = new LiveInventoryHandler(console, context, new LiveMonitorHandler(console, context));
        var connection = new LiveConnectionHandler(console, context, inventory);
        await Assert.ThrowsAsync<CliUsageException>(() => connection.ReconnectAsync(timeout.Token));
        Assert.True(CliConnectionOptions.TryCreate("127.0.0.1", host.BoundPort, "1.0.1", "none", out var options, out _));
        try
        {
            Assert.True(await connection.ConnectAsync(options, timeout.Token));
            var original = context.Reader;
            await connection.DisconnectAsync(timeout.Token);
            Assert.True(await connection.ReconnectAsync(timeout.Token));
            Assert.NotSame(original, context.Reader);
            Assert.True(context.IsConnected);
            Assert.Null(context.InventorySession);
            Assert.Null(context.Reader!.AppliedInventory);
        }
        finally { await connection.DisposeAsync(); }
    }
}
