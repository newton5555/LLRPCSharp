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

    [Theory]
    [InlineData(LlrpProtocolVersion.Version101, LlrpProtocolVersionPolicy.Force101)]
    [InlineData(LlrpProtocolVersion.Version11, LlrpProtocolVersionPolicy.Force11)]
    [InlineData(LlrpProtocolVersion.Version20, LlrpProtocolVersionPolicy.Force20)]
    public async Task SharedTagReadsPreserveManagedSessionAndRejectMissingTargets(LlrpProtocolVersion version, LlrpProtocolVersionPolicy policy)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await using var host = Host(version);
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).WithProtocolVersionPolicy(policy).Build();
        await reader.ConnectAsync(token);
        const string epc = "E28011710000020D056E9BEE";
        const string tid = "E20034120123456789ABCDEF";
        received.Clear();
        Assert.Throws<CliUsageException>(() => TagReadWorkflow.Parse("read", ["--count", "2"]));
        Assert.Throws<CliUsageException>(() => TagReadWorkflow.Parse("read-tid", ["tid:"]));
        Assert.Throws<CliUsageException>(() => TagReadWorkflow.Parse("read", [epc]));
        Assert.Empty(received);
        var input = TagReadWorkflow.Parse("read", ["tid:" + tid, "--bank", "user", "--count", "2", "--timeout", "5"]);
        var read = TagReadWorkflow.Project("read", input, await TagReadWorkflow.ExecuteAsync(reader, "read", input, token));
        Assert.True(read.Success);
        Assert.Equal(epc, read.Epc);
        Assert.Equal("tid:" + tid, read.Selector);
        Assert.Equal("00010002", read.ReadDataHex);
        Assert.Equal(new ushort[] { 1, 2 }, read.ReadWords);
        Assert.Null(reader.AppliedInventory);
        var idle = await reader.ObserveResourcesAsync(token);
        Assert.Empty(idle.RoSpecs);
        Assert.Empty(idle.AccessSpecs);

        var session = await reader.StartInventoryAsync(new InventorySettings(), ResourceTakeoverPolicy.PreserveForeign, token);
        var claim = reader.AppliedInventory;
        received.Clear();
        var tidInput = TagReadWorkflow.Parse("read-tid", [epc, "--timeout", "5"]);
        var tidRead = TagReadWorkflow.Project("read-tid", tidInput, await TagReadWorkflow.ExecuteAsync(reader, "read-tid", tidInput, token));
        Assert.True(tidRead.Success);
        Assert.Equal(tid, tidRead.ReadDataHex);
        Assert.Equal("epc:" + epc, tidRead.Selector);
        Assert.Equal(6, tidRead.TotalWords);
        Assert.Same(claim, reader.AppliedInventory);
        Assert.False(session.IsCompleted);
        Assert.DoesNotContain(V101.STOP_ROSPEC.MessageType, received);
        Assert.DoesNotContain(V101.DELETE_ROSPEC.MessageType, received);
        await session.StopAsync(token);
        await reader.ClearInventorySettingsAsync(token);
    }

    [Theory]
    [InlineData(LlrpProtocolVersion.Version101, LlrpProtocolVersionPolicy.Force101)]
    [InlineData(LlrpProtocolVersion.Version11, LlrpProtocolVersionPolicy.Force11)]
    [InlineData(LlrpProtocolVersion.Version20, LlrpProtocolVersionPolicy.Force20)]
    public async Task SharedTagMutationsRequireSingleUseConfirmationAndPreserveResults(LlrpProtocolVersion version, LlrpProtocolVersionPolicy policy)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var token = timeout.Token;
        await using var host = Host(version, killPassword: 2);
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort).WithProtocolVersionPolicy(policy).Build();
        await reader.ConnectAsync(token);
        var mutation = new TagMutationSession();
        const string epc = "E28011710000020D056E9BEE";
        const string tid = "E20034120123456789ABCDEF";
        const string newEpc = "E28011710000020D056E9BFF";
        string[] write = [epc, "--bank", "user", "--word", "0", "--data", "ABCD1234", "--timeout", "5"];
        received.Clear();
        var dry = await mutation.RunAsync(reader, "write", [.. write, "--dry-run"], token);
        Assert.Equal("dry_run", dry.Outcome);
        var preview = await mutation.RunAsync(reader, "write", write, token);
        Assert.Equal("preview", preview.Outcome);
        Assert.Equal("epc:" + epc, preview.Selector);
        Assert.Contains("ABCD1234", preview.Requested[0].Payload);
        Assert.Empty(received);
        await Assert.ThrowsAsync<CliUsageException>(() => mutation.RunAsync(reader, "write",
            [epc, "--bank", "user", "--word", "0", "--data", "4321", "--timeout", "5", "--confirm", preview.Confirmation!], token));
        Assert.Empty(received);
        await Assert.ThrowsAsync<CliUsageException>(() => mutation.RunAsync(reader, "write", [.. write, "--confirm", preview.Confirmation!], token));
        Assert.Empty(received);
        var done = await Confirm("write", write);
        Assert.Equal("acknowledged", done.Outcome);
        Assert.Equal<ushort?>(2, Assert.Single(done.Results).WordsWritten);
        received.Clear();
        var once = await mutation.RunAsync(reader, "write", write, token);
        mutation.InvalidatePreview();
        await Assert.ThrowsAsync<CliUsageException>(() => mutation.RunAsync(reader, "write", [.. write, "--confirm", once.Confirmation!], token));
        Assert.Empty(received);
        var read = await mutation.RunAsync(reader, "sequence", [epc, "--read", "user:0:2", "--read", "tid:0:2", "--timeout", "5"], token);
        Assert.Equal("read_complete", read.Outcome);
        Assert.Equal("ABCD1234", read.Results[0].ReadDataHex);
        Assert.Equal("E2003412", read.Results[1].ReadDataHex);
        Assert.Equal(2, read.ExpectedCount);
        var sequence = await Confirm("sequence", ["tid:" + tid, "--write", "user:0:CAFE", "--read", "user:0:1", "--timeout", "5"]);
        Assert.Equal("acknowledged", sequence.Outcome);
        Assert.Equal("CAFE", sequence.Results[1].ReadDataHex);
        var written = await Confirm("write-epc", ["tid:" + tid, newEpc, "--timeout", "5"]);
        Assert.Equal("acknowledged", written.Outcome);
        Assert.Equal(tid, (await TagReadWorkflow.ReadAsync(reader, "read-tid", [newEpc, "--timeout", "5"], token)).ReadDataHex);
        var erased = await Confirm("erase", [newEpc, "--bank", "user", "--word", "0", "--count", "1", "--timeout", "5"]);
        Assert.Equal("acknowledged", erased.Outcome);
        Assert.Equal("0000", (await TagReadWorkflow.ReadAsync(reader, "read", [newEpc, "--bank", "user", "--count", "1", "--timeout", "5"], token)).ReadDataHex);
        Assert.Equal("acknowledged", (await Confirm("lock", [newEpc, "--target", "user", "--privilege", "lock", "--timeout", "5"])).Outcome);
        Assert.Equal("acknowledged", (await Confirm("lock", [newEpc, "--target", "user", "--privilege", "unlock", "--timeout", "5"])).Outcome);
        var partial = await Confirm("sequence", [newEpc, "--write", "user:0:BEEF", "--read", "user:100:1", "--timeout", "5"]);
        Assert.Equal("incomplete", partial.Outcome);
        Assert.True(partial.ReviewRequired);
        Assert.True(partial.Results[0].Success);
        Assert.False(partial.Results[1].Success);
        Assert.Equal("BEEF", (await TagReadWorkflow.ReadAsync(reader, "read", [newEpc, "--bank", "user", "--count", "1", "--timeout", "5"], token)).ReadDataHex);
        Assert.False(mutation.Review(true).ReviewRequired);
        // Disposable virtual tag only: incorrect fixture value must fail rather than report success.
        var failed = await Confirm("kill", [newEpc, "--kill-pwd", "00000001", "--timeout", "5"]);
        Assert.Equal("incomplete", failed.Outcome);
        Assert.True(failed.ReviewRequired);
        received.Clear();
        await Assert.ThrowsAsync<InvalidOperationException>(() => mutation.RunAsync(reader, "write", write, token));
        Assert.Empty(received);
        Assert.True(mutation.Review(false).ReviewRequired);
        Assert.False(mutation.Review(true).ReviewRequired);
        Assert.Empty(received);
        Assert.Equal(tid, (await TagReadWorkflow.ReadAsync(reader, "read-tid", [newEpc, "--timeout", "5"], token)).ReadDataHex);
        var killed = await Confirm("kill", [newEpc, "--kill-pwd", "00000002", "--timeout", "5"]);
        Assert.Equal("acknowledged", killed.Outcome);
        Assert.True(Assert.Single(killed.Results).Success);
        var resources = await reader.ObserveResourcesAsync(token);
        Assert.Empty(resources.RoSpecs);
        Assert.Empty(resources.AccessSpecs);

        async Task<TagMutationView> Confirm(string action, string[] args)
        {
            var proposed = await mutation.RunAsync(reader, action, args, token);
            Assert.Equal("preview", proposed.Outcome);
            if (proposed.Authorization is { } phrase)
            {
                received.Clear();
                await Assert.ThrowsAsync<CliUsageException>(() => mutation.RunAsync(reader, action, [.. args, "--confirm", proposed.Confirmation!], token));
                Assert.Empty(received);
                proposed = await mutation.RunAsync(reader, action, args, token);
                return await mutation.RunAsync(reader, action, [.. args, "--authorize", phrase, "--confirm", proposed.Confirmation!], token);
            }
            return await mutation.RunAsync(reader, action, [.. args, "--confirm", proposed.Confirmation!], token);
        }
    }

    [Fact]
    public async Task LostTagMutationResponseRequiresReviewAndDoesNotRetry()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions
            {
                Port = 0, ProtocolVersion = LlrpProtocolVersion.Version101,
                CloseConnectionAfterRequestMessageTypes = new HashSet<ushort> { V101.ADD_ACCESSSPEC.MessageType },
            },
        });
        var received = new ConcurrentQueue<ushort>();
        host.MessageObserved += (_, e) => { if (e.Incoming) { received.Enqueue(e.MessageType); } };
        await host.StartAsync(token);
        await using var reader = LlrpReader.CreateBuilder("127.0.0.1").WithPort(host.BoundPort)
            .WithProtocolVersionPolicy(LlrpProtocolVersionPolicy.Force101).Build();
        await reader.ConnectAsync(token);
        var mutation = new TagMutationSession();
        string[] args = ["E28011710000020D056E9BEE", "--bank", "user", "--data", "ABCD", "--timeout", "5"];
        received.Clear();
        var preview = await mutation.RunAsync(reader, "write", args, token);
        Assert.Empty(received);
        await Assert.ThrowsAnyAsync<Exception>(() => mutation.RunAsync(reader, "write", [.. args, "--confirm", preview.Confirmation!], token));
        Assert.True(mutation.NeedsReview);
        Assert.Equal(1, received.Count(m => m == V101.ADD_ACCESSSPEC.MessageType));
        received.Clear();
        await Assert.ThrowsAsync<InvalidOperationException>(() => mutation.RunAsync(reader, "write", args, token));
        Assert.Empty(received);
        Assert.True(mutation.Review(false).ReviewRequired);
    }

    private static VirtualLlrpDeviceHost Host(LlrpProtocolVersion version, uint killPassword = 0) => new(new VirtualLlrpDeviceHostOptions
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
                KillPassword = killPassword,
            }],
        },
    });
}
