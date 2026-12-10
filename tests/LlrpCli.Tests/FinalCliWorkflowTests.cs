using System.Collections.Concurrent;
using System.Text.Json;
using LlrpCli.Commands;
using LlrpDevice.Server;
using LlrpDevice.Virtual;
using LlrpDevice.Virtual.Hosting;
using LlrpNet.Core.Protocol;
using LlrpSdk;
using Spectre.Console;
using V101 = LlrpNet.Protocol.Messages.V1_0_1;

namespace LlrpCli.Tests;

public sealed class FinalCliWorkflowTests
{
    [Fact]
    public void EditorDiff_TracksSemanticChangesInsteadOfReferenceIdentity()
    {
        var original = new ReaderSettings
        {
            Inventory = new InventorySettings { AntennaIds = [1, 2], Session = 1 },
            Configuration = new ReaderConfiguration { Keepalive = new KeepaliveConfiguration { TriggerType = KeepaliveTriggerType.Periodic, IntervalMs = 5000 } },
        };
        var copy = original with { Inventory = original.Inventory with { AntennaIds = [1, 2] } };
        Assert.Empty(SettingsEditor.GetChangedPaths(original, copy));
        var updated = copy with
        {
            Inventory = copy.Inventory! with { Session = 2, TagPopulationEstimate = 128 },
            Configuration = copy.Configuration with { Keepalive = copy.Configuration.Keepalive with { IntervalMs = 1000 } },
        };
        var paths = SettingsEditor.GetChangedPaths(original, updated);
        Assert.Contains(paths, p => p.EndsWith("session", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(paths, p => p.EndsWith("tagPopulationEstimate", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(paths, p => p.EndsWith("intervalMs", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task SettingsApplyJson_ReportsActualDeploymentAndRejectsInvalidSyntax()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var host = Host(LlrpProtocolVersion.Version101);
        await host.StartAsync(timeout.Token);
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).Build();
        await reader.ConnectAsync(timeout.Token);
        using var output = new StringWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings { Out = new AnsiConsoleOutput(output), Ansi = AnsiSupport.No });
        var context = new LiveSessionContext { Reader = reader, InventoryDraft = new InventorySettings { Session = 2 } };
        var handler = new LiveSettingsHandler(console, context);
        received.Clear();
        await Assert.ThrowsAsync<CliUsageException>(() => handler.HandleAsync(["settings", "apply", "--defaults", "a", "b", "--yes", "--json"], timeout.Token));
        await Assert.ThrowsAsync<CliUsageException>(() => handler.HandleAsync(["settings", "apply", "--defaults", "--yes", "--yes"], timeout.Token));
        Assert.Empty(received);
        await handler.HandleAsync(["settings", "apply", "--defaults", "--yes", "--json"], timeout.Token);
        using var json = JsonDocument.Parse(output.ToString());
        Assert.True(json.RootElement.GetProperty("success").GetBoolean());
        Assert.True(json.RootElement.GetProperty("data").GetProperty("applied").GetBoolean());
        Assert.Null(context.InventoryDraft);
        Assert.NotNull(reader.AppliedInventory);
        Assert.Contains(V101.ADD_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.START_ROSPEC.MessageType, received);
        await reader.ClearInventorySettingsAsync(timeout.Token);
    }

    [Theory]
    [InlineData(LlrpProtocolVersion.Version101, "1.0.1")]
    [InlineData(LlrpProtocolVersion.Version11, "1.1")]
    [InlineData(LlrpProtocolVersion.Version20, "2.0")]
    public async Task OneShot_TagMemoryAndGpoRoundTrip(LlrpProtocolVersion version, string policy)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await using var host = Host(version);
        await host.StartAsync(timeout.Token);
        const string epc = "E28011710000020D056E9BEE";
        const string tid = "E20034120123456789ABCDEF";
        const string newEpc = "E28011710000020D056E9BFF";

        var read = await Invoke("tag", "read", epc, "--bank", "user", "--word", "0", "--count", "2", "--timeout", "5");
        Assert.Equal("00010002", read.GetProperty("readDataHex").GetString());
        var readTid = await Invoke("tag", "read-tid", epc, "--timeout", "5");
        Assert.Equal(tid, readTid.GetProperty("readDataHex").GetString());
        await Invoke("tag", "write", "tid:" + tid, "--bank", "user", "--word", "0", "--data", "ABCD1234", "--yes", "--timeout", "5");
        var afterWrite = await Invoke("tag", "read", epc, "--bank", "user", "--word", "0", "--count", "2", "--timeout", "5");
        Assert.Equal("ABCD1234", afterWrite.GetProperty("readDataHex").GetString());
        var writtenEpc = await Invoke("tag", "write-epc", epc, newEpc, "--yes", "--timeout", "5");
        Assert.True(writtenEpc.GetProperty("operation").GetProperty("success").GetBoolean());
        var afterEpc = await Invoke("tag", "read-tid", newEpc, "--timeout", "5");
        Assert.Equal(tid, afterEpc.GetProperty("readDataHex").GetString());

        var gpo = await Invoke("gpo", "set", "1", "on", "--yes");
        Assert.True(gpo.GetProperty("acknowledged").GetBoolean());
        var ports = await Invoke("gpo", "list");
        Assert.Contains(ports.GetProperty("ports").EnumerateArray(), p => p.GetProperty("gpoPortNumber").GetInt32() == 1 && p.GetProperty("gpoData").GetBoolean());
        await Invoke("gpo", "set", "1", "off", "--yes");
        var off = await Invoke("gpo", "list");
        Assert.Contains(off.GetProperty("ports").EnumerateArray(), p => p.GetProperty("gpoPortNumber").GetInt32() == 1 && !p.GetProperty("gpoData").GetBoolean());

        Task<JsonElement> Invoke(string group, string action, params string[] args) => InvokeExpected(0, group, action, args);
        async Task<JsonElement> InvokeExpected(int expected, string group, string action, params string[] args)
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            string[] tokens = [group, action, "127.0.0.1", "--port", host.BoundPort.ToString(), "--vendor", "none", "--llrp", policy, ..args];
            int code = await Task.Run(() => new LlrpCliApplication().Run(tokens, output, error), timeout.Token);
            Assert.True(code == expected, string.Join(" ", tokens) + Environment.NewLine + output + error);
            using var doc = JsonDocument.Parse(output.ToString());
            Assert.Equal(expected == 0, doc.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal(expected, doc.RootElement.GetProperty("exitCode").GetInt32());
            return doc.RootElement.GetProperty("data").Clone();
        }
    }

    private static VirtualLlrpDeviceHost Host(LlrpProtocolVersion version) => new(new VirtualLlrpDeviceHostOptions
    {
        Server = new LlrpDeviceServerOptions
        {
            Port = 0, ProtocolVersion = version,
            Reports = new LlrpDeviceReportOptions { ReportInterval = TimeSpan.FromMilliseconds(10), ReportCount = 1, Repeat = true },
        },
        Device = new VirtualDeviceOptions
        {
            Capabilities = VirtualDeviceOptions.CreateDefaultCapabilities() with { MaxNumberOfGpos = 1 },
            Tags = [new VirtualTagDefinition
            {
                ElectronicProductCode = Convert.FromHexString("E28011710000020D056E9BEE"),
                Tid = Convert.FromHexString("E20034120123456789ABCDEF"),
                UserMemory = [1, 2, 3, 4],
            }],
        },
    });
}
