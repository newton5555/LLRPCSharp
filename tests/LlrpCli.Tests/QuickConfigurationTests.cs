using System.Collections.Concurrent;
using LlrpCli.Commands;
using LlrpDevice.Server;
using LlrpDevice.Virtual.Hosting;
using LlrpNet.Core.Protocol;
using LlrpSdk;
using Spectre.Console;
using V101 = LlrpNet.Protocol.Messages.V1_0_1;

namespace LlrpCli.Tests;

public sealed class QuickConfigurationTests
{
    [Fact]
    public void AntennaPatch_PreservesOtherFieldsAndTransmitterTuple()
    {
        var antenna = new AntennaConfigurationSettings { AntennaId = 1, TransmitPowerIndex = 10, HopTableId = 2, ChannelIndex = 3, ReceiverSensitivityIndex = 4 };
        var other = new AntennaConfigurationSettings { AntennaId = 2, ReceiverSensitivityIndex = 5 };
        var source = new ReaderConfiguration { Antennas = [antenna, other], HoldEventsAndReportsUponReconnect = true };
        var changed = ConfigurationPatch.ParseSet(["antenna", "1", "--power-index", "20", "--yes"])(source);
        Assert.Equal((ushort)20, changed.Antennas[0].TransmitPowerIndex);
        Assert.Equal(antenna.HopTableId, changed.Antennas[0].HopTableId);
        Assert.Equal(antenna.ChannelIndex, changed.Antennas[0].ChannelIndex);
        Assert.Equal(antenna.ReceiverSensitivityIndex, changed.Antennas[0].ReceiverSensitivityIndex);
        Assert.Same(other, changed.Antennas[1]);
        Assert.Same(source.Events, changed.Events);
        Assert.True(changed.HoldEventsAndReportsUponReconnect);
        Assert.Equal((ushort)10, source.Antennas[0].TransmitPowerIndex);
        Assert.Throws<CliUsageException>(() => ConfigurationPatch.ParseSet(["antenna", "3", "--power-index", "20", "--yes"])(source));
    }

    [Theory]
    [InlineData("keepalive", "5000")]
    [InlineData("keepalive", "0", "--yes")]
    [InlineData("event", "unknown", "on", "--yes")]
    [InlineData("hold-events", "maybe", "--yes")]
    [InlineData("antenna", "1", "--power-index", "10", "--power-index", "20", "--yes")]
    public void InvalidConfigurationPatch_RejectsBeforeReadback(params string[] args) =>
        Assert.Throws<CliUsageException>(() => ConfigurationPatch.ParseSet(args));

    [Theory]
    [InlineData("--session", "4")]
    [InlineData("--population", "0")]
    [InlineData("--mode", "1", "--mode", "2")]
    [InlineData("--antennas", "0,1")]
    public void InvalidInventoryPatch_RejectsWholeCommand(params string[] args) =>
        Assert.Throws<CliUsageException>(() => InventoryPatch.Parse(args));

    [Fact]
    public void AntennaSelection_RetainsOnlyRelevantOverrides()
    {
        var first = new InventoryAntennaConfiguration { AntennaId = 1, TransmitPowerIndex = 10, HopTableId = 1, ChannelIndex = 1 };
        var second = new InventoryAntennaConfiguration { AntennaId = 2, TransmitPowerIndex = 20, HopTableId = 1, ChannelIndex = 1 };
        var original = new InventorySettings { AntennaIds = [1, 2], AntennaConfigurations = [first, second] };
        var changed = InventoryPatch.Parse(["--antennas", "2", "--session", "2"])(original);
        Assert.Equal(new ushort[] { 2 }, changed.AntennaIds);
        Assert.Same(second, Assert.Single(changed.AntennaConfigurations));
        Assert.Equal(2, original.AntennaConfigurations.Count);
        Assert.Equal((byte)2, changed.Session);
    }

    [Fact]
    public async Task ConfigurationPatchAndDraft_RespectWireBoundaries()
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
        var config = new LiveConfigurationHandler(console, context);
        var inv = new LiveInventoryHandler(console, context, new LiveMonitorHandler(console, context));
        received.Clear();
        await Assert.ThrowsAsync<CliUsageException>(() => config.HandleAsync(["configuration", "set", "keepalive", "5000"], timeout.Token));
        Assert.Empty(received);
        var baseline = (await reader.QueryConfigurationAsync(timeout.Token)).Configuration;
        received.Clear();
        var set = await config.HandleAsync(["configuration", "set", "keepalive", "5000", "--yes"], timeout.Token);
        Assert.True(set.Success, output.ToString());
        Assert.Contains(V101.GET_READER_CONFIG.MessageType, received);
        Assert.Contains(V101.SET_READER_CONFIG.MessageType, received);
        var readback = (await reader.QueryConfigurationAsync(timeout.Token)).Configuration;
        Assert.Equal(5000u, readback.Keepalive.IntervalMs);
        Assert.Equal(baseline.Events, readback.Events);
        Assert.Equal(baseline.HoldEventsAndReportsUponReconnect, readback.HoldEventsAndReportsUponReconnect);
        Assert.DoesNotContain(V101.ADD_ROSPEC.MessageType, received);

        received.Clear();
        await inv.HandleAsync(["inventory", "set", "--antennas", "1", "--session", "2", "--population", "128"], timeout.Token);
        Assert.NotNull(context.InventoryDraft);
        Assert.Equal((byte)2, context.InventoryDraft.Session);
        Assert.Equal((ushort)128, context.InventoryDraft.TagPopulationEstimate);
        Assert.Null(reader.AppliedInventory);
        await inv.HandleAsync(["inventory", "get"], timeout.Token);
        await Assert.ThrowsAsync<CliUsageException>(() => inv.HandleAsync(["inventory", "start", "--monitor", "none"], timeout.Token));
        Assert.All(received, type => Assert.Equal(V101.KEEPALIVE_ACK.MessageType, type));
        await inv.HandleAsync(["inventory", "prepare"], timeout.Token);
        Assert.Null(context.InventoryDraft);
        Assert.Equal((byte)2, reader.AppliedInventory!.SourceSettings!.Session);
        Assert.Contains(V101.ADD_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.START_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.SET_READER_CONFIG.MessageType, received);
        await inv.HandleAsync(["inventory", "start", "--monitor", "none"], timeout.Token);
        Assert.NotNull(context.InventorySession);
        await inv.HandleAsync(["inventory", "stop"], timeout.Token);
        await inv.HandleAsync(["inventory", "clear", "--yes"], timeout.Token);
    }
}
